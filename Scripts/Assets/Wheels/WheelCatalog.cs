namespace EnsembleRoot.Scripts.Assets.Wheels;

/// <summary>Distinct 3D wheel geometry archetypes.</summary>
public enum WheelArchetype : byte
{
	StandardCar = 0,
	SportCar = 1,
	OffRoad = 2,
	Tractor = 3,
	MonsterTruck = 4,
	DualTire = 5,
	Kart = 6
}

/// <summary>Tread pattern profile generated in 3D on the tire outer carcass.</summary>
public enum WheelTreadStyle : byte
{
	StandardRibs = 0,
	SportDirectional = 1,
	OffRoadKnobs = 2,
	TractorChevron = 3,
	MonsterPaddle = 4,
	DualHighway = 5,
	KartSemiSlick = 6
}

/// <summary>Rim/spoke layout generated in 3D inside the wheel opening.</summary>
public enum WheelRimStyle : byte
{
	FiveSpokeAlloy = 0,
	TwinFiveSport = 1,
	SixSpokeBeadlock = 2,
	HeavyTractorSteel = 3,
	DeepMonsterBeadlock = 4,
	DualTruckSteel = 5,
	FourSpokeKart = 6
}

/// <summary>
///     Geometric and physical specification for a wheel archetype.
///     All wheels rotate around their local Y axis to stay compatible with
///     ConstructTool auto-centering and motor/servo/free-hinge shaft attachment.
/// </summary>
public sealed record WheelSpec(
	int AssetId,
	string AssetName,
	string TurkishName,
	WheelArchetype Archetype,
	WheelTreadStyle TreadStyle,
	WheelRimStyle RimStyle,
	float Radius,
	float Width,
	float RimRadiusRatio,
	float SidewallBulge,
	int RadialSegments,
	int SpokeCount,
	int LugCount,
	float LugHeight,
	float LugWidthRatio,
	float HubRadiusRatio,
	int HubBoltCount,
	float DualGapRatio,
	float Density,
	bool HasBeadlockRing,
	bool HasBrakeDisc);

/// <summary>
///     Pure C# registry of all wheel specifications. Shared by procedural mesh generation,
///     ConstructTool wheel-to-shaft auto-centering, inventory classification, and unit tests.
/// </summary>
public static class WheelCatalog
{
	public const int Tire2x1Id = 120;
	public const int Tire3x2Id = 121;
	public const int Tire4x1Id = 122;
	public const int Tire5x2Id = 123;
	public const int TireSportId = 124;
	public const int TireDualId = 125;
	public const int TireKartId = 126;

	// Legacy cylindrical shapes that also snap onto shafts in ConstructTool
	private static readonly HashSet<int> LegacySnapShapeIds = [4, 6, 19, 24];

	public static readonly WheelSpec[] All =
	[
		// 1. Standard Car Tire (preserves Tire 2x1 AssetId 120 & exact collision bounds)
		new(
			Tire2x1Id, "Tire 2x1", "Standart Lastik 2x1",
			WheelArchetype.StandardCar, WheelTreadStyle.StandardRibs, WheelRimStyle.FiveSpokeAlloy,
			Radius: 0.50f, Width: 0.50f, RimRadiusRatio: 0.56f, SidewallBulge: 0.03f,
			RadialSegments: 20, SpokeCount: 5, LugCount: 16, LugHeight: 0.022f, LugWidthRatio: 0.42f,
			HubRadiusRatio: 0.20f, HubBoltCount: 5, DualGapRatio: 0f, Density: 46.875f,
			HasBeadlockRing: false, HasBrakeDisc: false),

		// 2. Off-Road Tire (preserves Tire 3x2 AssetId 121 & exact collision bounds)
		new(
			Tire3x2Id, "Tire 3x2", "Arazi Lastiği 3x2",
			WheelArchetype.OffRoad, WheelTreadStyle.OffRoadKnobs, WheelRimStyle.SixSpokeBeadlock,
			Radius: 0.75f, Width: 1.00f, RimRadiusRatio: 0.50f, SidewallBulge: 0.07f,
			RadialSegments: 20, SpokeCount: 6, LugCount: 14, LugHeight: 0.055f, LugWidthRatio: 0.44f,
			HubRadiusRatio: 0.22f, HubBoltCount: 6, DualGapRatio: 0f, Density: 46.875f,
			HasBeadlockRing: true, HasBrakeDisc: false),

		// 3. Tractor Tire (preserves Tire 4x1 AssetId 122 & exact collision bounds)
		new(
			Tire4x1Id, "Tire 4x1", "Traktör Lastiği 4x1",
			WheelArchetype.Tractor, WheelTreadStyle.TractorChevron, WheelRimStyle.HeavyTractorSteel,
			Radius: 1.00f, Width: 0.50f, RimRadiusRatio: 0.52f, SidewallBulge: 0.045f,
			RadialSegments: 24, SpokeCount: 4, LugCount: 16, LugHeight: 0.068f, LugWidthRatio: 0.36f,
			HubRadiusRatio: 0.24f, HubBoltCount: 8, DualGapRatio: 0f, Density: 52.0f,
			HasBeadlockRing: false, HasBrakeDisc: false),

		// 4. Monster Truck Tire (preserves Tire 5x2 AssetId 123 & exact collision bounds)
		new(
			Tire5x2Id, "Tire 5x2", "Monster Truck Lastiği 5x2",
			WheelArchetype.MonsterTruck, WheelTreadStyle.MonsterPaddle, WheelRimStyle.DeepMonsterBeadlock,
			Radius: 1.25f, Width: 1.00f, RimRadiusRatio: 0.42f, SidewallBulge: 0.12f,
			RadialSegments: 24, SpokeCount: 6, LugCount: 14, LugHeight: 0.095f, LugWidthRatio: 0.48f,
			HubRadiusRatio: 0.21f, HubBoltCount: 8, DualGapRatio: 0f, Density: 46.875f,
			HasBeadlockRing: true, HasBrakeDisc: false),

		// 5. Sport Car Tire (low-profile, wide, twin-5-spoke + brake disc)
		new(
			TireSportId, "Tire Sport", "Spor Lastik",
			WheelArchetype.SportCar, WheelTreadStyle.SportDirectional, WheelRimStyle.TwinFiveSport,
			Radius: 0.50f, Width: 0.625f, RimRadiusRatio: 0.68f, SidewallBulge: 0.015f,
			RadialSegments: 24, SpokeCount: 5, LugCount: 20, LugHeight: 0.014f, LugWidthRatio: 0.55f,
			HubRadiusRatio: 0.18f, HubBoltCount: 5, DualGapRatio: 0f, Density: 44.0f,
			HasBeadlockRing: false, HasBrakeDisc: true),

		// 6. Dual Tire (two paired heavy truck tires separated by a visible spacer gap)
		new(
			TireDualId, "Tire Dual", "Çift Tekerlek",
			WheelArchetype.DualTire, WheelTreadStyle.DualHighway, WheelRimStyle.DualTruckSteel,
			Radius: 0.75f, Width: 1.25f, RimRadiusRatio: 0.54f, SidewallBulge: 0.035f,
			RadialSegments: 20, SpokeCount: 6, LugCount: 16, LugHeight: 0.032f, LugWidthRatio: 0.40f,
			HubRadiusRatio: 0.24f, HubBoltCount: 8, DualGapRatio: 0.16f, Density: 56.0f,
			HasBeadlockRing: false, HasBrakeDisc: false),

		// 7. Small Kart Tire (compact wide semi-slick racing wheel)
		new(
			TireKartId, "Tire Kart", "Karting Lastiği",
			WheelArchetype.Kart, WheelTreadStyle.KartSemiSlick, WheelRimStyle.FourSpokeKart,
			Radius: 0.3125f, Width: 0.375f, RimRadiusRatio: 0.58f, SidewallBulge: 0.038f,
			RadialSegments: 16, SpokeCount: 4, LugCount: 12, LugHeight: 0.009f, LugWidthRatio: 0.50f,
			HubRadiusRatio: 0.26f, HubBoltCount: 4, DualGapRatio: 0f, Density: 40.0f,
			HasBeadlockRing: false, HasBrakeDisc: false)
	];

	private static readonly Dictionary<int, WheelSpec> ById = All.ToDictionary(static s => s.AssetId);

	private static readonly Dictionary<WheelArchetype, WheelSpec> ByArchetype =
		All.ToDictionary(static s => s.Archetype);

	public static WheelSpec? GetByAssetId(int assetId) => ById.GetValueOrDefault(assetId);

	public static WheelSpec GetByArchetype(WheelArchetype archetype) => ByArchetype[archetype];

	/// <summary>Returns true for all dedicated wheel assets and legacy cylinder wheel shapes.</summary>
	public static bool IsWheelAsset(int assetId) => ById.ContainsKey(assetId) || LegacySnapShapeIds.Contains(assetId);

	/// <summary>Returns true only for dedicated tire assets with procedural 3D geometry.</summary>
	public static bool IsTireAsset(int assetId) => ById.ContainsKey(assetId);

	public const float MinGrip = 0.2f;
	public const float MaxGrip = 2.0f;

	/// <summary>
	///     Returns the Jolt-safe baseline friction coefficient for a wheel archetype so sport,
	///     off-road, tractor, dual, and kart tires behave distinctly on concrete, grass, and dirt.
	/// </summary>
	public static float GetDefaultGrip(WheelArchetype archetype) => archetype switch
	{
		WheelArchetype.Kart => 1.45f,
		WheelArchetype.SportCar => 1.35f,
		WheelArchetype.Tractor => 1.20f,
		WheelArchetype.DualTire => 1.15f,
		WheelArchetype.MonsterTruck => 1.10f,
		WheelArchetype.OffRoad => 1.05f,
		_ => 1.00f
	};

	/// <summary>
	///     Resolves effective friction for a wheel asset with an optional user grip multiplier.
	/// </summary>
	public static float GetFrictionForAsset(int assetId, float gripMultiplier = 1f)
	{
		var baseGrip = ById.TryGetValue(assetId, out var spec) ? GetDefaultGrip(spec.Archetype) : 1.0f;
		var safeMult = float.IsFinite(gripMultiplier) ? Math.Clamp(gripMultiplier, MinGrip, MaxGrip) : 1.0f;
		return Math.Clamp(baseGrip * safeMult, MinGrip, MaxGrip);
	}
}
