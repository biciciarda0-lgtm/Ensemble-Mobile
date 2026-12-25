using EnsembleRoot.Scripts.Assets.Wheels;
using EnsembleRoot.Scripts.Cameras;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Tooling.Tools;
using EnsembleRoot.Ui.Mobile;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

public sealed class Alpha040GeminiTests
{
	[Fact]
	public void WheelCatalog_HasSevenDistinctArchetypesWithUniqueIds()
	{
		Assert.Equal(7, WheelCatalog.All.Length);
		Assert.Equal(7, WheelCatalog.All.Select(static w => w.AssetId).Distinct().Count());
		Assert.Equal(7, WheelCatalog.All.Select(static w => w.Archetype).Distinct().Count());
		Assert.Equal(7, WheelCatalog.All.Select(static w => w.TreadStyle).Distinct().Count());
		Assert.Equal(7, WheelCatalog.All.Select(static w => w.RimStyle).Distinct().Count());

		foreach (var spec in WheelCatalog.All)
		{
			Assert.True(spec.Radius > 0.2f);
			Assert.True(spec.Width > 0.2f);
			Assert.InRange(spec.RimRadiusRatio, 0.35f, 0.80f);
			Assert.True(spec.LugHeight > 0f);
			Assert.True(spec.RadialSegments >= 16);
			Assert.True(WheelCatalog.IsWheelAsset(spec.AssetId));
			Assert.True(WheelCatalog.IsTireAsset(spec.AssetId));
		}

		var dual = WheelCatalog.GetByArchetype(WheelArchetype.DualTire);
		Assert.True(dual.DualGapRatio > 0.1f);

		var tractor = WheelCatalog.GetByArchetype(WheelArchetype.Tractor);
		Assert.Equal(WheelTreadStyle.TractorChevron, tractor.TreadStyle);

		var kart = WheelCatalog.GetByArchetype(WheelArchetype.Kart);
		var monster = WheelCatalog.GetByArchetype(WheelArchetype.MonsterTruck);
		Assert.True(kart.Radius < monster.Radius * 0.4f);

		// Legacy snap shapes remain supported
		Assert.True(WheelCatalog.IsWheelAsset(19));
		Assert.False(WheelCatalog.IsTireAsset(19));
	}

	[Fact]
	public void InventoryCatalog_ClassifiesKnownAndFutureAssets()
	{
		Assert.Equal(InventoryCategories.Wheels, InventoryCatalog.Classify(WheelCatalog.TireSportId, "Tire Sport", "Mechanics/Garage"));
		Assert.Equal(InventoryCategories.Motors, InventoryCatalog.Classify(13, "Motor", "Mechanics/Hinges"));
		Assert.Equal(InventoryCategories.Servos, InventoryCatalog.Classify(15, "Servo (Motor2)", "Mechanics/Hinges"));
		Assert.Equal(InventoryCategories.Suspensions, InventoryCatalog.Classify(12, "Suspension", "Mechanics/PrismaticJoints"));
		Assert.Equal(InventoryCategories.Pistons, InventoryCatalog.Classify(20, "Piston", "Mechanics/PrismaticJoints"));
		Assert.Equal(InventoryCategories.Seats, InventoryCatalog.Classify(14, "Seat", "Mechanics"));
		Assert.Equal(InventoryCategories.Joints, InventoryCatalog.Classify(16, "Free Hinge", "Mechanics/Hinges"));
		Assert.Equal(InventoryCategories.Decorative, InventoryCatalog.Classify(114, "Glass", "Mechanics/Garage"));
		Assert.Equal(InventoryCategories.Blocks, InventoryCatalog.Classify(100, "Beam 2", "Mechanics/Garage"));

		// Auto-discovery for future unseen part names
		Assert.Equal(InventoryCategories.Wheels, InventoryCatalog.Classify(999, "Future Mega Wheel", "Mods"));
		Assert.Equal(InventoryCategories.Pistons, InventoryCatalog.Classify(998, "Hydraulic Piston Mk2", "Mods"));
	}

	[Fact]
	public void InventoryCatalog_SupportsSearchFavoritesAndLruRecent()
	{
		var catalog = new InventoryCatalog();
		InventoryEntry[] entries =
		[
			new(120, "Tire 2x1", "Standart Lastik 2x1", "Mechanics/Garage", InventoryCategories.Wheels),
			new(124, "Tire Sport", "Spor Lastik", "Mechanics/Garage", InventoryCategories.Wheels),
			new(13, "Motor", "Motor", "Mechanics/Hinges", InventoryCategories.Motors)
		];

		Assert.True(catalog.ToggleFavorite(124));
		Assert.Single(catalog.Filter(entries, InventoryCategories.Favorites, ""));
		Assert.False(catalog.ToggleFavorite(124));
		Assert.Empty(catalog.Filter(entries, InventoryCategories.Favorites, ""));

		catalog.RecordUsed(13);
		catalog.RecordUsed(124);
		catalog.RecordUsed(13);
		Assert.Equal([13, 124], catalog.Recent);
		Assert.Equal(13, catalog.Filter(entries, InventoryCategories.Recent, "")[0].AssetId);

		// Bilingual search
		Assert.Single(catalog.Filter(entries, InventoryCategories.All, "spor"));
		Assert.Single(catalog.Filter(entries, InventoryCategories.All, "sport"));

		// LRU max cap
		for (var i = 0; i < InventoryCatalog.MaxRecentCount + 10; i++)
			catalog.RecordUsed(1000 + i);
		Assert.Equal(InventoryCatalog.MaxRecentCount, catalog.Recent.Count);
	}

	[Fact]
	public void CrouchMath_KeepsFeetAnchoredAcrossBlend()
	{
		var standingBottom = CrouchMath.GetColliderCenterY(0f) - CrouchMath.GetCapsuleHeight(0f) * 0.5f;
		var halfBottom = CrouchMath.GetColliderCenterY(0.5f) - CrouchMath.GetCapsuleHeight(0.5f) * 0.5f;
		var crouchedBottom = CrouchMath.GetColliderCenterY(1f) - CrouchMath.GetCapsuleHeight(1f) * 0.5f;

		Assert.Equal(CrouchMath.FootBottomY, standingBottom, 4);
		Assert.Equal(CrouchMath.FootBottomY, halfBottom, 4);
		Assert.Equal(CrouchMath.FootBottomY, crouchedBottom, 4);
		Assert.True(CrouchMath.GetEyeOffsetY(1f) < CrouchMath.GetEyeOffsetY(0f));
		Assert.True(CrouchMath.GetCapsuleHeight(1f) < CrouchMath.GetCapsuleHeight(0f));
	}

	[Fact]
	public void CameraModeHelper_CyclesProperlyAndClampsFreeCam()
	{
		Assert.Equal(CameraMode.ThirdPerson, CameraModeHelper.NextMode(CameraMode.FirstPerson, false, true));
		Assert.Equal(CameraMode.FreeBuild, CameraModeHelper.NextMode(CameraMode.ThirdPerson, false, true));
		Assert.Equal(CameraMode.FirstPerson, CameraModeHelper.NextMode(CameraMode.FreeBuild, false, true));

		// Without free cam permission, FreeBuild is skipped
		Assert.Equal(CameraMode.FirstPerson, CameraModeHelper.NextMode(CameraMode.ThirdPerson, false, false));

		// Seated uses VehicleChase
		Assert.Equal(CameraMode.VehicleChase, CameraModeHelper.NextMode(CameraMode.FirstPerson, true, true));

		var clamped = CameraModeHelper.ClampToBounds(new Vector3(500, -100, 999), new Vector3(40, 20, 40));
		Assert.Equal(19.5f, clamped.X, 3);
		Assert.Equal(-9.5f, clamped.Y, 3);
		Assert.Equal(19.5f, clamped.Z, 3);
	}

	[Fact]
	public void SymmetryHelper_MirrorsAcrossAxesAndProtectsMotorPolarity()
	{
		var single = SymmetryHelper.ComputePlacements(100, new Vector3(3, 1, 2), Quaternion.Identity, SymmetryAxes.None, Vector3.Zero);
		Assert.Single(single);

		var pairX = SymmetryHelper.ComputePlacements(100, new Vector3(3, 1, 2), Quaternion.Identity, SymmetryAxes.X, Vector3.Zero);
		Assert.Equal(2, pairX.Count);
		Assert.Contains(pairX, static p => p.Position.IsEqualApprox(new Vector3(-3, 1, 2)));

		// On the mirror plane itself, no duplicate is emitted
		var onPlane = SymmetryHelper.ComputePlacements(100, new Vector3(0, 1, 2), Quaternion.Identity, SymmetryAxes.X, Vector3.Zero);
		Assert.Single(onPlane);

		// Multi-axis XZ gives 4 unique placements
		var quad = SymmetryHelper.ComputePlacements(100, new Vector3(2, 1, 4), Quaternion.Identity, SymmetryAxes.X | SymmetryAxes.Z, Vector3.Zero);
		Assert.Equal(4, quad.Count);

		// Vertical-shaft motor stays unflipped when mirrored laterally across X
		var motorPair = SymmetryHelper.ComputePlacements(13, new Vector3(2, 1, 0), Quaternion.Identity, SymmetryAxes.X, Vector3.Zero);
		Assert.Equal(2, motorPair.Count);
		Assert.True(motorPair[0].Rotation.IsEqualApprox(motorPair[1].Rotation));
	}

	[Fact]
	public void BatchPlacementHelper_ComputesLineRectangleAndClamps()
	{
		var line = BatchPlacementHelper.ComputeLine(Vector3.Zero, new Vector3(4, 0, 0));
		Assert.Equal(5, line.Cells.Count);
		Assert.False(line.WasClamped);

		var rect = BatchPlacementHelper.ComputeRectangle(Vector3.Zero, new Vector3(2, 0, 3), Vector3.Up);
		Assert.Equal(12, rect.Cells.Count);
		Assert.False(rect.WasClamped);

		var huge = BatchPlacementHelper.ComputeRectangle(Vector3.Zero, new Vector3(20, 0, 20), Vector3.Up);
		Assert.Equal(BatchPlacementHelper.MaxBatchCount, huge.Cells.Count);
		Assert.True(huge.WasClamped);
	}

	[Fact]
	public void WorldMenuHooks_Round2HooksDefaultUnbound()
	{
		Assert.False(WorldMenuHooks.CanSpawnTestVehicle);
		Assert.False(WorldMenuHooks.CanResetTestVehicle);
	}
}
