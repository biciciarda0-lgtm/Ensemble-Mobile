namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

/// <summary>
///     Pure C# tire slip measurement and progressive Traction Control System (TCS) math.
///     Computes wheel tangential velocity (v = omega * r), longitudinal/lateral slip ratios,
///     and smooth torque modulation without ever faking visual wheel speed.
/// </summary>
public static class TractionControl
{
	public const float DefaultSlipStart = 0.16f;
	public const float DefaultSlipMax = 0.60f;
	public const float MinTorqueFloor = 0.16f;
	public const float MinSpeedEpsilon = 0.50f;
	public const float DefaultWheelRadiusMeters = 0.50f;

	/// <summary>
	///     Tangential surface velocity of the wheel rim: v = omega * r (m/s).
	/// </summary>
	public static float ComputeTangentialSpeed(float angularVelocityRadPerSec, float wheelRadiusMeters)
	{
		if (!float.IsFinite(angularVelocityRadPerSec) || !float.IsFinite(wheelRadiusMeters) || wheelRadiusMeters <= 0f)
			return 0f;

		return angularVelocityRadPerSec * wheelRadiusMeters;
	}

	/// <summary>
	///     Longitudinal slip ratio in [-1, 1]:
	///     0 = pure rolling, positive = wheel spinning faster than ground (wheelspin), negative = lockup/braking.
	/// </summary>
	public static float ComputeLongitudinalSlip(
		float wheelTangentialSpeedMps, float groundLongitudinalSpeedMps, float minSpeedMps = MinSpeedEpsilon)
	{
		if (!float.IsFinite(wheelTangentialSpeedMps) || !float.IsFinite(groundLongitudinalSpeedMps))
			return 0f;

		var denom = MathF.Max(
			MathF.Max(MathF.Abs(wheelTangentialSpeedMps), MathF.Abs(groundLongitudinalSpeedMps)),
			MathF.Max(minSpeedMps, 0.1f));

		return Math.Clamp((wheelTangentialSpeedMps - groundLongitudinalSpeedMps) / denom, -1f, 1f);
	}

	/// <summary>
	///     Absolute lateral slip ratio measuring sideways scrub/drift at the contact patch.
	/// </summary>
	public static float ComputeLateralSlip(
		float groundLateralSpeedMps, float groundLongitudinalSpeedMps, float minSpeedMps = MinSpeedEpsilon)
	{
		if (!float.IsFinite(groundLateralSpeedMps) || !float.IsFinite(groundLongitudinalSpeedMps))
			return 0f;

		var denom = MathF.Max(MathF.Abs(groundLongitudinalSpeedMps), MathF.Max(minSpeedMps, 0.1f));
		return Math.Clamp(MathF.Abs(groundLateralSpeedMps) / denom, 0f, 2f);
	}

	/// <summary>
	///     Computes a smooth progressive torque scale factor in [minTorqueFloor, 1.0].
	///     Allows controlled slip and drift below slipStart, then reduces excess drive torque smoothly
	///     so the wheel regains mechanical grip without oscillating or snapping to zero.
	/// </summary>
	public static float ComputeTcsTorqueFactor(
		float longitudinalSlip,
		float lateralSlip,
		float slipStart = DefaultSlipStart,
		float slipMax = DefaultSlipMax,
		float minTorqueFloor = MinTorqueFloor)
	{
		if (!float.IsFinite(longitudinalSlip))
			return 1f;

		var start = Math.Clamp(slipStart, 0.05f, 0.80f);
		var max = Math.Clamp(MathF.Max(slipMax, start + 0.10f), start + 0.10f, 1.0f);
		var floor = Math.Clamp(minTorqueFloor, 0.05f, 0.85f);

		var absLong = MathF.Abs(longitudinalSlip);
		// Slight assist if sliding sideways strongly while under heavy throttle
		var effectiveSlip = absLong + (float.IsFinite(lateralSlip) ? Math.Clamp(lateralSlip - 0.35f, 0f, 0.5f) * 0.25f : 0f);

		if (effectiveSlip <= start)
			return 1f;

		if (effectiveSlip >= max)
			return floor;

		var t = (effectiveSlip - start) / (max - start);
		// Smooth ease-out curve reduces wheelspin promptly while preserving progressive feel
		var eased = 1f - (1f - t) * (1f - t);
		return 1f - eased * (1f - floor);
	}

	/// <summary>
	///     Computes a realistic maximum traction torque limit for a single wheel given load, friction, and radius:
	///     tau_max = mu * F_n * r. Useful for verifying motor torque sizing in tests.
	/// </summary>
	public static float ComputeGripTorqueLimit(float wheelLoadNewtons, float frictionCoeff, float wheelRadiusMeters)
	{
		if (!float.IsFinite(wheelLoadNewtons) || !float.IsFinite(frictionCoeff) || !float.IsFinite(wheelRadiusMeters))
			return 0f;

		return MathF.Max(0f, wheelLoadNewtons) * MathF.Max(0f, frictionCoeff) * MathF.Max(0f, wheelRadiusMeters);
	}
}
