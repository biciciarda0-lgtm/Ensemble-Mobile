using Godot;

namespace EnsembleRoot.Scripts.Creations;

public partial class Assembly
{
	private BodyState? _state;

	/// <summary>The sum of this tick's forces so far, in world space.</summary>
	internal Vector3 Force { get; private set; }

	/// <summary>The sum of this tick's torques so far, about the center of mass, in world space.</summary>
	internal Vector3 Torque { get; private set; }

	/// <summary>
	///     The body's motion this physics tick, read from the engine at most once per tick, so assets that ask for it
	///     cost one read between them. Meant for simulation ticks, which run before the tick's physics step.
	/// </summary>
	public BodyState State => _state ??= new BodyState(GlobalTransform, LinearVelocity, AngularVelocity);

	/// <summary>Pushes the body this physics tick with a force at a point, both in world space.</summary>
	/// <remarks>
	///     Forces are summed in C# and applied once per body per tick, so a thousand wings make a thousand additions,
	///     not a thousand engine calls.
	/// </remarks>
	public void AddForce(Vector3 force, Vector3 position)
	{
		Force += force;
		Torque += (position - State.Transform.Origin).Cross(force);
	}

	/// <summary>Turns the body this physics tick with a torque in world space.</summary>
	public void AddTorque(Vector3 torque) => Torque += torque;

	// After every asset has ticked. Only sums that aren't zero are applied, as applying one wakes the body, and an idle
	// creation should fall asleep.
	private int _activeJets;
	private int _previousJets;
	internal float JetEfficiency()
	{
		_activeJets++;
		return 1f / MathF.Sqrt(1f + .16f * Math.Max(0, _previousJets - 1));
	}

	private Vector3 _projectedAreas;
	private float _dragScale;
	internal void EndTick()
	{
		if (IsFree && !Sleeping && TireRadius <= 0 && State.LinearVelocity.LengthSquared() > 1f)
		{
			if (_dragScale == 0)
			{
				var s = Bounds.Size.Abs();
				_projectedAreas = new Vector3(s.Y*s.Z, s.X*s.Z, s.X*s.Y);
				var slenderness = s.MinAxisIndex();
				_dragScale = .6125f * Math.Clamp(.6f + .55f * s[(int)slenderness] / Math.Max(.01f,s[(int)s.MaxAxisIndex()]), .6f, 1.15f);
			}
			var v = State.LinearVelocity;
			var direction = State.Transform.Basis.Transposed() * v.Normalized();
			var projected = _projectedAreas * direction.Abs();
			// Smooth diagonal drag peaks on boxy assemblies.
			var area = .65f * (projected.X + projected.Y + projected.Z) + .35f * projected.Length();
			// Bound the per-step velocity change for extreme lightweight designs.
			Force -= v * Math.Min(_dragScale * area * v.Length(), _mass * Engine.PhysicsTicksPerSecond * .085f);
		}
		if (IsFree && !Sleeping && float.IsFinite(WaterPhysics.Height))
		{
			var surface = WaterPhysics.Height;
			var centerY = _state?.Transform.Origin.Y ?? GlobalPosition.Y;
			var radius = Math.Max(.15f, Bounds.Size.Y * .5f);
			if (centerY < surface + radius)
			{
				var submerged = WaterPhysics.Immersion(centerY, radius, surface);
				// Partial displacement. Limit drag impulses during high speed water entry.
				Force += (Vector3.Up * 7.5f - State.LinearVelocity.LimitLength(32f) * 2.4f) * (_mass * submerged);
			}
		}
		_previousJets = _activeJets;
		_activeJets = 0;
		_state = null;

		if (Force != Vector3.Zero)
			ApplyCentralForce(Force);

		if (Torque != Vector3.Zero)
			ApplyTorque(Torque);

		Force = Torque = Vector3.Zero;
	}
}
