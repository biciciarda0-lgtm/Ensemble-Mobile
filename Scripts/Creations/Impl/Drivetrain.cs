using Godot;

namespace EnsembleRoot.Scripts.Creations;

public interface IDriveConstraint
{
	bool PrepareDrive(float dt);
	void SolveDrive();
}

public partial class Assembly
{
	// The native hinge motor is replaced only on rotors connected to a transmission.
	internal bool IsDrivePort { get; set; }
	private Basis _driveInverse;
	private uint _rotorPrepStamp;
	internal static uint CurrentDrivePrepStamp { get; private set; }
	internal static uint NextDrivePrepStamp()
	{
		var next = unchecked(CurrentDrivePrepStamp + 1u);
		CurrentDrivePrepStamp = next == 0u ? 1u : next;
		return CurrentDrivePrepStamp;
	}
	internal void PrepareRotor()
	{
		var stamp = CurrentDrivePrepStamp;
		if (stamp != 0u && _rotorPrepStamp == stamp)
			return;
		_rotorPrepStamp = stamp;
		_driveInverse = IsFree ? GetInverseInertiaTensor() : default;
	}
	internal Vector3 Response(Vector3 axis) => _driveInverse * axis;
	internal Vector3 PredictedSpin(float dt) => State.AngularVelocity + _driveInverse * Torque * dt;
}

public partial class LiveCreation
{
	internal bool DriveRequested { get; private set; }
	private readonly List<IDriveConstraint> _driveRows = [];

	private void SolveDrivetrain(float dt)
	{
		if (!(dt > 0)) return;
		_ = Assembly.NextDrivePrepStamp();
		DriveRequested = false;
		foreach (var (asset, item) in _ticked)
			if (asset.IsIntact && item is EnsembleRoot.BuildAssets.Mechanics.Hinges.Motor { DriveRequested: true })
			{
				DriveRequested = true;
				break;
			}
		foreach (var (handle, ticked) in _ticked)
			if (ticked is IDriveConstraint row && handle.IsIntact && row.PrepareDrive(dt))
				_driveRows.Add(row);

		// Symmetric sweeps propagate load both ways, independent of construction order.
		// Each row clamps its accumulated torque, not each individual correction.
		for (var pass = 0; pass < 16 && _driveRows.Count > 0; pass++)
		{
			foreach (var row in _driveRows) row.SolveDrive();
			for (var i = _driveRows.Count - 1; i >= 0; --i) _driveRows[i].SolveDrive();
		}
		_driveRows.Clear();
	}
}
