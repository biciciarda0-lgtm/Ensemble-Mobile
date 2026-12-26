using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.World;
using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _guide;
	private int _lesson;
	private AudioStreamPlayer? _jetSound;
	private AudioStreamPlayer? _ambientWindSound;
	private AudioStreamPlayer3D? _driveSound;
	private AudioStreamPlayer3D? _surfaceSound;
	private AudioStreamPlayer3D? _brakeSound;
	private CpuParticles3D? _dustParticles;
	private StandardMaterial3D? _dustMaterial;
	private float _soundLevel;
	private float _ambientLevel;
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

		_soundLevel = Math.Clamp(UserData.GetValue(Section,"mechanical_volume",.38f).AsSingle(),0,1);
		AddSliderRow(settings,L("Mekanik ses","Mechanical audio"),0,1,.05,_soundLevel, value =>
		{
			_soundLevel=(float)value;
			UserData.SetValue(Section,"mechanical_volume",_soundLevel);
		});

		_ambientLevel = Math.Clamp(UserData.GetValue(Section,"ambient_volume",.32f).AsSingle(),0,1);
		AddSliderRow(settings,L("Çevre sesi","Environment audio"),0,1,.05,_ambientLevel, value =>
		{
			_ambientLevel=(float)value;
			UserData.SetValue(Section,"ambient_volume",_ambientLevel);
			if (_ambientLevel <= 0.001f) _ambientWindSound?.Stop();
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

		var perfBtn = MakeButton(L("Performans paneli (F3)", "Perf overlay (F3)"), 240, 52, ButtonBg);
		perfBtn.Pressed += () =>
		{
			var overlay = GetTree().CurrentScene?.FindChild("PerfOverlay", true, false);
			if (overlay is not null && overlay.HasMethod("toggle_overlay"))
				overlay.Call("toggle_overlay");
		};
		settings.AddChild(perfBtn);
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

	// Seamless, original procedural audio loops (no external downloads, zero per-frame allocations).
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

	private static AudioStreamWav AmbientWindLoop()
	{
		const int rate = 16000;
		const int length = rate * 2;
		var bytes = new byte[length * 2];
		var rng = new Random(505);
		var low = 0f;
		for (var i = 0; i < length; i++)
		{
			var t = (float)i / length;
			var breeze = 0.55f + 0.45f * MathF.Sin(MathF.Tau * t * 1.0f);
			low += 0.045f * ((rng.NextSingle() * 2f - 1f) - low);
			var sample = Math.Clamp(low * 2.2f * breeze, -0.9f, 0.9f);
			var pcm = (short)(sample * 14000);
			bytes[2 * i] = (byte)pcm;
			bytes[2 * i + 1] = (byte)(pcm >> 8);
		}
		return new AudioStreamWav
		{
			Format = AudioStreamWav.FormatEnum.Format16Bits,
			MixRate = rate,
			Data = bytes,
			LoopMode = AudioStreamWav.LoopModeEnum.Forward,
			LoopEnd = length
		};
	}

	private void EnsureDustParticles()
	{
		if (_dustParticles is not null || Main.IsHeadlessServer) return;
		var mesh = new BoxMesh { Size = new Vector3(0.20f, 0.20f, 0.20f) };
		_dustMaterial = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			AlbedoColor = new Color(0.68f, 0.56f, 0.40f, 0.45f),
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha
		};
		mesh.Material = _dustMaterial;
		_dustParticles = new CpuParticles3D
		{
			Name = "SurfaceDustFX",
			Mesh = mesh,
			Amount = 18,
			Lifetime = 0.55,
			Emitting = false,
			Spread = 38f,
			InitialVelocityMin = 0.9f,
			InitialVelocityMax = 2.4f,
			Gravity = new Vector3(0, -1.4f, 0),
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_dustParticles);
	}

	private void UpdateAmbientAudio(Vector3 playerPos)
	{
		if (_ambientLevel <= 0.001f)
		{
			_ambientWindSound?.Stop();
			return;
		}
		if (_ambientWindSound is null)
		{
			_ambientWindSound = new AudioStreamPlayer { Stream = AmbientWindLoop() };
			AddChild(_ambientWindSound);
		}

		var localPos = WorldSurfaceQuery.ToLocal(playerPos);
		var biome = WorldSurfaceQuery.GetBiome(playerPos);
		var altBoost = Math.Clamp(localPos.Y / 90f, 0f, 0.7f);
		var biomePitch = biome switch
		{
			WorldBiomeKind.Forest => 0.78f,
			WorldBiomeKind.Mountains => 1.18f + altBoost * 0.25f,
			WorldBiomeKind.Desert => 1.05f,
			WorldBiomeKind.LakeOrRiver => 0.72f,
			_ => 0.90f
		};
		var gain = _ambientLevel * (0.38f + altBoost * 0.45f + (biome == WorldBiomeKind.Forest ? 0.16f : 0f));
		_ambientWindSound.PitchScale = biomePitch;
		_ambientWindSound.VolumeDb = Mathf.LinearToDb(Math.Clamp(gain, 0.02f, 1f)) - 14f;
		if (!_ambientWindSound.Playing) _ambientWindSound.Play();
	}

	private void AudioTick(double delta)
	{
		_soundClock += delta;
		if (_soundClock < .08 || Main.IsHeadlessServer) return;
		_soundClock=0;

		if (PlayerManager.Instance?.LocalHandle is { } localPlayer)
			UpdateAmbientAudio(localPlayer.Body.GlobalPosition);

		if (TouchInput.Flying && _soundLevel > 0)
		{
			if (_jetSound == null) { _jetSound=new AudioStreamPlayer { Stream=Loop(false) }; AddChild(_jetSound); }
			_jetSound.VolumeDb=Mathf.LinearToDb(_soundLevel)-9;
			_jetSound.PitchScale=TouchInput.JumpPressed ? 1.24f : .87f;
			if (!_jetSound.Playing) _jetSound.Play();
		}
		else _jetSound?.Stop();

		var peak=.5f;
		var peakAssetId = MotorProfiles.LegacyMotorId;
		var peakRpmRatio = 0f;
		var source=Vector3.Zero;
		var vehicleSpeed = 0f;
		if (_soundLevel>0 && ToolCommon.LocalHandle?.Creation is { } live && PlayerManager.Instance?.LocalHandle is { } player)
		{
			foreach (var part in live.Buses.Keys)
			{
				var assetId = part.Instance.Asset.Id;
				if (!part.IsIntact || !MotorProfiles.IsMotorAsset(assetId) || part.Pieces.Count==0 || part.Pieces[0].Assembly is not { } head ||
				    part.Assembly is not { } body || body.GlobalPosition.DistanceSquaredTo(player.Body.GlobalPosition)>900) continue;
				var spin=(head.AngularVelocity-body.AngularVelocity).Length();
				if (spin>peak)
				{
					peak=spin;
					peakAssetId = assetId;
					var rpm = spin * 60f / MathF.Tau;
					var refRpm = (float)(MotorProfiles.Get(assetId)?.DefaultRpm ?? 200.0);
					peakRpmRatio = refRpm > 1f ? rpm / refRpm : 0f;
					source=body.GlobalPosition;
					vehicleSpeed=body.LinearVelocity.Length();
				}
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
			_driveSound=new AudioStreamPlayer3D { Stream=Loop(true), MaxDistance=36, UnitSize=4 };
			AddChild(_driveSound);
		}
		_driveSound.GlobalPosition=source;
		_driveSound.PitchScale=Math.Clamp(MotorProfiles.GetPitchScale(peakAssetId, peakRpmRatio), 0.45f, 3.0f);
		_driveSound.VolumeDb=Mathf.LinearToDb(_soundLevel)-11;
		if (!_driveSound.Playing) _driveSound.Play();

		// Surface-aware rolling audio and dust strictly gated by real movement speed (> 1.2 m/s)
		if (_vehicleFxEnabled && vehicleSpeed > 1.2f)
		{
			var surface = WorldSurfaceQuery.GetSurface(source);
			if (_surfaceSound == null)
			{
				_surfaceSound = new AudioStreamPlayer3D { Stream = Loop(false), MaxDistance = 28, UnitSize = 3 };
				AddChild(_surfaceSound);
			}
			_surfaceSound.GlobalPosition = source;
			_surfaceSound.PitchScale = Math.Clamp(WorldSurfaceQuery.GetSurfaceAudioPitch(surface) * (0.75f + vehicleSpeed * 0.03f), 0.6f, 2.2f);
			_surfaceSound.VolumeDb = Mathf.LinearToDb(_soundLevel * Math.Clamp(vehicleSpeed / 18f, 0.1f, 0.65f)) - 14;
			if (!_surfaceSound.Playing) _surfaceSound.Play();

			if (WorldSurfaceQuery.ProducesDust(surface))
			{
				EnsureDustParticles();
				if (_dustMaterial is not null)
					_dustMaterial.AlbedoColor = WorldSurfaceQuery.GetDustColor(surface);
				if (_dustParticles is not null)
				{
					_dustParticles.GlobalPosition = source - new Vector3(0, 0.35f, 0);
					_dustParticles.Emitting = true;
				}
			}
			else if (_dustParticles is not null)
			{
				_dustParticles.Emitting = false;
			}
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
				_brakeSound = new AudioStreamPlayer3D { Stream = Loop(false), MaxDistance = 24, UnitSize = 3 };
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
