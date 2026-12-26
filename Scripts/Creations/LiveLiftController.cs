using Godot;

namespace EnsembleRoot.Scripts.Creations;

/// <summary>State of a single vehicle held on the advanced in-place open-world lift.</summary>
public sealed class LiftedVehicleState
{
	public long ControlBus { get; init; }
	public Transform3D AnchorTransform { get; set; }
	public float HeightOffsetMeters { get; set; }
	public Vector3 AddedEulerRadians { get; set; }
	public bool IsPinned { get; set; }
	internal List<(Assembly Body, Transform3D LocalOffset)> HeldBodies { get; } = [];
}

/// <summary>
///     In-place open-world vehicle lift supporting height adjustment, controlled rotation,
///     optional temporary pinning, and flip recovery. Only affects the selected vehicle's
///     real <see cref="Assembly" /> physics bodies and zeroes dangerous velocities on release
///     to prevent Jolt explosion spikes.
/// </summary>
public sealed class LiveLiftController
{
	public const float MinHeightOffsetMeters = -1.0f;
	public const float MaxHeightOffsetMeters = 12.0f;

	private readonly Dictionary<long, LiftedVehicleState> _lifted = [];

	public bool IsPinned(long controlBus) =>
		_lifted.TryGetValue(controlBus, out var st) && st.IsPinned;

	public LiftedVehicleState Pin(long controlBus, Transform3D currentWorldTransform)
	{
		if (!_lifted.TryGetValue(controlBus, out var state))
		{
			state = new LiftedVehicleState
			{
				ControlBus = controlBus,
				AnchorTransform = currentWorldTransform
			};
			_lifted[controlBus] = state;
		}
		else
		{
			state.AnchorTransform = currentWorldTransform;
		}
		state.IsPinned = true;
		return state;
	}

	/// <summary>Freezes and holds ONLY the selected vehicle's real Jolt physics bodies at the anchor transform.</summary>
	public LiftedVehicleState PinBodies(long controlBus, IReadOnlyList<Assembly> bodies, Transform3D anchorTransform)
	{
		var state = Pin(controlBus, anchorTransform);
		state.HeldBodies.Clear();
		state.HeightOffsetMeters = 0f;
		state.AddedEulerRadians = Vector3.Zero;

		var invAnchor = anchorTransform.AffineInverse();
		foreach (var body in bodies)
		{
			if (!GodotObject.IsInstanceValid(body) || body.IsKilled)
				continue;
			body.LinearVelocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.SetHeld(this, true);
			body.ResetPhysicsInterpolation();
			state.HeldBodies.Add((body, invAnchor * body.GlobalTransform));
		}
		return state;
	}

	public bool AdjustHeight(long controlBus, float deltaMeters, out Transform3D targetTransform)
	{
		targetTransform = Transform3D.Identity;
		if (!_lifted.TryGetValue(controlBus, out var state)) return false;
		state.HeightOffsetMeters = Math.Clamp(state.HeightOffsetMeters + deltaMeters, MinHeightOffsetMeters, MaxHeightOffsetMeters);
		targetTransform = ComputeTargetTransform(state);
		ApplyHeldBodyTransforms(state, targetTransform);
		return true;
	}

	public bool Rotate(long controlBus, Vector3 deltaEulerRadians, out Transform3D targetTransform)
	{
		targetTransform = Transform3D.Identity;
		if (!_lifted.TryGetValue(controlBus, out var state)) return false;
		state.AddedEulerRadians += deltaEulerRadians;
		targetTransform = ComputeTargetTransform(state);
		ApplyHeldBodyTransforms(state, targetTransform);
		return true;
	}

	/// <summary>Computes an upright transform preserving current yaw to recover flipped vehicles.</summary>
	public static Transform3D ComputeUprightRecoveryTransform(Transform3D currentWorldTransform, float safetyLiftMeters = 0.65f)
	{
		var forward = -currentWorldTransform.Basis.Z;
		forward.Y = 0f;
		if (forward.LengthSquared() < 0.0001f)
			forward = Vector3.Forward;
		else
			forward = forward.Normalized();

		var uprightBasis = Basis.LookingAt(forward, Vector3.Up);
		var pos = currentWorldTransform.Origin + Vector3.Up * MathF.Max(0f, safetyLiftMeters);
		return new Transform3D(uprightBasis, pos);
	}

	/// <summary>Moves ONLY the selected vehicle's live Jolt bodies upright with zero velocity.</summary>
	public bool RightBodies(IReadOnlyList<Assembly> bodies, float safetyLiftMeters = 0.65f)
	{
		Assembly? chassis = null;
		foreach (var body in bodies)
		{
			if (!GodotObject.IsInstanceValid(body) || body.IsKilled)
				continue;
			if (chassis is null || body.Mass > chassis.Mass)
				chassis = body;
		}
		if (chassis is null)
			return false;

		var invChassis = chassis.GlobalTransform.AffineInverse();
		var uprightChassis = ComputeUprightRecoveryTransform(chassis.GlobalTransform, safetyLiftMeters);
		foreach (var body in bodies)
		{
			if (!GodotObject.IsInstanceValid(body) || body.IsKilled)
				continue;
			var offset = invChassis * body.GlobalTransform;
			body.GlobalTransform = uprightChassis * offset;
			body.LinearVelocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.Sleeping = false;
			body.ResetPhysicsInterpolation();
		}
		return true;
	}

	/// <summary>Releases a pinned vehicle safely with zeroed release velocities (no physics explosion on drop).</summary>
	public bool Unpin(long controlBus, out Vector3 safeLinearVelocity, out Vector3 safeAngularVelocity)
	{
		safeLinearVelocity = Vector3.Zero;
		safeAngularVelocity = Vector3.Zero;
		if (!_lifted.Remove(controlBus, out var state))
			return false;

		foreach (var (body, _) in state.HeldBodies)
		{
			if (!GodotObject.IsInstanceValid(body) || body.IsKilled)
				continue;
			body.LinearVelocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.SetHeld(this, false);
			body.Sleeping = false;
			body.ResetPhysicsInterpolation();
		}
		state.HeldBodies.Clear();
		return true;
	}

	public Transform3D ComputeTargetTransform(LiftedVehicleState state)
	{
		var rotBasis = Basis.FromEuler(state.AddedEulerRadians) * state.AnchorTransform.Basis;
		var pos = state.AnchorTransform.Origin + Vector3.Up * state.HeightOffsetMeters;
		return new Transform3D(rotBasis.Orthonormalized(), pos);
	}

	private static void ApplyHeldBodyTransforms(LiftedVehicleState state, Transform3D targetAnchorTransform)
	{
		foreach (var (body, localOffset) in state.HeldBodies)
		{
			if (!GodotObject.IsInstanceValid(body) || body.IsKilled)
				continue;
			body.GlobalTransform = targetAnchorTransform * localOffset;
			body.LinearVelocity = Vector3.Zero;
			body.AngularVelocity = Vector3.Zero;
			body.ResetPhysicsInterpolation();
		}
	}

	public void Clear()
	{
		foreach (var state in _lifted.Values)
		{
			foreach (var (body, _) in state.HeldBodies)
			{
				if (!GodotObject.IsInstanceValid(body) || body.IsKilled)
					continue;
				body.LinearVelocity = Vector3.Zero;
				body.AngularVelocity = Vector3.Zero;
				body.SetHeld(this, false);
				body.ResetPhysicsInterpolation();
			}
			state.HeldBodies.Clear();
		}
		_lifted.Clear();
	}
}
