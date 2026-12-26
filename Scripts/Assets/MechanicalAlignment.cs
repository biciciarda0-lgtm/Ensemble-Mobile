using Godot;

namespace EnsembleRoot.Scripts.Assets;

/// <summary>Type of mechanical connection port derived directly from authored .tscn node geometry.</summary>
public enum MechanicalPortKind
{
	FixedMount,
	RotatingInput,
	RotatingOutput
}

/// <summary>Exact local-space port coordinate and outward normal on a mechanical asset.</summary>
public sealed record MechanicalPort(
	string Name,
	MechanicalPortKind Kind,
	Vector3 LocalPosition,
	Vector3 LocalNormal);

/// <summary>Result of evaluating a proposed mechanical alignment between two ports.</summary>
public sealed record AlignmentCheckResult(
	bool IsValid,
	float AxisDot,
	float DistanceMeters,
	Color IndicatorColor,
	string ReasonTr,
	string ReasonEn);

/// <summary>
///     Exact mechanical port catalog derived from build_assets/Mechanics/Hinges/*.tscn.
///     Lives in EnsembleRoot.Scripts.Assets so both Tooling (ConstructTool) and Ui can use it
///     without violating NsDepCop rules.
/// </summary>
public static class MechanicalAlignment
{
	public static readonly Color RotatingColor = new(0.18f, 0.88f, 0.42f, 0.92f);
	public static readonly Color FixedMountColor = new(0.24f, 0.56f, 0.96f, 0.92f);
	public static readonly Color InvalidColor = new(0.94f, 0.24f, 0.24f, 0.92f);

	private static readonly MechanicalPort[] MotorPorts =
	[
		new("Base", MechanicalPortKind.FixedMount, new Vector3(0, -0.25f, 0), Vector3.Down),
		new("Head", MechanicalPortKind.RotatingOutput, new Vector3(0, 0.25f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] InlineTransmissionPorts =
	[
		new("CaseFront", MechanicalPortKind.FixedMount, new Vector3(0, 0, -0.25f), Vector3.Forward),
		new("CaseRear", MechanicalPortKind.FixedMount, new Vector3(0, 0, 0.25f), Vector3.Back),
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.20f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0, 0.20f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] DifferentialPorts =
	[
		new("CaseFront", MechanicalPortKind.FixedMount, new Vector3(0, 0, -0.25f), Vector3.Forward),
		new("CaseRear", MechanicalPortKind.FixedMount, new Vector3(0, 0, 0.25f), Vector3.Back),
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.20f, 0), Vector3.Down),
		new("Right", MechanicalPortKind.RotatingOutput, new Vector3(0.20f, 0, 0), Vector3.Right),
		new("Left", MechanicalPortKind.RotatingOutput, new Vector3(-0.20f, 0, 0), Vector3.Left)
	];

	private static readonly MechanicalPort[] DiscBrakePorts =
	[
		new("CaseFront", MechanicalPortKind.FixedMount, new Vector3(0, 0, -0.25f), Vector3.Forward),
		new("CaseRear", MechanicalPortKind.FixedMount, new Vector3(0, 0, 0.25f), Vector3.Back),
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.20f, 0), Vector3.Down)
	];

	private static readonly MechanicalPort[] DriveshaftPorts =
	[
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.45f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0, 0.45f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] LongshaftPorts =
	[
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.95f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0, 0.95f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] AngleDrivePorts =
	[
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.20f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0.20f, 0.20f, 0), new Vector3(1, 1, 0).Normalized())
	];

	private static readonly MechanicalPort[] TirePorts =
	[
		new("HubInner", MechanicalPortKind.RotatingInput, new Vector3(0, -0.25f, 0), Vector3.Down)
	];

	public static IReadOnlyList<MechanicalPort> GetPorts(int assetId)
	{
		if (MotorProfiles.IsMotorAsset(assetId)) return MotorPorts;
		return assetId switch
		{
			200 or 202 or 205 => InlineTransmissionPorts,
			201 => DifferentialPorts,
			206 => DiscBrakePorts,
			203 => DriveshaftPorts,
			207 => LongshaftPorts,
			204 => AngleDrivePorts,
			>= 120 and <= 126 => TirePorts,
			_ => []
		};
	}

	public static Color GetPortColor(MechanicalPortKind kind) => kind switch
	{
		MechanicalPortKind.FixedMount => FixedMountColor,
		MechanicalPortKind.RotatingInput or MechanicalPortKind.RotatingOutput => RotatingColor,
		_ => InvalidColor
	};

	/// <summary>Validates pairing two world-space ports, preventing wheels from attaching to fixed housings.</summary>
	public static AlignmentCheckResult EvaluatePairing(
		int targetAssetId,
		MechanicalPort sourcePort,
		Vector3 sourceWorldPos,
		Vector3 sourceWorldNormal,
		MechanicalPort targetPort,
		Vector3 targetWorldPos,
		Vector3 targetWorldNormal,
		float minAxisOpposition = 0.85f)
	{
		var dist = sourceWorldPos.DistanceTo(targetWorldPos);
		var dot = sourceWorldNormal.Normalized().Dot(targetWorldNormal.Normalized());
		var isWheel = targetAssetId is >= 120 and <= 126;

		if (isWheel && sourcePort.Kind == MechanicalPortKind.FixedMount)
		{
			return new AlignmentCheckResult(
				false, dot, dist, InvalidColor,
				"Tekerlek sabit gövdeye bağlanamaz; dönen çıkış milini kullan.",
				"Wheel cannot attach to a fixed housing; use the rotating output shaft.");
		}

		var sourceRotating = sourcePort.Kind is MechanicalPortKind.RotatingInput or MechanicalPortKind.RotatingOutput;
		var targetRotating = targetPort.Kind is MechanicalPortKind.RotatingInput or MechanicalPortKind.RotatingOutput;
		if (sourceRotating != targetRotating)
		{
			return new AlignmentCheckResult(
				false, dot, dist, InvalidColor,
				"Sabit gövde ile dönen mil birbirine bağlanmamalı.",
				"Fixed housing must not be paired directly with a rotating shaft.");
		}

		if (dot > -minAxisOpposition)
		{
			return new AlignmentCheckResult(
				false, dot, dist, InvalidColor,
				"Eksen hizalaması hatalı; parçayı doğru yöne döndür.",
				"Axis misaligned; rotate the part so ports face each other.");
		}

		return new AlignmentCheckResult(
			true, dot, dist, GetPortColor(sourcePort.Kind),
			"Uygun mekanik bağlantı.",
			"Valid mechanical alignment.");
	}

	/// <summary>Finds the nearest port on an asset to a world-space hit point.</summary>
	public static MechanicalPort? FindNearestPort(int assetId, Transform3D assetGlobalTransform, Vector3 worldPoint)
	{
		var ports = GetPorts(assetId);
		MechanicalPort? best = null;
		var bestDistSq = float.MaxValue;
		for (var i = 0; i < ports.Count; i++)
		{
			var worldPos = assetGlobalTransform * ports[i].LocalPosition;
			var dSq = worldPos.DistanceSquaredTo(worldPoint);
			if (dSq < bestDistSq)
			{
				bestDistSq = dSq;
				best = ports[i];
			}
		}
		return best;
	}
}
