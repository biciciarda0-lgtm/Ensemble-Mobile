using EnsembleRoot.Replication.Actions;
using Godot;
using Godot.Collections;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Metadata for a built-in editable vehicle template.</summary>
public sealed record VehicleTemplateInfo(
	string Id,
	string NameTr,
	string NameEn,
	string SummaryTr,
	string SummaryEn,
	bool IsExperimental,
	Func<Vector3, IReadOnlyList<InstanceSpec>> Build);

/// <summary>
///     Six editable vehicle templates built exclusively from real registered sandbox assets.
///     Preserves the existing 20-part <see cref="TestVehicleBlueprint" /> untouched.
///     Multi-joint templates requiring on-device Jolt verification are honestly marked experimental.
/// </summary>
public static class VehicleTemplateLibrary
{
	public static readonly IReadOnlyList<VehicleTemplateInfo> All =
	[
		new(
			"offroad_4x4",
			"4x4 Arazi Aracı",
			"4x4 Off-Roader",
			"Ackermann yönlendirme, süspansiyon, TCS ve 3x2 arazi lastikleri.",
			"Ackermann steering, suspension, TCS and 3x2 off-road tires.",
			false,
			CreateOffroad4x4),
		new(
			"truck_6x6",
			"6x6 Ağır Kamyon",
			"6x6 Heavy Truck",
			"Üç akslı ağır şasi, çift/arazi lastik, şanzıman (200) ve yüksek tork.",
			"Three-axle heavy chassis, dual/off-road tires, gearbox (200) and high torque.",
			false,
			CreateTruck6x6),
		new(
			"sports_car",
			"Spor Otomobil",
			"Sports Car",
			"Alçak ağırlık merkezi, sert süspansiyon, spor lastik ve disk fren.",
			"Low center of gravity, stiff suspension, sport tires and disc brake.",
			false,
			CreateSportsCar),
		new(
			"tractor_trailer",
			"Traktör ve Römork",
			"Tractor & Trailer",
			"Büyük arka traktör lastiği, küresel mafsal (208) ve kargo römorku.",
			"Large rear tractor tires, ball-joint hitch (208) and cargo trailer.",
			true,
			CreateTractorTrailer),
		new(
			"hydraulic_loader",
			"Hidrolik Kepçe",
			"Hydraulic Loader",
			"Arka denge ağırlığı, çift kaldırma pistonu (20) ve ön kepçe ağzı.",
			"Rear counterweight, dual lift pistons (20) and front bucket blade.",
			true,
			CreateHydraulicLoader),
		new(
			"lift_platform",
			"Kaldırma Platformlu İş Aracı",
			"Lift Platform Utility",
			"Çift dikey piston (20), yükseltilebilir çalışma tablası ve korkuluk.",
			"Dual vertical pistons (20), elevating work deck and safety rails.",
			true,
			CreateLiftPlatform)
	];

	private static InstanceSpec Part(Vector3 gridOrigin, int id, Vector3 meters, Quaternion rotation, Dictionary? props = null) =>
		new(id, gridOrigin + meters / GridToWorldScale, rotation, props ?? new Dictionary());

	private static Dictionary SeatProps() => new() { ["hasControls"] = true, ["forwardDirection"] = 0 };

	private static Dictionary ServoProps(double deg, double wheelBase, double track, int steerSide, bool invertDirection = false) => new()
	{
		["maxAngle"] = deg,
		["leftAngle"] = deg,
		["rightAngle"] = deg,
		["useAsymmetricAngles"] = true,
		["fullTurnTime"] = 0.22,
		["invertDirection"] = invertDirection,
		["autoAlignDirection"] = true,
		["returnsToCenter"] = true,
		["brakesWhenIdle"] = true,
		["speed"] = 50.0,
		["torque"] = 6500.0,
		["wheelBaseM"] = wheelBase,
		["trackM"] = track,
		["steerSide"] = steerSide
	};

	private static Dictionary MotorProps(int side, double rpm, double torque, bool tcs = true) => new()
	{
		["speed"] = side * rpm,
		["torque"] = torque,
		["brakesWhenIdle"] = true,
		["brakeBeforeReverse"] = true,
		["torqueFalloff"] = true,
		["tractionControl"] = tcs,
		["tcsSlipLimit"] = 0.20,
		["forwardKey"] = 87L,
		["reverseKey"] = 83L
	};

	private static Dictionary SuspProps(double stiffness, double damping) => new()
	{
		["stiffness"] = stiffness,
		["damping"] = damping,
		["minLength"] = 1.0,
		["maxLength"] = 3.0,
		["targetLength"] = 2.0
	};

	private static Dictionary PistonProps(double maxLen, double speed, double force) => new()
	{
		["stopMin"] = 0.0,
		["maxLength"] = maxLen,
		["speed"] = speed,
		["pullSpeed"] = -1.0,
		["force"] = force,
		["pullForce"] = -1.0,
		["idleTarget"] = -1.0,
		["floatIdle"] = false,
		["autoRetract"] = false,
		["extendKey"] = 84L,
		["retractKey"] = 71L
	};

	public static IReadOnlyList<InstanceSpec> CreateOffroad4x4(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);

		list.Add(Part(origin, 110, new Vector3(0, 2.5f, 0), upright)); // Deck 5x5
		list.Add(Part(origin, 14, new Vector3(0, 3.0f, 0), new Quaternion(Vector3.Up, Mathf.Pi), SeatProps()));
		list.Add(Part(origin, 115, new Vector3(0, 3.0f, -1.0f), upright)); // Windshield
		list.Add(Part(origin, 333, new Vector3(0, 2.5f, -1.5f), upright)); // Bull Bar
		list.Add(Part(origin, 339, new Vector3(0, 3.55f, -1.0f), upright)); // Light Bar
		list.Add(Part(origin, 311, new Vector3(0, 2.0f, -1.25f), upright)); // Skid Plate

		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var z = front * 1.0f;
			list.Add(Part(origin, 12, new Vector3(x, 1.5f, z), upright, SuspProps(15000, 1200)));
			if (front == -1)
			{
				list.Add(Part(origin, 15, new Vector3(x, 1.0f, z), down, ServoProps(35.0, 2.0, 1.5, side)));
				list.Add(Part(origin, 0, new Vector3(x, 0.5f, z), upright));
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 0.75f, z), verticalBeam));
			}

			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 0.5f, z), shaft, MotorProps(side, 170.0, 340.0)));
			list.Add(Part(origin, 121, new Vector3(x + side * 1.0f, 0.5f, z), shaft)); // Tire 3x2
		}

		return list;
	}

	public static IReadOnlyList<InstanceSpec> CreateTruck6x6(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);

		// Heavy twin-rail ladder frame + cargo deck
		list.Add(Part(origin, 306, new Vector3(-0.5f, 2.5f, 0), upright)); // Chassis Rail 6
		list.Add(Part(origin, 306, new Vector3(0.5f, 2.5f, 0), upright));
		list.Add(Part(origin, 109, new Vector3(0, 2.85f, -0.5f), upright)); // Deck 5x3
		list.Add(Part(origin, 109, new Vector3(0, 2.85f, 1.0f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 3.35f, -1.0f), new Quaternion(Vector3.Up, Mathf.Pi), SeatProps()));
		list.Add(Part(origin, 115, new Vector3(0, 3.475f, -1.18f), upright));
		list.Add(Part(origin, 333, new Vector3(0, 2.5f, -2.0f), upright)); // Bull Bar
		list.Add(Part(origin, 327, new Vector3(-0.75f, 3.5f, -0.5f), upright)); // Exhaust
		list.Add(Part(origin, 327, new Vector3(0.75f, 3.5f, -0.5f), upright));
		list.Add(Part(origin, 337, new Vector3(0, 3.225f, 1.0f), upright)); // Cargo Crate
		list.Add(Part(origin, 200, new Vector3(0, 2.75f, -0.25f), upright, new Dictionary
		{
			["ratio"] = 3.0, ["efficiency"] = 0.95, ["capacityNm"] = 4000.0,
			["gear"] = 1.0, ["engagement"] = 1.0, ["forwardKey"] = 84L, ["reverseKey"] = 71L
		}));

		float[] axles = [-1.5f, 0.25f, 1.5f];
		foreach (var z in axles)
		foreach (var side in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var isFront = z < -1f;
			list.Add(Part(origin, 12, new Vector3(x, 1.5f, z), upright, SuspProps(26000, 2200)));
			if (isFront)
			{
				list.Add(Part(origin, 15, new Vector3(x, 1.0f, z), down, ServoProps(30.0, 2.375, 1.5, side)));
				list.Add(Part(origin, 0, new Vector3(x, 0.5f, z), upright));
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 0.75f, z), verticalBeam));
			}

			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 0.5f, z), shaft, MotorProps(side, 130.0, 480.0)));
			list.Add(Part(origin, isFront ? 121 : 125, new Vector3(x + side * 1.0f, 0.5f, z), shaft));
		}

		return list;
	}

	public static IReadOnlyList<InstanceSpec> CreateSportsCar(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);

		list.Add(Part(origin, 109, new Vector3(0, 2.0f, 0), upright)); // Low Deck 5x3
		list.Add(Part(origin, 14, new Vector3(0, 2.45f, 0), new Quaternion(Vector3.Up, Mathf.Pi), SeatProps()));
		list.Add(Part(origin, 329, new Vector3(0, 2.5f, -1.0f), upright)); // Canopy Glass
		list.Add(Part(origin, 318, new Vector3(0, 2.25f, -1.5f), upright)); // Low Slope nose
		list.Add(Part(origin, 321, new Vector3(0, 2.18f, 0.65f), upright)); // Spoiler Wing
		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var z = front * 1.0f;
			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			list.Add(Part(origin, 12, new Vector3(x, 1.25f, z), upright, SuspProps(32000, 2600)));
			if (front == -1)
			{
				list.Add(Part(origin, 15, new Vector3(x, 0.75f, z), down, ServoProps(28.0, 2.0, 1.5, side)));
				list.Add(Part(origin, 0, new Vector3(x, 0.35f, z), upright));
				list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 0.35f, z), shaft, MotorProps(side, 320.0, 380.0)));
				list.Add(Part(origin, 124, new Vector3(x + side * 1.0f, 0.35f, z), shaft)); // Tire Sport (driven front)
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 0.6f, z), verticalBeam));
				// Disc brake mounted on chassis hub (-Y Input rotor faces outward into spinning rear wheel)
				var discRot = new Quaternion(Vector3.Back, side * Mathf.Pi / 2);
				list.Add(Part(origin, 206, new Vector3(x + side * 0.39f, 0.35f, z), discRot, new Dictionary
				{
					["capacityNm"] = 2500.0, ["engagement"] = 0.0, ["forwardKey"] = 32L
				}));
				list.Add(Part(origin, 124, new Vector3(x + side * 0.95f, 0.35f, z), shaft)); // Tire Sport (braked rear)
			}
		}

		return list;
	}

	public static IReadOnlyList<InstanceSpec> CreateTractorTrailer(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);

		// Tractor chassis
		list.Add(Part(origin, 108, new Vector3(0, 2.35f, -0.5f), upright)); // Deck 3x3
		list.Add(Part(origin, 14, new Vector3(0, 2.85f, -0.25f), new Quaternion(Vector3.Up, Mathf.Pi), SeatProps()));
		list.Add(Part(origin, 326, new Vector3(0, 3.35f, 0.25f), upright)); // Heavy Roll Bar
		list.Add(Part(origin, 334, new Vector3(0, 2.35f, -1.5f), upright)); // Front Counterweight
		list.Add(Part(origin, 317, new Vector3(0, 2.15f, 0.75f), upright)); // Hitch Coupler
		list.Add(Part(origin, 208, new Vector3(0, 2.15f, 1.25f), upright)); // Ball joint hitch

		// Trailer deck attached behind hitch
		list.Add(Part(origin, 109, new Vector3(0, 2.15f, 2.25f), upright)); // Trailer bed
		list.Add(Part(origin, 337, new Vector3(0, 2.525f, 2.25f), upright)); // Cargo Crate

		// Tractor wheels
		foreach (var side in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			list.Add(Part(origin, 12, new Vector3(x, 1.5f, -1.25f), upright, SuspProps(18000, 1400)));
			list.Add(Part(origin, 15, new Vector3(x, 1.0f, -1.25f), down, ServoProps(38.0, 1.75, 1.5, side)));
			list.Add(Part(origin, 0, new Vector3(x, 0.5f, -1.25f), upright));
			list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 0.5f, -1.25f), shaft, MotorProps(side, 110.0, 420.0)));
			list.Add(Part(origin, 120, new Vector3(x + side * 1.0f, 0.5f, -1.25f), shaft));

			list.Add(Part(origin, 100, new Vector3(x, 1.35f, 0.5f), verticalBeam));
			list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 1.0f, 0.5f), shaft, MotorProps(side, 95.0, 620.0)));
			list.Add(Part(origin, 122, new Vector3(x + side * 1.0f, 1.0f, 0.5f), shaft)); // Tire 4x1 tractor

			// Trailer free-rolling wheels
			list.Add(Part(origin, 100, new Vector3(x, 1.25f, 2.5f), verticalBeam));
			list.Add(Part(origin, 16, new Vector3(x + side * 0.5f, 0.5f, 2.5f), shaft));
			list.Add(Part(origin, 120, new Vector3(x + side * 1.0f, 0.5f, 2.5f), shaft));
		}

		return list;
	}

	public static IReadOnlyList<InstanceSpec> CreateHydraulicLoader(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);

		list.Add(Part(origin, 110, new Vector3(0, 2.35f, 0), upright)); // Deck 5x5
		list.Add(Part(origin, 14, new Vector3(0, 2.85f, 0.25f), new Quaternion(Vector3.Up, Mathf.Pi), SeatProps()));
		list.Add(Part(origin, 335, new Vector3(0, 2.35f, 1.5f), upright)); // Heavy Rear Counterweight
		// Dual hydraulic lift pistons + front bucket blade
		foreach (var side in new[] { -1, 1 })
			list.Add(Part(origin, 20, new Vector3(side * 0.65f, 2.6f, -1.25f), upright, PistonProps(3.0, 4.0, 12000.0)));
		list.Add(Part(origin, 322, new Vector3(0, 2.95f, -1.25f), upright)); // Bucket Blade

		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var z = front * 1.0f;
			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			list.Add(Part(origin, 12, new Vector3(x, 1.5f, z), upright, SuspProps(24000, 2000)));
			if (front == 1)
			{
				list.Add(Part(origin, 15, new Vector3(x, 1.0f, z), down, ServoProps(30.0, 2.0, 1.5, side, invertDirection: true)));
				list.Add(Part(origin, 0, new Vector3(x, 0.5f, z), upright));
				// Real disc brake on rear steered axle (-Y Input rotor faces outward into Tire 3x2)
				var discRot = new Quaternion(Vector3.Back, side * Mathf.Pi / 2);
				list.Add(Part(origin, 206, new Vector3(x + side * 0.39f, 0.5f, z), discRot, new Dictionary
				{
					["capacityNm"] = 4500.0, ["engagement"] = 0.0, ["forwardKey"] = 32L
				}));
				list.Add(Part(origin, 121, new Vector3(x + side * 1.14f, 0.5f, z), shaft));
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 0.75f, z), verticalBeam));
				list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 0.5f, z), shaft, MotorProps(side, 110.0, 820.0)));
				list.Add(Part(origin, 121, new Vector3(x + side * 1.0f, 0.5f, z), shaft));
			}
		}

		return list;
	}

	public static IReadOnlyList<InstanceSpec> CreateLiftPlatform(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var verticalBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);

		list.Add(Part(origin, 110, new Vector3(0, 2.35f, 0), upright)); // Base Deck 5x5
		list.Add(Part(origin, 14, new Vector3(0, 2.85f, -0.75f), new Quaternion(Vector3.Up, Mathf.Pi), SeatProps()));
		list.Add(Part(origin, 334, new Vector3(-0.75f, 2.35f, 0.75f), upright));
		list.Add(Part(origin, 334, new Vector3(0.75f, 2.35f, 0.75f), upright));

		// Dual vertical lift pistons + elevated platform + guardrails
		list.Add(Part(origin, 20, new Vector3(-0.6f, 2.85f, 0.35f), upright, PistonProps(5.0, 3.0, 14000.0)));
		list.Add(Part(origin, 20, new Vector3(0.6f, 2.85f, 0.35f), upright, PistonProps(5.0, 3.0, 14000.0)));
		list.Add(Part(origin, 108, new Vector3(0, 3.75f, 0.35f), upright)); // Elevated work deck
		list.Add(Part(origin, 336, new Vector3(0, 3.9375f, 1.05f), upright)); // Safety rail rear
		list.Add(Part(origin, 336, new Vector3(0, 3.9375f, -0.35f), upright)); // Safety rail front

		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var z = front * 1.0f;
			list.Add(Part(origin, 12, new Vector3(x, 1.5f, z), upright, SuspProps(22000, 1800)));
			if (front == -1)
			{
				list.Add(Part(origin, 15, new Vector3(x, 1.0f, z), down, ServoProps(32.0, 2.0, 1.5, side)));
				list.Add(Part(origin, 0, new Vector3(x, 0.5f, z), upright));
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 0.75f, z), verticalBeam));
			}

			var shaft = new Quaternion(Vector3.Back, -side * Mathf.Pi / 2);
			list.Add(Part(origin, 13, new Vector3(x + side * 0.5f, 0.5f, z), shaft, MotorProps(side, 100.0, 460.0)));
			list.Add(Part(origin, 125, new Vector3(x + side * 1.0f, 0.5f, z), shaft)); // Tire Dual
		}

		return list;
	}
}
