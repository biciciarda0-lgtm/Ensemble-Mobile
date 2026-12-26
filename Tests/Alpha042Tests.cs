using EnsembleRoot.Ui.Mobile;
using EnsembleRoot.Scripts.Assets.Wheels;
using EnsembleRoot.BuildAssets.Mechanics.Hinges;
using EnsembleRoot.Scripts.Assets.Components;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

public sealed class Alpha042Tests
{
	[Fact]
	public void ServoMath_ComputeTargetAngle_HandlesAsymmetricAndInvertedMounts()
	{
		var leftRad = float.DegreesToRadians(35f);
		var rightRad = float.DegreesToRadians(22f);

		// Upright bearing
		Assert.Equal(leftRad, ServoMath.ComputeTargetAngle(1, 1f, false, leftRad, rightRad), 5);
		Assert.Equal(-rightRad, ServoMath.ComputeTargetAngle(-1, 1f, false, leftRad, rightRad), 5);
		Assert.Equal(0f, ServoMath.ComputeTargetAngle(0, 1f, false, leftRad, rightRad), 5);

		// Upside-down / opposed bearing with invertDirection = true
		Assert.Equal(-rightRad, ServoMath.ComputeTargetAngle(1, 1f, true, leftRad, rightRad), 5);
		Assert.Equal(leftRad, ServoMath.ComputeTargetAngle(-1, 1f, true, leftRad, rightRad), 5);

		// Negative RPM flips once; negative RPM + invert cancels back to upright
		Assert.Equal(-rightRad, ServoMath.ComputeTargetAngle(1, -1f, false, leftRad, rightRad), 5);
		Assert.Equal(leftRad, ServoMath.ComputeTargetAngle(1, -1f, true, leftRad, rightRad), 5);
	}

	[Fact]
	public void ServoMath_ResolveAngularSpeed_PrefersFullTurnTimeOverRpm()
	{
		var angle = float.DegreesToRadians(45f);
		var speedFromTime = ServoMath.ResolveAngularSpeed(10f, 0.25f, angle, angle);
		Assert.Equal(angle / 0.25f, speedFromTime, 4);

		var speedFromRpm = ServoMath.ResolveAngularSpeed(60f, 0f, angle, angle);
		Assert.Equal(float.Tau, speedFromRpm, 4);

		// Clamps very small turn times safely
		var clamped = ServoMath.ResolveAngularSpeed(0f, 0.0001f, float.Pi, float.Pi);
		Assert.Equal(ServoMath.MaxAngularSpeedRadPerSec, clamped, 4);
	}

	[Fact]
	public void ServoMath_DualServos_ConvergeToTargetAt120Hz()
	{
		const float dt = 1f / 120f;
		var targetDeg = 32f;
		var leftAngle = 0f;
		var rightAngle = 0f;
		var targetLeft = ServoMath.ComputeTargetAngle(-1, 1f, false, float.DegreesToRadians(targetDeg), float.DegreesToRadians(targetDeg));
		var targetRight = ServoMath.ComputeTargetAngle(-1, 1f, true, float.DegreesToRadians(targetDeg), float.DegreesToRadians(targetDeg));
		var maxSpeed = ServoMath.ResolveAngularSpeed(45f, 0.22f, float.DegreesToRadians(targetDeg), float.DegreesToRadians(targetDeg));

		for (var step = 0; step < 180; step++)
		{
			leftAngle += ServoMath.ComputeVelocityCommand(leftAngle, targetLeft, maxSpeed, 10f, 1f / 1024f) * dt;
			rightAngle += ServoMath.ComputeVelocityCommand(rightAngle, targetRight, maxSpeed, 10f, 1f / 1024f) * dt;
		}

		Assert.InRange(MathF.Abs(leftAngle - targetLeft), 0f, 0.01f);
		Assert.InRange(MathF.Abs(rightAngle - targetRight), 0f, 0.01f);
	}

	[Fact]
	public void ServoMath_ComputeJointLimits_RespectsFullCircleAndAsymmetry()
	{
		var full = ServoMath.ComputeJointLimits(float.Pi, float.Pi, 1f / 16f);
		Assert.False(full.UseLimit);

		var left = float.DegreesToRadians(40f);
		var right = float.DegreesToRadians(20f);
		var asym = ServoMath.ComputeJointLimits(left, right, 0.05f);
		Assert.True(asym.UseLimit);
		Assert.Equal(-right - 0.05f, asym.Lower, 4);
		Assert.Equal(left + 0.05f, asym.Upper, 4);
	}

	[Fact]
	public void Seat_DirectionToLocalVector_MapsAllFourCardinalDirections()
	{
		Assert.Equal(Vector3.Back, Seat.DirectionToLocalVector(0));
		Assert.Equal(Vector3.Right, Seat.DirectionToLocalVector(1));
		Assert.Equal(Vector3.Forward, Seat.DirectionToLocalVector(2));
		Assert.Equal(Vector3.Left, Seat.DirectionToLocalVector(3));
		Assert.Equal(Vector3.Back, Seat.DirectionToLocalVector(4));
	}

	[Fact]
	public void ServoMath_LegacyMaxAngle_IsNotOverriddenBySceneDefaults()
	{
		var (left, right) = ServoMath.ResolveAngleLimitsDeg(28f, useAsymmetricAngles: false, 45f, 45f);
		Assert.Equal(28f, left);
		Assert.Equal(28f, right);

		var (asymLeft, asymRight) = ServoMath.ResolveAngleLimitsDeg(28f, useAsymmetricAngles: true, 35f, 60f);
		Assert.Equal(35f, asymLeft);
		Assert.Equal(60f, asymRight);
	}

	[Fact]
	public void ServoMath_AutoAlign_FlipsUpsideDownBearingAndRespectsManualInvert()
	{
		Assert.False(ServoMath.ComputeAutoFlip(1f));
		Assert.True(ServoMath.ComputeAutoFlip(-1f));
		Assert.True(ServoMath.ResolveEffectiveInvert(autoAlignDirection: true, axisDotUp: -1f, manualInvert: false));
		Assert.False(ServoMath.ResolveEffectiveInvert(autoAlignDirection: true, axisDotUp: -1f, manualInvert: true));
		Assert.False(ServoMath.ResolveEffectiveInvert(autoAlignDirection: false, axisDotUp: -1f, manualInvert: false));
	}

	[Fact]
	public void ServoMath_EffectiveLimits_MatchInvertedAsymmetricAngles()
	{
		var (loNormal, hiNormal, useNormal) = ServoMath.ComputeEffectiveJointLimits(
			MathF.PI / 6f, MathF.PI / 3f, 0.05f, effectiveInvert: false);
		var (loInv, hiInv, useInv) = ServoMath.ComputeEffectiveJointLimits(
			MathF.PI / 6f, MathF.PI / 3f, 0.05f, effectiveInvert: true);

		Assert.True(useNormal && useInv);
		Assert.Equal(-hiNormal, loInv, 4);
		Assert.Equal(-loNormal, hiInv, 4);
	}

	[Fact]
	public void Motor_BrakeBeforeReverse_TriggersOnlyWhenOpposed()
	{
		Assert.True(Motor.ShouldBrakeBeforeReverse(5f, -10f, 0.75f));
		Assert.True(Motor.ShouldBrakeBeforeReverse(-5f, 10f, 0.75f));
		Assert.False(Motor.ShouldBrakeBeforeReverse(0.2f, -10f, 0.75f));
		Assert.False(Motor.ShouldBrakeBeforeReverse(5f, 10f, 0.75f));
		Assert.Equal(1500f, Motor.ComputeMotorTorque(1000f, 1.5f, isBraking: true, isIdleBrake: false, false, 5f, -10f));
		Assert.Equal(ServoMath.MaxTorqueNm, Motor.ComputeMotorTorque(15000f, 3f, isBraking: true, isIdleBrake: false, false, 5f, -10f));
	}

	[Fact]
	public void WheelCatalog_ArchetypeGripAndClamping_DifferAppropriately()
	{
		var kart = WheelCatalog.GetDefaultGrip(WheelArchetype.Kart);
		var sport = WheelCatalog.GetDefaultGrip(WheelArchetype.SportCar);
		var standard = WheelCatalog.GetDefaultGrip(WheelArchetype.StandardCar);
		var offRoad = WheelCatalog.GetDefaultGrip(WheelArchetype.OffRoad);
		var tractor = WheelCatalog.GetDefaultGrip(WheelArchetype.Tractor);

		Assert.True(kart > sport && sport > standard);
		Assert.True(tractor > offRoad && offRoad >= standard);
		Assert.Equal(WheelCatalog.MinGrip, WheelCatalog.GetFrictionForAsset(WheelCatalog.Tire2x1Id, 0.01f));
		Assert.Equal(WheelCatalog.MaxGrip, WheelCatalog.GetFrictionForAsset(WheelCatalog.TireSportId, 5f));
	}

	[Fact]
	public void InventoryCatalog_ClassifiesYellowLiftIntoJoints()
	{
		Assert.Equal(InventoryCategories.Joints,
			InventoryCatalog.Classify(130, "Vehicle Lift", "Mechanics"));
	}

	[Fact]
	public void TractionControl_ComputesTangentialSpeedAndSlipRatios()
	{
		// v = omega * r = 10 rad/s * 0.5 m = 5.0 m/s
		Assert.Equal(5.0f, TractionControl.ComputeTangentialSpeed(10f, 0.5f), 4);
		// Pure rolling: wheel speed == ground speed -> 0 slip
		Assert.Equal(0f, TractionControl.ComputeLongitudinalSlip(5.0f, 5.0f), 4);
		// Severe wheelspin: wheel 10 m/s, ground 2 m/s -> +0.8 slip
		Assert.Equal(0.8f, TractionControl.ComputeLongitudinalSlip(10f, 2f), 4);
		// Lockup under braking: wheel 0 m/s, ground 6 m/s -> -1.0 slip
		Assert.Equal(-1f, TractionControl.ComputeLongitudinalSlip(0f, 6f), 4);
		// Lateral slip ratio for drifting
		Assert.Equal(0.5f, TractionControl.ComputeLateralSlip(3f, 6f), 4);
	}

	[Fact]
	public void TractionControl_ModulatesTorqueProgressivelyWhileAllowingControlledSlip()
	{
		// Within normal slip threshold -> full torque (allows brisk launch & controlled slip)
		Assert.Equal(1f, TractionControl.ComputeTcsTorqueFactor(0.10f, 0.05f, 0.16f, 0.60f));
		// Moderate wheelspin -> partial reduction
		var mid = TractionControl.ComputeTcsTorqueFactor(0.35f, 0.0f, 0.16f, 0.60f);
		Assert.True(mid > TractionControl.MinTorqueFloor && mid < 1f);
		// Extreme wheelspin -> clamped to floor (never snaps to zero)
		Assert.Equal(TractionControl.MinTorqueFloor, TractionControl.ComputeTcsTorqueFactor(0.85f, 0.0f, 0.16f, 0.60f), 4);
	}
}
