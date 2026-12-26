using EnsembleRoot.Scripts.Assets;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Severity for mechanical build diagnostics.</summary>
public enum DiagnosticSeverity
{
	Suggestion,
	Warning,
	Error
}

/// <summary>A single localized diagnostic finding on a player-built vehicle.</summary>
public sealed record MechanicalDiagnosticItem(
	string Code,
	DiagnosticSeverity Severity,
	int AssetId,
	string MessageTr,
	string MessageEn);

/// <summary>Lightweight summary of a part used by <see cref="MechanicalDiagnostics" />.</summary>
public sealed record DiagnosticPartSnapshot(
	int InstanceId,
	int AssetId,
	bool HousingMountedToFrame,
	bool HasRotatingOutputConnected,
	bool FixedShortedToRotating,
	bool ShaftMisaligned,
	bool IsWiredToControlSource,
	double? PeakTorqueNm,
	float EstimatedMassKg);

/// <summary>
///     Non-blocking mechanical diagnostics for Alpha 0.5.2 Part 2.
///     Reports errors only for definite structural faults and uses suggestions for uncertain cases
///     so unusual valid designs are never blocked.
/// </summary>
public static class MechanicalDiagnostics
{
	public static List<MechanicalDiagnosticItem> Analyze(
		IReadOnlyList<DiagnosticPartSnapshot> parts,
		float totalVehicleMassKg)
	{
		var items = new List<MechanicalDiagnosticItem>();
		double totalMotorTorque = 0;
		var motorCount = 0;

		foreach (var part in parts)
		{
			var isMotor = MotorProfiles.IsMotorAsset(part.AssetId);
			var isGearbox = part.AssetId == 200;
			var isShaft = part.AssetId is 203 or 207;
			var isDrivetrain = part.AssetId is 200 or 201 or 202 or 203 or 204 or 205 or 206 or 207;

			if (part.FixedShortedToRotating)
			{
				items.Add(new MechanicalDiagnosticItem(
					"FIXED_ROTATING_SHORT",
					DiagnosticSeverity.Error,
					part.AssetId,
					$"Sabit gövde ve dönen mil birbirine kaynaklanmış (#{part.AssetId}).",
					$"Fixed housing and rotating shaft are welded together (#{part.AssetId})."));
			}

			if (isMotor)
			{
				motorCount++;
				totalMotorTorque += Math.Max(0, part.PeakTorqueNm ?? 0);

				if (!part.HousingMountedToFrame)
				{
					items.Add(new MechanicalDiagnosticItem(
						"UNMOUNTED_MOTOR",
						DiagnosticSeverity.Warning,
						part.AssetId,
						"Motor gövdesi şasiye sabitlenmemiş görünüyor.",
						"Motor housing does not appear mounted to the frame."));
				}
				if (!part.HasRotatingOutputConnected)
				{
					items.Add(new MechanicalDiagnosticItem(
						"DISCONNECTED_MOTOR_OUTPUT",
						DiagnosticSeverity.Suggestion,
						part.AssetId,
						"Motor çıkış mili hiçbir parçaya bağlı değil.",
						"Motor output shaft is not connected to any part."));
				}
				if (!part.IsWiredToControlSource)
				{
					items.Add(new MechanicalDiagnosticItem(
						"UNWIRED_MOTOR",
						DiagnosticSeverity.Suggestion,
						part.AssetId,
						"Motor bir koltuğa veya kumanda kaynağına bağlı değil.",
						"Motor is not wired to a seat or control source."));
				}
			}

			if (isGearbox && !part.HousingMountedToFrame)
			{
				items.Add(new MechanicalDiagnosticItem(
					"UNMOUNTED_GEARBOX",
					DiagnosticSeverity.Warning,
					part.AssetId,
					"Şanzıman gövdesi şasiye sabitlenmemiş görünüyor.",
					"Gearbox housing does not appear mounted to the frame."));
			}

			if (isDrivetrain && !isShaft && !part.HasRotatingOutputConnected)
			{
				items.Add(new MechanicalDiagnosticItem(
					"DISCONNECTED_DRIVETRAIN",
					DiagnosticSeverity.Suggestion,
					part.AssetId,
					$"Güç aktarım çıkışı boşta (#{part.AssetId}).",
					$"Drivetrain output is unconnected (#{part.AssetId})."));
			}

			if (isShaft && part.ShaftMisaligned)
			{
				items.Add(new MechanicalDiagnosticItem(
					"MISALIGNED_SHAFT",
					DiagnosticSeverity.Warning,
					part.AssetId,
					"Şaft ekseni yanlış hizalanmış görünüyor.",
					"Shaft axis appears misaligned."));
			}

			if (part.AssetId is 15 or 20 or 200 or 205 or 206 or 210 && !part.IsWiredToControlSource)
			{
				items.Add(new MechanicalDiagnosticItem(
					"UNWIRED_CONTROL_PART",
					DiagnosticSeverity.Suggestion,
					part.AssetId,
					$"Mekanik parça kontrol kaynağına bağlı değil (#{part.AssetId}).",
					$"Mechanical part is not wired to a control source (#{part.AssetId})."));
			}
		}

		// Suggest stronger motor only when torque-to-mass ratio is clearly very low (never blocks).
		if (motorCount > 0 && totalVehicleMassKg > 150f && totalMotorTorque / totalVehicleMassKg < 0.8)
		{
			items.Add(new MechanicalDiagnosticItem(
				"LOW_MOTOR_POWER",
				DiagnosticSeverity.Suggestion,
				0,
				$"Araç kütlesine göre motor gücü düşük olabilir ({totalMotorTorque:F0} Nm / {totalVehicleMassKg:F0} kg).",
				$"Motor torque may be low for vehicle mass ({totalMotorTorque:F0} Nm / {totalVehicleMassKg:F0} kg)."));
		}

		return items;
	}
}
