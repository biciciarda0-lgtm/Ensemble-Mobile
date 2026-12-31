using EnsembleRoot.Scripts.Creations;
using Godot;

namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

/// <summary>
///     Steering bearing that turns its head to a controlled angle: supports independent left/right limits (0-180 deg)
///     when useAsymmetricAngles is enabled, automatic opposed/upside-down direction alignment, manual direction invert,
///     full-turn duration, auto-center, hold-position, and idle braking. Legacy saves with only maxAngle remain fully
///     compatible and are never overridden by scene default leftAngle/rightAngle values.
/// </summary>
public partial class Servo : DrivenHinge, ITelemetrySource
{
	TelemetryPartKind ITelemetrySource.TelemetryKind => TelemetryPartKind.Servo;

	void ITelemetrySource.ReadTelemetry(ref TelemetrySample sample)
	{
		sample.ValueA = TargetRadians;
		sample.ValueB = MeasuredRadians;
		sample.ValueC = TrackingError;
		sample.OptionalFloat = ArrivalSeconds;
	}
	private const string MaxAngleKey = "maxAngle";
	private const string LeftAngleKey = "leftAngle";
	private const string RightAngleKey = "rightAngle";
	private const string UseAsymmetricAnglesKey = "useAsymmetricAngles";
	private const string AutoAlignDirectionKey = "autoAlignDirection";
	private const string FullTurnTimeKey = "fullTurnTime";
	private const string InvertDirectionKey = "invertDirection";
	private const string ReturnsToCenterKey = "returnsToCenter";
	private const string BrakesWhenIdleKey = "brakesWhenIdle";

	// Past the servo's reach, so the joint's limit only catches what overpowers the motor, without fighting it
	private const float LimitMargin = 1 / 16f;

	// Per second, of the angle left to go. Tuned for 120 Hz Jolt physics to reach target firmly without chatter.
	private const float Gain = 10f;

	// How far past a half turn the angle still counts from the same side.
	private const float Overlap = float.Pi / 2;

	// Tighter deadband so steering reaches target under wheel load instead of stopping short
	private const float SettledAngle = 1 / 1024f;

	private float _angle;
	private float _reference, _start, _elapsed, _duration, _goal, _centerFactor, _fade, _geometry;
	private int _side;
	public float TargetRadians => _reference;
	public float MeasuredRadians => _angle;
	public float TrackingError => _reference - _angle;
	public float ReferenceRate { get; private set; }
	public float MeasuredRate { get; private set; }
	public float? ArrivalSeconds { get; private set; }
	private Vector3 _axis = Vector3.Back;
	private Quaternion _builtRotation = Quaternion.Identity;
	private bool _brakesWhenIdle = true;
	private bool _effectiveInvert;
	private bool _hasMotorEnabled;
	private bool _isHolding;
	private float _leftAngleRad;
	private float _maxSpeedRadPerSec;
	private bool _returnsToCenter;
	private float _rightAngleRad;
	private float _target;

	protected override void OnInitialized()
	{
		base.OnInitialized();

		if (!IsLive)
			return;

		var fallbackMaxAngleDeg = GetNumberProperty(MaxAngleKey, 0, ServoMath.MaxAngleDegrees);
		var props = Instance.Properties.Source.All;

		var useAsymmetric = props.ContainsKey(UseAsymmetricAnglesKey) &&
		                    Instance.Properties.GetValue(UseAsymmetricAnglesKey).AsBool();
		var rawLeftDeg = props.ContainsKey(LeftAngleKey)
			? GetNumberProperty(LeftAngleKey, 0, ServoMath.MaxAngleDegrees)
			: fallbackMaxAngleDeg;
		var rawRightDeg = props.ContainsKey(RightAngleKey)
			? GetNumberProperty(RightAngleKey, 0, ServoMath.MaxAngleDegrees)
			: fallbackMaxAngleDeg;

		var (leftDeg, rightDeg) = ServoMath.ResolveAngleLimitsDeg(
			fallbackMaxAngleDeg, useAsymmetric, rawLeftDeg, rawRightDeg);

		_leftAngleRad = float.DegreesToRadians(leftDeg);
		_rightAngleRad = float.DegreesToRadians(rightDeg);
		_returnsToCenter = Instance.Properties.GetValue(ReturnsToCenterKey).AsBool();
		var manualInvert = props.ContainsKey(InvertDirectionKey) &&
		                   Instance.Properties.GetValue(InvertDirectionKey).AsBool();
		var autoAlign = !props.ContainsKey(AutoAlignDirectionKey) ||
		                Instance.Properties.GetValue(AutoAlignDirectionKey).AsBool();
		_brakesWhenIdle = !props.ContainsKey(BrakesWhenIdleKey) ||
		                  Instance.Properties.GetValue(BrakesWhenIdleKey).AsBool();

		var fullTurnTime = props.ContainsKey(FullTurnTimeKey)
			? GetNumberProperty(FullTurnTimeKey, 0, ServoMath.MaxTurnTimeSeconds)
			: 0f;
		_maxSpeedRadPerSec = ServoMath.ResolveAngularSpeed(SpeedRpm, fullTurnTime, _leftAngleRad, _rightAngleRad);

		_centerFactor = GetNumberProperty("centerFactor", .1f, 3);
		_fade = GetNumberProperty("speedFade", 0, 1);
		_side = (int)GetNumberProperty("steerSide", -1, 1);
		_geometry = GetNumberProperty("trackM", .1f, 10) / (2 * GetNumberProperty("wheelBaseM", .25f, 20));
		// Compute normalized relative rotation and hinge axis in Base's local space at spawn time
		var baseBasis = Base.Assembly!.GlobalBasis.Orthonormalized();
		_builtRotation = (baseBasis.Inverse() * Head.Assembly!.GlobalBasis.Orthonormalized())
			.GetRotationQuaternion().Normalized();
		var worldAxis = Hinge.GlobalBasis.Z.LengthSquared() > 1e-6f
			? Hinge.GlobalBasis.Z.Normalized()
			: Vector3.Up;
		var localAxis = baseBasis.Inverse() * worldAxis;
		_axis = localAxis.LengthSquared() > 1e-6f ? localAxis.Normalized() : Vector3.Back;

		// Auto-flip upside-down steering bearings so opposed dual mounts steer in the same vehicle direction
		var axisDotUp = worldAxis.Dot(Vector3.Up);
		_effectiveInvert = ServoMath.ResolveEffectiveInvert(autoAlign, axisDotUp, manualInvert);

		var (lower, upper, useLimit) = ServoMath.ComputeEffectiveJointLimits(
			_leftAngleRad, _rightAngleRad, LimitMargin, _effectiveInvert);
		Hinge.SetFlag(HingeJoint3D.Flag.UseLimit, useLimit);
		if (useLimit)
		{
			Hinge.SetParam(HingeJoint3D.Param.LimitLower, lower);
			Hinge.SetParam(HingeJoint3D.Param.LimitUpper, upper);
		}

		_hasMotorEnabled = true;
		Hinge.SetFlag(HingeJoint3D.Flag.EnableMotor, true);
	}

	protected override void Drive(bool isDirectionChanged, in SimulationTick tick)
	{
		var dt = (float)tick.Delta;
		if (!(dt > 0 && dt < 1)) return;
		var previous = _angle;
		UpdateAngle(tick.IsResuming);
		MeasuredRate = tick.IsResuming ? 0 : (_angle - previous) / dt;

		var isHolding = IsOpposed || (Direction is 0 && !_returnsToCenter);

		// What it held before another peer simulated it may have moved since
		if (isHolding && (!_isHolding || tick.IsResuming))
			_target = _angle;

		_isHolding = isHolding;

		if (!isHolding)
		{
			_target = ServoMath.ComputeTargetAngle(
				Direction, MathF.Sign(SpeedRpm == 0f ? 1f : SpeedRpm),
				false, _leftAngleRad, _rightAngleRad);
			if (_side != 0 && MathF.Abs(_target) < MathF.PI / 2 && _side * _target > 0)
				_target = MathF.Atan2(MathF.Sin(_target), MathF.Cos(_target) + _geometry * MathF.Abs(MathF.Sin(_target)));
			if (_effectiveInvert) _target = -_target;
		}

		var shouldEnableMotor = !isHolding || _brakesWhenIdle || IsOpposed;
		if (shouldEnableMotor != _hasMotorEnabled)
		{
			_hasMotorEnabled = shouldEnableMotor;
			Hinge.SetFlag(HingeJoint3D.Flag.EnableMotor, shouldEnableMotor);
		}

		if (!shouldEnableMotor)
		{
			SetVelocity(0f);
			SetTorque(0f, tick.Delta);
			return;
		}

		// Track a clocked reference. Load changes affect feedback, never the next reference.
		if (tick.IsResuming || isHolding) _reference = _angle;
		var rate = _maxSpeedRadPerSec * (Direction == 0 ? _centerFactor : 1);
		if (tick.IsResuming || isDirectionChanged || _goal != _target || isHolding)
		{
			_reference = _angle;
			_start = _angle;
			_goal = _target;
			_elapsed = 0;
			ArrivalSeconds = null;
			_duration = MathF.Abs(_goal - _start) / MathF.Max(rate, .00001f);
		}
		_elapsed += dt;
		var u = MathF.Min(1, _elapsed / MathF.Max(dt, _duration));
		var next = _start + (_goal - _start) * u * u * (3 - 2 * u);
		var attenuation = 1 + .04f * _fade * Base.Assembly!.State.LinearVelocity.Length();
		var goal = next / (isHolding ? 1 : attenuation);
		ReferenceRate = (goal - _reference) / dt;
		_reference = goal;
		if (u >= 1 && MathF.Abs(TrackingError) < .01f) ArrivalSeconds ??= _elapsed;
		var cap = MathF.Min(ServoMath.MaxAngularSpeedRadPerSec, rate * 1.5f);
		var velocity = Math.Clamp(ReferenceRate + Gain * (_reference - ReferenceRate * dt - _angle), -cap, cap);
		if (u >= 1 && MathF.Abs(TrackingError) < SettledAngle * (MeasuredRate == 0 ? 2f : 1f)) velocity = 0;
		SetVelocity(velocity);
		var lag = _reference - ReferenceRate * dt - _angle;
		var deficit = (velocity - MeasuredRate) * MathF.Sign(velocity);
		SetTorque(ServoMath.TrackingTorque(MathF.Max(4500f, Torque), lag, deficit), tick.Delta);
	}

	// Counted past a half turn, as a full circle's two ends are the same pose, and only the way there tells them apart
	private void UpdateAngle(bool isResuming)
	{
		var angle = GetAngle();

		_angle = isResuming ? angle : _angle + Mathf.Wrap(angle - _angle, -float.Pi, float.Pi);

		if (MathF.Abs(_angle) > float.Pi + Overlap)
			_angle -= MathF.CopySign(float.Tau, _angle);
	}

	// How far the head has turned about the hinge since it was built, within a half turn
	private float GetAngle()
	{
		var baseBasis = Base.Assembly!.State.Transform.Basis.Orthonormalized();
		var headBasis = Head.Assembly!.State.Transform.Basis.Orthonormalized();
		var relative = (baseBasis.Inverse() * headBasis).GetRotationQuaternion().Normalized();

		var turn = (relative * _builtRotation.Inverse()).Normalized();

		return Mathf.Wrap(2f * MathF.Atan2(new Vector3(turn.X, turn.Y, turn.Z).Dot(_axis), turn.W), -float.Pi, float.Pi);
	}
}
