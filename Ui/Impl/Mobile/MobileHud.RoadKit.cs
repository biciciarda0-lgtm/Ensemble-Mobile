using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using Godot;
namespace EnsembleRoot.Ui.Mobile;
public partial class MobileHud
{
	private Node3D? _roadFx;
	private HBoxContainer? _lightsBar;
	private bool _beams;
	private ulong _driverId;
	private void BuildRoadKit(Control parent)
	{
		_lightsBar=new HBoxContainer { AnchorLeft=.5f, AnchorRight=.5f, OffsetLeft=-78,OffsetTop=22,Visible=false };
		parent.AddChild(_lightsBar);
		var beam=MakeButton("",68,60,ButtonBg);
		Glyph(beam,"headlights",60);
		beam.Pressed+=()=>{_beams=!_beams;beam.Modulate=_beams?new Color(.54f,1,.81f):Colors.White;};
		_lightsBar.AddChild(beam);
		var horn=MakeButton(L("Korna","Horn"),88,60,ButtonBg);
		horn.ButtonDown+=()=>_roadFx?.Call("sound");
		_lightsBar.AddChild(horn);
		parent.AddChild(GD.Load<PackedScene>("res://scenes/world/atlas.tscn").Instantiate<Control>());
	}
	private void RoadEffects()
	{
		if (_lightsBar==null) return;
		var seat=PlayerManager.Instance?.LocalHandle?.Seat;
		if (seat is not {HasControls:true} || seat.Handle.Assembly is not { IsKilled:false } body)
		{
			_lightsBar.Visible=false;
			if (IsInstanceValid(_roadFx)) _roadFx!.Call("reset_driver");
			_driverId=0;
			return;
		}
		_lightsBar.Visible=true;
		if (!IsInstanceValid(_roadFx))
		{
			_roadFx=GD.Load<PackedScene>("res://scenes/world/road_kit.tscn").Instantiate<Node3D>();
			AddChild(_roadFx);
		}
		var origin=seat.Handle.GlobalPosition;
		var orient=seat.Handle.GlobalBasis.Orthonormalized();
		var forward=orient*EnsembleRoot.Scripts.Assets.Components.Seat.DirectionToLocalVector(seat.ForwardDirection);
		var pose=new Transform3D(Basis.LookingAt(forward,orient.Y),origin);
		if (_driverId!=seat.Handle.GetInstanceId())
		{
			_driverId=seat.Handle.GetInstanceId();
			var bounds=new Vector4(.46f,.8f,.8f,.44f);
			var inv=pose.AffineInverse();
			foreach(var wheel in body.Creation.Assemblies)
			{
				if(wheel.ControlGroup!=body.ControlGroup || wheel.IsKilled || wheel.TireRadius<=0) continue;
				var p=inv*wheel.GlobalPosition;
				bounds.X=Math.Max(bounds.X,Math.Abs(p.X)*.72f);
				bounds.Y=Math.Max(bounds.Y,-p.Z+wheel.TireRadius);
				bounds.Z=Math.Max(bounds.Z,p.Z+wheel.TireRadius);
				bounds.W=Math.Max(bounds.W,-p.Y+wheel.TireRadius);
			}
			_roadFx!.Call("fit",bounds);
		}
		_roadFx!.Call("drive",pose,_beams,TouchInput.HeldKeys.Contains(Key.Space),body.LinearVelocity.Length());
	}
}
