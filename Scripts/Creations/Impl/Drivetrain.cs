using Godot;

namespace EnsembleRoot.Scripts.Creations;

public interface IDriveConstraint
{
	void PrepareDrive(float dt);
	void SolveDrive();
}

public partial class Assembly
{
	// The native hinge motor is replaced only on rotors connected to a transmission.
	internal bool IsDrivePort { get; set; }
	private Basis _driveInverse;
	internal void PrepareRotor() => _driveInverse = IsFree ? GetInverseInertiaTensor() : default;
	internal Vector3 Response(Vector3 axis) => _driveInverse * axis;
	internal Vector3 PredictedSpin(float dt) => State.AngularVelocity + _driveInverse * Torque * dt;
}

public partial class LiveCreation
{
	private readonly List<IDriveConstraint> _driveRows = [];

	private void SolveDrivetrain(float dt)
	{
		if (!(dt > 0)) return;
		foreach (var (handle, ticked) in _ticked)
			if (handle.IsIntact && ticked is IDriveConstraint row)
			{
				row.PrepareDrive(dt);
				_driveRows.Add(row);
			}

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
