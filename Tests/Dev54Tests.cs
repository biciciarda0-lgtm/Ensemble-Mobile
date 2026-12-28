using EnsembleRoot.BuildAssets.Mechanics.Hinges;
using EnsembleRoot.Common.Graphics;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Plots.Placement;
using EnsembleRoot.Ui.Mobile;
using Godot;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev54Tests
{
	[Theory]
	[InlineData(460,80,-736,false)]
	[InlineData(1960,80,764,false)]
	[InlineData(-1049,80,-736,true)]
	[InlineData(460,80,773,true)]
	[InlineData(460,-65,-736,true)]
	public void RecoveryBoundary(float x,float y,float z,bool lost) =>
		Assert.Equal(lost, EnsembleRoot.Scripts.Plots.OpenWorldZoneManager.NeedsRecovery(new Vector3(x,y,z)));

	[Theory]
	[InlineData(60,false,60)]
	[InlineData(90,false,90)]
	[InlineData(15,false,120)]
	[InlineData(60,true,120)]
	[InlineData(90,true,120)]
	public void Dev6Clock(int hz, bool multi, int target) =>
		Assert.Equal(target, MobileGraphicsSettings.ValidRate(hz,multi));

	[Theory]
	[InlineData(60, 120, true, 60)]
	[InlineData(120, 119.99, true, 0)]
	[InlineData(60, 60, false, 60)]
	[InlineData(120, -1, true, 120)]
	public void FramePacing(int request, double refresh, bool sync, int expected) =>
		Assert.Equal(expected, MobileGraphicsSettings.FrameLimit(request, refresh, sync));

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	public void LiftRotationsRoundTrip(int axis)
	{
		var part = new InstanceReference(1,14,new Vector3(3,2,1),Quaternion.Identity);
		var (pos, rot) = MoveStructureAction.Destination(part, Vector3.Zero, Vector3.Zero, axis);
		Assert.False(pos.IsEqualApprox(part.Position));
		var (original, orientation) = MoveStructureAction.Destination(part with {Position=pos, Rotation=rot}, Vector3.Zero, Vector3.Zero,-axis);
		Assert.True(original.IsEqualApprox(part.Position));
		Assert.True(orientation.IsEqualApprox(Quaternion.Identity));
	}

	[Theory]
	[InlineData(90, 50)]
	[InlineData(180, 0)]
	[InlineData(23, -61)]
	public void LevelSeat(float x, float z)
	{
		var q = new Quaternion(Vector3.Up,.61f) * new Quaternion(Vector3.Right, Mathf.DegToRad(x)) * new Quaternion(Vector3.Back, Mathf.DegToRad(z));
		var corrected = MobileHud.UprightCorrection(q) * q;
		Assert.True((corrected * Vector3.Up).DistanceTo(Vector3.Up) < .0001f);
	}

	[Fact]
	public void ShaftContactsAndHalfGrid()
	{
		foreach (var (id, span) in new[] {(200,.25f),(201,.25f),(203,.50f),(205,.25f),(207,1f)})
		foreach (var port in MechanicalAlignment.GetPorts(id))
			Assert.Equal(span, port.LocalPosition.Dot(port.LocalNormal), 5);
		var center = PlacementSolver.FaceCenter(new Vector3(.5f,.25f,.5f), Vector3.One*.25f, new Vector3(.24f,.25f,0), Vector3.Up,.5f);
		Assert.Equal(new Vector3(.25f,.5f,0), center);
	}

	[Fact]
	public void LowFpsUsesSlowestFrames()
	{
		var recorder = new EnsembleRoot.Common.Diagnostics.PerfTelemetryRecorder { Enabled = true };
		for (var i = 0; i < 999; i++) recorder.RecordFrame(10);
		recorder.RecordFrame(100);
		Assert.Equal(10d, recorder.GetSummary().PointOnePercentLowFps, 4);
	}

	[Fact]
	public void ServoLoadResponseIsBounded()
	{
		Assert.Equal(0, ServoMath.TrackingTorque(0,.35f,2));
		Assert.Equal(4500, ServoMath.TrackingTorque(4500,0,0));
		Assert.InRange(ServoMath.TrackingTorque(4500,.03f,1),4501,20000);
		Assert.Equal(20000, ServoMath.TrackingTorque(4500,.3f,5));
	}

	[Fact]
	public void ForwardGearsIncreaseOutputSpeed()
	{
		Assert.Equal(0, Transmission.GearRatio(3,0));
		Assert.Equal(-3, Transmission.GearRatio(3,-1));
		var rpm = 0f;
		for (int gear=1; gear<=4; gear++)
		{
			var next = 450 / Transmission.GearRatio(3,gear);
			Assert.True(next > rpm);
			rpm = next;
		}
		Assert.Equal(468.75f,rpm,2);
	}
}
