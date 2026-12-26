using EnsembleRoot.Scripts.World;
using Xunit;

namespace EnsembleRoot.Tests;

public sealed class Alpha050Tests
{
	[Theory]
	[InlineData(WorldSurfaceKind.Asphalt,1.10f)]
	[InlineData(WorldSurfaceKind.Grass,.78f)]
	[InlineData(WorldSurfaceKind.Concrete,1.05f)]
	[InlineData(WorldSurfaceKind.Rock,.88f)]
	[InlineData(WorldSurfaceKind.Sand,.48f)]
	[InlineData(WorldSurfaceKind.Dirt,.60f)]
	[InlineData(WorldSurfaceKind.Snow,.42f)]
	[InlineData(WorldSurfaceKind.Water,.45f)]
	public void SurfaceMaterial(WorldSurfaceKind kind, float expected) =>
		Assert.Equal(expected, WorldSurfaceQuery.GetPhysicsFriction(kind), 4);
}
