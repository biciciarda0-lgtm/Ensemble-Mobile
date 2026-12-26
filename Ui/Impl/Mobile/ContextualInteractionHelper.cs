using EnsembleRoot.Scripts.Assets;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Contextual action shown near the center crosshair when aiming at an interactive part.</summary>
public enum ContextActionKind
{
	None,
	Tune,
	Sit,
	Use
}

/// <summary>
///     Pure C# classification for contextual crosshair actions (AYARLA / OTUR / KULLAN).
///     Normal building blocks intentionally return <see cref="ContextActionKind.None" /> so the HUD stays clean.
/// </summary>
public static class ContextualInteractionHelper
{
	public static ContextActionKind ResolveAction(int assetId, IReadOnlyCollection<string> propertyKeys)
	{
		if (assetId == 14 || propertyKeys.Contains("hasControls"))
			return ContextActionKind.Sit;

		if (assetId == 130)
			return ContextActionKind.Use;

		if (MotorProfiles.IsMotorAsset(assetId))
			return ContextActionKind.Tune;

		if (assetId is 15 or 12 or 20 or 200 or 201 or 202 or 205 or 206 or 209 or 210)
			return ContextActionKind.Tune;

		if (propertyKeys.Contains("torque") || propertyKeys.Contains("capacityNm") ||
		    propertyKeys.Contains("maxAngle") || propertyKeys.Contains("stopMin") ||
		    propertyKeys.Contains("stiffness"))
			return ContextActionKind.Tune;

		return ContextActionKind.None;
	}

	public static string GetLabel(ContextActionKind kind, bool turkish) => kind switch
	{
		ContextActionKind.Tune => turkish ? "AYARLA" : "TUNE",
		ContextActionKind.Sit => turkish ? "OTUR" : "SIT",
		ContextActionKind.Use => turkish ? "KULLAN" : "USE",
		_ => string.Empty
	};

	public static bool RequiresEditPermission(ContextActionKind kind) =>
		kind is ContextActionKind.Tune or ContextActionKind.Use;
}
