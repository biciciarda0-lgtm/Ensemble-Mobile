using System.Globalization;
using System.Text;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Pure C# assembly mass sample used to avoid double-counting shared assemblies.</summary>
public sealed record AssemblyMassSample(int ControlGroup, ulong AssemblyInstanceId, float MassKg);

/// <summary>Compact telemetry snapshot sampled strictly from real live Part 1 handle properties.</summary>
public sealed record TelemetrySnapshot(
	float SpeedMps,
	float TotalMassKg,
	int MotorCount,
	float AvgMotorTargetRpm,
	float AvgMotorMeasuredRpm,
	float MaxMotorTorqueLimitNm,
	float MaxLongitudinalSlip,
	float MinTcsFactor,
	string? ContactSurfaceName,
	int ServoCount,
	float ServoTargetDeg,
	float ServoMeasuredDeg,
	float ServoErrorDeg,
	float? ServoArrivalSeconds,
	int? GearboxGear,
	float? TransInputRpm,
	float? TransOutputRpm,
	float? TransSecondRpm,
	float? TransInputTorqueNm,
	float? TransOutputTorqueNm,
	float? PistonExtensionM,
	float? PistonTargetM,
	float? SuspensionCompressionM);

/// <summary>
///     Formats live Part 1 telemetry at ~7 Hz without inventing unmeasured physics values
///     (such as Jolt reaction torque).
/// </summary>
public static class TelemetryFormatter
{
	public const double SampleIntervalSeconds = 0.14;

	/// <summary>Sums each unique live Assembly.Mass exactly once per ControlGroup.</summary>
	public static float SumUniqueMassKg(IEnumerable<AssemblyMassSample> samples, int controlGroup)
	{
		var seen = new HashSet<ulong>();
		var total = 0f;
		foreach (var s in samples)
		{
			if (s.ControlGroup != controlGroup || !float.IsFinite(s.MassKg) || s.MassKg <= 0f)
				continue;
			if (seen.Add(s.AssemblyInstanceId))
				total += s.MassKg;
		}
		return total;
	}

	public static string Format(TelemetrySnapshot snap, bool turkish)
	{
		var sb = new StringBuilder(256);
		var kmh = snap.SpeedMps * 3.6f;
		sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
			turkish
				? $"Hız: {kmh:F1} km/sa ({snap.SpeedMps:F1} m/s)"
				: $"Speed: {kmh:F1} km/h ({snap.SpeedMps:F1} m/s)"));
		sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
			turkish
				? $"Kütle: {snap.TotalMassKg:F0} kg"
				: $"Mass: {snap.TotalMassKg:F0} kg"));

		if (snap.MotorCount > 0)
		{
			var surface = snap.ContactSurfaceName ?? (turkish ? "Havada" : "Air");
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Motor ({snap.MotorCount}): {snap.AvgMotorMeasuredRpm:F0}/{snap.AvgMotorTargetRpm:F0} RPM"
					: $"Motor ({snap.MotorCount}): {snap.AvgMotorMeasuredRpm:F0}/{snap.AvgMotorTargetRpm:F0} RPM"));
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Tork sınırı*: {snap.MaxMotorTorqueLimitNm:F0} Nm | TCS: {snap.MinTcsFactor * 100:F0}%"
					: $"Torque cap*: {snap.MaxMotorTorqueLimitNm:F0} Nm | TCS: {snap.MinTcsFactor * 100:F0}%"));
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Kayma: {snap.MaxLongitudinalSlip:F2} | Zemin: {surface}"
					: $"Slip: {snap.MaxLongitudinalSlip:F2} | Surface: {surface}"));
		}

		if (snap.ServoCount > 0)
		{
			var arr = snap.ServoArrivalSeconds.HasValue
				? string.Create(CultureInfo.InvariantCulture, $"{snap.ServoArrivalSeconds.Value:F2}s")
				: "-";
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Servo ({snap.ServoCount}): {snap.ServoMeasuredDeg:F1}°/{snap.ServoTargetDeg:F1}° (Δ{snap.ServoErrorDeg:F1}°, t:{arr})"
					: $"Servo ({snap.ServoCount}): {snap.ServoMeasuredDeg:F1}°/{snap.ServoTargetDeg:F1}° (Δ{snap.ServoErrorDeg:F1}°, t:{arr})"));
		}

		if (snap.GearboxGear.HasValue)
		{
			var gearLabel = snap.GearboxGear.Value switch
			{
				-1 => "R",
				0 => "N",
				var g => g.ToString(CultureInfo.InvariantCulture)
			};
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Şanzıman: Vites {gearLabel}"
					: $"Gearbox: Gear {gearLabel}"));
		}

		if (snap.TransInputRpm.HasValue && snap.TransOutputRpm.HasValue)
		{
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Aktarma RPM: G:{snap.TransInputRpm.Value:F0} Ç:{snap.TransOutputRpm.Value:F0}" +
					  (snap.TransSecondRpm.HasValue ? $" / {snap.TransSecondRpm.Value:F0}" : "")
					: $"Driveline RPM: In:{snap.TransInputRpm.Value:F0} Out:{snap.TransOutputRpm.Value:F0}" +
					  (snap.TransSecondRpm.HasValue ? $" / {snap.TransSecondRpm.Value:F0}" : "")));
		}

		if (snap.PistonExtensionM.HasValue && snap.PistonTargetM.HasValue)
		{
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Piston: {snap.PistonExtensionM.Value:F2} / {snap.PistonTargetM.Value:F2} m"
					: $"Piston: {snap.PistonExtensionM.Value:F2} / {snap.PistonTargetM.Value:F2} m"));
		}

		if (snap.SuspensionCompressionM.HasValue)
		{
			sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
				turkish
					? $"Süspansiyon sıkışma: {snap.SuspensionCompressionM.Value:F2} m"
					: $"Suspension comp: {snap.SuspensionCompressionM.Value:F2} m"));
		}

		sb.Append(turkish ? "*Komut sınırı (Jolt tepki torku ölçülmez)" : "*Commanded cap (Jolt reaction unmeasured)");
		return sb.ToString();
	}
}
