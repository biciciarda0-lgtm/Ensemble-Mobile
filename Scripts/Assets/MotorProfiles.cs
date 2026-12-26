namespace EnsembleRoot.Scripts.Assets;

/// <summary>
///     Shared catalog of the six physical motor variants introduced in Alpha 0.5.2 Part 2.
///     Preserves legacy AssetId 13 (Motor.tscn) untouched for old save compatibility.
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
	string AccentHex);

public static class MotorProfiles
{
	public const int LegacyMotorId = 13;
	public const int MiniMotorId = 220;
	public const int StandardMotorId = 221;
	public const int SportMotorId = 222;
	public const int OffroadMotorId = 223;
	public const int HeavyDieselMotorId = 224;
	public const int IndustrialMotorId = 225;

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
			"#2DD4BF"),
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
			"#FF7014"),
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
			"#EF4444"),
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
			"#F59E0B"),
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
			"#EAB308"),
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
			"#38BDF8")
	];

	private static readonly Dictionary<int, MotorProfileInfo> ById =
		All.ToDictionary(static p => p.AssetId);

	public static bool IsMotorAsset(int assetId) =>
		assetId == LegacyMotorId || ById.ContainsKey(assetId);

	public static bool IsVariantMotorAsset(int assetId) =>
		ById.ContainsKey(assetId);

	public static MotorProfileInfo? Get(int assetId) =>
		ById.GetValueOrDefault(assetId);

	public static float GetPitchScale(int assetId, float rpmRatio)
	{
		var info = Get(assetId);
		var basePitch = info?.AudioBasePitch ?? 1.0f;
		var clamped = Math.Clamp(MathF.Abs(rpmRatio), 0f, 1.5f);
		return basePitch * (0.65f + clamped * 0.90f);
	}
}
