using EnsembleRoot.Common.Utils;
using Godot;
using Serilog;

namespace EnsembleRoot.Common.Graphics;

public enum RenderResolution
{
	P360 = 360,
	P480 = 480,
	P540 = 540,
	P720 = 720,
	P900 = 900,
	P1080 = 1080,
	Native = 0
}

public enum GraphicsProfile
{
	Low = 0,
	Medium = 1,
	High = 2,
	Ultra = 3
}

/// <summary>
///     Manages adjustable 3D render resolution (keeping UI sharp at native resolution),
///     FPS cap, shadows, glow, and visual-only graphics profiles (Low/Medium/High/Ultra)
///     with live application and persistence via <see cref="UserData" />.
///     Never modifies physics frequency (120 Hz Jolt Physics remains fixed).
/// </summary>
public static class MobileGraphicsSettings
{
	private const string Section = "graphics";
	private const string ResolutionKey = "render_resolution";
	private const string FpsLimitKey = "fps_limit";
	private const string ShadowsKey = "shadows_enabled";
	private const string GlowKey = "glow_enabled";
	private const string ProfileKey = "graphics_profile";

	private const float MinScale = 0.25f;
	private const float MaxScale = 1.0f;

	public static readonly RenderResolution[] AllResolutions =
	[
		RenderResolution.P360,
		RenderResolution.P480,
		RenderResolution.P540,
		RenderResolution.P720,
		RenderResolution.P900,
		RenderResolution.P1080,
		RenderResolution.Native
	];

	public static readonly int[] AllFpsLimits = [30, 60, 90, 120, 0];

	private static bool _loaded;
	private static RenderResolution _resolution = RenderResolution.P720;
	private static GraphicsProfile _profile = GraphicsProfile.Medium;
	private static int _fpsLimit = 60;
	private static bool _shadowsEnabled;
	private static bool _glowEnabled;
	private static DisplayServer.VSyncMode? _lastRequestedVsync;

	public static GraphicsProfile Profile
	{
		get
		{
			EnsureLoaded();
			return _profile;
		}
		set
		{
			EnsureLoaded();
			_profile = value;
			UserData.SetValue(Section, ProfileKey, (int)value);
			SettingsChanged?.Invoke();
		}
	}

	public static void ApplyProfile(GraphicsProfile profile)
	{
		EnsureLoaded();
		_profile = profile;
		UserData.SetValue(Section, ProfileKey, (int)profile);
		switch (profile)
		{
			case GraphicsProfile.Low:
				_shadowsEnabled = false;
				_glowEnabled = false;
				break;
			case GraphicsProfile.Medium:
				_shadowsEnabled = true;
				_glowEnabled = false;
				break;
			case GraphicsProfile.High:
				_shadowsEnabled = true;
				_glowEnabled = false;
				break;
			case GraphicsProfile.Ultra:
				_shadowsEnabled = true;
				_glowEnabled = true;
				break;
		}
		UserData.SetValue(Section, ResolutionKey, (int)_resolution);
		UserData.SetValue(Section, ShadowsKey, _shadowsEnabled);
		UserData.SetValue(Section, GlowKey, _glowEnabled);
		SettingsChanged?.Invoke();
	}

	public static RenderResolution Resolution
	{
		get
		{
			EnsureLoaded();
			return _resolution;
		}
		set
		{
			EnsureLoaded();
			_resolution = value;
			UserData.SetValue(Section, ResolutionKey, (int)value);
			SettingsChanged?.Invoke();
		}
	}

	public static int FpsLimit
	{
		get
		{
			EnsureLoaded();
			return _fpsLimit;
		}
		set
		{
			EnsureLoaded();
			_fpsLimit = value < 0 ? 0 : value;
			UserData.SetValue(Section, FpsLimitKey, _fpsLimit);
			SettingsChanged?.Invoke();
		}
	}

	public static bool ShadowsEnabled
	{
		get
		{
			EnsureLoaded();
			return _shadowsEnabled;
		}
		set
		{
			EnsureLoaded();
			_shadowsEnabled = value;
			UserData.SetValue(Section, ShadowsKey, value);
			SettingsChanged?.Invoke();
		}
	}

	public static bool GlowEnabled
	{
		get
		{
			EnsureLoaded();
			return _glowEnabled;
		}
		set
		{
			EnsureLoaded();
			_glowEnabled = value;
			UserData.SetValue(Section, GlowKey, value);
			SettingsChanged?.Invoke();
		}
	}

	public static event Action? SettingsChanged;

	public static string GetResolutionLabel(RenderResolution resolution) =>
		resolution is RenderResolution.Native ? "Native" : $"{(int)resolution}p";

	public static string GetFpsLimitLabel(int fps) => fps <= 0 ? "Unlimited" : $"{fps} FPS";

	/// <summary>
	///     Computes the 3D viewport scale factor from the short edge so aspect ratio is always preserved.
	/// </summary>
	public static float ComputeScaleForSize(RenderResolution resolution, Vector2I windowSize)
	{
		if (resolution is RenderResolution.Native)
			return 1.0f;

		var shortEdge = Math.Min(windowSize.X, windowSize.Y);
		if (shortEdge <= 0)
			return 1.0f;

		var target = (float)(int)resolution;
		return Math.Clamp(target / shortEdge, MinScale, MaxScale);
	}

	public static void Apply(SceneTree tree)
	{
		if (DisplayServer.GetName() == "headless")
			return;

		EnsureLoaded();

		var root = tree.Root;
		var size = root.Size;
		var scale = ComputeScaleForSize(_resolution, size);

		root.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
		root.Scaling3DScale = scale;

		// Avoid stacking a software timer on an already synchronized Android display.
		ApplyVsyncMode(!SyncDisplay ? DisplayServer.VSyncMode.Disabled : DisplayServer.VSyncMode.Enabled);
		ApplyFrameLimit();

		ApplySceneEffects(root);

		Log.Information(
			"Applied graphics settings: Profile={Profile}, Resolution={Resolution} (scale={Scale:F3}, window={W}x{H}), " +
			"MaxFps={MaxFps}, Shadows={Shadows}, Glow={Glow}",
			_profile, GetResolutionLabel(_resolution), scale, size.X, size.Y,
			GetFpsLimitLabel(_fpsLimit), _shadowsEnabled, _glowEnabled);
	}

	public static int FrameLimit(int requested, double hz, bool synchronized) =>
		synchronized && hz >= 20 && double.IsFinite(hz) && Math.Abs(hz - requested) < .51 ? 0 : requested;

	public static bool SyncDisplay
	{
		get => UserData.GetValue(Section,"sync_display",false).AsBool();
		set { UserData.SetValue(Section,"sync_display",value); SettingsChanged?.Invoke(); }
	}

	public static int ValidRate(int hz, bool network) => !network && hz is 60 or 90 ? hz : 120;
	public static int SoloHz
	{
		get => ValidRate(UserData.GetValue(Section,"solo_physics",60).AsInt32(),false);
		set => UserData.SetValue(Section,"solo_physics",ValidRate(value,false));
	}

	internal static void ResumeFramePolicy()
	{
		_lastRequestedVsync = null;
		ApplyVsyncMode(SyncDisplay ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
		ApplyFrameLimit();
	}

	internal static void ApplyFrameLimit()
	{
		var android = OS.HasFeature("android");
		// Never touch the swapchain from the periodic limit check.
		if (Engine.Singleton.GetMeta("requested_fps", -1).AsInt32() != FpsLimit)
			Engine.Singleton.SetMeta("requested_fps", FpsLimit);
		var limit = android ? FrameLimit(FpsLimit, DisplayServer.ScreenGetRefreshRate(),
			DisplayServer.WindowGetVsyncMode() == DisplayServer.VSyncMode.Enabled) : FpsLimit;
		if (android && Engine.MaxPhysicsStepsPerFrame < 8)
			Engine.MaxPhysicsStepsPerFrame = 8;
		if (limit != Engine.MaxFps) Engine.MaxFps = limit;
	}

	private static void ApplyVsyncMode(DisplayServer.VSyncMode desired)
	{
		// Some mobile drivers report the requested mode before falling back asynchronously.
		if (OS.HasFeature("android") && _lastRequestedVsync == desired) return;
		_lastRequestedVsync = desired;

		var current = DisplayServer.WindowGetVsyncMode();
		if (current == desired)
			return;

		DisplayServer.WindowSetVsyncMode(desired);

		// Some Android drivers do not support disabling V-Sync; stop repeating the request to avoid warning spam
		if (desired is DisplayServer.VSyncMode.Disabled &&
		    DisplayServer.WindowGetVsyncMode() != DisplayServer.VSyncMode.Disabled)
		{

			Log.Information("Device does not support disabling V-Sync; keeping current mode ({Mode})",
				DisplayServer.WindowGetVsyncMode());
		}
	}

	public static void ApplySceneEffects(Node root)
	{
		Engine.Singleton.SetMeta("shadows612", _shadowsEnabled);
		foreach (var node in root.FindChildren("*", nameof(DirectionalLight3D), true, false))
		{
			if (node is DirectionalLight3D dirLight)
				dirLight.ShadowEnabled = _shadowsEnabled;
		}

		foreach (var node in root.FindChildren("*", nameof(WorldEnvironment), true, false))
		{
			if (node is WorldEnvironment { Environment: not null } env)
				env.Environment.GlowEnabled = _glowEnabled;
		}

		// Sync visual-only world profile (LOD distances, foliage range, fog, water quality, clouds)
		foreach (var node in root.FindChildren("GraphicsController", "", true, false))
		{
			if (node.HasMethod("apply_profile"))
				node.Call("apply_profile", (int)_profile);
		}
	}

	private static void EnsureLoaded()
	{
		if (_loaded)
			return;

		_loaded = true;

		var rawProfile = UserData.GetValue(Section, ProfileKey, (int)GraphicsProfile.Medium).AsInt32();
		_profile = Enum.IsDefined(typeof(GraphicsProfile), rawProfile)
			? (GraphicsProfile)rawProfile
			: GraphicsProfile.Medium;

		var rawRes = UserData.GetValue(Section, ResolutionKey, (int)RenderResolution.P720).AsInt32();
		_resolution = Enum.IsDefined(typeof(RenderResolution), rawRes)
			? (RenderResolution)rawRes
			: RenderResolution.P720;

		var rawFps = UserData.GetValue(Section, FpsLimitKey, 60).AsInt32();
		_fpsLimit = Array.IndexOf(AllFpsLimits, rawFps) >= 0 ? rawFps : 60;

		_shadowsEnabled = UserData.GetValue(Section, ShadowsKey, false).AsBool();
		_glowEnabled = UserData.GetValue(Section, GlowKey, false).AsBool();
	}
}
