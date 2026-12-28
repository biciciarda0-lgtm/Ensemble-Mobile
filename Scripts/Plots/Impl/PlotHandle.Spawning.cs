using System.Diagnostics;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Plots.Placement;
using Godot;
using Serilog;

namespace EnsembleRoot.Scripts.Plots;

public partial class PlotHandle
{
	private const string DynamicInstancesPath = "Instances/Dynamic";
	private const int MaxLiftPasses = 64;

	private readonly List<Obb> _liftCandidates = [];
	private readonly PlacementSolver _solver = new();

	private Node3D _dynamicInstances = null!;

	/// <summary>The creation while the plot is spawned, else null.</summary>
	public LiveCreation? Creation { get; private set; }

	private void ReadySpawning()
	{
		_dynamicInstances = GetNode<Node3D>(DynamicInstancesPath);

		if (_plot.IsSpawned)
			Spawn();

		_plot.IsSpawnedChanged += OnIsSpawnedChanged;
	}

	private void ExitSpawning() => _plot.IsSpawnedChanged -= OnIsSpawnedChanged;

	private void OnIsSpawnedChanged(bool isSpawned)
	{
		if (isSpawned)
			Spawn();
		else
			Despawn();
	}

	private void Spawn()
	{
		var stopwatch = Stopwatch.StartNew();

		var retainedState = HasRetainedField ? Creation?.CaptureLocalFieldState(_retainedFieldIds) : null;
		if (Creation != null) DisposeFieldCreation();
		foreach (var id in _retainedFieldIds)
			if (_handlesByInstanceId.TryGetValue(id, out var mirror))
			{
				mirror.Visible = true;
				mirror.ProcessMode = ProcessModeEnum.Inherit;
			}
		_retainedFieldIds.Clear();
		SetStaticInstancesEnabled(false);
		SimulationEpoch++;

		Creation = new LiveCreation { Name = "Creation", Plot = this, Origin = OriginTransform };
		_dynamicInstances.AddChild(Creation);
		Creation.Build(_plot.Instances.GetAll());
		if (retainedState != null) Creation.RestoreLocalFieldState(retainedState);

		if (retainedState == null) MoveLocalCharacterClear();
		_sinceSimulatorHeard = 0d;

		stopwatch.Stop();
		Log.Debug(
			"Spawned plot {PlotId}'s {InstanceCount} instance(s) as {AssemblyCount} assemblies in {ElapsedMs:F3} ms",
			Id, _plot.Instances.Count, Creation.Assemblies.Count, stopwatch.Elapsed.TotalMilliseconds);
	}

	private Transform3D? _garageOrigin;
	private long _activeServiceBus;
	private VehicleControlGroupStore? _boundControlGroups;
	internal bool InField => _garageOrigin.HasValue;

	/// <summary>Binds the live HUD/session control group store so field edits update real vehicle profiles.</summary>
	public void BindControlGroups(VehicleControlGroupStore store) => _boundControlGroups = store;

	private long ResolvePrimaryControlBus()
	{
		foreach (var inst in _plot.Instances.GetAll())
		{
			if (inst.Properties.Source.All.ContainsKey("controlBus"))
			{
				var bus = inst.Properties.GetValue("controlBus").AsInt64();
				if (bus > 0) return bus;
			}
		}
		return 0L;
	}

	internal readonly record struct ParkedPose(int Id, Vector3 Position, Quaternion Rotation);

	// Carry the build geometry by its chassis. Wheel spin and suspension travel
	// must never become permanent changes to the saved attachment geometry.
	internal bool TryGetParkedPoses(out ParkedPose[] poses, bool saving = false)
	{
		poses = [];
		if (Creation is not { } live || (!saving && live.Seats.Any(s => s.Occupant != null))) return false;
		var changes = new Dictionary<int, Transform3D>();
		var origin = OriginTransform;
		var inverse = origin.AffineInverse();
		var chassis = live.Seats.Select(s => s.Handle.Assembly).OfType<Assembly>().ToHashSet();
		foreach (var group in live.Assemblies.GroupBy(b => b.ControlGroup))
		{
			if (group.Any(b => b.IsKilled)) return false;
			var root = group.OrderByDescending(b => chassis.Contains(b)).ThenBy(b => b.TireRadius > 0f)
				.ThenByDescending(b => b.Mass).ThenBy(b => b.Id).First();
			if (!root.TryReadChassis(saving, out var current)) return false;
			var delta = live.FieldDelta(root, current);
			if (!delta.IsFinite()) return false;
			changes[group.Key] = inverse * delta * origin;
		}
		var next = new ParkedPose[_plot.Instances.Count];
		var index = 0;
		foreach (var item in _plot.Instances.GetAll())
		{
			if (!live.FieldBodies.TryGetValue(item.Id, out var body))
			{
				if (!saving || !HasRetainedField) return false;
				next[index++] = new(item.Id, item.Position, item.Rotation);
				continue;
			}
			if (!changes.TryGetValue(body.ControlGroup, out var delta)) return false;
			var pose = (delta * GetInstanceTransform(item)).Orthonormalized();
			if (!pose.IsFinite()) return false;
			next[index++] = new(item.Id, pose.Origin / GridToWorldScale, pose.Basis.GetRotationQuaternion());
		}
		if (!CanApplyParkedPoses(next)) return false;
		poses = next;
		return true;
	}

	internal bool CanApplyParkedPoses(ParkedPose[] poses)
	{
		if (poses.Length != _plot.Instances.Count) return false;
		var ids = new HashSet<int>();
		var occupied = new ObbGrid();
		var bounds = PlotPlacement.GetBounds(this);
		foreach (var pose in poses)
		{
			if (!ids.Add(pose.Id) || !_handlesByInstanceId.ContainsKey(pose.Id) ||
			    _plot.Instances.GetInstance(pose.Id) is not { SupportsFieldPose: true } item ||
			    !pose.Position.IsFinite() || !pose.Rotation.IsNormalized()) return false;
			var box = PlotPlacement.GetBox(item.Asset.Id, pose.Position, pose.Rotation);
			if (!PlotPlacement.IsWithin(box, bounds) || occupied.Overlaps(box)) return false;
			if (PlotPlacement.OpenWorldFreeBuildEnabled)
			{
				var world = GridToWorld(pose.Position, pose.Rotation);
				if (!OpenWorldZoneManager.IsWithinOpenWorld(world.Origin) ||
				    !PlotPlacement.IsWithin(Obb.From(GAssetManager.GetBoundary(item.Asset.Id), world),
					    OpenWorldZoneManager.GetOpenWorldBounds())) return false;
			}
			occupied.Add(pose.Id, box);
		}
		return true;
	}

	internal bool IsParkingInPlace { get; private set; }

	internal void ApplyParkedPoses(ParkedPose[] poses)
	{
		LastBuildActivity = Time.GetTicksMsec();
		WriteFieldPoses(poses);
		IsParkingInPlace = true;
		try { _plot.Despawn(); }
		finally { IsParkingInPlace = false; }
		MoveLocalCharacterClear();
	}

	private void WriteFieldPoses(ParkedPose[] poses)
	{
		foreach (var pose in poses)
		{
			var item = _plot.Instances.GetInstance(pose.Id)!;
			item.SetFieldPose(pose.Position, pose.Rotation);
			var handle = _handlesByInstanceId[item.Id];
			handle.Transform = GetInstanceTransform(item);
			handle.ResetPhysicsInterpolation();
			InstanceBoxes.Remove(item.Id);
			InstanceBoxes.Add(item.Id, Obb.From(GAssetManager.GetBoundary(item.Asset.Id), handle.Transform));
		}
		SyncWorldZonePositions();
	}

	internal bool BeginService(long controlBus = 0L)
	{
		if (IsStreaming || !IsSimulatedLocally || Creation is not { } live ||
		    !live.TryServiceFrame(out var frame)) return false;

		var activeBus = controlBus > 0 ? controlBus : ResolvePrimaryControlBus();
		_activeServiceBus = activeBus;

		Assembly? chassis = null;
		foreach (var body in live.Assemblies)
			if (!body.IsKilled && (chassis is null || body.Mass > chassis.Mass))
				chassis = body;

		if (chassis is not null && activeBus > 0)
		{
			var memberIds = _plot.Instances.GetAll()
				.Where(i => !i.Properties.Source.All.ContainsKey("controlBus") ||
				            i.Properties.GetValue("controlBus").AsInt64() == activeBus)
				.Select(static i => i.Id);
			FieldEditor.BeginEdit(
				activeBus,
				chassis.GlobalTransform,
				chassis.LinearVelocity,
				chassis.AngularVelocity,
				memberIds,
				(ulong)Engine.GetPhysicsFrames());
		}
		_garageOrigin ??= OriginTransform;
		SetBuildFrame(frame);
		return true;
	}

	/// <summary>
	///     Exits live field editing safely at the next real physics tick boundary without teleporting
	///     the vehicle back to the old garage origin and without creating an empty control-group store.
	/// </summary>
	internal void ReturnToGarage()
	{
		if (!_garageOrigin.HasValue) return;
		var serviceBus = _activeServiceBus;
		var store = _boundControlGroups;
		var validIds = _plot.Instances.GetAll().Select(static i => i.Id).ToHashSet();

		// Queue strictly for the next PlotHandle._PhysicsProcess tick boundary — never flush synchronously here.
		FieldEditor.QueueLocalRebuild(() =>
		{
			if (serviceBus > 0 && store is not null)
			{
				var snap = FieldEditor.EndEdit(serviceBus, store, validIds, out _);
				if (snap is not null && Creation is { } live)
				{
					// Restore clamped velocity only on the affected live vehicle's assemblies.
					var targetGroup = live.Assemblies
						.Where(a => !a.IsKilled && live.Buses.Any(kv => kv.Value == serviceBus && kv.Key.Assembly == a))
						.Select(a => a.ControlGroup)
						.FirstOrDefault(-1);
					if (targetGroup >= 0)
					{
						foreach (var body in live.Assemblies)
						{
							if (body.IsKilled || body.ControlGroup != targetGroup || !body.IsFree) continue;
							body.LinearVelocity = snap.LinearVelocity;
							body.AngularVelocity = snap.AngularVelocity;
							body.ResetPhysicsInterpolation();
						}
					}
				}
			}
			// Keep vehicle at its real field world transform (do NOT SetBuildFrame(home)).
			_garageOrigin = null;
			_activeServiceBus = 0L;
		});
	}

	private void SetBuildFrame(Transform3D frame)
	{
		_originTransform = frame;
		_staticInstances.GlobalTransform = frame;
		_staticInstances.ResetPhysicsInterpolation();
		SyncWorldZonePositions();
	}

	private void Despawn()
	{
		if (Creation is { } creation)
		{
			creation.VacateSeats();
			creation.WakeNeighbors();
			DisposeFieldCreation();
		}

		GPlotManager.ForgetArbitration(this);

		// The host announces the hand-off before peers despawn, so it must carry the epoch they still hold
		ArbitratedSimulatorPeerId = null;
		ClearSimulatorOverride();
		SimulationEpoch++;

		SetStaticInstancesEnabled(true);
		if (InField) MoveLocalCharacterClear();

		Log.Debug("Despawned plot {PlotId}", Id);
	}

	private void SetStaticInstancesEnabled(bool isEnabled)
	{
		_staticInstances.ProcessMode = isEnabled ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
		_staticInstances.Visible = isEnabled;
	}

	// Placement ignores characters, so the creation may spawn around one; each peer moves its own, before physics does
	private void MoveLocalCharacterClear()
	{
		if (GPlayerManager.LocalHandle is not { } player)
			return;

		var body = player.Body;
		var origin = OriginTransform;
		var box = Obb.From(player.BodyBounds, origin.AffineInverse() * body.GlobalTransform);

		if (!InstanceBoxes.Overlaps(box))
			return;

		var cleared = LiftClear(_solver.Settle(box, InstanceBoxes, float.NegativeInfinity, Vector3.Up, null));
		player.Teleport(body.GlobalPosition + origin.Basis * (cleared.Center - box.Center));
	}

	// Rises above whatever the sideways push couldn't escape, e.g., inside a closed shell
	private Obb LiftClear(Obb box)
	{
		for (var pass = 0; pass < MaxLiftPasses && InstanceBoxes.Overlaps(box); pass++)
		{
			InstanceBoxes.Query(box, _liftCandidates);

			var lift = _liftCandidates
				.Where(box.Overlaps)
				.Max(obstacle => box.GetSeparationDistance(obstacle, Vector3.Up));

			box = box.At(box.Center + Vector3.Up * lift);
		}

		return box;
	}
}
