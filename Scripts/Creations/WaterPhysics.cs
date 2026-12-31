using Godot;

namespace EnsembleRoot.Scripts.Creations;

// The world publishes its transformed water plane. Maps without a plane stay dry.
public static class WaterPhysics
{
	private const string Plane = "formnix_water_plane";
	private static ulong _frame = ulong.MaxValue;
	private static float _height;
	public static float Height
	{
		get
		{
			var frame = Engine.GetPhysicsFrames();
			if (frame != _frame)
			{
				_frame = frame;
				_height = Engine.Singleton.GetMeta(Plane, float.NegativeInfinity).AsSingle();
			}
			return _height;
		}
	}
	public static float Immersion(float y, float halfHeight, float surface) =>
		Math.Clamp(.5f + (surface-y) / (2f*Math.Max(.05f,halfHeight)),0f,1f);
	public static bool Flooded(float y, float surface, bool wet) => y < surface + (wet ? .12f : -.08f);
}
