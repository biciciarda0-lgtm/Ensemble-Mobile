using Godot;

namespace EnsembleRoot.Scripts.Cameras;

/// <summary>Supported camera perspectives in Ensemble-Mobile.</summary>
public enum CameraMode : byte
{
	FirstPerson = 0,
	ThirdPerson = 1,
	VehicleChase = 2,
	FreeBuild = 3
}

/// <summary>
///     Pure C# helpers for cycling camera modes and clamping the FreeBuild camera
///     inside authorized plot boundaries so multiplayer permissions are never bypassed.
/// </summary>
public static class CameraModeHelper
{
	public const float ThirdPersonDistance = 4.5f;
	public const float VehicleChaseDistance = 7.2f;
	public const float FreeBuildMoveSpeed = 14f;
	public const float FreeBuildBoundaryMargin = 0.5f;

	public static string GetDisplayKey(CameraMode mode) => mode switch
	{
		CameraMode.FirstPerson => "Cam: 1st Person",
		CameraMode.ThirdPerson => "Cam: 3rd Person",
		CameraMode.VehicleChase => "Cam: Vehicle",
		CameraMode.FreeBuild => "Cam: Free Build",
		_ => "Cam: 1st Person"
	};

	/// <summary>Cycles to the next valid camera mode based on whether the player is seated and allowed to free-build.</summary>
	public static CameraMode NextMode(CameraMode current, bool isSeated, bool canUseFreeCam)
	{
		if (isSeated)
		{
			return current switch
			{
				CameraMode.FirstPerson => CameraMode.VehicleChase,
				CameraMode.VehicleChase => CameraMode.ThirdPerson,
				_ => CameraMode.FirstPerson
			};
		}

		if (canUseFreeCam)
		{
			return current switch
			{
				CameraMode.FirstPerson => CameraMode.ThirdPerson,
				CameraMode.ThirdPerson => CameraMode.FreeBuild,
				_ => CameraMode.FirstPerson
			};
		}

		return current switch
		{
			CameraMode.FirstPerson => CameraMode.ThirdPerson,
			_ => CameraMode.FirstPerson
		};
	}

	/// <summary>Clamps a local plot-space position inside the plot cuboid with a small safety margin.</summary>
	public static Vector3 ClampToBounds(Vector3 localPos, Vector3 boundarySize, float margin = FreeBuildBoundaryMargin)
	{
		var hx = MathF.Max(0.5f, boundarySize.X * 0.5f - margin);
		var hy = MathF.Max(0.5f, boundarySize.Y * 0.5f - margin);
		var hz = MathF.Max(0.5f, boundarySize.Z * 0.5f - margin);

		return new Vector3(
			Math.Clamp(localPos.X, -hx, hx),
			Math.Clamp(localPos.Y, -hy, hy),
			Math.Clamp(localPos.Z, -hz, hz));
	}
}
