namespace EnsembleRoot.Scripts.Assets;

/// <summary>
///     Shared catalog of the six physical motor variants introduced in Alpha 0.5.2 Part 2
///     with geometry metadata matching the original saved asset definitions.
///     Preserves AssetIds 13 and 220–225 physical definitions for save and network compatibility.
///     Dev4 adds non-conflicting multi-cell sized motor metadata on AssetIds 230–235.
/// </summary>
public sealed record MotorProfileInfo(
	int AssetId,
	string Key,
	string NameTr,
	string NameEn,
	string DescriptionTr,
	string DescriptionEn,
	double DefaultRpm,
	double DefaultTorqueNm,
	float Density,
	float ScaleXZ,
	float ScaleY,
	float AudioBasePitch,
	float AudioGainDb,
	string AccentHex,
	float BaseWidthM = 0.50f,
	float BaseHeightM = 0.13f,
	float HeadRadiusM = 0.195f,
	float HeadHeightM = 0.35f,
	float PortSpanM = 0.50f)
{
	public float PhysicalVolumeM3 =>
		BaseWidthM * BaseWidthM * BaseHeightM + MathF.PI * HeadRadiusM * HeadRadiusM * HeadHeightM;

	public float EstimatedMassKg => PhysicalVolumeM3 * Density;
}

/// <summary>
///     Dev4 multi-cell physical motor dimensions (1 grid cell = 0.50 m).
///     Kept on dedicated AssetIds 230–235 so legacy saves using 13 and 220–225 remain untouched.
/// </summary>
public sealed record SizedMotorSpec(
	int AssetId,
	int LegacyAssetId,
	string Key,
	int GridWidthX,
	int GridHeightY,
	int GridDepthZ,
	float CellSizeM,
	float DensityKgPerM3,
	float BaseWidthM,
	float BaseHeightM,
	float HeadRadiusM,
	float HeadHeightM)
{
	public float WorldWidthM => GridWidthX * CellSizeM;
	public float WorldHeightM => GridHeightY * CellSizeM;
	public float WorldDepthM => GridDepthZ * CellSizeM;

	public float BasePortY => -0.5f * WorldHeightM;
	public float HeadPortY => 0.5f * WorldHeightM;

	public bool IsEvenFootprintXZ => (GridWidthX % 2 == 0) || (GridDepthZ % 2 == 0);

	// Same unscaled box + cylinder collider volumes as the Sized .tscn scenes
	// and AssetHandle.CalculateVolume. Density overrides still take precedence at runtime.
	public float EstimatedVolumeM3 =>
		BaseWidthM * BaseWidthM * BaseHeightM + MathF.PI * HeadRadiusM * HeadRadiusM * HeadHeightM;

	public float FillFactor => EstimatedVolumeM3 / (WorldWidthM * WorldHeightM * WorldDepthM);

	public float EstimatedMassKg => EstimatedVolumeM3 * DensityKgPerM3;

	/// <summary>Approximate envelope-box inertia (Ix, Iy, Iz) in kg·m², not Jolt per-body inertia.</summary>
	public (float Ix, float Iy, float Iz) InertiaEstimateKgM2
	{
		get
		{
			var m = EstimatedMassKg;
			var w = WorldWidthM;
			var h = WorldHeightM;
			var d = WorldDepthM;
			return (
				m * (h * h + d * d) / 12f,
				m * (w * w + d * d) / 12f,
				m * (w * w + h * h) / 12f);
		}
	}
}

public static class MotorProfiles
{
	public const float GridCellMeters = 0.50f;

	// Legacy motor AssetIds (preserved verbatim for save & multiplayer compatibility)
	public const int LegacyMotorId = 13;
	public const int MiniMotorId = 220;
	public const int StandardMotorId = 221;
	public const int SportMotorId = 222;
	public const int OffroadMotorId = 223;
	public const int HeavyDieselMotorId = 224;
	public const int IndustrialMotorId = 225;

	// Dev4 multi-cell sized motor AssetIds (new IDs, zero conflict with legacy saves)
	public const int MiniSizedMotorId = 230;
	public const int StandardSizedMotorId = 231;
	public const int SportSizedMotorId = 232;
	public const int OffroadSizedMotorId = 233;
	public const int HeavyDieselSizedMotorId = 234;
	public const int IndustrialSizedMotorId = 235;

	public static readonly IReadOnlyList<MotorProfileInfo> All =
	[
		new(
			MiniMotorId,
			"mini",
			"Mini Motor",
			"Mini Motor",
			"Hafif ve kompakt araçlar için yüksek devirli küçük motor.\n350 RPM • 300 Nm",
			"Compact high-rev motor for light frames and karts.\n350 RPM • 300 Nm",
			350.0,
			300.0,
			42.0f,
			0.78f,
			0.82f,
			1.55f,
			-14.0f,
			"#2DD4BF",
			BaseWidthM: 0.340f,
			BaseHeightM: 0.110f,
			HeadRadiusM: 0.145f,
			HeadHeightM: 0.370f,
			PortSpanM: 0.50f),
		new(
			StandardMotorId,
			"standard",
			"Standart Motor",
			"Standard Motor",
			"Dengeli güç ve ağırlığa sahip genel amaçlı motor.\n200 RPM • 1000 Nm",
			"Balanced general-purpose motor for everyday builds.\n200 RPM • 1000 Nm",
			200.0,
			1000.0,
			65.0f,
			1.00f,
			1.00f,
			1.05f,
			-12.0f,
			"#FF7014",
			BaseWidthM: 0.440f,
			BaseHeightM: 0.130f,
			HeadRadiusM: 0.195f,
			HeadHeightM: 0.350f,
			PortSpanM: 0.50f),
		new(
			SportMotorId,
			"sport",
			"Spor Motor",
			"Sport Motor",
			"Yüksek hız ve çevik tepki sunan performans motoru.\n650 RPM • 1500 Nm",
			"High-RPM performance motor built for speed.\n650 RPM • 1500 Nm",
			650.0,
			1500.0,
			90.0f,
			1.12f,
			0.94f,
			1.38f,
			-10.5f,
			"#EF4444",
			BaseWidthM: 0.460f,
			BaseHeightM: 0.140f,
			HeadRadiusM: 0.215f,
			HeadHeightM: 0.340f,
			PortSpanM: 0.50f),
		new(
			OffroadMotorId,
			"offroad",
			"Arazi Motoru",
			"Off-road Motor",
			"Dik eğimler ve zorlu arazi için yüksek torklu motor.\n220 RPM • 3200 Nm",
			"High-torque motor tuned for climbs and rough terrain.\n220 RPM • 3200 Nm",
			220.0,
			3200.0,
			165.0f,
			1.24f,
			1.14f,
			0.86f,
			-9.5f,
			"#F59E0B",
			BaseWidthM: 0.480f,
			BaseHeightM: 0.160f,
			HeadRadiusM: 0.225f,
			HeadHeightM: 0.320f,
			PortSpanM: 0.50f),
		new(
			HeavyDieselMotorId,
			"heavy_diesel",
			"Ağır Dizel Motor",
			"Heavy Diesel Motor",
			"Kamyon ve ağır makineler için güçlü, ağır dizel blok.\n145 RPM • 6000 Nm",
			"Heavy high-torque diesel unit for trucks and loaders.\n145 RPM • 6000 Nm",
			145.0,
			6000.0,
			290.0f,
			1.38f,
			1.32f,
			0.66f,
			-8.5f,
			"#EAB308",
			BaseWidthM: 0.490f,
			BaseHeightM: 0.190f,
			HeadRadiusM: 0.235f,
			HeadHeightM: 0.290f,
			PortSpanM: 0.50f),
		new(
			IndustrialMotorId,
			"industrial",
			"Sanayi Motoru",
			"Industrial Motor",
			"Ağır yük ve sabit düzenekler için dev torklu sanayi motoru.\n75 RPM • 10000 Nm",
			"Massive low-speed industrial stator for extreme loads.\n75 RPM • 10000 Nm",
			75.0,
			10000.0,
			460.0f,
			1.56f,
			1.48f,
			0.50f,
			-8.0f,
			"#38BDF8",
			BaseWidthM: 0.500f,
			BaseHeightM: 0.210f,
			HeadRadiusM: 0.245f,
			HeadHeightM: 0.270f,
			PortSpanM: 0.50f)
	];

	/// <summary>
	///     Target multi-cell motor specifications (W×D×H in grid cells):
	///     Mini 1×1×1, Standard 2×2×1, Sport 2×2×2, Off-road 3×3×2, Heavy Diesel 3×3×3, Industrial 4×4×3.
	/// </summary>
	public static readonly IReadOnlyList<SizedMotorSpec> SizedAll =
	[
		new(MiniSizedMotorId, MiniMotorId, "mini", 1, 1, 1, GridCellMeters, 42f, 0.48f, 0.18f, 0.22f, 0.32f),
		new(StandardSizedMotorId, StandardMotorId, "standard", 2, 1, 2, GridCellMeters, 40f, 0.96f, 0.18f, 0.44f, 0.32f),
		new(SportSizedMotorId, SportMotorId, "sport", 2, 2, 2, GridCellMeters, 36f, 0.96f, 0.36f, 0.44f, 0.64f),
		new(OffroadSizedMotorId, OffroadMotorId, "offroad", 3, 2, 3, GridCellMeters, 32f, 1.44f, 0.36f, 0.66f, 0.64f),
		new(HeavyDieselSizedMotorId, HeavyDieselMotorId, "heavy_diesel", 3, 3, 3, GridCellMeters, 30f, 1.44f, 0.54f, 0.66f, 0.96f),
		new(IndustrialSizedMotorId, IndustrialMotorId, "industrial", 4, 3, 4, GridCellMeters, 28f, 1.92f, 0.54f, 0.88f, 0.96f)
	];

	private static readonly Dictionary<int, MotorProfileInfo> ById =
		All.ToDictionary(static p => p.AssetId);

	private static readonly Dictionary<int, SizedMotorSpec> SizedById =
		SizedAll.ToDictionary(static p => p.AssetId);

	public static bool IsMotorAsset(int assetId) =>
		assetId == LegacyMotorId || ById.ContainsKey(assetId) || SizedById.ContainsKey(assetId);

	public static bool IsVariantMotorAsset(int assetId) =>
		ById.ContainsKey(assetId) || SizedById.ContainsKey(assetId);

	public static bool IsSizedMotorAsset(int assetId) =>
		SizedById.ContainsKey(assetId);

	public static SizedMotorSpec? GetSized(int assetId) =>
		SizedById.GetValueOrDefault(assetId);

	public static int GetLegacyIdForSized(int assetId) =>
		SizedById.TryGetValue(assetId, out var spec) ? spec.LegacyAssetId : assetId;

	public static (int WidthX, int HeightY, int DepthZ) GetGridDimensions(int assetId) =>
		SizedById.TryGetValue(assetId, out var spec)
			? (spec.GridWidthX, spec.GridHeightY, spec.GridDepthZ)
			: (1, 1, 1);

	public static MotorProfileInfo? Get(int assetId)
	{
		if (ById.TryGetValue(assetId, out var info))
			return info;
		if (SizedById.TryGetValue(assetId, out var spec))
			return ById.GetValueOrDefault(spec.LegacyAssetId);
		return null;
	}

	public static float GetPitchScale(int assetId, float rpmRatio)
	{
		var info = Get(assetId);
		var basePitch = info?.AudioBasePitch ?? 1.0f;
		var clamped = Math.Clamp(MathF.Abs(rpmRatio), 0f, 1.5f);
		return basePitch * (0.65f + clamped * 0.90f);
	}

	/// <summary>
	///     Computes mobile-audible motor gain in dB from real normalized RPM and load (0..1).
	///     Balances quiet idle hum with clear under-load drive response without clipping.
	/// </summary>
	public static float GetMotorGainDb(int assetId, float rpmRatio, float loadFactor, float masterVolume)
	{
		var clampedMaster = Math.Clamp(masterVolume, 0f, 1f);
		if (clampedMaster <= 0.001f)
			return -80f;

		var rpmNorm = Math.Clamp(MathF.Abs(rpmRatio), 0f, 1.5f);
		var loadNorm = Math.Clamp(loadFactor, 0f, 1f);
		var baseGainDb = Get(assetId)?.AudioGainDb ?? -12.0f;
		var activity = Math.Clamp(0.42f + 0.42f * Math.Min(rpmNorm, 1.2f) + 0.32f * loadNorm, 0.35f, 1.0f);
		var masterDb = 20f * MathF.Log10(clampedMaster);
		var activityDb = 20f * MathF.Log10(activity);
		// Compensate for phone-speaker roll-off and 3D distance attenuation while preventing clipping.
		return Math.Clamp(masterDb + baseGainDb + activityDb + 10.5f, -38f, -1f);
	}
}
