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
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.25f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0, 0.25f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] DifferentialPorts =
	[
		new("CaseFront", MechanicalPortKind.FixedMount, new Vector3(0, 0, -0.25f), Vector3.Forward),
		new("CaseRear", MechanicalPortKind.FixedMount, new Vector3(0, 0, 0.25f), Vector3.Back),
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.25f, 0), Vector3.Down),
		new("Right", MechanicalPortKind.RotatingOutput, new Vector3(0.25f, 0, 0), Vector3.Right),
		new("Left", MechanicalPortKind.RotatingOutput, new Vector3(-0.25f, 0, 0), Vector3.Left)
	];

	private static readonly MechanicalPort[] DiscBrakePorts =
	[
		new("CaseFront", MechanicalPortKind.FixedMount, new Vector3(0, 0, -0.25f), Vector3.Forward),
		new("CaseRear", MechanicalPortKind.FixedMount, new Vector3(0, 0, 0.25f), Vector3.Back),
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.25f, 0), Vector3.Down)
	];

	private static readonly MechanicalPort[] DriveshaftPorts =
	[
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.50f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0, 0.50f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] LongshaftPorts =
	[
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -1.00f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0, 1.00f, 0), Vector3.Up)
	];

	private static readonly MechanicalPort[] AngleDrivePorts =
	[
		new("Input", MechanicalPortKind.RotatingInput, new Vector3(0, -0.25f, 0), Vector3.Down),
		new("Output", MechanicalPortKind.RotatingOutput, new Vector3(0.20f, 0.20f, 0) + new Vector3(1, 1, 0).Normalized() * .05f, new Vector3(1, 1, 0).Normalized())
	];

	private static readonly Dictionary<int, MechanicalPort[]> TirePorts =
		Wheels.WheelCatalog.All.ToDictionary(w => w.AssetId, w => new MechanicalPort[]
		{
			new("HubInner", MechanicalPortKind.RotatingInput, Vector3.Down * (.5f * w.Width), Vector3.Down)
		});

	private static readonly Dictionary<int, MechanicalPort[]> SizedMotorPorts =
		MotorProfiles.SizedAll.ToDictionary(s => s.AssetId, s => new MechanicalPort[]
		{
			new("Base", MechanicalPortKind.FixedMount, new Vector3(0, s.BasePortY, 0), Vector3.Down),
			new("Head", MechanicalPortKind.RotatingOutput, new Vector3(0, s.HeadPortY, 0), Vector3.Up)
		});

	public static IReadOnlyList<MechanicalPort> GetPorts(int assetId)
	{
		if (SizedMotorPorts.TryGetValue(assetId, out var sizedMotor)) return sizedMotor;
		if (MotorProfiles.IsMotorAsset(assetId)) return MotorPorts;
		return assetId switch
		{
			200 or 202 or 205 => InlineTransmissionPorts,
			201 => DifferentialPorts,
			206 => DiscBrakePorts,
			203 => DriveshaftPorts,
			207 => LongshaftPorts,
			204 => AngleDrivePorts,
			_ when TirePorts.TryGetValue(assetId, out var tire) => tire,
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

	/// <summary>
	///     Returns 0.5 grid cells for positive even cell widths (e.g. 2, 4) so the part centerline
	///     aligns onto an integer shaft axis rather than drifting by half a cell; 0 for odd widths.
	/// </summary>
	public static float ComputeHalfCellOffset(float widthCells)
	{
		if (!float.IsFinite(widthCells) || widthCells <= 0f)
			return 0f;
		var rounded = MathF.Round(widthCells);
		if (MathF.Abs(widthCells - rounded) > 0.05f)
			return 0f;
		return ((int)rounded & 1) == 0 ? 0.5f : 0f;
	}

	/// <summary>Selects the primary rotating input port (or fixed motor Base) used for shaft-centered snapping.</summary>
	public static bool TryGetPreferredInputPort(int assetId, out MechanicalPort port)
	{
		var ports = GetPorts(assetId);
		for (var i = 0; i < ports.Count; i++)
		{
			if (ports[i].Kind == MechanicalPortKind.RotatingInput)
			{
				port = ports[i];
				return true;
			}
		}
		for (var i = 0; i < ports.Count; i++)
		{
			if (ports[i].Kind == MechanicalPortKind.FixedMount)
			{
				port = ports[i];
				return true;
			}
		}
		port = null!;
		return false;
	}

	/// <summary>
	///     Computes the exact shaft-centered local plot grid position in the hub's orthonormal frame.
	///     Shared across preview and placement so 30°, 40°, 90°, and arbitrary rotations match identically
	///     without half-cell offset drift on even-width wheels, motors, differentials, or transmissions.
	/// </summary>
	public static Vector3 ComputeShaftCenteredOrigin(
		Transform3D hubLocalTransform,
		Vector3 hubLocalOutputFace,
		Vector3 hubLocalOutputAxis,
		Quaternion placementRotation,
		Vector3 partInputLocalOffset,
		float gridToWorldScale)
	{
		var frame = hubLocalTransform.Basis.Orthonormalized();
		var axisWorld = (frame * hubLocalOutputAxis).Normalized();
		var portWorld = hubLocalTransform.Origin + frame * hubLocalOutputFace;
		var inputOffsetWorld = new Basis(placementRotation) * partInputLocalOffset;
		var scale = MathF.Max(gridToWorldScale, 1e-4f);
		// Align the part's exact input port directly onto the hub's output face along the shaft axis.
		var originWorld = portWorld - inputOffsetWorld;
		return float.IsFinite(axisWorld.LengthSquared()) ? originWorld / scale : Vector3.Zero;
	}
}
