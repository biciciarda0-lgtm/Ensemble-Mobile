using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using Godot;

namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

// The case takes the reaction. Ports are welded by the normal creation builder.
// No propagation through a graph, so a closed chain cannot recurse.
public partial class Transmission : AssetHandle, ISimulationTicked, IReplicatedState, ITelemetrySource, IDriveConstraint
{
	TelemetryPartKind ITelemetrySource.TelemetryKind => TelemetryPartKind.Transmission;

	void ITelemetrySource.ReadTelemetry(ref TelemetrySample sample)
	{
		sample.IntValue = Gear;
		sample.ValueA = InputRpm;
		sample.ValueB = OutputRpm;
		sample.ValueC = SecondRpm;
		sample.ValueD = InputTorqueNm;
		sample.ValueE = OutputTorqueNm;
	}
	private Assembly _case = null!, _input = null!, _output = null!;
	private Assembly? _second;
	private Vector3 _inAxis, _outAxis;
	private float _limit, _ratio, _efficiency, _engagement, _lock;
	private Key _plus, _minus;
	private bool _valid;
	private bool _upHeld, _downHeld;
	public static int ShiftGear(int current, bool up, bool down, ref bool upHeld, ref bool downHeld)
	{
		var step = up == down ? 0 : up && !upHeld ? 1 : down && !downHeld ? -1 : 0;
		upHeld = up;
		downHeld = down;
		return Math.Clamp(current + step, -1, 4);
	}
	private float _seedInput, _seedOutput, _seedRatio;
	private bool _seedReverse;
	public static float GearRatio(float first, int gear) => first * (gear switch
	{
		-1 => -1f, 0 => 0f, 1 => 1f, 2 => .65f, 3 => .45f, 4 => .32f, _ => 0f
	});
	public int Gear { get; private set; }
	int IReplicatedState.State
	{
		get => AssetId == 205 ? (int)MathF.Round(_engagement * 1000) : Gear;
		set
		{
			if (AssetId == 205) _engagement = Math.Clamp(value, 0, 1000) * .001f;
			else if (AssetId == 200) Gear = Math.Clamp(value, -1, 4);
		}
	}
	public float InputRpm { get; private set; }
	public float OutputRpm { get; private set; }
	public float SecondRpm { get; private set; }
	public float InputTorqueNm { get; private set; }
	public float OutputTorqueNm { get; private set; }

	protected override void OnInitialized()
	{
		if (!IsLive) return;
		_case = Assembly!;
		_input = Pieces[0].Assembly!;
		if (AssetId == 206)
		{
			_inAxis = _case.GlobalBasis.Inverse() * GlobalBasis.Y;
			_limit = GetNumberProperty("capacityNm", 0, 20000);
			_engagement = GetNumberProperty("engagement", 0, 1);
			_plus = GetKeyProperty("forwardKey");
			_valid = _case != _input;
			return;
		}
		_output = Pieces[1].Assembly!;
		if (Pieces.Count > 2) _second = Pieces[2].Assembly;
		if (_case == _input || _case == _output || _input == _output ||
			(_second != null && (_second == _input || _second == _output || _second == _case))) return;
		var inv = _case.GlobalBasis.Inverse();
		_inAxis = inv * GlobalBasis.Y;
		_outAxis = inv * (AssetId switch { 201 => GlobalBasis.X, 204 => (GlobalBasis.Y + GlobalBasis.X).Normalized(), _ => GlobalBasis.Y });
		_limit = GetNumberProperty("capacityNm", 0, 20000);
		_ratio = GetNumberProperty("ratio", .1f, 20);
		_efficiency = GetNumberProperty("efficiency", .1f, 1);
		_engagement = GetNumberProperty("engagement", 0, 1);
		_lock = GetNumberProperty("lockFactor", 0, 1);
		Gear = (int)GetNumberProperty("gear", -1, 4);
		_plus = GetKeyProperty("forwardKey");
		_minus = GetKeyProperty("reverseKey");
		_input.IsDrivePort = _output.IsDrivePort = true;
		if (_second != null) _second.IsDrivePort = true;
		_valid = true;
	}

	// Effective inverse inertia along a constraint gradient.
	private static float Response(Assembly a, Vector3 j) => j.Dot(a.GetInverseInertiaTensor() * j);

	public void Tick(in SimulationTick tick)
	{
		if (!_valid || !(tick.Delta > 0)) return;
		var dt = (float)tick.Delta;
		var basis = _case.State.Transform.Basis;
		var x = basis * _inAxis;
		var y = basis * _outAxis;
		var w = _case.State.AngularVelocity;
		var a = (_input.State.AngularVelocity - w).Dot(x);
		if (AssetId == 206)
		{
			var strength = _limit * (tick.Input.IsPressed(_plus) ? 1 : _engagement);
			var inv = Response(_case,x) + Response(_input,x);
			InputRpm = a * 60 / MathF.Tau;
			InputTorqueNm = Math.Clamp(-.4f * a / (dt * MathF.Max(inv,.00001f)), -strength, strength);
			if (float.IsFinite(InputTorqueNm)) { _input.AddTorque(x * InputTorqueNm); _case.AddTorque(-x * InputTorqueNm); }
			return;
		}
		var b = (_output.State.AngularVelocity - w).Dot(y);
		var c = _second == null ? b : (_second.State.AngularVelocity - w).Dot(y);
		InputRpm = a * 60 / MathF.Tau;
		OutputRpm = b * 60 / MathF.Tau;
		SecondRpm = c * 60 / MathF.Tau;
		// Warm start only consecutive powered ticks. Carry both sides, including the
		// loss direction, so a saturated row can remove its own contribution exactly.
		_seedRatio = tick.IsResuming ? 0 : _currentRatio;
		_seedInput = InputTorqueNm;
		_seedOutput = OutputTorqueNm;
		_seedReverse = _lastGain == _reverseGain;
		InputTorqueNm = OutputTorqueNm = 0;
		if (AssetId == 200)
			Gear = ShiftGear(Gear, tick.Input.IsPressed(_plus), tick.Input.IsPressed(_minus), ref _upHeld, ref _downHeld);
		if (AssetId == 205)
			_engagement = Math.Clamp(_engagement + dt * 2 * ((tick.Input.IsPressed(_plus) ? 1 : 0) - (tick.Input.IsPressed(_minus) ? 1 : 0)), 0, 1);
		_currentRatio = AssetId switch
		{
			203 or 205 or 207 => 1f,
			200 => GearRatio(_ratio, Gear),
			_ => _ratio
		};
		// Avoid an instantaneous full-load impulse after shifting or resuming.
		if (AssetId is 200 or 202)
		{
			if (tick.IsResuming || (_seedRatio != _currentRatio && AssetId == 200))
				_coupling = .25f;
			_coupling = MathF.Min(1f, _coupling + dt * 7.5f);
		}
	}

	private Vector3 _axisA, _axisB;
	private float _outResponse, _caseCross, _caseOut;
	private float _coupling = 1f;
	private float _currentRatio, _dt, _bias, _splitGain, _capacity, _gain, _lastGain, _forwardGain, _reverseGain, _lastTorqueDelta;
	float IDriveConstraint.LastTorqueDelta => _lastTorqueDelta;

	bool IDriveConstraint.PrepareDrive(float dt)
	{
		_gain = _lastGain = _bias = _splitGain = _lastTorqueDelta = 0;
		if (AssetId == 206) return false; // Tick already applied and recorded the brake.
		if (!_valid || _currentRatio == 0 || _engagement <= 0)
		{
			InputTorqueNm = OutputTorqueNm = 0;
			return false;
		}
		// Leave tiny idle shaft jitter to Jolt. Re-evaluate every tick.
		if (MathF.Abs(InputRpm) < .1f && MathF.Abs(OutputRpm) < .1f &&
		    MathF.Abs(SecondRpm) < .1f && _input.Torque == Vector3.Zero &&
		    _output.Torque == Vector3.Zero && _case.Torque == Vector3.Zero &&
		    (_second is null || _second.Torque == Vector3.Zero) &&
		    !_input.Creation.DriveRequested(_input.ControlGroup)) return false;
		if (!_input.Creation.DriveRequested(_input.ControlGroup) && _input.Sleeping && _output.Sleeping && (_second is null || _second.Sleeping) && _case.Sleeping)
			return false;
		_dt = dt;
		_capacity = _limit * _engagement * _coupling;
		_input.PrepareRotor();
		_output.PrepareRotor();
		_second?.PrepareRotor();
		_case.PrepareRotor();
		var basis = _case.State.Transform.Basis;
		_axisA = (basis * _inAxis).Normalized();
		_axisB = (basis * _outAxis).Normalized();
		var ib = _axisB.Dot(_output.Response(_axisB));
		if (_second != null)
		{
			var total = ib + _axisB.Dot(_second.Response(_axisB));
			if (total > 1e-7f) _splitGain = 1f / (dt * total);
			ib = .25f * total;
		}
		// Relative velocity uses the geometric ratio. Only the torque lever includes loss.
		var r = _currentRatio;
		_outResponse = ib;
		_caseCross = _axisB.Dot(_case.Response(_axisA));
		_caseOut = _axisB.Dot(_case.Response(_axisB));
		var input = _axisA.Dot(_input.Response(_axisA));
		var caseAxis = _axisA - r * _axisB;
		float Gain(float lever)
		{
			var response = input + r * lever * ib + caseAxis.Dot(_case.Response(_axisA - lever * _axisB));
			return response > 1e-7f ? 1f / (dt * response) : 0f;
		}
		_gain = _lastGain = _forwardGain = Gain(r * _efficiency);
		_reverseGain = Gain(r / _efficiency);
		if (_input.Creation.DriveRequested(_input.ControlGroup) && _seedRatio == r && _seedInput != 0 &&
		    _forwardGain > 0 && _reverseGain > 0 && _capacity > 0)
		{
			var fraction = MathF.Min(.8f, _capacity / MathF.Abs(_seedInput));
			InputTorqueNm = _seedInput * fraction;
			OutputTorqueNm = _seedOutput * fraction;
			_gain = _lastGain = _seedReverse ? _reverseGain : _forwardGain;
			_input.AddTorque(_axisA * InputTorqueNm);
			_case.AddTorque(-_axisA * InputTorqueNm - _axisB * OutputTorqueNm);
			var output = _axisB * OutputTorqueNm;
			if (_second == null) _output.AddTorque(output);
			else { _output.AddTorque(output * .5f); _second.AddTorque(output * .5f); }
		}
		return _gain > 0;
	}

	// A powered chain can be very ill-conditioned: a tiny rotor between two
	// massive wheels consumes almost all the scalar Gauss-Seidel correction.
	// Seed a distributed impulse along an unbranched path. The scalar rows
	// still solve slip, differential bias, backdrive and capacity every tick.
	internal Assembly InputRotor => _input;
	internal Assembly OutputRotor => _output;
	internal Assembly Housing => _case;
	internal bool Split => _second != null;
	internal Vector3 AxisIn => _axisA;
	internal Vector3 AxisOut => _axisB;
	internal float Ratio => _currentRatio;
	internal float Lever => _currentRatio * _efficiency;
	internal float Capacity => _capacity;
	internal float OutputResponse => _outResponse;
	internal float RelativeOutput
	{
		get
		{
			var speed = _output.PredictedSpin(_dt);
			if (_second != null) speed = (speed + _second.PredictedSpin(_dt)) * .5f;
			return (speed - _case.PredictedSpin(_dt)).Dot(_axisB);
		}
	}
	internal void SeedForward(float input)
	{
		var output = input * Lever;
		var da = -input - InputTorqueNm;
		var db = output - OutputTorqueNm;
		_input.AddTorque(_axisA * da);
		_case.AddTorque(-_axisA * da - _axisB * db);
		if (_second == null) _output.AddTorque(_axisB * db);
		else
		{
			_output.AddTorque(_axisB * (.5f * db));
			_second.AddTorque(_axisB * (.5f * db));
		}
		InputTorqueNm = -input;
		OutputTorqueNm = output;
		_lastGain = _gain = _forwardGain;
	}

	void IDriveConstraint.SolveDrive()
	{
		if (_gain == 0) return;
		var w = _case.PredictedSpin(_dt);
		var a = (_input.PredictedSpin(_dt) - w).Dot(_axisA);
		var b = (_output.PredictedSpin(_dt) - w).Dot(_axisB);
		var c = _second == null ? b : (_second.PredictedSpin(_dt) - w).Dot(_axisB);
		var slip = a - _currentRatio * ((b+c) * .5f);
		// Remove this row's previous contribution using the exact gain active when it was applied.
		// Prevents RPM chatter when switching between forward and reverse efficiency branches.
		var prevGain = _lastGain > 0 ? _lastGain : _gain;
		var freeSlip = slip - InputTorqueNm / prevGain;
		// Remove the previous row impulse from relative output speed (b - w_case) with exact sign.
		// Verified numerically: err = 0.000000 against pre-row (w_out0 - w_case0).
		var freeOutput = .5f * (b + c) - _dt *
			((_outResponse + _caseOut) * OutputTorqueNm + _caseCross * InputTorqueNm);
		if (!float.IsFinite(freeSlip) || !float.IsFinite(freeOutput)) return;
		var reverse = freeSlip * _currentRatio * freeOutput < 0;
		var nextGain = reverse ? _reverseGain : _forwardGain;
		if (nextGain == 0) return;
		_gain = _lastGain = nextGain;
		var torque = Math.Clamp(freeSlip * nextGain, -_capacity, _capacity);
		if (!float.IsFinite(torque)) return;
		var change = torque + InputTorqueNm;
		var output = torque * _currentRatio * (reverse ? 1f / _efficiency : _efficiency);
		var outputChange = output - OutputTorqueNm;
		var maxDelta = MathF.Max(MathF.Abs(change), MathF.Abs(outputChange));
		InputTorqueNm = -torque;
		OutputTorqueNm = output;
		_input.AddTorque(-_axisA * change);
		_case.AddTorque(_axisA * change - _axisB * outputChange);
		if (_second == null) _output.AddTorque(_axisB * outputChange);
		else
		{
			var half = _axisB * (.5f * outputChange);
			_output.AddTorque(half);
			_second.AddTorque(half);
			if (_splitGain != 0 && _lock != 0)
			{
				var diff = (_output.PredictedSpin(_dt) - _second.PredictedSpin(_dt)).Dot(_axisB);
				var biasLimit = _limit * _lock;
				var next = Math.Clamp(_bias + diff * _splitGain, -biasLimit, biasLimit);
				if (float.IsFinite(next))
				{
					var biasDelta = next - _bias;
					_output.AddTorque(_axisB * -biasDelta);
					_second.AddTorque(_axisB * biasDelta);
					_bias = next;
					maxDelta = MathF.Max(maxDelta, MathF.Abs(biasDelta));
				}
			}
		}
		_lastTorqueDelta = maxDelta;
	}
}
