using EnsembleRoot.BuildAssets.Mechanics.Hinges;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev68Tests
{
	[Fact]
	public void PressOnceAndHoldDoesNotSkipGears()
	{
		bool a = false, b = false;
		int gear = 1;
		void Send(bool up, bool down) => gear = Transmission.ShiftGear(gear, up, down, ref a, ref b);
		for (int i = 0; i < 120; i++) Send(true, false);
		Assert.Equal(2, gear);
		Send(false, false);
		Send(true,true);
		Send(false,true);
		Assert.Equal(2,gear);
		for (int i=0;i<6;i++) { Send(false,false); Send(false,true); }
		Assert.Equal(-1,gear);
		for (int i=0;i<7;i++) { Send(false,false); Send(true,false); }
		Assert.Equal(4,gear);
	}

	[Theory]
	[InlineData(-1,-3f)]
	[InlineData(0,0f)]
	[InlineData(1,3f)]
	[InlineData(2,1.95f)]
	[InlineData(3,1.35f)]
	[InlineData(4,.96f)]
	public void TransmissionRatios(int gear,float expected) =>
		Assert.Equal(expected,Transmission.GearRatio(3f,gear),4);
}
