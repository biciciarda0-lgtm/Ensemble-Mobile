using EnsembleRoot.Scripts.Creations;
using Godot;

namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

/// <summary>
///     Spins its head while driven; a negative speed reverses it. Supports controlled braking before reversing
///     (prevents harsh axle snaps), idle braking, electric torque falloff, and optional Traction Control (TCS)
///     that measures real wheel tangential speed (v = omega * r) and contact-point slip ratios without faking
///     visual wheel rotation.
/// </summary>
public partial class Motor : DrivenHinge
{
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

	protected override void Drive(bool isDirectionChanged, in SimulationTick tick)
	{
		if (Head.Assembly is null || Base.Assembly is null)
			return;

		var axis = Hinge.GlobalBasis.Z.LengthSquared() > 1e-6f ? Hinge.GlobalBasis.Z.Normalized() : Vector3.Right;
		var spin = ReadRelativeSpin(axis);
		UpdateSlipTelemetry(axis, spin);

		var targetSpeed = Direction * Speed;
		var brakeFirst = _brakeBeforeReverse && ShouldBrakeBeforeReverse(spin, targetSpeed, ReverseBrakeThresholdRadPerSec);

		if (isDirectionChanged || brakeFirst != _isBrakingBeforeReverse)
		{
			_isBrakingBeforeReverse = brakeFirst;
			ApplyMotorCommand(brakeFirst ? 0f : targetSpeed);
		}

		// When throttle is released (Direction == 0), preserve natural free-rolling or configured idle brake
		if (Direction is 0)
		{
			_tcsFactor = 1f;
			SetTorque(_brakesWhenIdle ? Torque : 0f, tick.Delta);
			return;
		}

		var rawTorque = GetTorque(spin, brakeFirst);
		if (_tractionControlEnabled && Head.Assembly is { TireRadius: > 0f } && !brakeFirst)
		{
			var targetFactor = TractionControl.ComputeTcsTorqueFactor(
				CurrentLongitudinalSlip,
				CurrentLateralSlip,
				_tcsSlipLimit,
				MathF.Max(_tcsSlipLimit + 0.40f, TractionControl.DefaultSlipMax),
				TractionControl.MinTorqueFloor);
			// Smooth TCS response to avoid rapid torque chatter at 120 Hz
			_tcsFactor = Mathf.Lerp(_tcsFactor, targetFactor, 0.25f);
			rawTorque *= _tcsFactor;
		}
		else
		{
			_tcsFactor = 1f;
		}

		SetTorque(rawTorque, tick.Delta);
	}

	private float DetectWheelRadius() =>
		Head.Assembly is { TireRadius: > 0f } wheel
			? wheel.TireRadius
			: TractionControl.DefaultWheelRadiusMeters;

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

		// Wheel-center linear velocity, compared with tangential rolling speed.
		var chassisVelAtContact = head.State.LinearVelocity;

		var forward = axis.Cross(Vector3.Up);
		if (forward.LengthSquared() < 1e-6f)
		{
			CurrentGroundSpeedMps = 0f;
			CurrentLongitudinalSlip = 0f;
			CurrentLateralSlip = 0f;
			return;
		}
		forward = forward.Normalized();

		CurrentGroundSpeedMps = chassisVelAtContact.Dot(forward);
		var lateralSpeed = chassisVelAtContact.Dot(axis);

		CurrentLongitudinalSlip = TractionControl.ComputeLongitudinalSlip(
			CurrentWheelSpeedMps, CurrentGroundSpeedMps);
		CurrentLateralSlip = TractionControl.ComputeLateralSlip(
			lateralSpeed, CurrentGroundSpeedMps);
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
			_hasTorqueFalloff && Direction is not 0, spin, Direction * Speed);
}
