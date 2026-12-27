using EnsembleRoot.Scripts.Assets;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev4GeminiTests
{
	[Fact]
	public void MotorProfiles_SizedMotorIdsAreDistinctAndPreserveLegacyIds()
	{
		Assert.Equal(13, MotorProfiles.LegacyMotorId);
		Assert.Equal(6, MotorProfiles.All.Count);
		Assert.Equal(6, MotorProfiles.SizedAll.Count);

		var expected = new (int SizedId, int LegacyId, int W, int H, int D, bool EvenXZ)[]
		{
			(MotorProfiles.MiniSizedMotorId, MotorProfiles.MiniMotorId, 1, 1, 1, false),
			(MotorProfiles.StandardSizedMotorId, MotorProfiles.StandardMotorId, 2, 1, 2, true),
			(MotorProfiles.SportSizedMotorId, MotorProfiles.SportMotorId, 2, 2, 2, true),
			(MotorProfiles.OffroadSizedMotorId, MotorProfiles.OffroadMotorId, 3, 2, 3, false),
			(MotorProfiles.HeavyDieselSizedMotorId, MotorProfiles.HeavyDieselMotorId, 3, 3, 3, false),
			(MotorProfiles.IndustrialSizedMotorId, MotorProfiles.IndustrialMotorId, 4, 3, 4, true)
		};

		var prevMass = 0f;
		var prevIx = 0f;
		foreach (var (sizedId, legacyId, w, h, d, evenXZ) in expected)
		{
			Assert.True(MotorProfiles.IsMotorAsset(sizedId));
			Assert.True(MotorProfiles.IsVariantMotorAsset(sizedId));
			Assert.True(MotorProfiles.IsSizedMotorAsset(sizedId));
			Assert.False(MotorProfiles.IsSizedMotorAsset(legacyId));
			Assert.Equal(legacyId, MotorProfiles.GetLegacyIdForSized(sizedId));

			var spec = MotorProfiles.GetSized(sizedId);
			Assert.NotNull(spec);
			Assert.Equal((w, h, d), MotorProfiles.GetGridDimensions(sizedId));
			Assert.Equal(evenXZ, spec!.IsEvenFootprintXZ);
			Assert.Equal(w * 0.50f, spec.WorldWidthM, 4);
			Assert.Equal(h * 0.50f, spec.WorldHeightM, 4);
			Assert.Equal(d * 0.50f, spec.WorldDepthM, 4);
			Assert.Equal(-0.5f * spec.WorldHeightM, spec.BasePortY, 4);
			Assert.Equal(0.5f * spec.WorldHeightM, spec.HeadPortY, 4);

			Assert.True(spec.EstimatedMassKg > prevMass);
			var (ix, iy, iz) = spec.InertiaEstimateKgM2;
			Assert.True(ix > prevIx && iy > 0f && iz > 0f);
			prevMass = spec.EstimatedMassKg;
			prevIx = ix;

			// Base profile resolves seamlessly from sized IDs for audio and specs.
			Assert.Equal(MotorProfiles.Get(legacyId)!.DefaultRpm, MotorProfiles.Get(sizedId)!.DefaultRpm, 3);
			Assert.Equal(MotorProfiles.Get(legacyId)!.DefaultTorqueNm, MotorProfiles.Get(sizedId)!.DefaultTorqueNm, 3);
		}
	}

	[Theory]
	[InlineData(MotorProfiles.MiniSizedMotorId, 3.785417f)]
	[InlineData(MotorProfiles.StandardSizedMotorId, 14.420638f)]
	[InlineData(MotorProfiles.SportSizedMotorId, 25.957148f)]
	[InlineData(MotorProfiles.OffroadSizedMotorId, 51.914297f)]
	[InlineData(MotorProfiles.HeavyDieselSizedMotorId, 73.004479f)]
	[InlineData(MotorProfiles.IndustrialSizedMotorId, 121.133359f)]
	public void MotorProfiles_SizedMotorNominalMassMatchesSceneColliders(int assetId, float expectedKg)
	{
		var spec = MotorProfiles.GetSized(assetId);
		Assert.NotNull(spec);
		Assert.Equal(expectedKg, spec!.EstimatedMassKg, 3);
		Assert.InRange(spec.FillFactor, 0f, 1f);
	}

	[Fact]
	public void MechanicalAlignment_SizedMotorPortsMatchSpecHeights()
	{
		foreach (var spec in MotorProfiles.SizedAll)
		{
			var ports = MechanicalAlignment.GetPorts(spec.AssetId);
			Assert.Equal(2, ports.Count);
			Assert.Equal(MechanicalPortKind.FixedMount, ports[0].Kind);
			Assert.Equal(spec.BasePortY, ports[0].LocalPosition.Y, 4);
			Assert.Equal(MechanicalPortKind.RotatingOutput, ports[1].Kind);
			Assert.Equal(spec.HeadPortY, ports[1].LocalPosition.Y, 4);
		}

		// Legacy motor port height remains ±0.25 m untouched.
		var legacyPorts = MechanicalAlignment.GetPorts(MotorProfiles.StandardMotorId);
		Assert.Equal(-0.25f, legacyPorts[0].LocalPosition.Y, 4);
		Assert.Equal(0.25f, legacyPorts[1].LocalPosition.Y, 4);
	}

	[Theory]
	[InlineData(1f, 0f)]
	[InlineData(2f, 0.5f)]
	[InlineData(3f, 0f)]
	[InlineData(4f, 0.5f)]
	[InlineData(0f, 0f)]
	[InlineData(-2f, 0f)]
	public void MechanicalAlignment_HalfCellOffsetMatchesParity(float widthCells, float expectedOffset)
	{
		Assert.Equal(expectedOffset, MechanicalAlignment.ComputeHalfCellOffset(widthCells), 4);
	}

	[Theory]
	[InlineData(0f)]
	[InlineData(30f)]
	[InlineData(40f)]
	[InlineData(90f)]
	public void MechanicalAlignment_ShaftCenteredOriginPreservesAlignmentAcrossRotations(float yawDeg)
	{
		var rot = new Quaternion(Vector3.Up, Mathf.DegToRad(yawDeg));
		var hubLocal = new Transform3D(new Basis(rot), new Vector3(1.5f, 0.5f, -2.0f));
		var hubFace = new Vector3(0f, 0.25f, 0f);
		var inputOffset = new Vector3(0f, -0.50f, 0f);

		var gridPos = MechanicalAlignment.ComputeShaftCenteredOrigin(
			hubLocal, hubFace, Vector3.Up, rot, inputOffset, 0.50f);

		var placedInputWorld = (gridPos * 0.50f) + (new Basis(rot) * inputOffset);
		var expectedPortWorld = hubLocal.Origin + (new Basis(rot) * hubFace);
		Assert.True(placedInputWorld.DistanceTo(expectedPortWorld) < 1e-4f);
	}

	[Fact]
	public void MotorProfiles_GainDbScalesWithRpmAndLoadAndStaysBounded()
	{
		var muted = MotorProfiles.GetMotorGainDb(MotorProfiles.StandardMotorId, 0.8f, 0.8f, 0f);
		Assert.Equal(-80f, muted, 3);

		var idle = MotorProfiles.GetMotorGainDb(MotorProfiles.StandardMotorId, 0.1f, 0.0f, 0.38f);
		var loaded = MotorProfiles.GetMotorGainDb(MotorProfiles.StandardMotorId, 0.9f, 0.9f, 0.38f);
		Assert.True(loaded > idle);
		Assert.InRange(idle, -38f, -1f);
		Assert.InRange(loaded, -38f, -1f);
	}
}
