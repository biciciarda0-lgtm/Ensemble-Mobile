using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _guide;
	private int _lesson;
	private AudioStreamPlayer? _jetSound;
	private AudioStreamPlayer3D? _driveSound;
	private AudioStreamPlayer3D? _surfaceSound;
	private AudioStreamPlayer3D? _brakeSound;
	private CpuParticles3D? _dustParticles;
	private float _soundLevel;
	private bool _vehicleFxEnabled = true;
	private double _soundClock;
	private float _prevSpeed;

	private void BuildFeedback(Control parent, VBoxContainer settings)
	{
		var help = MakeButton(L("Hızlı rehber","Quick guide"),220,58,ButtonBg);
		_guideStart = help;
		settings.AddChild(help);
		_guide = MakeButton("",620,64,ButtonBg);
		parent.AddChild(_guide);
		_guide.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		_guide.OffsetLeft=-310; _guide.OffsetRight=310; _guide.OffsetTop=96; _guide.OffsetBottom=160;
		_guide.Visible=false;
		help.Pressed += () => { SetPauseVisible(false); _lesson=0; NextHint(); };
		_guide.Pressed += NextHint;
		_soundLevel=Math.Clamp(UserData.GetValue(Section,"mechanical_volume",.38f).AsSingle(),0,1);
		AddSliderRow(settings,L("Mekanik ses","Mechanical audio"),0,1,.05,_soundLevel, value =>
		{
			_soundLevel=(float)value;
			UserData.SetValue(Section,"mechanical_volume",_soundLevel);
		});
		_vehicleFxEnabled = UserData.GetValue(Section, "vehicle_fx", true).AsBool();
		var fxToggle = new CheckButton
		{
			Text = L("Yüzey sesi, fren ve toz efekti", "Surface audio, brake & dust FX"),
			ButtonPressed = _vehicleFxEnabled,
			CustomMinimumSize = new Vector2(0, 52)
		};
		fxToggle.Toggled += on =>
		{
			_vehicleFxEnabled = on;
			UserData.SetValue(Section, "vehicle_fx", on);
			if (!on && _dustParticles is not null) _dustParticles.Emitting = false;
			if (!on) { _surfaceSound?.Stop(); _brakeSound?.Stop(); }
		};
		settings.AddChild(fxToggle);
	}

	private void NextHint()
	{
		if (_guide == null) return;
		_guide.Text = _lesson++ switch {
			0 => L("Sol çubukla yürü • sağ tarafı kaydır   ›","Move left • swipe right to look   ›"),
			1 => L("Alan seç • çantadan blok al   ›","Claim a plot • pick a part in the bag   ›"),
			2 => L("Nişan al • küple ekle, çöple sil   ›","Aim • place with cube, remove with bin   ›"),
			3 => L("Motor miline tekerlek tak   ›","Place a wheel on a motor shaft   ›"),
			4 => L("Kablo • koltuk seç, kanal seç, motora bağla   ›","Wire • seat, channel, then motor   ›"),
			5 => L("Başlat • koltuğa yaklaş, sağdan gaz ver   ›","Play • approach seat, accelerate on right   ›"),
			6 => L("Uçuş için zıplamaya çift dokun   ×","Double tap jump for flight   ×"),
			_ => ""
		};
		_guide.Visible = _guide.Text.Length > 0;
	}

	// One-second seamless, original non-musical loops. No asset downloads or per-frame buffers.
	private static AudioStreamWav Loop(bool motor)
	{
		const int rate=16000;
		var bytes=new byte[rate*2];
		var rng=new Random(41);
		var noise=0f;
		for (var i=0;i<rate;i++)
		{
			var phase=MathF.Tau*i/rate;
			noise += .33f*(rng.NextSingle()*2-1-noise);
			var sample=motor ? .45f*MathF.Sin(phase*64)+.2f*MathF.Sin(phase*128)+noise*.22f : noise;
			var pcm=(short)(sample*16000);
			bytes[2*i]=(byte)pcm;
			bytes[2*i+1]=(byte)(pcm>>8);
		}
		return new AudioStreamWav { Format=AudioStreamWav.FormatEnum.Format16Bits, MixRate=rate,
			Data=bytes, LoopMode=AudioStreamWav.LoopModeEnum.Forward, LoopEnd=rate };
	}

	private static float SurfacePitch(Vector3 pos)
	{
		if (MathF.Abs(pos.X) < 65f && pos.Z > 28f && pos.Z < 88f) return 0.92f; // concrete
		if (MathF.Abs(pos.X) < 90f && pos.Z > -121f && pos.Z < -99f) return 1.18f; // dirt
		return 1.03f; // grass
	}

	private static bool IsDirtZone(Vector3 pos) =>
		MathF.Abs(pos.X) < 90f && pos.Z > -121f && pos.Z < -99f;

	private void EnsureDustParticles()
	{
		if (_dustParticles is not null || Main.IsHeadlessServer) return;
		var mesh = new BoxMesh { Size = new Vector3(0.18f, 0.18f, 0.18f) };
		mesh.Material = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			AlbedoColor = new Color(0.68f, 0.56f, 0.40f, 0.45f),
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha
		};
		_dustParticles = new CpuParticles3D
		{
			Name = "DirtDustFX",
			Mesh = mesh,
			Amount = 16,
			Lifetime = 0.55,
			Emitting = false,
			Spread = 35f,
			InitialVelocityMin = 0.8f,
			InitialVelocityMax = 2.2f,
			Gravity = new Vector3(0, -1.5f, 0),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_dustParticles);
	}

	private void AudioTick(double delta)
	{
		_soundClock += delta;
		if (_soundClock < .08 || Main.IsHeadlessServer) return;
		_soundClock=0;
		if (TouchInput.Flying && _soundLevel > 0)
		{
			if (_jetSound == null) { _jetSound=new AudioStreamPlayer { Stream=Loop(false) }; AddChild(_jetSound); }
			_jetSound.VolumeDb=Mathf.LinearToDb(_soundLevel)-9;
			_jetSound.PitchScale=TouchInput.JumpPressed ? 1.24f : .87f;
			if (!_jetSound.Playing) _jetSound.Play();
		}
		else _jetSound?.Stop();

		var peak=.5f;
		var source=Vector3.Zero;
		var vehicleSpeed = 0f;
		if (_soundLevel>0 && ToolCommon.LocalHandle?.Creation is { } live && PlayerManager.Instance?.LocalHandle is { } player)
		{
			foreach (var part in live.Buses.Keys)
			{
				if (!part.IsIntact || part.Instance.Asset.Id != 13 || part.Pieces.Count==0 || part.Pieces[0].Assembly is not { } head ||
				    part.Assembly is not { } body || body.GlobalPosition.DistanceSquaredTo(player.Body.GlobalPosition)>900) continue;
				var spin=(head.AngularVelocity-body.AngularVelocity).Length();
				if (spin>peak) { peak=spin; source=body.GlobalPosition; vehicleSpeed=body.LinearVelocity.Length(); }
			}
		}

		if (peak <= .5f)
		{
			_driveSound?.Stop();
			_surfaceSound?.Stop();
			_brakeSound?.Stop();
			if (_dustParticles is not null) _dustParticles.Emitting = false;
			_prevSpeed = 0f;
			return;
		}

		if (_driveSound == null)
		{
			_driveSound=new AudioStreamPlayer3D { Stream=Loop(true), MaxDistance=30, UnitSize=4 };
			AddChild(_driveSound);
		}
		_driveSound.GlobalPosition=source;
		_driveSound.PitchScale=Math.Clamp(.6f+peak*.055f,.6f,3f);
		_driveSound.VolumeDb=Mathf.LinearToDb(_soundLevel)-11;
		if (!_driveSound.Playing) _driveSound.Play();

		if (_vehicleFxEnabled && vehicleSpeed > 1.2f)
		{
			if (_surfaceSound == null)
			{
				_surfaceSound = new AudioStreamPlayer3D { Stream = Loop(false), MaxDistance = 24, UnitSize = 3 };
				AddChild(_surfaceSound);
			}
			_surfaceSound.GlobalPosition = source;
			_surfaceSound.PitchScale = Math.Clamp(SurfacePitch(source) * (0.75f + vehicleSpeed * 0.03f), 0.6f, 2.2f);
			_surfaceSound.VolumeDb = Mathf.LinearToDb(_soundLevel * Math.Clamp(vehicleSpeed / 18f, 0.1f, 0.65f)) - 14;
			if (!_surfaceSound.Playing) _surfaceSound.Play();

			if (IsDirtZone(source))
			{
				EnsureDustParticles();
				if (_dustParticles is not null)
				{
					_dustParticles.GlobalPosition = source - new Vector3(0, 0.35f, 0);
					_dustParticles.Emitting = true;
				}
			}
			else if (_dustParticles is not null) _dustParticles.Emitting = false;
		}
		else
		{
			_surfaceSound?.Stop();
			if (_dustParticles is not null) _dustParticles.Emitting = false;
		}

		var decel = (_prevSpeed - vehicleSpeed) / 0.08f;
		_prevSpeed = vehicleSpeed;
		if (_vehicleFxEnabled && decel > 6.5f && vehicleSpeed > 0.8f)
		{
			if (_brakeSound == null)
			{
				_brakeSound = new AudioStreamPlayer3D { Stream = Loop(false), MaxDistance = 20, UnitSize = 3 };
				AddChild(_brakeSound);
			}
			_brakeSound.GlobalPosition = source;
			_brakeSound.PitchScale = 1.85f;
			_brakeSound.VolumeDb = Mathf.LinearToDb(_soundLevel) - 16;
			if (!_brakeSound.Playing) _brakeSound.Play();
		}
		else _brakeSound?.Stop();
	}
}
