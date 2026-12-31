namespace EnsembleRoot.Ui.Mobile;

/// <summary>
///     Describes which dynamic mobile driving controls should appear based on the real parts
///     mounted on the currently controlled vehicle.
/// </summary>
public sealed record DynamicDrivingCapabilities(
	bool HasThrottle,
	bool HasSteering,
	bool HasBrake,
	bool HasGearbox,
	bool HasClutch,
	bool HasDiffLock,
	bool HasPiston,
	bool HasAux)
{
	public static DynamicDrivingCapabilities DetectFromAssetIds(IEnumerable<int> assetIds)
	{
		bool hasMotor = false;
		bool hasSteer = false;
		bool hasBrake = false;
		bool hasGearbox = false;
		bool hasClutch = false;
		bool hasDiff = false;
		bool hasPiston = false;

		foreach (var id in assetIds)
		{
			if (id is 13 or >= 220 and <= 225 or >= 230 and <= 235 or >= 240 and <= 242) hasMotor = true;
			else if (id is 15 or 210) hasSteer = true;
			else if (id == 206) hasBrake = true;
			else if (id == 200) hasGearbox = true;
			else if (id == 205) hasClutch = true;
			else if (id == 201) hasDiff = true;
			else if (id == 20) hasPiston = true;
		}

		return new DynamicDrivingCapabilities(
			HasThrottle: hasMotor,
			HasSteering: hasSteer,
			HasBrake: hasBrake,
			HasGearbox: hasGearbox,
			HasClutch: hasClutch,
			HasDiffLock: hasDiff,
			HasPiston: hasPiston,
			HasAux: hasClutch || hasDiff || hasPiston);
	}

	public static string FormatGearIndicator(int gear, bool turkish) => gear switch
	{
		-1 => "R",
		0 => "N",
		> 0 => gear.ToString(),
		_ => turkish ? "-" : "-"
	};
}
