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

	private void Tick(double delta)
	{
		if (!Plot.IsSimulatedLocally)
			return;


		// An asset jointed to a killed piece would read and drive what's gone
		foreach (var (handle, ticked) in _ticked)
			if (handle.IsIntact)
			{
				var drive = Drives.GetValueOrDefault(handle.Assembly!.ControlGroup);
				var bus = Buses.GetValueOrDefault(handle);
				var enabled = drive != null && (bus == 0 || bus == drive.Source);
				ticked.Tick(new SimulationTick(enabled ? drive!.Current : default,
					enabled ? drive!.Previous : default, delta, _isResuming));
			}

		SolveDrivetrain((float)delta);
		foreach (var mechanism in _mechanisms)
			mechanism.EndTick((float)delta);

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
	private void KillLostAssemblies()
	{
		foreach (var assembly in _assemblies)
		{
			if (assembly.IsKilled)
				continue;

			var transform = assembly.IsSimulated ? assembly.GlobalTransform : assembly.ProxyTransform;

			if (transform.Origin.Y < KillHeight || !transform.IsFinite())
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
