using EnsembleRoot.BuildAssets.Mechanics.Thrusters;
using EnsembleRoot.Scripts.Creations;
using Xunit;

namespace EnsembleRoot.Tests;

public class Dev65Tests
{
	[Fact]
	public void FloodingUsesHysteresis()
	{
		Assert.True(WaterPhysics.Flooded(73.7f, 73.9f, false));
		Assert.True(WaterPhysics.Flooded(73.94f, 73.9f, true));
		Assert.False(WaterPhysics.Flooded(74.1f, 73.9f, true));
		Assert.False(WaterPhysics.Flooded(-100, float.NegativeInfinity, false));
	}

	[Theory]
	[InlineData(60)]
	[InlineData(90)]
	[InlineData(120)]
	public void JetSpoolsAndCuts(int hz)
	{
		float power = 0;
		for (var i = 0; i < hz / 2; i++) power = JetEngine.Advance(power,true,false,false,1f/hz);
		Assert.Equal(1f, power);
		Assert.True(JetEngine.Advance(power,true,true,false,1f/hz) < power);
		Assert.Equal(0f, JetEngine.Advance(power,true,false,true,1f/hz));
	}

	[Fact]
	public void WaterForceIsBounded()
	{
		Assert.Equal(1f, WaterPhysics.Immersion(-3, 1, 0));
		Assert.Equal(0f, WaterPhysics.Immersion(1, 1, 0));
		Assert.Equal(.5f, WaterPhysics.Immersion(0, 0, 0));
	}
}
