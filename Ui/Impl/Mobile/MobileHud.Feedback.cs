using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Plots;
using EnsembleRoot.BuildAssets.Mechanics.Hinges;
using EnsembleRoot.Scripts.World;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _guide;
	private int _lesson;

	private AudioStreamPlayer? _ambientWindSound;
	private const int MaxMotorVoices = 4;
	private const float MaxMotorAudioDistanceSq = 48f * 48f;

	private readonly struct MotorCandidate
	{
		public readonly ulong MotorId;
		public readonly ulong PlotId;
		public readonly int ControlGroup;
		public readonly int AssetId;
		public readonly float RpmRatio;
		public readonly float LoadFactor;
		public readonly float Score;
		public readonly Vector3 Position;
		public readonly float VehicleSpeed;

		public MotorCandidate(
			ulong motorId,
			ulong plotId,
			int controlGroup,
			int assetId,
			float rpmRatio,
			float loadFactor,
			float score,
			Vector3 position,
			float vehicleSpeed)
		{
			MotorId = motorId;
			PlotId = plotId;
			ControlGroup = controlGroup;
			AssetId = assetId;
			RpmRatio = rpmRatio;
			LoadFactor = loadFactor;
			Score = score;
			Position = position;
			VehicleSpeed = vehicleSpeed;
		}
	}

	private AudioStreamWav? _motorLoopStream;
	private readonly AudioStreamPlayer3D?[] _motorVoices = new AudioStreamPlayer3D?[MaxMotorVoices];
	private readonly ulong[] _voiceMotorIds = new ulong[MaxMotorVoices];
	private readonly float[] _voiceLastPitch = new float[MaxMotorVoices];
	private readonly float[] _voiceLastDb = new float[MaxMotorVoices];
	private readonly MotorCandidate[] _motorCandidates = new MotorCandidate[MaxMotorVoices];
	private int _motorCandidateCount;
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

		var recordBtn = MakeButton(L("Performans kaydı başlat/durdur", "Start/stop performance capture"), 280, 52, ButtonBg);
		recordBtn.Pressed += () =>
		{
			if (Main.Instance is not { } main) return;
			main.SetPerfRecording(!main.IsPerfRecording);
			recordBtn.Text = main.IsPerfRecording
				? L("Kaydı durdur (aktif)", "Stop capture (active)")
				: L("Performans kaydı başlat", "Start performance capture");
		};
		settings.AddChild(recordBtn);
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
			5 => L("Koltuğa yaklaş, OTUR’a dokun, sağdan gaz ver   ›","Approach seat, tap SIT, accelerate on right   ›"),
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
			// Add mid-range harmonics so motors remain clearly audible on small phone speakers
			// whose acoustic response rolls off steeply below ~180 Hz.
			var sample=motor
				? .30f*MathF.Sin(phase*128)+.28f*MathF.Sin(phase*192)+.18f*MathF.Sin(phase*256)+.10f*MathF.Sin(phase*320)+noise*.16f
				: noise;
			var pcm=(short)(Math.Clamp(sample, -0.95f, 0.95f)*(motor ? 27500f : 16000f));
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

	private float _lastAmbientPitch = -1f;
	private float _lastAmbientDb = float.NaN;
	private ulong _audioMotorId;

	private void StopMotorVoices()
	{
		for (var i = 0; i < MaxMotorVoices; i++)
		{
			var voice = _motorVoices[i];
			if (voice is not null && IsInstanceValid(voice) && voice.Playing)
				voice.Stop();
			_voiceMotorIds[i] = 0;
			_voiceLastPitch[i] = -1f;
			_voiceLastDb[i] = float.NaN;
		}
		_motorCandidateCount = 0;
	}

	private void StopVehicleAudio()
	{
		StopMotorVoices();
		_surfaceSound?.Stop();
		_brakeSound?.Stop();
		if (_dustParticles is not null) _dustParticles.Emitting = false;
		_prevSpeed = 0f;
		_audioMotorId = 0;
	}

	private void StopFeedbackAudio()
	{
		StopVehicleAudio();

		_ambientWindSound?.Stop();
		_soundClock = 0;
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
		if (playerPos.Y < WaterPhysics.Height)
		{
			biomePitch = .36f;
			gain *= .55f;
		}
		var targetDb = Mathf.LinearToDb(Math.Clamp(gain, 0.02f, 1f)) - 14f;
		if (MathF.Abs(biomePitch - _lastAmbientPitch) > 0.005f)
		{
			_lastAmbientPitch = biomePitch;
			_ambientWindSound.PitchScale = biomePitch;
		}
		if (!float.IsFinite(_lastAmbientDb) || MathF.Abs(targetDb - _lastAmbientDb) > 0.05f)
		{
			_lastAmbientDb = targetDb;
			_ambientWindSound.VolumeDb = targetDb;
		}
		if (!_ambientWindSound.Playing) _ambientWindSound.Play();
	}

	// Relative spin about the actual shaft, not vehicle yaw or rotation of the entire chassis.
	public static float MotorAudioSpin(Vector3 headVelocity, Vector3 baseVelocity, Vector3 shaftAxis)
	{
		var spin = MathF.Abs((headVelocity - baseVelocity).Dot(shaftAxis.Normalized()));
		return float.IsFinite(spin) ? spin : 0f;
	}

	// Keeps at most MaxMotorVoices active candidates, deduplicated by VehicleKey so
	// a single vehicle with multiple motors never occupies more than one voice slot.
	private void InsertMotorCandidate(in MotorCandidate candidate)
	{
		for (var i = 0; i < _motorCandidateCount; i++)
		{
			if (_motorCandidates[i].PlotId != candidate.PlotId || _motorCandidates[i].ControlGroup != candidate.ControlGroup) continue;
			if (candidate.Score <= _motorCandidates[i].Score) return;
			_motorCandidates[i] = candidate;
			while (i > 0 && _motorCandidates[i].Score > _motorCandidates[i - 1].Score)
			{
				(_motorCandidates[i], _motorCandidates[i - 1]) = (_motorCandidates[i - 1], _motorCandidates[i]);
				i--;
			}
			return;
		}

		int insertAt;
		if (_motorCandidateCount < MaxMotorVoices)
		{
			insertAt = _motorCandidateCount++;
		}
		else
		{
			if (candidate.Score <= _motorCandidates[MaxMotorVoices - 1].Score) return;
			insertAt = MaxMotorVoices - 1;
		}
		_motorCandidates[insertAt] = candidate;
		while (insertAt > 0 && _motorCandidates[insertAt].Score > _motorCandidates[insertAt - 1].Score)
		{
			(_motorCandidates[insertAt], _motorCandidates[insertAt - 1]) = (_motorCandidates[insertAt - 1], _motorCandidates[insertAt]);
			insertAt--;
		}
	}

	private void AudioTick(double delta)
	{
		_soundClock += delta;
		if (_soundClock < .08 || Main.IsHeadlessServer) return;
		var sampleSeconds = (float)_soundClock;
		_soundClock = 0;
		if (!GSessionManager.IsActive || PlayerManager.Instance?.LocalHandle is not { } player ||
		    !IsInstanceValid(player.Body))
		{
			StopFeedbackAudio();
			return;
		}
		var playerPos = player.Body.GlobalPosition;
		UpdateAmbientAudio(playerPos);

		_motorCandidateCount = 0;
		TelemetrySample telemetrySample = default;
		// Buses are already populated by the live creation. Enumerate current entries
		// at audio rate (not physics rate), keeping at most 1 voice per vehicle control group
		// so a multi-motor rig cannot starve nearby multiplayer vehicles.
		if (_soundLevel > 0 && WorldManager.Instance?.World?.GetNodeOrNull<PlotManager>("Plots") is { } plots)
		{
			foreach (var plot in plots.AudioHandles)
			{
				if (!IsInstanceValid(plot) || plot.Creation is not { } live) continue;
				foreach (var part in live.Buses.Keys)
				{
					if (part is not Motor motor || !IsInstanceValid(motor) || !motor.IsIntact ||
					    !IsInstanceValid(motor.Base) || !IsInstanceValid(motor.Head) || !IsInstanceValid(motor.Hinge) ||
					    motor.Head.Assembly is not { } head || motor.Base.Assembly is not { } body ||
					    !IsInstanceValid(head) || !IsInstanceValid(body) || ReferenceEquals(head, body)) continue;
					var pos = motor.Base.GlobalPosition;
					var distanceSquared = pos.DistanceSquaredTo(playerPos);
					if (!float.IsFinite(distanceSquared) || distanceSquared > MaxMotorAudioDistanceSq) continue;
					// A free-rolling shaft is not ignition. Proxy vehicles can lack local throttle telemetry.
					if (pos.Y < WaterPhysics.Height - .08f) continue;
					if (!motor.HasPowerCommand && (plot.IsSimulatedLocally ||
					    !live.Seats.Any(s => s.Occupant != null && s.Handle.Assembly?.ControlGroup == body.ControlGroup)
					    && live.RemoteGroup != body.ControlGroup)) continue;
					var spin = MotorAudioSpin(head.AngularVelocity, body.AngularVelocity, motor.Hinge.GlobalBasis.Z);
					var assetId = motor.Instance.Asset.Id;
					var refRpm = (float)(MotorProfiles.Get(assetId)?.DefaultRpm ?? 200.0);
					var rpm = spin * 60f / MathF.Tau;
					var rpmRatio = rpm / Math.Max(refRpm, 1f);
					var loadFactor = Math.Clamp(rpmRatio * 0.65f, 0f, 1f);
					var hasActiveTelemetry = false;
					if (motor is ITelemetrySource sourceTelemetry && sourceTelemetry.TelemetryKind == TelemetryPartKind.Motor)
					{
						telemetrySample = default;
						sourceTelemetry.ReadTelemetry(ref telemetrySample);
						var targetRpmAbs = MathF.Abs(telemetrySample.ValueA);
						var measuredRpmAbs = MathF.Abs(telemetrySample.ValueB);
						if (targetRpmAbs > 1f || measuredRpmAbs > 1f)
						{
							hasActiveTelemetry = true;
							var effectiveRpm = MathF.Max(rpm, measuredRpmAbs);
							rpmRatio = effectiveRpm / Math.Max(refRpm, 1f);
							var demand = Math.Clamp(targetRpmAbs / Math.Max(refRpm, 1f), 0f, 1f);
							var slipLoad = targetRpmAbs > 1f ? Math.Clamp((targetRpmAbs - measuredRpmAbs) / targetRpmAbs, 0f, 1f) : 0f;
							loadFactor = Math.Clamp(demand * .30f + slipLoad * .55f + Math.Clamp(telemetrySample.ValueC / 6000f, 0f, 1f) * .15f, 0f, 1f);
						}
					}
					if (spin <= 0.35f && !hasActiveTelemetry) continue;
					var id = motor.GetInstanceId();
					var score = (0.25f + Math.Clamp(rpmRatio, 0f, 1.5f) + 0.35f * loadFactor) / (1f + distanceSquared / 24f);
					if (id == _audioMotorId) score *= 1.15f;
					var candidate = new MotorCandidate(id, plot.GetInstanceId(), body.ControlGroup, assetId, rpmRatio, loadFactor, score, pos, body.LinearVelocity.Length());
					InsertMotorCandidate(in candidate);
				}
			}
		}
		if (_motorCandidateCount == 0)
		{
			StopVehicleAudio();
			return;
		}

		// Update bounded voice pool (reusing one shared AudioStreamWav across all voices).
		_motorLoopStream ??= Loop(true);
		for (var i = 0; i < MaxMotorVoices; i++)
		{
			if (i >= _motorCandidateCount)
			{
				var unused = _motorVoices[i];
				if (unused is not null && IsInstanceValid(unused) && unused.Playing)
					unused.Stop();
				_voiceMotorIds[i] = 0;
				_voiceLastPitch[i] = -1f;
				_voiceLastDb[i] = float.NaN;
				continue;
			}

			ref readonly var c = ref _motorCandidates[i];
			var voice = _motorVoices[i];
			if (voice is null || !IsInstanceValid(voice))
			{
				voice = new AudioStreamPlayer3D { Stream = _motorLoopStream, MaxDistance = 48f, UnitSize = 8f };
				_motorVoices[i] = voice;
				AddChild(voice);
			}
			var targetPitch = Math.Clamp(MotorProfiles.GetPitchScale(c.AssetId, c.RpmRatio), 0.45f, 3.0f);
			if (_voiceMotorIds[i] == c.MotorId && _voiceLastPitch[i] > 0f)
				targetPitch = Mathf.Lerp(_voiceLastPitch[i], targetPitch, 1f - MathF.Exp(-12f * sampleSeconds));
			var targetDb = MotorProfiles.GetMotorGainDb(c.AssetId, c.RpmRatio, c.LoadFactor, _soundLevel);
			if (_voiceMotorIds[i] != c.MotorId || voice.GlobalPosition.DistanceSquaredTo(c.Position) > 0.01f)
				voice.GlobalPosition = c.Position;
			if (_voiceMotorIds[i] != c.MotorId || MathF.Abs(targetPitch - _voiceLastPitch[i]) > 0.01f)
			{
				_voiceLastPitch[i] = targetPitch;
				voice.PitchScale = targetPitch;
			}
			if (_voiceMotorIds[i] != c.MotorId || !float.IsFinite(_voiceLastDb[i]) || MathF.Abs(targetDb - _voiceLastDb[i]) > 0.15f)
			{
				_voiceLastDb[i] = targetDb;
				voice.VolumeDb = targetDb;
			}
			_voiceMotorIds[i] = c.MotorId;
			if (!voice.Playing) voice.Play();
		}

		// Highest-scoring vehicle drives surface rolling, dust, and brake audio.
		ref readonly var primary = ref _motorCandidates[0];
		var source = primary.Position;
		var vehicleSpeed = primary.VehicleSpeed;
		var sourceId = primary.MotorId;
		if (!float.IsFinite(vehicleSpeed)) vehicleSpeed = 0f;
		if (_audioMotorId != sourceId)
		{
			_prevSpeed = vehicleSpeed;
			_brakeSound?.Stop();
			_audioMotorId = sourceId;
		}

		// Surface-aware rolling audio and dust strictly gated by real movement speed (> 1.2 m/s)
		if (_vehicleFxEnabled && vehicleSpeed > 1.2f)
		{
			var surface = WorldSurfaceQuery.GetSurface(source);
			if (GodotObject.InstanceFromId(primary.MotorId) is Motor activeMotor &&
				activeMotor.ContactSurface is { } measured) surface = measured;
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

		var decel = (_prevSpeed - vehicleSpeed) / Math.Max(sampleSeconds, 0.001f);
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
