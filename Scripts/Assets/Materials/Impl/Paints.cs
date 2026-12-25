using Godot;
using Serilog;

namespace EnsembleRoot.Scripts.Assets.Materials;

/// <summary>
///     Shares one painted material per asset material, fallback look, color, and shading, so painted geometry still
///     batches while keeping surface textures visible on unpainted/default blocks.
/// </summary>
public static class Paints
{
	private const string DefaultPlasticTexturePath = "res://assets/textures/block_default_plastic.png";

	// Past this many paints, those no geometry uses are swept out, so painting endless colors can't fill memory
	private const int MinSweepCount = 1024;

	private static readonly Dictionary<
		(AssetMaterial? Material, BaseMaterial3D? FallbackLook, Color Color, BaseMaterial3D.ShadingModeEnum Shading),
		BaseMaterial3D> PaintsByKey = [];

	private static Texture2D? _defaultPlasticTexture;
	private static bool _defaultPlasticTextureLoaded;
	private static int _sweepCount = MinSweepCount;

	/// <summary>
	///     Paints with <paramref name="material" />'s look, or else <paramref name="fallbackLook" /> if it carries a
	///     texture, or a default textured plastic material in <paramref name="shading" />.
	///     Transparent only if <paramref name="color" /> is.
	/// </summary>
	public static BaseMaterial3D Get(
		AssetMaterial? material, Color color, BaseMaterial3D.ShadingModeEnum shading,
		BaseMaterial3D? fallbackLook = null)
	{
		var effectiveFallback = material?.Look is not null ? null : fallbackLook;
		var effectiveShading = material?.Look?.ShadingMode ?? effectiveFallback?.ShadingMode ?? shading;
		var key = (material, effectiveFallback, color, effectiveShading);

		if (PaintsByKey.TryGetValue(key, out var paint))
			return paint;

		if (PaintsByKey.Count >= _sweepCount)
			Sweep();

		PaintsByKey.Add(key, paint = Create(material, effectiveFallback, color, effectiveShading));
		return paint;
	}

	private static BaseMaterial3D Create(
		AssetMaterial? material, BaseMaterial3D? fallbackLook, Color color, BaseMaterial3D.ShadingModeEnum shading)
	{
		BaseMaterial3D paint;
		if (material?.Look is { } look)
			paint = (BaseMaterial3D)look.Duplicate();
		else if (fallbackLook is not null)
			paint = (BaseMaterial3D)fallbackLook.Duplicate();
		else
			paint = new StandardMaterial3D
			{
				ShadingMode = shading,
				AlbedoTexture = GetDefaultPlasticTexture(),
				Roughness = 0.55f,
				Uv1Triplanar = true,
				Uv1Scale = new Vector3(2f, 2f, 2f)
			};

		paint.AlbedoColor *= color;

		if (color.A < 1)
			paint.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;

		return paint;
	}

	private static Texture2D? GetDefaultPlasticTexture()
	{
		if (!_defaultPlasticTextureLoaded)
		{
			_defaultPlasticTextureLoaded = true;
			_defaultPlasticTexture = ResourceLoader.Exists(DefaultPlasticTexturePath)
				? GD.Load<Texture2D>(DefaultPlasticTexturePath)
				: null;
		}

		return _defaultPlasticTexture;
	}

	// A paint only this cache references is on no geometry. The next sweep waits until the cache has doubled, so
	// sweeping stays cheap however many paints are in use.
	private static void Sweep()
	{
		var count = PaintsByKey.Count;

		foreach (var (key, paint) in PaintsByKey)
			if (paint.GetReferenceCount() <= 1)
			{
				PaintsByKey.Remove(key);
				paint.Dispose();
			}

		_sweepCount = Math.Max(MinSweepCount, 2 * PaintsByKey.Count);
		Log.Verbose("Swept {Count} unused paint(s), keeping {Kept}", count - PaintsByKey.Count, PaintsByKey.Count);
	}
}
