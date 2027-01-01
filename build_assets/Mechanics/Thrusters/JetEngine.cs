using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using Godot;

namespace EnsembleRoot.BuildAssets.Mechanics.Thrusters;

public partial class JetEngine : AssetHandle, ISimulationTicked, IReplicatedState
{
	private Key _forward, _cut;
	private float _spool, _force, _response;
	private bool _flooded;
	private Transform3D _mount;
	private Node3D? _flame;
	private AudioStreamPlayer3D? _audio;
	private static AudioStreamWav? _noise;

	public int State
	{
		get => (int)MathF.Round(_spool * 100);
		set => SetSpool(Math.Clamp(value, 0, 100) * .01f);
	}

	public static float Advance(float power, bool throttle, bool cut, bool wet, float dt) =>
		wet ? 0f : Mathf.MoveToward(power, throttle && !cut ? 1f : 0f, dt * (cut ? 10f : 3f));

	protected override void OnInitialized()
	{
		if (!IsLive) return;
		_forward = GetKeyProperty("powerUpKey");
		_cut = GetKeyProperty("powerDownKey");
		_force = GetNumberProperty("maxForce", 0, AssetId == 240 ? 900 : AssetId == 241 ? 4200 : 14000);
		_response = AssetId == 240 ? 1.25f : AssetId == 241 ? 1f : .75f;
		_mount = Assembly!.GlobalTransform.AffineInverse() * GlobalTransform;
		if (Main.IsHeadlessServer || DisplayServer.GetName() == "headless") return;
		_flame = GetNode<Node3D>("Plume");
		_audio = new AudioStreamPlayer3D { Stream = Noise(), MaxDistance = 48, UnitSize = 4 };
		AddChild(_audio);
	}

	private static AudioStreamWav Noise()
	{
		if (_noise != null && IsInstanceValid(_noise)) return _noise;
		var random = new Random(65);
		var bytes = new byte[22050];
		float value = 0;
		for (var i = 0; i < bytes.Length; i++)
		{
			value = .76f * value + .24f * (2 * random.NextSingle() - 1);
			bytes[i] = unchecked((byte)(sbyte)(value * 118));
		}
		return _noise = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format8Bits,
			MixRate = 22050, Data = bytes, LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopEnd = bytes.Length };
	}

	private void SetSpool(float power)
	{
		if (_spool == power) return;
		_spool = power;
		if (_flame == null || _audio == null) return;
		_flame.Visible = power > .01f;
		_flame.Scale = new Vector3(1, 1, Math.Max(.01f, power));
		if (!_flame.Visible) { _audio.Stop(); return; }
		_audio.VolumeDb = -21 + power * 12;
		_audio.PitchScale = .7f + .6f * power;
		if (!_audio.Playing) _audio.Play();
	}

	public void Tick(in SimulationTick tick)
	{
		var pose = Assembly!.State.Transform * _mount;
		_flooded = WaterPhysics.Flooded(pose.Origin.Y, WaterPhysics.Height, _flooded);
		SetSpool(Advance(_spool, tick.Input.IsPressed(_forward), tick.Input.IsPressed(_cut), _flooded, (float)tick.Delta * _response));
		if (_spool > 0)
		{
			var axis = -pose.Basis.Z.Normalized();
			var forward = Math.Max(0f,Assembly.State.LinearVelocity.Dot(axis));
			var reference = AssetId == 240 ? 52f : AssetId == 241 ? 95f : 132f;
			var efficiency = 1f / (1f + forward * forward / (reference * reference));
			Assembly.AddForce(axis * (_spool * _force * efficiency * Assembly.JetEfficiency()), pose.Origin);
		}
	}
}
