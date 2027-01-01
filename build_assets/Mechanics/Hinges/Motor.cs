using EnsembleRoot.Scripts.Creations;
using Godot;
using EnsembleRoot.Scripts.World;

namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

/// <summary>
///     Spins its head while driven; a negative speed reverses it. Supports controlled braking before reversing
///     (prevents harsh axle snaps), idle braking, electric torque falloff, and optional Traction Control (TCS)
///     that measures real wheel tangential speed (v = omega * r) and contact-point slip ratios without faking
///     visual wheel rotation.
/// </summary>
public partial class Motor : DrivenHinge, ITelemetrySource, IDriveConstraint
{
	TelemetryPartKind ITelemetrySource.TelemetryKind => TelemetryPartKind.Motor;

	void ITelemetrySource.ReadTelemetry(ref TelemetrySample sample)
	{
		sample.ValueA = TargetRpm;
		sample.ValueB = MeasuredRpm;
		sample.ValueC = TorqueLimitNm;
		sample.ValueD = CurrentLongitudinalSlip;
		sample.ValueE = CurrentTcsFactor;
		sample.Text = ContactSurface?.ToString();
	}
	private const string BrakesWhenIdleKey = "brakesWhenIdle";
	private const string TorqueFalloffKey = "torqueFalloff";
	private const string BrakeBeforeReverseKey = "brakeBeforeReverse";
	private const string ParkBrakeMultiplierKey = "brakeMultiplier";
	private const string TractionControlKey = "tractionControl";
	private const string TcsSlipLimitKey = "tcsSlipLimit";
	private const float ReverseBrakeThresholdRadPerSec = 0.75f;
	private const float MaxSafeBrakeMultiplier = 3.0f;

	private bool _brakeBeforeReverse = true;
	private float _brakeMultiplier = 1.5f;
	private bool _brakesWhenIdle;
	private const float TopSpeedScale = 1.175f;
	private bool _hasTorqueFalloff;
	private bool _isBrakingBeforeReverse;
	private float _tcsFactor = 1f;
	private float _tcsSlipLimit = TractionControl.DefaultSlipStart;
	private bool _tractionControlEnabled = true;
	private float _wheelRadius = TractionControl.DefaultWheelRadiusMeters;

	/// <summary>Detected physical wheel radius (m) from the attached head assembly.</summary>
	public float WheelRadiusMeters => _wheelRadius;

	/// <summary>Current measured tangential wheel speed v = omega * r (m/s).</summary>
	public float CurrentWheelSpeedMps { get; private set; }

	/// <summary>Current measured longitudinal ground speed at the contact point (m/s).</summary>
	public float CurrentGroundSpeedMps { get; private set; }

	/// <summary>Current longitudinal slip ratio in [-1, 1] (+ wheelspin, - lockup).</summary>
	public float CurrentLongitudinalSlip { get; private set; }

	/// <summary>Current absolute lateral slip ratio measuring drift/scrub.</summary>
	public float CurrentLateralSlip { get; private set; }

	/// <summary>Current progressive TCS torque multiplier in [0.16, 1.0].</summary>
	public float CurrentTcsFactor => _tcsFactor;

	protected override void OnInitialized()
	{
		base.OnInitialized();

		if (!IsLive)
			return;

		var props = Instance.Properties.Source.All;
		_brakesWhenIdle = Instance.Properties.GetValue(BrakesWhenIdleKey).AsBool();
		_hasTorqueFalloff = Instance.Properties.GetValue(TorqueFalloffKey).AsBool() && Speed is not 0;
		_brakeBeforeReverse = !props.ContainsKey(BrakeBeforeReverseKey) ||
		                      Instance.Properties.GetValue(BrakeBeforeReverseKey).AsBool();
		_brakeMultiplier = props.ContainsKey(ParkBrakeMultiplierKey)
			? GetNumberProperty(ParkBrakeMultiplierKey, 0.5f, MaxSafeBrakeMultiplier)
			: 1.5f;
		_tractionControlEnabled = !props.ContainsKey(TractionControlKey) ||
		                          Instance.Properties.GetValue(TractionControlKey).AsBool();
		_tcsSlipLimit = props.ContainsKey(TcsSlipLimitKey)
			? GetNumberProperty(TcsSlipLimitKey, 0.08f, 0.80f)
			: TractionControl.DefaultSlipStart;

		_tcsFactor = 1f;
		_isBrakingBeforeReverse = false;
		CurrentWheelSpeedMps = 0f;
		CurrentGroundSpeedMps = 0f;
		CurrentLongitudinalSlip = 0f;
		CurrentLateralSlip = 0f;
		_wheelRadius = DetectWheelRadius();
		ApplyMotorCommand(0f);
	}

	internal Assembly? SteeringBody { get; set; }
	private float _turnRatio = 1f;
	private float _lastTarget;
	private bool _flooded;
	protected override void Drive(bool isDirectionChanged, in SimulationTick tick)
	{
		if (Head.Assembly is null || Base.Assembly is null)
			return;

		var wasWet = _flooded;
		_flooded = WaterPhysics.Flooded(Base.GlobalPosition.Y, WaterPhysics.Height, wasWet);
		if (_flooded)
		{
			if (!wasWet || tick.IsResuming) Hinge.SetFlag(HingeJoint3D.Flag.EnableMotor, false);
			TorqueLimitNm = TargetRpm = _driveTarget = _applied = 0f;
			_isBrakingBeforeReverse = false;
			return;
		}
		isDirectionChanged |= wasWet;
		var axis = Hinge.GlobalBasis.Z.LengthSquared() > 1e-6f ? Hinge.GlobalBasis.Z.Normalized() : Vector3.Right;
		var spin = ReadRelativeSpin(axis);
		UpdateSlipTelemetry(axis, spin);

		if (tick.IsResuming || isDirectionChanged) _applied = 0;
		var ratio = 1f;
		if (SteeringBody is { IsKilled: false } chassis && !Head.Assembly.IsDrivePort && Engine.Singleton.GetMeta("diff613", true).AsBool() &&
			(tick.Input.IsPressed(Key.A) || tick.Input.IsPressed(Key.D)))
		{
			var state = chassis.State;
			var velocity = state.LinearVelocity;
			var up = state.Transform.Basis.Y.Normalized();
			velocity -= up * velocity.Dot(up);
			// Relative path speed at this axle follows measured yaw, including reverse.
			var local = (up * state.AngularVelocity.Dot(up)).Cross(Head.Assembly.State.Transform.Origin - state.Transform.Origin);
			ratio = Math.Clamp(1f + local.Dot(velocity) / Math.Max(3f,velocity.LengthSquared()), .74f, 1.18f);
		}
		_turnRatio = Mathf.MoveToward(_turnRatio, ratio, (float)tick.Delta * 2.1f);
		var targetSpeed = Direction * Speed * _turnRatio * TopSpeedScale;
		TargetRpm = targetSpeed * 60 / MathF.Tau;
		MeasuredRpm = spin * 60 / MathF.Tau;
		var brakeFirst = _brakeBeforeReverse &&
		    (!Head.Assembly.IsDrivePort || isDirectionChanged || _isBrakingBeforeReverse) && ShouldBrakeBeforeReverse(spin, targetSpeed, ReverseBrakeThresholdRadPerSec);

		if (Head.Assembly.IsDrivePort)
		{
			if (!_external) Hinge.SetFlag(HingeJoint3D.Flag.EnableMotor, false);
			_external = true;
			_isBrakingBeforeReverse = brakeFirst;
			_driveAxis = axis;
			_driveTarget = brakeFirst ? 0f : targetSpeed;
		}
		else if (isDirectionChanged || brakeFirst != _isBrakingBeforeReverse || MathF.Abs(_lastTarget-targetSpeed)>.005f)
		{
			_isBrakingBeforeReverse = brakeFirst;
			_lastTarget=targetSpeed;
			ApplyMotorCommand(brakeFirst ? 0f : targetSpeed);
		}

		// When throttle is released (Direction == 0), preserve natural free-rolling or configured idle brake
		if (Direction is 0)
		{
			_tcsFactor = 1f;
			TorqueLimitNm = _brakesWhenIdle ? Torque : 0f;
			if (!_external) SetTorque(TorqueLimitNm, tick.Delta);
			return;
		}

		var rawTorque = GetTorque(spin, brakeFirst);
		if (_tractionControlEnabled && ContactSurface.HasValue && Head.Assembly is { TireRadius: > 0f } && !brakeFirst)
		{
			var targetFactor = TractionControl.ComputeTcsTorqueFactor(
				CurrentLongitudinalSlip,
				CurrentLateralSlip,
				_tcsSlipLimit,
				MathF.Max(_tcsSlipLimit + 0.40f, TractionControl.DefaultSlipMax),
				TractionControl.MinTorqueFloor);
			// Smooth TCS response to avoid rapid torque chatter at 120 Hz
			_tcsFactor = Mathf.Lerp(_tcsFactor, targetFactor, 1f - MathF.Pow(.75f, (float)tick.Delta * 120f));
			rawTorque *= _tcsFactor;
		}
		else
		{
			_tcsFactor = 1f;
		}

		TorqueLimitNm = rawTorque;
		if (!_external) SetTorque(rawTorque, tick.Delta);
	}

	private float DetectWheelRadius() =>
		Head.Assembly is { TireRadius: > 0f } wheel
			? wheel.TireRadius
			: TractionControl.DefaultWheelRadiusMeters;

	private static readonly StringName SurfaceKey = "surface_kind";
	private ulong _surfaceBody;
	private WorldSurfaceKind? _tileSurface;
	public WorldSurfaceKind? ContactSurface { get; private set; }
	public float TargetRpm { get; private set; }
	public float MeasuredRpm { get; private set; }
	public float TorqueLimitNm { get; private set; }

	private void UpdateSlipTelemetry(Vector3 axis, float spinRadPerSec)
	{
		var head = Head.Assembly;
		var body = Base.Assembly;
		if (head is null || body is null)
		{
			CurrentWheelSpeedMps = 0f;
			CurrentGroundSpeedMps = 0f;
			CurrentLongitudinalSlip = 0f;
			CurrentLateralSlip = 0f;
			return;
		}

		// Tangential rim velocity v = omega * r
		CurrentWheelSpeedMps = TractionControl.ComputeTangentialSpeed(spinRadPerSec, _wheelRadius);

		ContactSurface = null;
		CurrentGroundSpeedMps = CurrentLateralSlip = CurrentLongitudinalSlip = 0;
		if (head.TireRadius <= 0 || (head.Sleeping && Direction == 0)) return;
		var state = PhysicsServer3D.BodyGetDirectState(head.GetRid());
		if (state == null) return;
		var best = 0f;
		for (var i = 0; i < state.GetContactCount(); i++)
		{
			var normal = state.GetContactLocalNormal(i).Normalized();
			var forward = axis.Cross(normal);
			if (forward.LengthSquared() < .25f || normal.Y <= best) continue;
			best = normal.Y;
			forward = forward.Normalized();
			var point = state.GetContactColliderPosition(i);
			var relative = head.State.LinearVelocity + head.State.AngularVelocity.Cross(point - head.State.Transform.Origin)
				- state.GetContactColliderVelocityAtPosition(i);
			CurrentGroundSpeedMps = relative.Dot(forward) + CurrentWheelSpeedMps;
			CurrentLongitudinalSlip = TractionControl.ComputeLongitudinalSlip(CurrentWheelSpeedMps, CurrentGroundSpeedMps);
			CurrentLateralSlip = TractionControl.ComputeLateralSlip(relative.Dot(normal.Cross(forward)), CurrentGroundSpeedMps);
			// Jolt applies the actual collider material once. Biome is telemetry only.
			var hit = state.GetContactColliderObject(i);
			var collider = hit?.GetInstanceId() ?? 0UL;
			if (collider != _surfaceBody)
			{
				_surfaceBody = collider;
				_tileSurface = hit is GodotObject obj && obj.HasMeta(SurfaceKey)
					? (WorldSurfaceKind)obj.GetMeta(SurfaceKey).AsInt32() : null;
			}
			ContactSurface = head.ContactMaterial switch
				{
					9 or 10 => WorldSurfaceKind.Dirt,
					>= 0 and <= 7 => (WorldSurfaceKind)head.ContactMaterial,
					_ => _tileSurface ?? WorldSurfaceQuery.GetSurface(point)
				};
		}
	}

	/// <summary>
	///     Returns true when the motor is spinning significantly opposite to the newly commanded direction,
	///     so controlled braking brings it toward zero before reversing.
	/// </summary>
	public static bool ShouldBrakeBeforeReverse(float currentSpinRadPerSec, float targetSpeedRadPerSec, float threshold) =>
		float.IsFinite(currentSpinRadPerSec) &&
		float.IsFinite(targetSpeedRadPerSec) &&
		MathF.Abs(targetSpeedRadPerSec) > 0.01f &&
		MathF.Abs(currentSpinRadPerSec) > threshold &&
		currentSpinRadPerSec * targetSpeedRadPerSec < 0f;

	/// <summary>
	///     Computes Jolt-safe drive or braking torque in N*m.
	/// </summary>
	public static float ComputeMotorTorque(
		float baseTorque, float brakeMultiplier, bool isBraking, bool isIdleBrake, bool hasFalloff,
		float spinRadPerSec, float targetSpeedRadPerSec)
	{
		if (!float.IsFinite(baseTorque) || baseTorque <= 0f)
			return 0f;

		if (isBraking)
			return Math.Clamp(baseTorque * Math.Clamp(brakeMultiplier, 0.5f, MaxSafeBrakeMultiplier), 0f, ServoMath.MaxTorqueNm);

		if (isIdleBrake)
			return Math.Clamp(baseTorque, 0f, ServoMath.MaxTorqueNm);

		if (!hasFalloff || MathF.Abs(targetSpeedRadPerSec) < 1e-4f)
			return baseTorque;

		return baseTorque * Math.Clamp(1f - spinRadPerSec / targetSpeedRadPerSec, 0f, 1f);
	}

	private void ApplyMotorCommand(float velocity)
	{
		var shouldEnable = Direction is not 0 || _brakesWhenIdle || _isBrakingBeforeReverse;
		Hinge.SetFlag(HingeJoint3D.Flag.EnableMotor, shouldEnable);
		SetVelocity(velocity);
	}

	private float ReadRelativeSpin(Vector3 axis) =>
		Head.Assembly is { } head && Base.Assembly is { } body
			? (head.State.AngularVelocity - body.State.AngularVelocity).Dot(axis)
			: 0f;

	private float GetTorque(float spin, bool brakeFirst) =>
		ComputeMotorTorque(
			Torque, _brakeMultiplier, brakeFirst, Direction is 0 && _brakesWhenIdle,
			_hasTorqueFalloff && Direction is not 0, spin, Direction * Speed * _turnRatio * TopSpeedScale);

	internal bool HasPowerCommand => !_flooded && Direction != 0 && SpeedRpm != 0 && Torque > 0;
	internal bool DriveRequested => !_flooded && _external && Direction != 0;
	private bool _external;
	private Vector3 _driveAxis;
	private float _driveTarget, _applied, _step, _gain, _lastTorqueDelta;
	float IDriveConstraint.LastTorqueDelta => _lastTorqueDelta;

	bool IDriveConstraint.PrepareDrive(float dt)
	{
		var seed = _applied;
		_gain = _applied = _lastTorqueDelta = 0;
		if (!_external || TorqueLimitNm <= 0 || Head.Assembly is not { } head || Base.Assembly is not { } body) return false;
		if (Direction == 0 && ((head.Sleeping && body.Sleeping) ||
		    (!head.Creation.DriveRequested(head.ControlGroup) && MathF.Abs(MeasuredRpm) < .1f &&
		     head.Torque == Vector3.Zero && body.Torque == Vector3.Zero))) return false;
		_step = dt;
		head.PrepareRotor();
		body.PrepareRotor();
		var response = _driveAxis.Dot(head.Response(_driveAxis) + body.Response(_driveAxis));
		if (response > 1e-7f) _gain = 1f / (dt * response);
		if (_gain > 0 && _driveTarget * seed > 0)
		{
			_applied = Math.Clamp(seed * .8f, -TorqueLimitNm, TorqueLimitNm);
			head.AddTorque(_driveAxis * _applied);
			body.AddTorque(-_driveAxis * _applied);
		}
		return _gain > 0;
	}

	private readonly List<(Transmission Row, float Multiplier)> _path = [];
	internal void SeedShaftLoad(List<IDriveConstraint> active)
	{
		if (!_external || _driveTarget == 0 || _gain <= 0 || TorqueLimitNm <= 0) return;
		var body = Base.Assembly!;
		var rotor = Head.Assembly!;
		var axis = _driveAxis;
		var ratio = 1f;
		var lever = 1f;
		var cap = TorqueLimitNm;
		_path.Clear();
		for (var depth = 0; depth < 12; depth++)
		{
			Transmission? link = null;
			foreach (var row in active)
			{
				if (row is not Transmission candidate || candidate.InputRotor != rotor) continue;
				if (link != null) return;
				link = candidate;
			}
			if (link == null) break;
			if (link.Housing != body || link.Ratio <= 0 || link.Lever <= 0) return;
			foreach (var seen in _path) if (seen.Row == link) return;
			var dot = axis.Dot(link.AxisIn);
			if (MathF.Abs(dot) < .9999f) return;
			var orientation = MathF.Sign(dot);
			lever *= orientation;
			cap = MathF.Min(cap, link.Capacity / MathF.Abs(lever));
			_path.Add((link, lever));
			ratio *= orientation * link.Ratio;
			lever *= link.Lever;
			axis = link.AxisOut;
			rotor = link.OutputRotor;
			if (link.Split) break;
		}
		if (_path.Count == 0 || MathF.Abs(ratio)<.001f || !float.IsFinite(lever)) return;
		var end = _path[^1].Row;
		var target = _driveTarget / ratio;
		var difference = target - end.RelativeOutput;
		if (difference * target <= 0 || end.OutputResponse <= 0) return;
		// Work in the output frame, limiting this predictor to 75% of available
		// torque. Scalar iterations resolve the remaining housing/rotor motion.
		var estimate = (end.OutputTorqueNm + difference / (_step * end.OutputResponse)) / lever;
		if (!float.IsFinite(estimate) || estimate * _driveTarget <= 0) return;
		var seed = Math.Clamp(estimate, -cap*.75f, cap*.75f);
		var change = _driveAxis * (seed - _applied);
		Head.Assembly!.AddTorque(change);
		body.AddTorque(-change);
		_applied = seed;
		foreach (var entry in _path) entry.Row.SeedForward(seed * entry.Multiplier);
	}

	void IDriveConstraint.SolveDrive()
	{
		if (_gain == 0) return;
		var head = Head.Assembly!;
		var body = Base.Assembly!;
		var speed = (head.PredictedSpin(_step) - body.PredictedSpin(_step)).Dot(_driveAxis);
		var next = Math.Clamp(_applied + (_driveTarget - speed) * _gain, -TorqueLimitNm, TorqueLimitNm);
		if (!float.IsFinite(next)) return;
		var delta = next - _applied;
		_lastTorqueDelta = MathF.Abs(delta);
		var change = _driveAxis * delta;
		head.AddTorque(change);
		body.AddTorque(-change);
		_applied = next;
	}
}
