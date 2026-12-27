using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Replication.Actions;
using Godot;
using Godot.Collections;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Metadata for a built-in editable mechanical example vehicle template.</summary>
public sealed record VehicleTemplateInfo(
	string Id,
	string NameTr,
	string NameEn,
	string SummaryTr,
	string SummaryEn,
	bool IsExperimental,
	Func<Vector3, IReadOnlyList<InstanceSpec>> Build);

/// <summary>
///     Seven editable mechanical example vehicles built exclusively from real registered sandbox assets.
///     Every template satisfies PlotPlacement floor bounds (min Y &gt;= 0) and zero pairwise OBB overlaps,
///     keeps drivetrain housings welded to the frame while isolating rotor flanges, and preserves
///     <see cref="TestVehicleBlueprint" /> untouched.
/// </summary>
public static class VehicleTemplateLibrary
{
	public static readonly IReadOnlyList<VehicleTemplateInfo> All =
	[
		new(
			"gearbox_car",
			"Şanzımanlı Otomobil",
			"Gearbox Car",
			"Gerçek aktarma: Motor → Debriyaj (R/F) → 4 vites Şanzıman (T/G) → Şaft → Diferansiyel → arka tekerlekler.",
			"Real drivetrain: Motor → Clutch (R/F) → 4-speed Gearbox (T/G) → Driveshaft → Differential → rear wheels.",
			false,
			o => AttachDefaultControlGroups("gearbox_car", CreateGearboxCar(o))),
		new(
			"offroad_4x4",
			"4x4 Arazi Aracı",
			"4x4 Off-Roader",
			"Bağımsız süspansiyon, arka Redüktör (5:1) + Diferansiyel, ön Ackermann direksiyon ve 3x2 arazi lastikleri.",
			"Independent suspension, rear Reducer (5:1) + Differential, front Ackermann steering and 3x2 off-road tires.",
			false,
			o => AttachDefaultControlGroups("offroad_4x4", CreateOffroad4x4(o))),
		new(
			"sports_car",
			"Spor Otomobil",
			"Sports Car",
			"Çift ön servo, Ackermann direksiyon, arka disk fren (Space) ve spor lastikler.",
			"Dual front servos, Ackermann steering, rear disc brakes (Space) and sport tires.",
			false,
			o => AttachDefaultControlGroups("sports_car", CreateSportsCar(o))),
		new(
			"truck_6x6",
			"6x6 Ağır Kamyon",
			"6x6 Heavy Truck",
			"3 akslı kamyon: orta aks Motor→Şanzıman(T/G)→Diferansiyel, arka aks Motor→Redüktör→Diferansiyel.",
			"3-axle truck: mid axle Motor→Gearbox(T/G)→Differential, rear axle Motor→Reducer→Differential.",
			false,
			o => AttachDefaultControlGroups("truck_6x6", CreateTruck6x6(o))),
		new(
			"hydraulic_loader",
			"Hidrolik Kepçe",
			"Hydraulic Loader",
			"Çift hidrolik piston (U/J), mafsallı kepçe ağzı, arka direksiyon ve disk fren (Space).",
			"Dual hydraulic pistons (U/J), hinged bucket blade, rear steering and disc brakes (Space).",
			false,
			o => AttachDefaultControlGroups("hydraulic_loader", CreateHydraulicLoader(o))),
		new(
			"forklift",
			"Forklift",
			"Forklift",
			"Hidrolik kaldırma pistonu (U/J), doğrusal kızak rayları, kremayer yan kaydırma (A/D) ve arka denge ağırlığı.",
			"Hydraulic lift piston (U/J), linear slide mast rails, steering-rack side-shift (A/D) and rear counterweight.",
			false,
			o => AttachDefaultControlGroups("forklift", CreateForklift(o))),
		new(
			"mechanical_trainer",
			"Mekanik Eğitim Aracı",
			"Mechanical Trainer",
			"Alpha 0.5.0 parçalarının tamamını (200–210) çalışan örneklerle gösteren açık şasi. Gaz W/S, Vites T/G, Debriyaj R/F, Fren Space.",
			"Open chassis demonstrating all Alpha 0.5.0 parts (200–210). Drive W/S, Shift T/G, Clutch R/F, Brake Space.",
			false,
			o => AttachDefaultControlGroups("mechanical_trainer", CreateMechanicalTrainer(o)))
	];

	private static InstanceSpec Part(Vector3 gridOrigin, int id, Vector3 meters, Quaternion rotation, Dictionary? props = null) =>
		new(id, gridOrigin + meters / GridToWorldScale, rotation, props ?? new Dictionary());

	private static Quaternion Shaft(int side) => new(Vector3.Back, -side * Mathf.Pi / 2);
	private static Quaternion DiscRot(int side) => new(Vector3.Back, side * Mathf.Pi / 2);

	private static Dictionary SeatProps() => new() { ["hasControls"] = true, ["forwardDirection"] = 0 };

	private static Dictionary ServoProps(double deg, double wheelBase, double track, double steerSide, bool invertDirection = false) => new()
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

	private static Dictionary MotorProps(double rpm, double torque, bool tcs = true, double tcsSlipLimit = 0.20) => new()
	{
		["speed"] = rpm,
		["torque"] = torque,
		["brakesWhenIdle"] = true,
		["brakeBeforeReverse"] = true,
		["torqueFalloff"] = true,
		["tractionControl"] = tcs,
		["tcsSlipLimit"] = tcsSlipLimit,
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

	private static Dictionary GearboxProps(double ratio = 3.0, double capacityNm = 4000.0, long upKey = 84L, long downKey = 71L) => new()
	{
		["ratio"] = ratio,
		["efficiency"] = 0.95,
		["capacityNm"] = capacityNm,
		["gear"] = 1.0,
		["engagement"] = 1.0,
		["forwardKey"] = upKey,
		["reverseKey"] = downKey
	};

	private static Dictionary ClutchProps(double capacityNm = 4000.0, long engageKey = 82L, long releaseKey = 70L) => new()
	{
		["ratio"] = 1.0,
		["efficiency"] = 1.0,
		["capacityNm"] = capacityNm,
		["engagement"] = 1.0,
		["forwardKey"] = engageKey,
		["reverseKey"] = releaseKey
	};

	private static Dictionary ReducerProps(double ratio = 5.0, double capacityNm = 6000.0) => new()
	{
		["ratio"] = ratio,
		["efficiency"] = 0.95,
		["capacityNm"] = capacityNm,
		["engagement"] = 1.0
	};

	private static Dictionary DiffProps(double lockFactor = 0.2, double capacityNm = 5000.0) => new()
	{
		["ratio"] = 1.0,
		["efficiency"] = 1.0,
		["capacityNm"] = capacityNm,
		["engagement"] = 1.0,
		["lockFactor"] = lockFactor
	};

	private static Dictionary DiscBrakeProps(double capacityNm = 3000.0) => new()
	{
		["capacityNm"] = capacityNm,
		["engagement"] = 0.0,
		["forwardKey"] = 32L
	};

	private static Dictionary PistonProps(double maxLen, double speed, double force, long extKey = 84L, long retKey = 71L) => new()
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
		["extendKey"] = extKey,
		["retractKey"] = retKey
	};

	/// <summary>1. Gearbox Car — Motor → Clutch (R/F) → Gearbox (T/G) → Driveshaft → Differential → rear wheels.</summary>
	public static IReadOnlyList<InstanceSpec> CreateGearboxCar(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var rwd = piY * new Quaternion(Vector3.Right, -Mathf.Pi / 2);
		const float yD = 0.50f;

		// Central RWD drivetrain (no motors on rear wheels)
		list.Add(Part(origin, 221, new Vector3(0, yD, -1.50f), rwd, MotorProps(450.0, 1400.0, tcs: false)));
		list.Add(Part(origin, 205, new Vector3(0, yD, -1.00f), rwd, ClutchProps()));
		list.Add(Part(origin, 200, new Vector3(0, yD, -0.50f), rwd, GearboxProps(3.0, 4500.0)));
		list.Add(Part(origin, 203, new Vector3(0, yD, 0.25f), rwd));
		list.Add(Part(origin, 201, new Vector3(0, yD, 1.00f), rwd, DiffProps(0.15)));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 100, new Vector3(side * 0.75f, yD, 1.00f), upright));
			list.Add(Part(origin, 120, new Vector3(side * 1.50f, yD, 1.00f), Shaft(side)));
		}

		// Overhead spine rail welded strictly to housings (rotors stay isolated)
		list.Add(Part(origin, 302, new Vector3(0, 0.875f, -0.25f), upright));
		list.Add(Part(origin, 308, new Vector3(0, 1.0625f, -0.25f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 1.425f, -0.25f), piY, SeatProps()));

		// Front Ackermann steering axle with free-rolling wheels
		list.Add(Part(origin, 300, new Vector3(0, 1.125f, -1.75f), upright));
		list.Add(Part(origin, 303, new Vector3(0, 1.375f, -2.00f), upright));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 15, new Vector3(side * 0.50f, 1.00f, -2.00f), down, ServoProps(32.0, 3.0, 3.0, side)));
			list.Add(Part(origin, 0, new Vector3(side * 0.50f, 0.50f, -2.00f), upright));
			list.Add(Part(origin, 16, new Vector3(side * 1.00f, 0.50f, -2.00f), Shaft(side)));
			list.Add(Part(origin, 120, new Vector3(side * 1.50f, 0.50f, -2.00f), Shaft(side)));
		}

		return list;
	}

	/// <summary>2. 4x4 Off-Roader — Rear Motor → Reducer (5:1) → Differential + independent suspension + front Ackermann.</summary>
	public static IReadOnlyList<InstanceSpec> CreateOffroad4x4(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var rwd = piY * new Quaternion(Vector3.Right, -Mathf.Pi / 2);
		const float yW = 0.75f;

		// Rear powered solid axle: Motor → Reducer (5:1) → Differential → Pipe2 half-shafts → Tire 3x2
		list.Add(Part(origin, 223, new Vector3(0, yW, 0.25f), rwd, MotorProps(220.0, 3200.0, tcs: false)));
		list.Add(Part(origin, 202, new Vector3(0, yW, 0.75f), rwd, ReducerProps(5.0, 6500.0)));
		list.Add(Part(origin, 201, new Vector3(0, yW, 1.25f), rwd, DiffProps(0.45, 6500.0)));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 324, new Vector3(side * 0.75f, yW, 1.25f), Shaft(side)));
			list.Add(Part(origin, 121, new Vector3(side * 1.75f, yW, 1.25f), Shaft(side)));
		}

		list.Add(Part(origin, 300, new Vector3(0, 1.125f, 0.50f), upright));
		list.Add(Part(origin, 303, new Vector3(0, 1.125f, 1.125f), upright));
		foreach (var side in new[] { -1, 1 })
			list.Add(Part(origin, 12, new Vector3(side * 0.50f, 1.50f, 1.125f), upright, SuspProps(18000, 1500)));

		// Front independent suspension + Ackermann steering + driven motors
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 12, new Vector3(side * 0.50f, 1.75f, -1.25f), upright, SuspProps(18000, 1500)));
			list.Add(Part(origin, 15, new Vector3(side * 0.50f, 1.25f, -1.25f), down, ServoProps(35.0, 2.5, 3.5, side)));
			list.Add(Part(origin, 0, new Vector3(side * 0.50f, 0.75f, -1.25f), upright));
			list.Add(Part(origin, 220, new Vector3(side * 1.00f, 0.75f, -1.25f), Shaft(side), MotorProps(side * 180.0, 420.0)));
			list.Add(Part(origin, 121, new Vector3(side * 1.75f, 0.75f, -1.25f), Shaft(side)));
		}

		list.Add(Part(origin, 303, new Vector3(0, 2.375f, 1.125f), upright));
		list.Add(Part(origin, 110, new Vector3(0, 2.625f, 0.00f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 3.05f, -0.25f), piY, SeatProps()));
		list.Add(Part(origin, 333, new Vector3(0, 2.675f, -1.375f), upright));
		list.Add(Part(origin, 339, new Vector3(0, 2.925f, -1.375f), upright));

		return list;
	}

	/// <summary>3. Sports Car — Dual front Ackermann servos, rear disc brakes (Space) and sport tires.</summary>
	public static IReadOnlyList<InstanceSpec> CreateSportsCar(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var rotY90 = new Quaternion(Vector3.Up, Mathf.Pi / 2);

		list.Add(Part(origin, 109, new Vector3(0, 2.375f, 0.00f), rotY90));
		list.Add(Part(origin, 14, new Vector3(0, 2.80f, 0.15f), piY, SeatProps()));
		list.Add(Part(origin, 329, new Vector3(0, 2.75f, -0.50f), upright));
		list.Add(Part(origin, 318, new Vector3(0, 2.625f, -1.00f), upright));
		list.Add(Part(origin, 321, new Vector3(0, 2.55f, 1.075f), upright));

		foreach (var side in new[] { -1, 1 })
		{
			var x = side * 0.50f;
			// Front steered + driven corner (balanced torque & damping prevents 4x-grip wheelspin without fake friction)
			list.Add(Part(origin, 12, new Vector3(x, 1.50f, -1.00f), upright, SuspProps(24000, 3200)));
			list.Add(Part(origin, 15, new Vector3(x, 1.00f, -1.00f), down, ServoProps(28.0, 2.0, 3.125, side)));
			list.Add(Part(origin, 0, new Vector3(x, 0.50f, -1.00f), upright));
			list.Add(Part(origin, 222, new Vector3(x + side * 0.50f, 0.50f, -1.00f), Shaft(side), MotorProps(side * 650.0, 750.0, tcs: true, tcsSlipLimit: 0.14)));
			list.Add(Part(origin, 124, new Vector3(x + side * 1.0625f, 0.50f, -1.00f), Shaft(side)));

			// Rear braked corner with real Disc Brake (206)
			list.Add(Part(origin, 12, new Vector3(x, 1.50f, 1.00f), upright, SuspProps(24000, 3200)));
			list.Add(Part(origin, 0, new Vector3(x, 1.00f, 1.00f), upright));
			list.Add(Part(origin, 0, new Vector3(x, 0.50f, 1.00f), upright));
			list.Add(Part(origin, 206, new Vector3(x + side * 0.39f, 0.50f, 1.00f), DiscRot(side), DiscBrakeProps(2500.0)));
			list.Add(Part(origin, 124, new Vector3(x + side * 0.9525f, 0.50f, 1.00f), Shaft(side)));
		}

		return list;
	}

	/// <summary>4. 6x6 Heavy Truck — Mid Motor→Gearbox(T/G)→Diff, rear Motor→Reducer→Diff, front steered axle.</summary>
	public static IReadOnlyList<InstanceSpec> CreateTruck6x6(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var rwd = piY * new Quaternion(Vector3.Right, -Mathf.Pi / 2);
		const float yW = 0.75f;

		// Mid axle: Motor → Gearbox (T/G) → Differential → dual tires
		list.Add(Part(origin, 224, new Vector3(0, yW, -0.75f), rwd, MotorProps(145.0, 6000.0, tcs: false)));
		list.Add(Part(origin, 200, new Vector3(0, yW, -0.25f), rwd, GearboxProps(3.2, 6500.0)));
		list.Add(Part(origin, 201, new Vector3(0, yW, 0.25f), rwd, DiffProps(0.35, 6500.0)));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 324, new Vector3(side * 0.75f, yW, 0.25f), Shaft(side)));
			list.Add(Part(origin, 125, new Vector3(side * 1.875f, yW, 0.25f), Shaft(side)));
		}

		// Rear axle: Motor → Reducer → Differential → dual tires
		list.Add(Part(origin, 224, new Vector3(0, yW, 1.00f), rwd, MotorProps(145.0, 6000.0, tcs: false)));
		list.Add(Part(origin, 202, new Vector3(0, yW, 1.50f), rwd, ReducerProps(3.5, 6500.0)));
		list.Add(Part(origin, 201, new Vector3(0, yW, 2.00f), rwd, DiffProps(0.35, 6500.0)));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 324, new Vector3(side * 0.75f, yW, 2.00f), Shaft(side)));
			list.Add(Part(origin, 125, new Vector3(side * 1.875f, yW, 2.00f), Shaft(side)));
		}

		// Heavy spine, cargo bed, cab and front steered axle
		list.Add(Part(origin, 302, new Vector3(0, 1.125f, 0.75f), upright));
		list.Add(Part(origin, 300, new Vector3(0, 1.375f, 1.25f), upright));
		list.Add(Part(origin, 109, new Vector3(0, 1.625f, 1.25f), upright));
		list.Add(Part(origin, 337, new Vector3(0, 2.00f, 1.50f), upright));

		list.Add(Part(origin, 301, new Vector3(0, 1.125f, -1.75f), upright));
		list.Add(Part(origin, 333, new Vector3(0, 1.125f, -2.875f), upright));
		list.Add(Part(origin, 300, new Vector3(0, 1.375f, -1.50f), upright));
		list.Add(Part(origin, 108, new Vector3(0, 1.625f, -1.50f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 2.05f, -1.25f), piY, SeatProps()));
		list.Add(Part(origin, 115, new Vector3(0, 2.25f, -2.00f), upright));

		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 15, new Vector3(side * 0.50f, 1.25f, -2.00f), down, ServoProps(30.0, 3.125, 3.5, side)));
			list.Add(Part(origin, 0, new Vector3(side * 0.50f, 0.75f, -2.00f), upright));
			list.Add(Part(origin, 221, new Vector3(side * 1.00f, 0.75f, -2.00f), Shaft(side), MotorProps(side * 145.0, 1000.0)));
			list.Add(Part(origin, 121, new Vector3(side * 1.75f, 0.75f, -2.00f), Shaft(side)));
		}

		return list;
	}

	/// <summary>5. Hydraulic Loader — Dual lift pistons (T/G), hinged bucket blade, rear steering and disc brakes.</summary>
	public static IReadOnlyList<InstanceSpec> CreateHydraulicLoader(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var vBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);
		var fwdNegZ = new Quaternion(Vector3.Right, -Mathf.Pi / 2);

		list.Add(Part(origin, 110, new Vector3(0, 2.625f, 0.00f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 3.05f, 0.25f), piY, SeatProps()));
		list.Add(Part(origin, 335, new Vector3(0, 2.50f, 1.50f), upright));

		// Dual hydraulic lift pistons + crossbar + articulated FreeHinge + moving Bucket Blade
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 0, new Vector3(side * 0.50f, 2.50f, -1.50f), upright));
			list.Add(Part(origin, 20, new Vector3(side * 0.50f, 3.00f, -1.50f), upright, PistonProps(3.0, 4.0, 14000.0, extKey: 85L, retKey: 74L)));
		}
		list.Add(Part(origin, 303, new Vector3(0, 3.375f, -1.50f), upright));
		list.Add(Part(origin, 16, new Vector3(0, 3.375f, -1.875f), fwdNegZ));
		list.Add(Part(origin, 322, new Vector3(0, 3.375f, -2.425f), upright));

		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var z = front * 1.00f;
			list.Add(Part(origin, 12, new Vector3(x, 1.75f, z), upright, SuspProps(24000, 2000)));
			if (front == 1)
			{
				list.Add(Part(origin, 15, new Vector3(x, 1.25f, z), down, ServoProps(30.0, 2.0, 3.78, side, invertDirection: true)));
				list.Add(Part(origin, 0, new Vector3(x, 0.75f, z), upright));
				list.Add(Part(origin, 206, new Vector3(x + side * 0.39f, 0.75f, z), DiscRot(side), DiscBrakeProps(4500.0)));
				list.Add(Part(origin, 121, new Vector3(x + side * 1.14f, 0.75f, z), Shaft(side)));
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 1.00f, z), vBeam));
				list.Add(Part(origin, 224, new Vector3(x + side * 0.50f, 0.75f, z), Shaft(side), MotorProps(side * 110.0, 3200.0)));
				list.Add(Part(origin, 121, new Vector3(x + side * 1.25f, 0.75f, z), Shaft(side)));
			}
		}

		return list;
	}

	/// <summary>6. Forklift — Hydraulic lift piston (T/G), linear slide mast guides, steering-rack side-shift (A/D).</summary>
	public static IReadOnlyList<InstanceSpec> CreateForklift(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var vBeam = new Quaternion(Vector3.Back, Mathf.Pi / 2);

		list.Add(Part(origin, 110, new Vector3(0, 2.375f, 0.00f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 2.80f, 0.25f), piY, SeatProps()));
		list.Add(Part(origin, 335, new Vector3(0, 2.25f, 1.50f), upright));

		// Vertical mast: central hydraulic Piston (20) + twin passive Linear Slide (209) guide rails
		list.Add(Part(origin, 0, new Vector3(0, 2.25f, -1.50f), upright));
		list.Add(Part(origin, 20, new Vector3(0, 2.75f, -1.50f), upright, PistonProps(4.0, 3.0, 14000.0, extKey: 85L, retKey: 74L)));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 0, new Vector3(side * 0.65f, 2.25f, -1.50f), upright));
			list.Add(Part(origin, 209, new Vector3(side * 0.65f, 2.75f, -1.50f), upright));
		}

		// Lifting carriage + isolated Steering Rack (210) side-shift + forward fork tines
		list.Add(Part(origin, 303, new Vector3(0, 3.125f, -1.50f), upright));
		list.Add(Part(origin, 300, new Vector3(-0.375f, 3.375f, -1.875f), upright));
		list.Add(Part(origin, 210, new Vector3(0, 3.375f, -2.625f), Shaft(1)));
		list.Add(Part(origin, 0, new Vector3(0.50f, 3.375f, -2.75f), upright));
		list.Add(Part(origin, 303, new Vector3(0, 3.375f, -3.125f), upright));
		foreach (var side in new[] { -1, 1 })
			list.Add(Part(origin, 300, new Vector3(side * 0.50f, 3.375f, -3.75f), upright));

		foreach (var side in new[] { -1, 1 })
		foreach (var front in new[] { -1, 1 })
		{
			var x = side * 0.75f;
			var z = front * 1.00f;
			list.Add(Part(origin, 12, new Vector3(x, 1.50f, z), upright, SuspProps(22000, 1800)));
			if (front == 1)
			{
				list.Add(Part(origin, 15, new Vector3(x, 1.00f, z), down, ServoProps(32.0, 2.0, 3.5, side, invertDirection: true)));
				list.Add(Part(origin, 0, new Vector3(x, 0.50f, z), upright));
			}
			else
			{
				list.Add(Part(origin, 100, new Vector3(x, 0.75f, z), vBeam));
			}
			list.Add(Part(origin, 223, new Vector3(x + side * 0.50f, 0.50f, z), Shaft(side), MotorProps(side * 120.0, 1800.0)));
			list.Add(Part(origin, 120, new Vector3(x + side * 1.00f, 0.50f, z), Shaft(side)));
		}

		return list;
	}

	/// <summary>7. Mechanical Trainer — Open chassis containing working, non-shorted examples of all Alpha 0.5.0 parts (200–210).</summary>
	public static IReadOnlyList<InstanceSpec> CreateMechanicalTrainer(Vector3 origin)
	{
		var list = new List<InstanceSpec>();
		var upright = Quaternion.Identity;
		var piY = new Quaternion(Vector3.Up, Mathf.Pi);
		var down = new Quaternion(Vector3.Right, Mathf.Pi);
		var fwdPosZ = new Quaternion(Vector3.Right, Mathf.Pi / 2);
		var rwd = piY * new Quaternion(Vector3.Right, -Mathf.Pi / 2);
		const float yD = 0.50f;

		// Primary RWD drivetrain: Motor → Clutch (205, R/F) → Gearbox (200, T/G) → Driveshaft (203) → Differential (201)
		list.Add(Part(origin, 221, new Vector3(0, yD, -1.50f), rwd, MotorProps(450.0, 1400.0, tcs: false)));
		list.Add(Part(origin, 205, new Vector3(0, yD, -1.00f), rwd, ClutchProps()));
		list.Add(Part(origin, 200, new Vector3(0, yD, -0.50f), rwd, GearboxProps(3.0, 4500.0)));
		list.Add(Part(origin, 203, new Vector3(0, yD, 0.25f), rwd));
		list.Add(Part(origin, 201, new Vector3(0, yD, 1.00f), rwd, DiffProps(0.20)));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 100, new Vector3(side * 0.75f, yD, 1.00f), upright));
			list.Add(Part(origin, 120, new Vector3(side * 1.50f, yD, 1.00f), Shaft(side)));
		}

		// Spine + open driver seat
		list.Add(Part(origin, 302, new Vector3(0, 0.875f, -0.25f), upright));
		list.Add(Part(origin, 300, new Vector3(0, 1.125f, -1.75f), upright));
		list.Add(Part(origin, 303, new Vector3(0, 1.375f, -2.00f), upright));
		foreach (var side in new[] { -1, 1 })
		{
			list.Add(Part(origin, 15, new Vector3(side * 0.50f, 1.00f, -2.00f), down, ServoProps(32.0, 3.0, 3.0, side)));
			list.Add(Part(origin, 0, new Vector3(side * 0.50f, 0.50f, -2.00f), upright));
			if (side == -1)
			{
				list.Add(Part(origin, 16, new Vector3(side * 1.00f, 0.50f, -2.00f), Shaft(side)));
				list.Add(Part(origin, 120, new Vector3(side * 1.50f, 0.50f, -2.00f), Shaft(side)));
			}
			else
			{
				list.Add(Part(origin, 206, new Vector3(side * 0.89f, 0.50f, -2.00f), DiscRot(side), DiscBrakeProps(3000.0)));
				list.Add(Part(origin, 120, new Vector3(side * 1.39f, 0.50f, -2.00f), Shaft(side)));
			}
		}

		list.Add(Part(origin, 308, new Vector3(0, 1.0625f, 0.00f), upright));
		list.Add(Part(origin, 14, new Vector3(0, 1.425f, 0.00f), piY, SeatProps()));

		// Rear showcase bay: Reducer (202), Longshaft (207), Angle Drive (204), Linear Slide (209), Ball Joint (208)
		list.Add(Part(origin, 303, new Vector3(0, 1.125f, 0.75f), upright));
		list.Add(Part(origin, 202, new Vector3(0, 1.50f, 0.75f), fwdPosZ, ReducerProps(4.0, 4000.0)));
		list.Add(Part(origin, 207, new Vector3(0, 1.50f, 2.00f), fwdPosZ));
		list.Add(Part(origin, 204, new Vector3(-0.65f, 1.50f, 0.75f), fwdPosZ));
		list.Add(Part(origin, 209, new Vector3(0.65f, 1.50f, 0.75f), upright));
		list.Add(Part(origin, 208, new Vector3(0, 0.875f, 1.50f), fwdPosZ));

		// Front showcase bar: Steering Rack (210, A/D), Piston (20, U/J), Suspension (12)
		list.Add(Part(origin, 210, new Vector3(0, 1.75f, -2.00f), upright));
		list.Add(Part(origin, 20, new Vector3(0.50f, 1.75f, -2.00f), upright, PistonProps(2.5, 3.0, 8000.0, extKey: 85L, retKey: 74L)));
		list.Add(Part(origin, 12, new Vector3(-0.50f, 1.75f, -2.00f), upright, SuspProps(15000, 1200)));

		return list;
	}

	/// <summary>
	///     Automatically builds an independent, conflict-free <see cref="VehicleControlProfile" /> for a preset vehicle
	///     and embeds it inside the Seat's <see cref="VehicleControlGroupStore.SeatPropertyName" /> property.
	/// </summary>
	public static IReadOnlyList<InstanceSpec> AttachDefaultControlGroups(string templateId, IReadOnlyList<InstanceSpec> parts)
	{
		var store = new VehicleControlGroupStore();
		const long bus = 0;

		var hasMotor = parts.Any(p => p.AssetId is 13 or >= 220 and <= 225 or >= 230 and <= 235);
		var hasSteer = parts.Any(p => p.AssetId is 15 or 210);
		var hasBrake = parts.Any(p => p.AssetId == 206);
		var hasGearbox = parts.Any(p => p.AssetId == 200);
		var hasClutch = parts.Any(p => p.AssetId == 205);
		var hasDiff = parts.Any(p => p.AssetId == 201);
		var pistonCount = parts.Count(p => p.AssetId == 20);

		if (hasMotor) store.CreateGroup(bus, "Gaz / Geri", ControlGroupKind.Throttle);
		if (hasSteer) store.CreateGroup(bus, "Direksiyon", ControlGroupKind.Steering);
		if (hasBrake) store.CreateGroup(bus, "Fren", ControlGroupKind.Brake);
		if (hasGearbox) store.CreateGroup(bus, "Vites", ControlGroupKind.GearShift);
		if (hasClutch) store.CreateGroup(bus, "Debriyaj", ControlGroupKind.Clutch);
		if (hasDiff) store.CreateGroup(bus, "Dif. Kilidi", ControlGroupKind.DiffLock);

		if (templateId == "hydraulic_loader" && pistonCount > 0)
			store.CreateGroup(bus, "Ana kol", ControlGroupKind.Hydraulic);
		else if (templateId == "forklift" && pistonCount > 0)
			store.CreateGroup(bus, "Kaldırma", ControlGroupKind.Hydraulic);
		else if (pistonCount > 0)
			store.CreateGroup(bus, "Hidrolik", ControlGroupKind.Hydraulic);

		var json = store.SerializeProfile(bus);
		if (json.Length == 0) return parts;

		var result = new List<InstanceSpec>(parts.Count);
		foreach (var part in parts)
		{
			if (part.AssetId == 14)
			{
				var props = new Dictionary();
				foreach (var kv in part.Properties) props[kv.Key] = kv.Value;
				props[VehicleControlGroupStore.SeatPropertyName] = json;
				result.Add(part with { Properties = props });
			}
			else
			{
				result.Add(part);
			}
		}
		return result;
	}
}
