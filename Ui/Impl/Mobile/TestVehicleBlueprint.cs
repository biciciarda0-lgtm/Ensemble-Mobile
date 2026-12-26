using EnsembleRoot.Replication.Actions;
using Godot;
using Godot.Collections;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>A small build made exclusively from normal, editable sandbox assets.</summary>
internal static class TestVehicleBlueprint
{
	public static IReadOnlyList<InstanceSpec> Create(Vector3 gridOrigin)
	{
		var result = new List<InstanceSpec>();
		void Part(int id, Vector3 meters, Quaternion rotation, Dictionary? properties = null) =>
			result.Add(new InstanceSpec(id, gridOrigin + meters / GridToWorldScale, rotation, properties ?? new Dictionary()));
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		Part(110, new Vector3(0, 2.375f, 0), upright);
		Part(14, new Vector3(0, 2.8f, 0), new Quaternion(Vector3.Up, Mathf.Pi), new Dictionary
		{
			["hasControls"] = true, ["forwardDirection"] = 0
		});
		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * .75f;
			var z = front * .9f;
			// Suspension top attaches underneath deck; the steering bearing base attaches to the bottom.
			Part(12, new Vector3(x, 1.5f, z), upright, new Dictionary
			{
				["stiffness"] = 12500.0, ["damping"] = 850.0,
				["minLength"] = 1.0, ["maxLength"] = 3.0, ["targetLength"] = 2.0
			});
			if (front == -1)
			{
				// Mounted upside down (head facing -Y), so invertDirection ensures A=left and D=right from the driver's view.
				Part(15, new Vector3(x, 1f, z), down, new Dictionary
				{
					["maxAngle"] = 32.0, ["leftAngle"] = 32.0, ["rightAngle"] = 32.0,
					["fullTurnTime"] = 0.22, ["invertDirection"] = true,
					["returnsToCenter"] = true, ["brakesWhenIdle"] = true,
					["speed"] = 45.0, ["torque"] = 6000.0
				});
				// A rigid hub below the rotating steering bearing head.
				Part(0, new Vector3(x, .5f, z), upright);
			}
			else
			{
				Part(100, new Vector3(x, .75f, z), verticalBeam);
			}
			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			Part(13, new Vector3(x + side * .5f, .5f, z), shaft, new Dictionary
			{
				["speed"] = side * 160.0, ["torque"] = 240.0, ["brakesWhenIdle"] = true, ["torqueFalloff"] = true, ["tractionControl"] = true, ["tcsSlipLimit"] = 0.20
			});
			Part(120, new Vector3(x + side * 1f, .5f, z), shaft);
		}
		return result;
	}
}
