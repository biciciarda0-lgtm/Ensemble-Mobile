namespace EnsembleRoot.Ui.Mobile;

/// <summary>Descriptor for a real numeric property key bound to mechanical/building parts.</summary>
public sealed record PartPropertyDescriptor(
	string Key,
	string LabelTr,
	string LabelEn,
	string Unit,
	double Min,
	double Max,
	double Step);

/// <summary>
///     Single source of truth for real supported property bounds, units, and compatibility groups
///     shared between the Garage settings UI and unit tests.
///     Never lists unmeasured or unimplemented properties.
/// </summary>
public static class PartSettingsRegistry
{
	public static readonly PartPropertyDescriptor[] AllNumeric =
	[
		// Gearbox / Differential / Reducer / Clutch / DiscBrake (IDs 200-206)
		new("capacityNm", "Tork sınırı", "Torque limit", "Nm", 0, 20000, 10),
		new("ratio", "Dişli oranı", "Gear ratio", ":1", 0.1, 20.0, 0.1),
		new("gear", "Vites (−1 geri, 0 boş)", "Gear (−1 rev, 0 neutral)", "", -1, 4, 1),
		new("lockFactor", "Diferansiyel kilidi", "Diff lock factor", "0-1", 0, 1, 0.05),
		new("efficiency", "Verim", "Efficiency", "0-1", 0.1, 1.0, 0.01),
		new("engagement", "Kavrama / el freni", "Clutch / park brake", "0-1", 0, 1, 0.05),

		// Motor / Servo
		new("speed", "Dönüş hızı", "Speed", "RPM", -1000, 1000, 1),
		new("torque", "Maks. tork", "Max torque", "Nm", 0, 20000, 50),
		new("brakeMultiplier", "Fren gücü çarpanı", "Brake multiplier", "x", 0.5, 3.0, 0.1),
		new("tcsSlipLimit", "İzin verilen kayma (TCS)", "Allowed slip (TCS)", "0-1", 0.08, 0.80, 0.02),
		new("maxAngle", "Maks. açı", "Max angle", "deg", 0, 180, 1),
		new("leftAngle", "Sol açı", "Left angle", "deg", 0, 180, 1),
		new("rightAngle", "Sağ açı", "Right angle", "deg", 0, 180, 1),
		new("fullTurnTime", "Tam dönüş süresi", "Full turn time", "s", 0.1, 10, 0.05),
		new("centerFactor", "Merkez hız çarpanı", "Center speed", "x", 0.1, 3.0, 0.1),
		new("speedFade", "Hız duyarlılığı", "Speed sensitivity", "0-1", 0, 1, 0.05),
		new("wheelBaseM", "Dingil arası", "Wheelbase", "m", 0.25, 20.0, 0.05),
		new("trackM", "İz genişliği", "Track width", "m", 0.1, 10.0, 0.05),
		new("steerSide", "Ackermann tarafı (−1/0/1)", "Ackermann side (−1/0/1)", "", -1, 1, 1),

		// Piston / Steering Rack / Linear Slide (IDs 20, 209, 210)
		new("stopMin", "Alt sınır", "Min travel", "blok", 0, 8, 0.05),
		new("maxLength", "Üst sınır", "Max travel", "blok", 0, 8, 0.05),
		new("pullSpeed", "Kısalma hızı (−1 eşit)", "Retract speed (−1 same)", "blok/s", -1, 32, 0.1),
		new("force", "İtme kuvveti", "Push force", "N", 0, 20000, 50),
		new("pullForce", "Çekme kuvveti (−1 eşit)", "Pull force (−1 same)", "N", -1, 20000, 1),
		new("idleTarget", "Boşta hedef (−1 oto)", "Idle target (−1 auto)", "blok", -1, 8, 0.05),

		// Suspension (ID 12)
		new("stiffness", "Yay sertliği", "Stiffness", "N/m", 0, 100000, 50),
		new("damping", "Sönümleme", "Damping", "Ns/m", 0, 10000, 10),
		new("minLength", "En kısa boy", "Min length", "m", 0.30, 1.0, 0.01),
		new("targetLength", "Serbest boy", "Rest length", "m", 0.30, 4.0, 0.01)
	];

	private static readonly Dictionary<string, PartPropertyDescriptor> ByKey =
		AllNumeric.ToDictionary(static d => d.Key, StringComparer.Ordinal);

	public static PartPropertyDescriptor? Get(string key) => ByKey.GetValueOrDefault(key);

	public static string FormatRange(string key, bool turkish)
	{
		if (!ByKey.TryGetValue(key, out var d))
			return string.Empty;
		var label = turkish ? d.LabelTr : d.LabelEn;
		var unit = d.Unit.Length > 0 ? $" {d.Unit}" : "";
		return $"{label} [{d.Min:0.##}..{d.Max:0.##}{unit}]";
	}

	public static double Clamp(string key, double value)
	{
		if (!ByKey.TryGetValue(key, out var d))
			return value;
		if (!double.IsFinite(value))
			return d.Min;
		return Math.Clamp(value, d.Min, d.Max);
	}

	public static string GetCompatibilityKind(IReadOnlyCollection<string> propertyKeys, int assetId, string assetName)
	{
		if (assetId is 13 or (>= 220 and <= 225) or (>= 230 and <= 235))
			return "motor";
		if (assetId is 200 or 201 or 202 or 203 or 204 or 205 or 206 or 207)
			return $"drivetrain_{assetId}";
		if (propertyKeys.Contains("maxAngle"))
			return "servo";
		if (propertyKeys.Contains("torque"))
			return "motor";
		if (propertyKeys.Contains("stiffness"))
			return "suspension";
		if (propertyKeys.Contains("stopMin"))
			return assetId == 210 ? "steering_rack" : "piston";
		if (propertyKeys.Contains("hasControls"))
			return "seat";
		return assetName;
	}

	public static bool AreCompatible(string sourceKind, string targetKind) =>
		string.Equals(sourceKind, targetKind, StringComparison.OrdinalIgnoreCase);

	/// <summary>Complete list of real property keys included in copy/paste snapshots.</summary>
	public static readonly string[] CopyableKeys =
	[
		"speed", "torque", "maxAngle", "leftAngle", "rightAngle", "useAsymmetricAngles",
		"fullTurnTime", "autoAlignDirection", "invertDirection", "returnsToCenter",
		"brakesWhenIdle", "brakeBeforeReverse", "brakeMultiplier", "tractionControl",
		"tcsSlipLimit", "toggles", "stiffness", "damping", "minLength", "maxLength",
		"centerFactor", "speedFade", "wheelBaseM", "trackM", "steerSide", "targetLength",
		"capacityNm", "efficiency", "ratio", "gear", "lockFactor", "engagement",
		"stopMin", "pullForce", "force", "pullSpeed", "idleTarget", "floatIdle",
		"autoRetract", "forwardDirection", "_colorHex"
	];
}
