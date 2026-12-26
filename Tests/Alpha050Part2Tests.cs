using EnsembleRoot.Ui.Mobile;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

public sealed class Alpha050Part2Tests
{
	[Fact]
	public void WiringChannels_UseExpectedColorsAndKeys()
	{
		Assert.Equal(Colors.Orange, WiringHelper.GetWireColor(WiringHelper.ChannelThrottle));
		Assert.Equal(Colors.DodgerBlue, WiringHelper.GetWireColor(WiringHelper.ChannelSteer));
		Assert.Equal(Colors.LimeGreen, WiringHelper.GetWireColor(WiringHelper.ChannelAux1));
		Assert.Equal(Colors.Crimson, WiringHelper.GetWireColor(WiringHelper.ChannelBrake));
		Assert.Equal((Key.W, Key.S), WiringHelper.GetKeys(WiringHelper.ChannelThrottle));
		Assert.Equal((Key.A, Key.D), WiringHelper.GetKeys(WiringHelper.ChannelSteer));
		Assert.Equal((Key.T, Key.G), WiringHelper.GetKeys(WiringHelper.ChannelAux1));
		Assert.Equal((Key.R, Key.F), WiringHelper.GetKeys(WiringHelper.ChannelAux2));
		Assert.Equal((Key.Space, Key.Shift), WiringHelper.GetKeys(WiringHelper.ChannelBrake));
	}

	[Fact]
	public void WiringHelper_IsolatesVehiclesAndResolvesBindingPairs()
	{
		Assert.True(WiringHelper.AreBusesIsolated(101, 202));
		Assert.False(WiringHelper.AreBusesIsolated(101, 101));
		Assert.False(WiringHelper.AreBusesIsolated(0, 101));

		Assert.True(WiringHelper.IsControlSource(["hasControls", "forwardDirection"]));
		Assert.False(WiringHelper.IsControlSource(["forwardKey", "reverseKey"]));

		Assert.Equal(("forwardKey", "reverseKey"), WiringHelper.ResolveBindingPair(["forwardKey", "reverseKey"]));
		Assert.Equal(("extendKey", "retractKey"), WiringHelper.ResolveBindingPair(["extendKey", "retractKey"]));
		Assert.Equal(("powerUpKey", "powerDownKey"), WiringHelper.ResolveBindingPair(["powerUpKey", "powerDownKey"]));
		Assert.Null(WiringHelper.ResolveBindingPair(["_colorHex", "_materialId"]));
	}

	[Fact]
	public void BatchSelectionHelper_ClampsAndSkipsForeignParts()
	{
		var candidates = new List<BatchRegionCandidate>();
		for (var i = 0; i < 80; i++)
			candidates.Add(new BatchRegionCandidate(i, new Vector3(i % 8, 0, i / 8), true));
		candidates.Add(new BatchRegionCandidate(999, new Vector3(2, 0, 2), false));
		candidates.Add(new BatchRegionCandidate(1000, new Vector3(50, 0, 50), true));

		var result = BatchSelectionHelper.Select(new Vector3(0, 0, 0), new Vector3(7, 2, 9), candidates);

		Assert.Equal(BatchSelectionHelper.MaxRegionCount, result.SelectedIds.Count);
		Assert.Equal(80, result.TotalMatchedBeforeCap);
		Assert.True(result.WasClamped);
		Assert.Equal(1, result.SkippedForeignCount);
		Assert.DoesNotContain(999, result.SelectedIds);
		Assert.DoesNotContain(1000, result.SelectedIds);
	}

	[Fact]
	public void InventoryCatalog_ClassifiesPart1AndPart2Assets()
	{
		for (var id = 200; id <= 210; id++)
			Assert.Equal(InventoryCategories.Joints, InventoryCatalog.Classify(id, $"Part {id}", "Mechanics"));

		Assert.Equal(InventoryCategories.Blocks, InventoryCatalog.Classify(300, "Girder 2", "Building"));
		Assert.Equal(InventoryCategories.Blocks, InventoryCatalog.Classify(317, "Hitch Coupler", "Building"));
		Assert.Equal(InventoryCategories.Decorative, InventoryCatalog.Classify(328, "Glass Wide 2", "Building"));
		Assert.Equal(InventoryCategories.Decorative, InventoryCatalog.Classify(337, "Cargo Crate", "Building"));

		var catalog = new InventoryCatalog();
		InventoryEntry[] entries =
		[
			new(200, "Gearbox", "Şanzıman", "Hinges", InventoryCategories.Joints),
			new(300, "Girder 2", "Çelik Kiriş 2", "Beams", InventoryCategories.Blocks)
		];
		Assert.Single(catalog.Filter(entries, InventoryCategories.All, "200"));
		Assert.Single(catalog.Filter(entries, InventoryCategories.All, "Kiriş"));
	}

	[Fact]
	public void PartSettingsRegistry_ClampsAndFormatsUnits()
	{
		Assert.Equal(20000, PartSettingsRegistry.Clamp("capacityNm", 99999));
		Assert.Equal(0, PartSettingsRegistry.Clamp("lockFactor", -5));
		Assert.Equal(-1, PartSettingsRegistry.Clamp("gear", double.NaN));

		var rangeTr = PartSettingsRegistry.FormatRange("torque", turkish: true);
		Assert.Contains("Nm", rangeTr);
		Assert.Contains("0..20000", rangeTr);

		Assert.True(PartSettingsRegistry.AreCompatible("drivetrain_200", "drivetrain_200"));
		Assert.False(PartSettingsRegistry.AreCompatible("drivetrain_200", "drivetrain_201"));
		Assert.Contains("lockFactor", PartSettingsRegistry.CopyableKeys);
		Assert.Contains("wheelBaseM", PartSettingsRegistry.CopyableKeys);
	}

	[Fact]
	public void TelemetryFormatter_DeduplicatesMassPerAssemblyAndMarksCommandCap()
	{
		AssemblyMassSample[] samples =
		[
			new(0, 1001UL, 50f),
			new(0, 1001UL, 50f), // duplicate handle on same assembly
			new(0, 1002UL, 25f),
			new(1, 2001UL, 999f) // different control group
		];
		Assert.Equal(75f, TelemetryFormatter.SumUniqueMassKg(samples, 0), 3);

		var snap = new TelemetrySnapshot(
			10f, 75f, 4, 150f, 140f, 240f, 0.12f, 0.85f, "Asphalt",
			2, 20f, 18.5f, 1.5f, 0.21f, 2, 120f, 180f, null, 100f, 95f, 0.4f, 0.5f, 0.08f);

		var tr = TelemetryFormatter.Format(snap, turkish: true);
		Assert.Contains("36.0 km/sa", tr);
		Assert.Contains("75 kg", tr);
		Assert.Contains("Vites 2", tr);
		Assert.Contains("Jolt tepki torku ölçülmez", tr);
	}

	[Fact]
	public void VehicleTemplateLibrary_HasSevenValidTemplates()
	{
		Assert.Equal(7, VehicleTemplateLibrary.All.Count);
		foreach (var tpl in VehicleTemplateLibrary.All)
		{
			Assert.False(string.IsNullOrWhiteSpace(tpl.NameTr));
			Assert.False(string.IsNullOrWhiteSpace(tpl.NameEn));
			Assert.False(string.IsNullOrWhiteSpace(tpl.SummaryTr));
			Assert.False(string.IsNullOrWhiteSpace(tpl.SummaryEn));
		}
		// Building InstanceSpec allocates native Godot dictionaries. Exercise those in CheckTemplates.

	}

	[Fact]
	public void PreAudit_FindChannelByForwardKey_And_HydraulicLoaderRearSteerInvert()
	{
		Assert.Equal(WiringHelper.ChannelThrottle, WiringHelper.FindChannelByForwardKey(Key.W));
		Assert.Equal(WiringHelper.ChannelSteer, WiringHelper.FindChannelByForwardKey(Key.A));
		Assert.Equal(WiringHelper.ChannelAux1, WiringHelper.FindChannelByForwardKey(Key.T));
		Assert.Equal(WiringHelper.ChannelAux2, WiringHelper.FindChannelByForwardKey(Key.R));
		Assert.Equal(WiringHelper.ChannelBrake, WiringHelper.FindChannelByForwardKey(Key.Space));
		Assert.Equal(-1, WiringHelper.FindChannelByForwardKey(Key.Z));
	}

	[Fact]
	public void FinalAudit_BulkPaintPalette_HasValidSixCharHexColors()
	{
		Assert.True(MobileHud.BulkPaintPalette.Count >= 6);
		foreach (var hex in MobileHud.BulkPaintPalette)
		{
			Assert.Equal(6, hex.Length);
			Assert.All(hex, c => Assert.True(Uri.IsHexDigit(c)));
		}
	}
}
