using Godot;

namespace EnsembleRoot.Scripts.World;

public enum WorldSurfaceKind
{
	Concrete = 0,
	Asphalt = 1,
	Grass = 2,
	Dirt = 3,
	Sand = 4,
	Rock = 5,
	Snow = 6,
	Water = 7
}

public enum WorldBiomeKind
{
	BuildHub = 0,
	Plains = 1,
	Mountains = 2,
	Forest = 3,
	Desert = 4,
	LakeOrRiver = 5,
	Industrial = 6
}

/// <summary>
///     Deterministic world surface and biome query interface aligned with WorldData (scenes/world/world_data.gd).
///     Origin matches Map/OpenWorld local offset (460, 80.4, -736).
///     Exposes matching Jolt PhysicsMaterial friction values for Part 3 audio/FX and future Part 1 integration.
/// </summary>
public static class WorldSurfaceQuery
{
	public static readonly Vector3 WorldOrigin = new(460f, 80.4f, -736f);
	public const float HubHalf = 200f;
	public const float WaterLevel = -6.5f;

	private static readonly Vector2 IndustrialCenter = new(-560f, -300f);
	private static readonly Vector2 IndustrialHalf = new(140f, 130f);
	private static readonly Vector2 LakeCenter = new(460f, 560f);
	private const float LakeRadius = 215f;

	public static Vector3 ToLocal(Vector3 worldPos) => worldPos - WorldOrigin;

	public static WorldBiomeKind GetBiome(Vector3 worldPos)
	{
		var local = ToLocal(worldPos);
		var x = local.X;
		var z = local.Z;

		if (MathF.Abs(x) <= HubHalf && MathF.Abs(z) <= HubHalf)
			return WorldBiomeKind.BuildHub;

		if (MathF.Abs(x - IndustrialCenter.X) <= IndustrialHalf.X &&
		    MathF.Abs(z - IndustrialCenter.Y) <= IndustrialHalf.Y)
			return WorldBiomeKind.Industrial;

		if (new Vector2(x - LakeCenter.X, z - LakeCenter.Y).Length() < LakeRadius + 15f)
			return WorldBiomeKind.LakeOrRiver;

		if (z < -380f && MathF.Abs(x + 40f) < 920f)
			return WorldBiomeKind.Mountains;

		if (x < -200f && z > 180f)
			return WorldBiomeKind.Desert;

		if (x > 300f && z > -980f && z < 320f)
			return WorldBiomeKind.Forest;

		return WorldBiomeKind.Plains;
	}

	public static WorldSurfaceKind GetSurface(Vector3 worldPos)
	{
		var local = ToLocal(worldPos);
		var x = local.X;
		var z = local.Z;

		if (local.Y < WaterLevel - 0.1f)
			return WorldSurfaceKind.Water;

		if (MathF.Abs(x) <= HubHalf && MathF.Abs(z) <= HubHalf)
		{
			if (MathF.Abs(x) < 65f && z > 28f && z < 88f)
				return WorldSurfaceKind.Concrete;
			if (MathF.Abs(x) < 90f && z > -121f && z < -99f)
				return WorldSurfaceKind.Dirt;
			if (x > -153f && x < -137f && z > -165f && z < 165f)
				return WorldSurfaceKind.Asphalt;
			if (z > 118f && z < 146f)
			{
				if (x > -92f && x < -58f) return WorldSurfaceKind.Asphalt;
				if (x > -42f && x < -8f) return WorldSurfaceKind.Concrete;
				if (x > 8f && x < 42f) return WorldSurfaceKind.Dirt;
				if (x > 58f && x < 92f) return WorldSurfaceKind.Sand;
			}
			return WorldSurfaceKind.Concrete;
		}

		return GetBiome(worldPos) switch
		{
			WorldBiomeKind.Industrial => WorldSurfaceKind.Concrete,
			WorldBiomeKind.Desert => WorldSurfaceKind.Sand,
			WorldBiomeKind.Mountains => local.Y > 82f ? WorldSurfaceKind.Snow : WorldSurfaceKind.Rock,
			WorldBiomeKind.Forest => WorldSurfaceKind.Dirt,
			WorldBiomeKind.LakeOrRiver => WorldSurfaceKind.Dirt,
			_ => WorldSurfaceKind.Grass
		};
	}

	public static float GetPhysicsFriction(WorldSurfaceKind surface) => surface switch
	{
		WorldSurfaceKind.Asphalt => 1.10f,
		WorldSurfaceKind.Concrete => 1.05f,
		WorldSurfaceKind.Rock => 0.88f,
		WorldSurfaceKind.Grass => 0.78f,
		WorldSurfaceKind.Dirt => 0.60f,
		WorldSurfaceKind.Sand => 0.48f,
		WorldSurfaceKind.Snow => 0.42f,
		WorldSurfaceKind.Water => 0.45f,
		_ => 0.78f
	};

	public static float GetSurfaceAudioPitch(WorldSurfaceKind surface) => surface switch
	{
		WorldSurfaceKind.Asphalt => 0.88f,
		WorldSurfaceKind.Concrete => 0.92f,
		WorldSurfaceKind.Grass => 1.03f,
		WorldSurfaceKind.Dirt => 1.18f,
		WorldSurfaceKind.Sand => 1.28f,
		WorldSurfaceKind.Rock => 0.82f,
		WorldSurfaceKind.Snow => 1.35f,
		_ => 1.0f
	};

	public static bool ProducesDust(WorldSurfaceKind surface) =>
		surface is WorldSurfaceKind.Dirt or WorldSurfaceKind.Sand or WorldSurfaceKind.Rock;

	public static Color GetDustColor(WorldSurfaceKind surface) => surface switch
	{
		WorldSurfaceKind.Sand => new Color(0.84f, 0.67f, 0.44f, 0.46f),
		WorldSurfaceKind.Rock => new Color(0.62f, 0.58f, 0.55f, 0.34f),
		_ => new Color(0.64f, 0.52f, 0.38f, 0.44f)
	};
}
