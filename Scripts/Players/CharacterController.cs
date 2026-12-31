using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using Godot;

// ReSharper disable MemberCanBePrivate.Global

namespace EnsembleRoot.Scripts.Players;

[GlobalClass]
public partial class CharacterController : CharacterBody3D
{
	// Godot's own, which IsOnFloor allows beyond FloorMaxAngle
	private const float FloorAngleThreshold = 0.01f;

	private static readonly StringName JumpAction = "character_jump";
	private static readonly StringName RunAction = "character_run";
	private static readonly StringName MoveLeftAction = "character_move_left";
	private static readonly StringName MoveRightAction = "character_move_right";
	private static readonly StringName MoveForwardAction = "character_move_forward";
	private static readonly StringName MoveBackwardAction = "character_move_backward";

	private static readonly StringName[] MoveActions =
		[MoveLeftAction, MoveRightAction, MoveForwardAction, MoveBackwardAction];

	private CollisionShape3D? _collider;
	private CapsuleShape3D? _capsule;
	private Node3D? _meshNode;
	private bool _flightPose;
	internal void PlayBuildPose() => _meshNode?.SetMeta("build_until", (long)Time.GetTicksMsec() + 380L);
	private CapsuleShape3D? _standCheckShape;
	private PhysicsShapeQueryParameters3D? _standCheckQuery;
	private bool _crouchKeyToggleHeld;
	private bool _keyboardCrouchToggled;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider,suffix:m/s")]
	public float WalkSpeed { get; set; } = 6f;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider,suffix:m/s")]
	public float RunSpeed { get; set; } = 16f;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider,suffix:m")]
	public float JumpHeight { get; set; } = 1.25f;

	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider")]
	public float TurnRate { get; set; } = 11.25f;

	[Export(PropertyHint.Range, "-1,0,or_greater,hide_slider")]
	public float FirstPersonInvisibleProximityThreshold { get; set; } = 1f;

	// A kinematic body has no weight of its own, so it presses on whatever simulated body it stands on
	[Export(PropertyHint.Range, "0,0,or_greater,hide_slider,suffix:kg")]
	public float Mass { get; set; } = 70f;

	internal bool IsSeated { get; set; }

	/// <summary>When true, FreeBuild camera owns movement input so the character remains anchored.</summary>
	internal bool IsMovementPausedForFreeCam { get; set; }

	/// <summary>True while physically crouched (including while blocked under a ceiling/vehicle).</summary>
	public bool IsCrouching { get; private set; }

	/// <summary>Smooth 0..1 crouch interpolation blend (0 = standing, 1 = crouched).</summary>
	public float CrouchBlend { get; private set; }

	/// <summary>Current eye offset Y relative to body origin, driven by <see cref="CrouchBlend" />.</summary>
	public float CurrentEyeOffsetY => CrouchMath.GetEyeOffsetY(CrouchBlend) - _stepLag;
	private float _stepLag;
	private readonly KinematicCollision3D _probe = new();

	[Export] public Camera3D Camera { get; set; } = null!;
	[Export] public Node3D Terrain { get; set; } = null!; // Terrain3D, whose C# bindings the game leaves out

	public override void _Ready()
	{
		PhysicsServer3D.BodySetEnableContinuousCollisionDetection(GetRid(), true);

		_collider = GetNodeOrNull<CollisionShape3D>("Collider");
		_meshNode = GetNodeOrNull<Node3D>("Mesh");
		if (_collider?.Shape is CapsuleShape3D originalCapsule)
		{
			// Duplicate so modifying capsule height never mutates the shared resource for remote players
			_capsule = (CapsuleShape3D)originalCapsule.Duplicate();
			_collider.Shape = _capsule;
		}

		_standCheckShape = new CapsuleShape3D
		{
			Radius = CrouchMath.CapsuleRadius * 0.94f,
			Height = CrouchMath.StandingHeight - 0.04f
		};
		_standCheckQuery = new PhysicsShapeQueryParameters3D
		{
			Shape = _standCheckShape,
			CollisionMask = CollisionMask,
			Exclude = [GetRid()]
		};

		Camera.MakeCurrent();

		// Terrain3D centers its mesh on its camera, and stops looking for one if there is none when it first looks
		// (e.g., while a client joins), so it is handed the view camera
		// ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
		if (Terrain?.IsClass("Terrain3D") is true)
			Terrain.Call("set_camera", Camera);
	}

	public override void _PhysicsProcess(double delta)
	{
		var isFirstPerson = Camera.GlobalPosition.DistanceTo(GlobalPosition) <= FirstPersonInvisibleProximityThreshold;
		Visible = !isFirstPerson;

		_stepLag = Mathf.MoveToward(_stepLag, 0, (float)delta * 3.8f);
		var flight = TouchInput.Flying && !IsSeated;
		if (_flightPose != flight)
		{
			_flightPose = flight;
			_meshNode?.SetMeta("flight", flight);
		}
		if (IsSeated)
		{
			TouchInput.Flying = false;
			_stepLag = 0;
			UpdateCrouchState(false, delta);
			return;
		}

		var wantsCrouch = !TouchInput.Flying && ReadCrouchIntent();
		UpdateCrouchState(wantsCrouch, delta);

		var velocity = Velocity;

		if (!IsOnFloor())
			velocity += GetGravity() * (float)delta;
		else if (!IsMovementPausedForFreeCam && !InputSink.IsSunk &&
		         (Input.IsActionPressed(JumpAction) || TouchInput.JumpPressed) &&
		         (!IsCrouching || CanStandUp()))
			velocity.Y = MathF.Sqrt(2 * JumpHeight * -GetGravity().Y);

		var inputDirection = InputSink.IsSunk || IsMovementPausedForFreeCam
			? Vector2.Zero
			: Input.GetVector(MoveLeftAction, MoveRightAction, MoveForwardAction, MoveBackwardAction);

		if (!InputSink.IsSunk && !IsMovementPausedForFreeCam && TouchInput.MoveVector != Vector2.Zero)
		{
			inputDirection += TouchInput.MoveVector;
			if (inputDirection.LengthSquared() > 1f)
				inputDirection = inputDirection.Normalized();
		}

		var cameraYaw = Camera.GlobalRotation.Y;

		if (inputDirection != Vector2.Zero)
		{
			var moveDirection = new Vector3(inputDirection.X, 0, inputDirection.Y).Rotated(Vector3.Up, cameraYaw);

			var baseSpeed = Input.IsActionPressed(RunAction) ? RunSpeed : WalkSpeed;
			var speed = IsCrouching ? WalkSpeed * CrouchMath.CrouchSpeedMultiplier : baseSpeed;
			velocity.X = moveDirection.X * speed;
			velocity.Z = moveDirection.Z * speed;

			if (!isFirstPerson)
			{
				var turnAngle = MathF.Atan2(moveDirection.X, moveDirection.Z);
				Rotation = Rotation with
				{
					Y = Mathf.LerpAngle(Rotation.Y, turnAngle, Smoothing.GetWeight(TurnRate, delta))
				};
			}
		}
		else
		{
			velocity.X = 0;
			velocity.Z = 0;
		}

		// In first person, the character faces wherever the camera does, moving or not. The camera looks down its
		// -Z, and the character faces its +Z.
		if (isFirstPerson && !IsMovementPausedForFreeCam)
			Rotation = Rotation with { Y = Mathf.Wrap(cameraYaw + float.Pi, -float.Pi, float.Pi) };

		var depth = EnsembleRoot.Scripts.Creations.WaterPhysics.Height - GlobalPosition.Y;
		var swimming = depth > -.12f && !TouchInput.Flying;
		if (swimming)
		{
			var verticalInput = InputSink.IsSunk || IsMovementPausedForFreeCam ? 0 :
				(TouchInput.JumpPressed || Input.IsActionPressed(JumpAction) ? 1 : 0) - (wantsCrouch ? 1 : 0);
			var verticalTarget = verticalInput != 0 ? 2.8f * verticalInput : Math.Clamp(depth * 4f, -.75f, 1.6f);
			velocity = Velocity.MoveToward(new Vector3(velocity.X * .5f, verticalTarget, velocity.Z * .5f), 12f * (float)delta);
		}
		else if (TouchInput.Flying)
		{
			var vertical = InputSink.IsSunk || IsMovementPausedForFreeCam ? 0 :
				(TouchInput.JumpPressed ? 1 : 0) - (TouchInput.Descend ? 1 : 0);
			velocity.Y = vertical * 5;
			velocity = Velocity.MoveToward(velocity.LimitLength(8), 28f * (float)delta);
		}
		else if (IsOnFloor() && velocity.Y <= 0 && inputDirection != Vector2.Zero)
			TryStep(new Vector3(velocity.X, 0, velocity.Z) * (float)delta);

		Velocity = velocity;
		MoveAndSlide();

		if (!TouchInput.Flying && !swimming) PressOnFloor();
		if (!swimming && IsOnFloor() && !TouchInput.Flying && inputDirection != Vector2.Zero)
		{
			var travel = GetPositionDelta();
			_stride += new Vector2(travel.X, travel.Z).Length();
			if (_stride >= 1.65f)
			{
				_stride = 0;
				var metal = false;
				for (int i = 0; i < GetSlideCollisionCount(); ++i)
				{
					var hit = GetSlideCollision(i);
					if (hit.GetNormal().Y > .6f && hit.GetCollider() is CollisionObject3D c &&
					    (c.CollisionLayer & (PhysicsLayers.DynamicInstances | PhysicsLayers.StaticInstances)) != 0)
						metal = true;
				}
				GetTree().CallGroup("footstep_surface", "play_step", GlobalPosition, metal);
			}
		}
		else _stride = 0;
	}

	private float _stride;
	private void TryStep(Vector3 motion)
	{
		if (motion.IsZeroApprox() || _stepLag > GridToWorldScale * .8f) return;
		var start = GlobalTransform;
		var direction = motion.Normalized();
		if (!TestMove(start, motion + direction * .025f, _probe) || IsFloorNormal(_probe.GetNormal()) ||
		    _probe.GetNormal().Dot(direction) > -.35f || _probe.GetCollider() is not StaticBody3D) return;

		// Probe the whole capsule, keeping the smallest path that clears the edge under a low ceiling.
		var across = direction * (CrouchMath.CapsuleRadius + .045f);
		for (var n = 1; n <= 3; n++)
		{
			var lift = Vector3.Up * (GridToWorldScale * n * .5f + .012f);
			if (TestMove(start, lift, _probe))
				lift = _probe.GetTravel() - Vector3.Up * .002f;
			if (lift.Y <= .01f || TestMove(start.Translated(lift), across)) continue;
			if (!TestMove(start.Translated(lift + across), -lift, _probe) ||
			    !IsFloorNormal(_probe.GetNormal()) || _probe.GetCollider() is not StaticBody3D) continue;
			var rise = lift.Y + _probe.GetTravel().Y;
			if (rise < .01f || rise > 1.5f * GridToWorldScale + .003f) continue;
			var up = Vector3.Up * (rise + .003f);
			if (TestMove(start, up) || TestMove(start.Translated(up), across)) continue;
			MoveAndCollide(up);
			MoveAndCollide(across);
			_stepLag = Mathf.Min(_stepLag + rise, CrouchMath.StandingHeight * .5f);
			ApplyFloorSnap();
			return;
		}
	}

	private bool ReadCrouchIntent()
	{
		if (InputSink.IsSunk)
			return IsCrouching;

		var cDown = Input.IsPhysicalKeyPressed(Key.C);
		if (cDown && !_crouchKeyToggleHeld)
			_keyboardCrouchToggled = !_keyboardCrouchToggled;
		_crouchKeyToggleHeld = cDown;

		var ctrlHeld = Input.IsPhysicalKeyPressed(Key.Ctrl);
		return TouchInput.CrouchToggled || _keyboardCrouchToggled || ctrlHeld;
	}

	private void UpdateCrouchState(bool wantsCrouch, double delta)
	{
		if (wantsCrouch)
			IsCrouching = true;
		else if (IsCrouching && CanStandUp())
			IsCrouching = false;

		var target = IsCrouching ? 1f : 0f;
		CrouchBlend = float.Lerp(CrouchBlend, target, Smoothing.GetWeight(CrouchMath.TransitionRate, delta));
		if (MathF.Abs(CrouchBlend - target) < 0.002f)
			CrouchBlend = target;

		ApplyCapsuleHeight(CrouchBlend);
	}

	private void ApplyCapsuleHeight(float blend)
	{
		if (_collider is not null && _capsule is not null)
		{
			_capsule.Height = CrouchMath.GetCapsuleHeight(blend);
			var pos = _collider.Position;
			pos.Y = CrouchMath.GetColliderCenterY(blend);
			_collider.Position = pos;
		}

		if (_meshNode is not null)
		{
			var scaleY = CrouchMath.GetVisualScaleY(blend);
			_meshNode.Scale = new Vector3(1f, scaleY, 1f);
			var meshPos = _meshNode.Position;
			meshPos.Y = (scaleY - 1f) * (CrouchMath.StandingHeight * 0.5f);
			_meshNode.Position = meshPos;
		}
	}

	/// <summary>
	///     Tests whether there is enough overhead clearance (e.g. under vehicles or low ceilings)
	///     to safely expand the player's physical collision capsule back to standing height.
	/// </summary>
	public bool CanStandUp()
	{
		if (_standCheckQuery is null || GetWorld3D()?.DirectSpaceState is not { } space)
			return true;

		var checkPos = GlobalPosition + new Vector3(0f, CrouchMath.GetStandingCheckCenterY(), 0f);
		_standCheckQuery.Transform = new Transform3D(Basis.Identity, checkPos);
		var hits = space.IntersectShape(_standCheckQuery, 1);
		return hits.Count == 0;
	}

	/// <summary>
	///     Takes back the step of a key press that was a shortcut instead (e.g., Ctrl+A), as actions match whatever
	///     modifiers are held; its key steps again once pressed anew.
	/// </summary>
	public static void ReleaseStep(InputEvent press)
	{
		foreach (var action in MoveActions)
			if (press.IsAction(action))
				Input.ActionRelease(action);
	}

	private void PressOnFloor()
	{
		if (!IsOnFloor())
			return;

		for (var i = 0; i < GetSlideCollisionCount(); i++)
		{
			var collision = GetSlideCollision(i);

			if (
				collision.GetCollider() is not RigidBody3D { Freeze: false } body ||
				!IsFloorNormal(collision.GetNormal()))
				continue;

			body.ApplyForce(GetGravity() * Mass, collision.GetPosition() - body.GlobalPosition);
			return;
		}
	}

	private bool IsFloorNormal(Vector3 normal) => normal.AngleTo(UpDirection) <= FloorMaxAngle + FloorAngleThreshold;
}
