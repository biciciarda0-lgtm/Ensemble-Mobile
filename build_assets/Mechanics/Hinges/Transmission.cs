using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using Godot;

namespace EnsembleRoot.BuildAssets.Mechanics.Hinges;

// The case takes the reaction. Ports are welded by the normal creation builder.
// No propagation through a graph, so a closed chain cannot recurse.
public partial class Transmission : AssetHandle, ISimulationTicked, IReplicatedState, ITelemetrySource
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
		InputTorqueNm = OutputTorqueNm = 0;
		if (AssetId == 200 && !tick.IsResuming)
			Gear = Math.Clamp(Gear + (tick.IsJustPressed(_plus) ? 1 : 0) - (tick.IsJustPressed(_minus) ? 1 : 0), -1, 4);
		if (AssetId == 205)
			_engagement = Math.Clamp(_engagement + dt * 2 * ((tick.Input.IsPressed(_plus) ? 1 : 0) - (tick.Input.IsPressed(_minus) ? 1 : 0)), 0, 1);
		var ratio = AssetId == 205 ? 1f : AssetId == 200 ? _ratio * (Gear switch { -1 => -1f, 0 => 0f, 2 => .65f, 3 => .45f, 4 => .32f, _ => 1f }) : _ratio;
		if (ratio == 0) return;
		var avg = (b + c) * .5f;
		var slip = a - ratio * avg;
		// Loss always opposes energy flow, including back-drive. Limit the step
		// by both relative speed and work so a reversal cannot inject energy.
		var k = ratio * (slip * avg * ratio > 0 ? _efficiency : 1);
		var reaction = x - k * y;
		var ib = Response(_output, y);
		var ic = _second == null ? 0 : Response(_second, y);
		var denom = Response(_input, x) + k*k*(_second == null ? ib : .25f*(ib+ic)) + Response(_case, reaction);
		var capacity = _limit * _engagement;
		// Dissipate some slip each step. Bound impulses even with a frozen case.
		var torque = Math.Clamp(.22f * slip / (dt * MathF.Max(denom, .00001f)), -capacity, capacity);
		if (!float.IsFinite(torque)) return;
		InputTorqueNm = -torque;
		OutputTorqueNm = torque * k;
		_input.AddTorque(-x * torque);
		_case.AddTorque(reaction * torque);
		if (_second == null) _output.AddTorque(y * OutputTorqueNm);
		else
		{
			var bias = Math.Clamp(.25f * (b-c) / (dt * MathF.Max(.00001f, ib+ic)), -_limit*_lock, _limit*_lock);
			_output.AddTorque(y * (OutputTorqueNm*.5f - bias));
			_second.AddTorque(y * (OutputTorqueNm*.5f + bias));
		}
	}
}
