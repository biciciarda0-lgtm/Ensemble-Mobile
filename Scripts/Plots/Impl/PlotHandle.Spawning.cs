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

		SetStaticInstancesEnabled(false);
		SimulationEpoch++;

		Creation = new LiveCreation { Name = "Creation", Plot = this, Origin = OriginTransform };
		_dynamicInstances.AddChild(Creation);
		Creation.Build(_plot.Instances.GetAll());

		MoveLocalCharacterClear();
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

	// Only the local single-player stop path calls this. Validate all poses before writing any.
	internal bool CaptureParkedGroups()
	{
		if (IsStreaming || !IsSimulatedLocally || Creation is not { } live) return false;
		var changes = new Dictionary<int, Transform3D>();
		foreach (var group in live.Assemblies.GroupBy(b => b.ControlGroup))
		{
			if (group.Any(b => b.IsKilled)) return false;
			var root = group.OrderByDescending(b => b.Mass).First();
			if (root.LinearVelocity.LengthSquared() > 1f || root.AngularVelocity.LengthSquared() > .25f) return false;
			var delta = live.FieldDelta(root);
			if (!delta.IsFinite()) return false;
			changes[group.Key] = OriginTransform.AffineInverse() * delta * OriginTransform;
		}
		var items = _plot.Instances.GetAll();
		var poses = new Dictionary<int, Transform3D>();
		var occupied = new ObbGrid();
		foreach (var item in items)
		{
			if (!item.SupportsFieldPose || !live.FieldBodies.TryGetValue(item.Id, out var body) ||
			    !_handlesByInstanceId.ContainsKey(item.Id)) return false;
			var pose = (changes[body.ControlGroup] * GetInstanceTransform(item)).Orthonormalized();
			var world = OriginTransform * pose;
			var box = Obb.From(GAssetManager.GetBoundary(item.Asset.Id), pose);
			if (!pose.IsFinite() || !OpenWorldZoneManager.IsWithinOpenWorld(world.Origin) ||
			    !PlotPlacement.IsWithin(Obb.From(GAssetManager.GetBoundary(item.Asset.Id), world),
			        OpenWorldZoneManager.GetOpenWorldBounds()) || occupied.Overlaps(box)) return false;
			occupied.Add(item.Id, box);
			poses.Add(item.Id, pose);
		}
		foreach (var item in items)
		{
			var pose = poses[item.Id];
			item.SetFieldPose(pose.Origin / GridToWorldScale, pose.Basis.GetRotationQuaternion());
			var handle = _handlesByInstanceId[item.Id];
			handle.Transform = GetInstanceTransform(item);
			handle.ResetPhysicsInterpolation();
			InstanceBoxes.Remove(item.Id);
			InstanceBoxes.Add(item.Id, Obb.From(GAssetManager.GetBoundary(item.Asset.Id), handle.Transform));
		}
		SyncWorldZonePositions();
		return true;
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
			creation.QueueFree();
			Creation = null;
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
