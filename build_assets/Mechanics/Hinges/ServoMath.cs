namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

/// <summary>
///     Shared math and clamping for steering bearings (servos), testable outside the Godot physics loop.
/// </summary>
public static class ServoMath
{
	// Increase available impulse only when a loaded drive falls behind its reference.
	public static float TrackingTorque(float configured, float error, float rateDeficit)
	{
		if (!float.IsFinite(configured) || configured <= 0) return 0;
		if (!float.IsFinite(error) || !float.IsFinite(rateDeficit)) return Math.Min(configured, MaxTorqueNm);
		var lag = Math.Clamp((MathF.Abs(error) - .008f) * 14f, 0, 1);
		var demand = Math.Clamp(lag + MathF.Max(0, rateDeficit) * lag * .2f, 0, 1);
		return MathF.Min(MaxTorqueNm, configured + demand * (MaxTorqueNm - configured));
	}

	public const float MaxAngleDegrees = 180f;
	public const float MaxTorqueNm = 20_000f;
	public const float MinTurnTimeSeconds = 0.025f;
	public const float MaxTurnTimeSeconds = 10f;
	public const float MaxSpeedRpm = 1000f;
	public const float MaxAngularSpeedRadPerSec = MaxSpeedRpm * MathF.Tau / 60f;
	public const float UpsideDownDotThreshold = -0.5f;

	/// <summary>
	///     Returns true when a hinge joint's world axis points opposite to the reference up vector
	///     (e.g. an upside-down steering bearing mounted on the opposite side of an axle).
	/// </summary>
	public static bool ComputeAutoFlip(float axisDotUp) =>
		float.IsFinite(axisDotUp) && axisDotUp < UpsideDownDotThreshold;

	/// <summary>
	///     Combines automatic upside-down alignment with the user's manual invertDirection override.
	/// </summary>
	public static bool ResolveEffectiveInvert(bool autoAlignDirection, float axisDotUp, bool manualInvert) =>
		(autoAlignDirection && ComputeAutoFlip(axisDotUp)) ^ manualInvert;

	/// <summary>
	///     Resolves effective left/right angle limits in degrees while guaranteeing legacy saves that only
	///     specify maxAngle are never overridden by default leftAngle/rightAngle scene properties.
	/// </summary>
	public static (float LeftDeg, float RightDeg) ResolveAngleLimitsDeg(
		float legacyMaxAngleDeg, bool useAsymmetricAngles, float leftAngleDeg, float rightAngleDeg)
	{
		var fallback = Math.Clamp(float.IsFinite(legacyMaxAngleDeg) ? legacyMaxAngleDeg : 45f, 0f, MaxAngleDegrees);
		if (!useAsymmetricAngles)
			return (fallback, fallback);

		var left = Math.Clamp(float.IsFinite(leftAngleDeg) ? leftAngleDeg : fallback, 0f, MaxAngleDegrees);
		var right = Math.Clamp(float.IsFinite(rightAngleDeg) ? rightAngleDeg : fallback, 0f, MaxAngleDegrees);
		return (left, right);
	}

	/// <summary>
	///     Computes the signed target angle (radians) about the joint's local Z axis.
	///     Left input (+1) turns toward +leftAngleRad; right input (-1) turns toward -rightAngleRad.
	///     Invert flips the sign so opposed or upside-down bearings steer in the same vehicle direction.
	/// </summary>
	public static float ComputeTargetAngle(
		int direction, float speedSign, bool invert, float leftAngleRad, float rightAngleRad)
	{
		if (direction == 0)
			return 0f;

		var effectiveSign = (invert ? -1f : 1f) * (speedSign < 0f ? -1f : 1f);
		var signedDirection = direction * effectiveSign;

		return signedDirection > 0f
			? Math.Clamp(leftAngleRad, 0f, MathF.PI)
			: -Math.Clamp(rightAngleRad, 0f, MathF.PI);
	}

	/// <summary>
	///     Resolves the maximum angular speed (rad/s) from either an explicit full-turn time or an RPM speed setting.
	/// </summary>
	public static float ResolveAngularSpeed(
		float speedRpm, float fullTurnTimeSeconds, float leftAngleRad, float rightAngleRad)
	{
		var maxSweep = MathF.Max(Math.Clamp(leftAngleRad, 0f, MathF.PI), Math.Clamp(rightAngleRad, 0f, MathF.PI));
		if (fullTurnTimeSeconds > 0f && maxSweep > 0f)
		{
			var clampedTime = Math.Clamp(fullTurnTimeSeconds, MinTurnTimeSeconds, MaxTurnTimeSeconds);
			return Math.Clamp(maxSweep / clampedTime, 0f, MaxAngularSpeedRadPerSec);
		}

		return Math.Clamp(MathF.Abs(speedRpm) * MathF.Tau / 60f, 0f, MaxAngularSpeedRadPerSec);
	}

	/// <summary>
	///     Computes the proportional motor velocity command for a steering bearing.
	///     Uses a tight deadband and clamps cleanly to maxSpeedRadPerSec to prevent Jolt overshoot chatter.
	/// </summary>
	public static float ComputeVelocityCommand(
		float currentAngleRad, float targetAngleRad, float maxSpeedRadPerSec, float gain, float settledAngleRad)
	{
		if (!float.IsFinite(currentAngleRad) || !float.IsFinite(targetAngleRad) || maxSpeedRadPerSec <= 0f)
			return 0f;

		var error = targetAngleRad - currentAngleRad;
		if (MathF.Abs(error) < settledAngleRad)
			return 0f;

		return Math.Clamp(error * gain, -maxSpeedRadPerSec, maxSpeedRadPerSec);
	}

	/// <summary>
	///     Maps asymmetric left/right angle limits into Godot HingeJoint3D lower/upper bounds with safety margin.
	/// </summary>
	public static (float Lower, float Upper, bool UseLimit) ComputeJointLimits(
		float leftAngleRad, float rightAngleRad, float marginRad)
	{
		var left = Math.Clamp(leftAngleRad, 0f, MathF.PI);
		var right = Math.Clamp(rightAngleRad, 0f, MathF.PI);

		if (left >= MathF.PI && right >= MathF.PI)
			return (-MathF.PI, MathF.PI, false);

		return (-right - marginRad, left + marginRad, true);
	}

	/// <summary>
	///     Computes lower/upper limits taking effective direction inversion into account so asymmetric
	///     steering limits always match the commanded left/right bounds.
	/// </summary>
	public static (float Lower, float Upper, bool UseLimit) ComputeEffectiveJointLimits(
		float leftAngleRad, float rightAngleRad, float marginRad, bool effectiveInvert)
	{
		var (lower, upper, useLimit) = ComputeJointLimits(leftAngleRad, rightAngleRad, marginRad);
		if (!useLimit || !effectiveInvert)
			return (lower, upper, useLimit);

		return (-upper, -lower, true);
	}
}
