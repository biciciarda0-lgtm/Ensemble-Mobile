using EnsembleRoot.Scripts.Assets;
using Motor = EnsembleRoot.BuildAssets.Mechanics.Hinges.Motor;
using Godot;

namespace EnsembleRoot.Scripts.Creations;

public interface IDriveConstraint
{
	bool PrepareDrive(float dt);
	void SolveDrive();
	/// <summary>Magnitude of the torque impulse change (N·m) applied in the most recent SolveDrive call.</summary>
	float LastTorqueDelta => float.PositiveInfinity;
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
	private readonly HashSet<int> _poweredGroups = [];
	internal bool DriveRequested(int group) => _poweredGroups.Contains(group);
	private readonly List<IDriveConstraint> _driveRows = [];

	// Membership is fixed for this LiveCreation. Liveness and input are evaluated every tick.
	private readonly List<(AssetHandle Handle, Motor Motor)> _motors = [];
	private readonly List<(AssetHandle Handle, IDriveConstraint Row)> _constraints = [];

	private void IndexTicked(AssetHandle handle, ISimulationTicked item)
	{
		_ticked.Add((handle, item));
		if (item is Motor motor) _motors.Add((handle, motor));
		if (item is IDriveConstraint row) _constraints.Add((handle, row));
	}

	private static long _driveTicks, _peakTicks, _samples, _sweeps;
	internal static string TakeDriveReport()
	{
		var ms = 1000d / System.Diagnostics.Stopwatch.Frequency;
		var result = FormattableString.Invariant($"drive_samples={_samples} drive_mean_ms={_driveTicks * ms / Math.Max(1,_samples):F4} drive_peak_ms={_peakTicks * ms:F4} drive_sweeps={_sweeps}");
		_driveTicks = _peakTicks = _samples = _sweeps = 0;
		return result;
	}

	private void SolveDrivetrain(float dt)
	{
		if (!(dt > 0)) return;
		_ = Assembly.NextDrivePrepStamp();
		_poweredGroups.Clear();
		foreach (var (asset, motor) in _motors)
			if (asset.IsIntact && motor.DriveRequested)
			{
				if (asset.Assembly is { } body) _poweredGroups.Add(body.ControlGroup);
			}
		if (_constraints.Count == 0) return;
		var timed = Main.Instance?.IsPerfRecording == true;
		var start = timed ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
		foreach (var (handle, row) in _constraints)
			if (handle.IsIntact && !_parked.Contains(handle.Assembly!.ControlGroup) && row.PrepareDrive(dt))
				_driveRows.Add(row);

		if (_driveRows.Count >= 2 && _poweredGroups.Count > 0)
			foreach (var row in _driveRows)
				if (row is Motor motor) motor.SeedShaftLoad(_driveRows);

		// Symmetric sweeps propagate load both ways, independent of construction order.
		// Each row clamps its accumulated torque, not each individual correction.
		// Keep the 16-sweep ceiling untouched while allowing safe early exit once converged.
		const float ConvergedTorqueDeltaNm = 0.005f;
		for (var pass = 0; pass < 16 && _driveRows.Count > 0; pass++)
		{
			if (timed) _sweeps++;
			var maxDelta = 0f;
			for (var i = 0; i < _driveRows.Count; i++)
			{
				var row = _driveRows[i];
				row.SolveDrive();
				var d = row.LastTorqueDelta;
				if (d > maxDelta) maxDelta = d;
			}
			for (var i = _driveRows.Count - 1; i >= 0; --i)
			{
				var row = _driveRows[i];
				row.SolveDrive();
				var d = row.LastTorqueDelta;
				if (d > maxDelta) maxDelta = d;
			}
			if (maxDelta == 0f || (pass >= 4 && maxDelta <= ConvergedTorqueDeltaNm))
				break;
		}
		_driveRows.Clear();
		if (timed)
		{
			var elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - start;
			_peakTicks = Math.Max(_peakTicks, elapsed);
			_driveTicks += elapsed;
			_samples++;
		}
	}
}
