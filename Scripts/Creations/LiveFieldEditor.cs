using Godot;

namespace EnsembleRoot.Scripts.Creations;

/// <summary>Immutable kinematic snapshot captured before a local live-vehicle edit.</summary>
public sealed record LiveVehicleEditSnapshot(
	long ControlBus,
	Transform3D WorldTransform,
	Vector3 LinearVelocity,
	Vector3 AngularVelocity,
	IReadOnlySet<int> MemberInstanceIds,
	ulong CapturedAtTick);

/// <summary>
///     Coordinates safe, single-vehicle live edits in the open world on physics-tick boundaries.
///     Never resets the world, never teleports the vehicle back to spawn, and never stops other vehicles.
/// </summary>
public sealed class LiveFieldEditor
{
	public const float MaxRestoredLinearSpeed = 80f;
	public const float MaxRestoredAngularSpeed = 20f;

	private readonly Queue<Action> _pendingTickBoundaryOps = new();
	private readonly Dictionary<long, LiveVehicleEditSnapshot> _activeSnapshots = [];

	public int PendingOperationCount => _pendingTickBoundaryOps.Count;

	/// <summary>Captures position, orientation, velocity, and members prior to editing a single live vehicle.</summary>
	public LiveVehicleEditSnapshot BeginEdit(
		long controlBus,
		Transform3D currentWorldTransform,
		Vector3 currentLinearVelocity,
		Vector3 currentAngularVelocity,
		IEnumerable<int> memberInstanceIds,
		ulong physicsTick = 0)
	{
		var members = new HashSet<int>(memberInstanceIds);
		var snap = new LiveVehicleEditSnapshot(
			controlBus,
			currentWorldTransform,
			ClampMagnitude(currentLinearVelocity, MaxRestoredLinearSpeed),
			ClampMagnitude(currentAngularVelocity, MaxRestoredAngularSpeed),
			members,
			physicsTick);
		_activeSnapshots[controlBus] = snap;
		return snap;
	}

	/// <summary>Queues a local assembly/joint reconfiguration to execute safely at the next physics tick boundary.</summary>
	public void QueueLocalRebuild(Action rebuildAction)
	{
		ArgumentNullException.ThrowIfNull(rebuildAction);
		_pendingTickBoundaryOps.Enqueue(rebuildAction);
	}

	/// <summary>Drains all queued local rebuilds safely at the start of _PhysicsProcess (never while Jolt is stepping).</summary>
	public int FlushTickBoundary()
	{
		var executed = 0;
		while (_pendingTickBoundaryOps.Count > 0)
		{
			var op = _pendingTickBoundaryOps.Dequeue();
			op();
			executed++;
		}
		return executed;
	}

	/// <summary>Completes a live edit, returning the clamped velocity to restore and pruning deleted control targets.</summary>
	public LiveVehicleEditSnapshot? EndEdit(
		long controlBus,
		VehicleControlGroupStore controlGroups,
		IReadOnlySet<int> remainingValidInstanceIds,
		out int prunedTargets)
	{
		prunedTargets = controlGroups.PruneMissingTargets(controlBus, remainingValidInstanceIds);
		return _activeSnapshots.Remove(controlBus, out var snap) ? snap : null;
	}

	public bool TryGetSnapshot(long controlBus, out LiveVehicleEditSnapshot? snapshot) =>
		_activeSnapshots.TryGetValue(controlBus, out snapshot);

	public void Clear()
	{
		_pendingTickBoundaryOps.Clear();
		_activeSnapshots.Clear();
	}

	public static Vector3 ClampMagnitude(Vector3 v, float maxLength)
	{
		if (!v.IsFinite()) return Vector3.Zero;
		var lenSq = v.LengthSquared();
		return lenSq > maxLength * maxLength ? v.Normalized() * maxLength : v;
	}
}
