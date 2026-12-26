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
	private float _soundLevel;
	private double _soundClock;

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
		if (_soundLevel>0 && ToolCommon.LocalHandle?.Creation is { } live && PlayerManager.Instance?.LocalHandle is { } player)
			foreach (var part in live.Buses.Keys)
			{
				if (!part.IsIntact || part.Instance.Asset.Id != 13 || part.Pieces.Count==0 || part.Pieces[0].Assembly is not { } head ||
				    part.Assembly is not { } body || body.GlobalPosition.DistanceSquaredTo(player.Body.GlobalPosition)>900) continue;
				var spin=(head.AngularVelocity-body.AngularVelocity).Length();
				if (spin>peak) { peak=spin; source=body.GlobalPosition; }
			}
		if (peak <= .5f) { _driveSound?.Stop(); return; }
		if (_driveSound == null)
		{
			_driveSound=new AudioStreamPlayer3D { Stream=Loop(true), MaxDistance=30, UnitSize=4 };
			AddChild(_driveSound);
		}
		_driveSound.GlobalPosition=source;
		_driveSound.PitchScale=Math.Clamp(.6f+peak*.055f,.6f,3f);
		_driveSound.VolumeDb=Mathf.LinearToDb(_soundLevel)-11;
		if (!_driveSound.Playing) _driveSound.Play();
	}
}
