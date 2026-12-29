using EnsembleRoot.Common.Input;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Plots;
using Godot;
using Serilog;

// ReSharper disable ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator

namespace EnsembleRoot.Scripts.Creations;

/// <summary>
///     A plot's creation while it's spawned: assemblies built from the plot's instances, alike on every peer, which
///     this peer either simulates and streams or shows as proxies of the simulator's stream. It's created on spawning
///     and freed on despawning, so nothing of it outlives a spawn. Its plot decides who simulates it (see
///     <see cref="PlotHandle.SimulatorPeerId" />) and routes its packets.
/// </summary>
public partial class LiveCreation : Node3D
{
	private const float KillHeight = -1024f;

	private readonly List<Assembly> _assemblies = [];
	private readonly List<Mechanism> _mechanisms = [];
	private readonly List<(AssetHandle Handle, ISimulationTicked Ticked)> _ticked = [];
	private readonly List<Assembly> _unreadInertias = [];

	private bool _isResuming;

	public PlotHandle Plot { get; init; } = null!;

	/// <summary>The plot's instance origin, to which built and streamed transforms are relative.</summary>
	public Transform3D Origin { get; init; }

	/// <summary>The assemblies, each at the index that is its ID.</summary>
	public IReadOnlyList<Assembly> Assemblies => _assemblies;

	internal sealed class Drive
	{
		internal InputState Current, Previous, Sent;
		internal double Heard, Elapsed;
		internal Players.PlayerHandle? Driver;
		internal long Source;
		internal bool Resuming;
		internal void Clear()
		{
			Current = Previous = Sent = default;
			Heard = 0;
			Elapsed = 1;
			Driver = null;
			Source = 0;
		}
	}
	internal readonly Dictionary<int, Drive> Drives = [];
	internal readonly Dictionary<AssetHandle, long> Buses = [];
	internal int RemoteGroup = -1;
	private readonly List<Transform3D> _home = [];

	// One edit frame can describe only one rigid chassis. Never pull unrelated
	// creations across the map when switching to field service.
	internal bool TryServiceFrame(out Transform3D frame)
	{
		frame = Origin;
		Assembly? chassis = null;
		foreach (var body in _assemblies)
		{
			if (!body.IsFree || chassis != null && body.ControlGroup != chassis.ControlGroup)
				return false;
			if (chassis == null || body.Mass > chassis.Mass) chassis = body;
		}
		if (chassis == null || chassis.LinearVelocity.LengthSquared() > 1f ||
		    chassis.AngularVelocity.LengthSquared() > .25f) return false;
		var delta = chassis.GlobalTransform * _home[chassis.Id].AffineInverse();
		frame = (delta * Origin).Orthonormalized().Translated(Vector3.Up * .25f);
		return frame.IsFinite();
	}

	// Run only during physics, on the authority that already publishes the group poses.
	internal bool RestoreVehicle(int group)
	{
		if (!Plot.IsSimulatedLocally || !Drives.TryGetValue(group,out var drive)) return false;
		var bodies = _assemblies.Where(a => a.ControlGroup == group).ToArray();
		if (bodies.Any(a => a.IsKilled || !a.IsFree)) return false;
		var except = new Godot.Collections.Array<Rid>();
		foreach (var body in bodies) except.Add(body.GetRid());
		foreach (var seat in Seats)
			if (seat.Handle.Assembly?.ControlGroup == group && seat.Occupant is { } rider)
				except.Add(rider.Body.GetRid());
		var space = GetWorld3D().DirectSpaceState;
		using var shape = new BoxShape3D();
		using var check = new PhysicsShapeQueryParameters3D { Shape = shape, Exclude = except };
		foreach (var body in bodies)
		{
			shape.Size = body.Bounds.Size + Vector3.One * .01f;
			check.CollisionMask = body.CollisionMask;
			check.Transform = _home[body.Id].TranslatedLocal(body.Bounds.GetCenter()).Translated(Vector3.Up * .15f);
			if (space.IntersectShape(check,1).Count != 0) return false;
		}
		foreach (var body in bodies)
		{
			body.GlobalTransform = _home[body.Id].Translated(Vector3.Up * .15f);
			body.LinearVelocity = body.AngularVelocity = Vector3.Zero;
			body.Sleeping = false;
			body.ResetPhysicsInterpolation();
		}
		drive.Clear();
		return true;
	}

	public override void _PhysicsProcess(double delta)
	{
		_unreadInertias.RemoveAll(static assembly => assembly.TryReadInertia());
		KillLostAssemblies();
		Tick(delta);
		UpdateStream(delta);
	}

	/// <summary>
	///     Hands the creation to this peer or away from it: a new simulator resumes from the latest received states,
	///     and an old one freezes its bodies into proxies where they are. The stream and the proxies' timelines start
	///     over, since another simulator's sequence numbers mean other moments.
	/// </summary>
	internal void HandOff(bool isSimulated)
	{
		foreach (var assembly in _assemblies)
			if (!assembly.IsKilled)
				assembly.HandOff(isSimulated, _clock);

		foreach (var mechanism in _mechanisms)
			mechanism.Reset();

		// The controller's next update reaches whoever simulates now
		foreach (var drive in Drives.Values) { drive.Clear(); drive.Resuming = true; }
		_isResuming = true;

		ForgetSentAssetStates();
		ResetStream();
	}

	// Jolt owns contact/wake. Only skip mechanical work on sleeping, undriven islands.
	private readonly HashSet<int> _distant = [];
	private readonly HashSet<int> _parked = [];
	private readonly HashSet<int> _wasDriven = [];
	private readonly HashSet<int> _braking = [];
	private double _distanceTimer;
	private void UpdateIdleGroups(double dt)
	{
		_distanceTimer -= dt;
		if (_distanceTimer <= 0 || _isResuming)
		{
			_distanceTimer = .25;
			_distant.Clear();
			var observed = false;
			foreach (var member in GPlayers.GetAll())
			{
				if (GPlayerManager.GetHandleOrNull(member.Id) is not { } player) continue;
				if (!observed)
				{
					foreach (var group in Drives.Keys) _distant.Add(group);
					observed = true;
				}
				var origin = player.Body.GlobalPosition;
				foreach (var a in _assemblies)
					if (a.GlobalPosition.DistanceSquaredTo(origin) <= 900f) _distant.Remove(a.ControlGroup);
			}
		}
		_parked.Clear();
		foreach (var group in _distant) _parked.Add(group);
		foreach (var (group, drive) in Drives)
		{
			if (drive.Driver?.Seat != null || group == RemoteGroup || drive.Current.Mask != 0 || drive.Previous.Mask != 0)
			{
				_parked.Remove(group);
				_braking.Remove(group);
				if (drive.Driver?.Seat != null) _wasDriven.Add(group);
			}
			else if (_wasDriven.Remove(group)) _braking.Add(group);
		}
		foreach (var seat in Seats)
			if (seat.Occupant != null && seat.Handle.Assembly is { } body)
			{
				_parked.Remove(body.ControlGroup);
				_braking.Remove(body.ControlGroup);
			}
		foreach (var a in _assemblies)
		{
			if (!_parked.Contains(a.ControlGroup) && !_braking.Contains(a.ControlGroup)) continue;
			if (a.IsKilled || a.Sleeping) continue;
			_parked.Remove(a.ControlGroup);
			if (_braking.Contains(a.ControlGroup) && a.IsFree && a.TireRadius > 0 && a.GetContactCount() > 0)
			{
				var v = a.LinearVelocity;
				var horizontal = new Vector3(v.X, 0, v.Z);
				if (horizontal.LengthSquared() > .0025f)
					a.ApplyCentralForce(-horizontal.LimitLength((float)dt * 7f) * (a.Mass / (float)dt));
			}
		}
	}

	private void Tick(double delta)
	{
		if (!Plot.IsSimulatedLocally)
			return;


		UpdateIdleGroups(delta);
		// An asset jointed to a killed piece would read and drive what's gone
		foreach (var (handle, ticked) in _ticked)
			if (handle.IsIntact && !_parked.Contains(handle.Assembly!.ControlGroup))
			{
				var drive = Drives.GetValueOrDefault(handle.Assembly!.ControlGroup);
				var bus = Buses.GetValueOrDefault(handle);
				var enabled = drive != null && (bus == 0 || bus == drive.Source);
				ticked.Tick(new SimulationTick(enabled ? drive!.Current : default,
					enabled ? drive!.Previous : default, delta, _isResuming));
			}

		SolveDrivetrain((float)delta);
		foreach (var mechanism in _mechanisms)
			if (!_parked.Contains(mechanism.Group)) mechanism.EndTick((float)delta);

		foreach (var assembly in _assemblies)
			if (!assembly.IsKilled)
			{
				assembly.UpdateTireContact();
				assembly.EndTick();
			}

		foreach (var drive in Drives.Values) drive.Previous = drive.Current;
		_isResuming = false;
	}

	// Every tick, before anything reads or draws them: a frame drawn with a blown-up body stalls rendering for seconds.
	// A plain loop, as a query here allocated every tick.
	// All bodies in a mechanism use the same translation. Check the complete destination
	// before moving any body. Only the simulator publishes the new pose.
	private bool RecoverGroup(int group)
	{
		var bodies = _assemblies.Where(a => a.ControlGroup == group).ToArray();
		if (bodies.Any(a => a.IsKilled)) return false;
		var box = _home[bodies[0].Id] * bodies[0].Bounds;
		var exclude = new Godot.Collections.Array<Rid>();
		foreach (var a in bodies)
		{
			box = box.Merge(_home[a.Id] * a.Bounds);
			exclude.Add(a.GetRid());
		}
		foreach (var seat in Seats)
			if (seat.Handle.Assembly?.ControlGroup == group && seat.Occupant is { } player)
				exclude.Add(player.Body.GetRid());
		using var shape = new BoxShape3D { Size = box.Size + Vector3.One * .1f };
		using var query = new PhysicsShapeQueryParameters3D { Shape = shape, Exclude = exclude,
			CollisionMask = PhysicsLayers.World | PhysicsLayers.DynamicInstances | PhysicsLayers.StaticInstances | PhysicsLayers.Character };
		var space = GetWorld3D().DirectSpaceState;
		var center = new Vector3(OpenWorldZoneManager.CenterX, 81.1f + box.Size.Y / 2, OpenWorldZoneManager.CenterZ);
		for (int i = 0; i < 81; i++)
		{
			int slot = (i * 37 + Plot.Id * 7 + group) % 81;
			var destination = center + new Vector3((slot % 9 - 4) * 18, 0, (slot / 9 - 4) * 18);
			query.Transform = new Transform3D(Basis.Identity, destination);
			var hits = space.IntersectShape(query, 1);
			if (hits.Count != 0) continue;
			var offset = destination - box.GetCenter();
			foreach (var a in bodies)
			{
				a.GlobalTransform = _home[a.Id].Translated(offset);
				a.LinearVelocity = a.AngularVelocity = Vector3.Zero;
				a.Sleeping = false;
				a.ResetPhysicsInterpolation();
			}
			if (Drives.TryGetValue(group, out var drive)) drive.Clear();
			foreach (var mechanism in _mechanisms)
				if (mechanism.Group == group) mechanism.Reset();
			return true;
		}
		return false;
	}

	private void KillLostAssemblies()
	{
		foreach (var assembly in _assemblies)
		{
			if (assembly.IsKilled)
				continue;

			var transform = assembly.IsSimulated ? assembly.GlobalTransform : assembly.ProxyTransform;

			if (assembly.IsSimulated && OpenWorldZoneManager.NeedsRecovery(transform.Origin) &&
			    RecoverGroup(assembly.ControlGroup)) continue;
			if (!transform.IsFinite() || (transform.Origin.Y < KillHeight && assembly.IsSimulated))
				Kill(assembly);
		}
	}

	// A blown-up body is put below the kill height first, so the state it's kept alive with takes its proxies along
	private void Kill(Assembly assembly)
	{
		var isBlownUp = !assembly.GlobalTransform.IsFinite();

		if (isBlownUp)
			assembly.GlobalTransform = new Transform3D(Basis.Identity, Origin.Origin with { Y = 2 * KillHeight });

		assembly.Kill();
		VacateSeats(assembly);

		Log.Debug(
			"Killed {Reason} assembly {AssemblyId} of plot {PlotId}",
			isBlownUp ? "blown-up" : "fallen", assembly.Id, Plot.Id);
	}
}
