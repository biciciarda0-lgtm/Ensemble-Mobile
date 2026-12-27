using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Ui.Mobile;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev2GeminiTests
{
	[Fact]
	public void MotorProfiles_PreservesAllAssetIdsAndTorqueRpm()
	{
		Assert.Equal(13, MotorProfiles.LegacyMotorId);
		Assert.Equal(6, MotorProfiles.All.Count);

		var expected = new (int Id, double Rpm, double TorqueNm)[]
		{
			(MotorProfiles.MiniMotorId, 350.0, 300.0),
			(MotorProfiles.StandardMotorId, 200.0, 1000.0),
			(MotorProfiles.SportMotorId, 650.0, 1500.0),
			(MotorProfiles.OffroadMotorId, 220.0, 3200.0),
			(MotorProfiles.HeavyDieselMotorId, 145.0, 6000.0),
			(MotorProfiles.IndustrialMotorId, 75.0, 10000.0)
		};

		foreach (var (id, rpm, torque) in expected)
		{
			Assert.True(MotorProfiles.IsMotorAsset(id));
			Assert.True(MotorProfiles.IsVariantMotorAsset(id));
			var info = MotorProfiles.Get(id);
			Assert.NotNull(info);
			Assert.Equal(rpm, info!.DefaultRpm, 3);
			Assert.Equal(torque, info.DefaultTorqueNm, 3);
		}

		Assert.True(MotorProfiles.IsMotorAsset(MotorProfiles.LegacyMotorId));
		Assert.False(MotorProfiles.IsVariantMotorAsset(MotorProfiles.LegacyMotorId));
	}

	[Fact]
	public void MotorProfiles_ExistingPhysicalGeometryAndMassArePreserved()
	{
		var ordered = MotorProfiles.All;
		for (var i = 1; i < ordered.Count; i++)
		{
			var prev = ordered[i - 1];
			var curr = ordered[i];
			Assert.True(curr.BaseWidthM > prev.BaseWidthM, $"{curr.Key} width must exceed {prev.Key}");
			Assert.True(curr.BaseHeightM > prev.BaseHeightM, $"{curr.Key} base height must exceed {prev.Key}");
			Assert.True(curr.HeadRadiusM > prev.HeadRadiusM, $"{curr.Key} head radius must exceed {prev.Key}");
			Assert.True(curr.PhysicalVolumeM3 > prev.PhysicalVolumeM3, $"{curr.Key} volume must exceed {prev.Key}");
			Assert.True(curr.EstimatedMassKg > prev.EstimatedMassKg, $"{curr.Key} mass must exceed {prev.Key}");
		}

		foreach (var motor in ordered)
		{
			Assert.Equal(0.50f, motor.PortSpanM, 4);
			Assert.True(motor.EstimatedMassKg > 0f);
		}

		var mini = MotorProfiles.Get(MotorProfiles.MiniMotorId)!;
		var industrial = MotorProfiles.Get(MotorProfiles.IndustrialMotorId)!;
		Assert.Equal(0.340f, mini.BaseWidthM, 4);
		Assert.Equal(0.500f, industrial.BaseWidthM, 4);
		Assert.Equal(47.57f, industrial.EstimatedMassKg, 1);
	}

	[Fact]
	public void MotorAudioSpin_UsesRelativeShaftRotationOnly()
	{
		Assert.Equal(0f, MobileHud.MotorAudioSpin(new Vector3(2, 3, 4), new Vector3(2, 3, 4), Vector3.Up));
		Assert.Equal(0f, MobileHud.MotorAudioSpin(Vector3.Right * 10f, Vector3.Zero, Vector3.Up));
		Assert.Equal(10f, MobileHud.MotorAudioSpin(new Vector3(2, -7, 4), new Vector3(2, 3, 4), Vector3.Up));
		Assert.Equal(10f, MobileHud.MotorAudioSpin(new Vector3(2, 13, 4), new Vector3(2, 3, 4), Vector3.Up * 2f));
		Assert.Equal(0f, MobileHud.MotorAudioSpin(new Vector3(float.NaN, 0, 0), Vector3.Zero, Vector3.Up));
	}

	[Fact]
	public void DynamicDrivingCapabilities_DetectsAllMotorVariants()
	{
		for (var id = MotorProfiles.MiniMotorId; id <= MotorProfiles.IndustrialMotorId; id++)
		{
			var caps = DynamicDrivingCapabilities.DetectFromAssetIds([id]);
			Assert.True(caps.HasThrottle);
		}
		var legacy = DynamicDrivingCapabilities.DetectFromAssetIds([MotorProfiles.LegacyMotorId]);
		Assert.True(legacy.HasThrottle);
		Assert.Equal("R", DynamicDrivingCapabilities.FormatGearIndicator(-1, true));
		Assert.Equal("N", DynamicDrivingCapabilities.FormatGearIndicator(0, false));
		Assert.Equal("3", DynamicDrivingCapabilities.FormatGearIndicator(3, true));
	}
}
