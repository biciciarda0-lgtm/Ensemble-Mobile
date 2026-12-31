using System.Globalization;
using EnsembleRoot.Common.Diagnostics;
using EnsembleRoot.Autoloading;
using EnsembleRoot.Common.Graphics;
using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.GdCore.Plots;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Cameras;
using EnsembleRoot.Sessions.Actions;
using EnsembleRoot.Tooling.Tools;
using Godot;
using Serilog;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>
///     Minimalist, state-based native Godot Control HUD for mobile sandbox play:
///     separates Walking, Building, Driving, and Menu layouts while preserving Codex's
///     multi-touch driving controls, 8-slot hotbar, cached 3D visual inventory,
///     world dropdown menu, crouch toggle, camera switcher, symmetry, and batch placement.
/// </summary>
[Autoload(
	Scope = AutoloadScope.RegularClient,
	Order = AutoloadOrder.Late - 8,
	FailurePolicy = AutoloadFailurePolicy.LogAndContinue)]
public partial class MobileHud : Node, IAutoload
{
	private const string Section = "mobile";
	private const string EnabledKey = "touch_hud_enabled";
	private const string ControlScaleKey = "control_scale";
	private const string JoystickOffsetXKey = "joystick_offset_x";
	private const string JoystickOffsetYKey = "joystick_offset_y";
	private const int HotbarSlotCount = 8;

	private const float BaseJoystickRadius = 103f;
	private const float BaseJoystickPad = 27f;
	private const float BaseJoystickLeft = 74f;
	private const float BaseJoystickBottom = 64f;
	private const float BaseActionRight = 28f;
	private const float BaseActionBottom = 40f;
	private const float JoystickDeadzone = 0.12f;

	private static readonly Color PanelBg = new(0.08f, 0.10f, 0.14f, 0.78f);
	private static readonly Color ButtonBg = new(0.065f, 0.115f, 0.15f, 0.75f);
	private static readonly Color ActiveBg = new(0.015f, 0.57f, 0.54f, 0.86f);
	private static readonly Color DangerBg = new(0.72f, 0.20f, 0.22f, 0.90f);
	private static readonly Color AccentBg = new(0.16f, 0.62f, 0.42f, 0.92f);

	private CanvasLayer? _layer;
	private Control? _root;
	private Control? _playLayer;
	private Control? _joystickArea;
	private Panel? _joystickBase;
	private Panel? _joystickKnob;
	private GridContainer? _actionGrid;
	private HBoxContainer? _rotateAxisBar;
	private HBoxContainer? _buildAuxBar;
	private Button? _symXButton;
	private Button? _symYButton;
	private Button? _symZButton;
	private Button? _batchModeButton;
	private Button? _crouchButton;
	private Button? _cameraButton;
	private Control? _lookArea;
	private Label? _statsLabel;
	private Button? _claimPlotButton;
	private Button? _languageButton;
	private Button? _editorPanelsButton;
	private Button? _placeButton;
	private Button? _deleteButton;
	private Button? _rotateButton;
	private PanelContainer? _inventoryOverlay;
	private HBoxContainer? _categoryBar;
	private GridContainer? _partGrid;
	private PanelContainer? _pauseOverlay;
	private Button[] _hotbarButtons = [];
	private readonly int[] _hotbarAssetIds = new int[HotbarSlotCount];
	private int _selectedHotbarSlot;
	private string _selectedCategory = InventoryCategories.All;
	private int _joystickFinger = -1;
	private Vector2 _joystickCenter;
	private float _joystickRadius = BaseJoystickRadius;
	private int _lookFinger = -1;
	private double _statsTimer;
	private bool _assetsLoaded;
	private bool _isDestructMode;
	private bool _isEnabledOnPlatform;
	private bool _placeHeld, _deleteHeld;
	private double _deleteDelay;
	private double _placeRepeatTimer;

	private readonly Dictionary<RenderResolution, Button> _resButtons = [];
	private readonly Dictionary<int, Button> _fpsButtons = [];
	private Button? _shadowsButton;
	private Button? _glowButton;
	private Button? _touchToggleButton;
	private HSlider? _sensitivitySlider;
	private Label? _sensitivityValueLabel;
	private HSlider? _controlScaleSlider;
	private Label? _controlScaleValueLabel;
	private HSlider? _joystickXSlider;
	private Label? _joystickXValueLabel;
	private HSlider? _joystickYSlider;
	private Label? _joystickYValueLabel;

	public static bool IsMobilePlatform => OS.HasFeature("android") || OS.HasFeature("mobile");

	public static bool IsHudEnabled
	{
		get => UserData.GetValue(Section, EnabledKey, IsMobilePlatform).AsBool();
		set => UserData.SetValue(Section, EnabledKey, value);
	}

	private static float ControlScale
	{
		get => Math.Clamp(UserData.GetValue(Section, ControlScaleKey, 1.0f).AsSingle(), 0.8f, 1.4f);
		set => UserData.SetValue(Section, ControlScaleKey, Math.Clamp(value, 0.8f, 1.4f));
	}

	private static float JoystickOffsetX
	{
		get => Math.Clamp(UserData.GetValue(Section, JoystickOffsetXKey, 0f).AsSingle(), -60f, 120f);
		set => UserData.SetValue(Section, JoystickOffsetXKey, Math.Clamp(value, -60f, 120f));
	}

	private static float JoystickOffsetY
	{
		get => Math.Clamp(UserData.GetValue(Section, JoystickOffsetYKey, 0f).AsSingle(), -80f, 60f);
		set => UserData.SetValue(Section, JoystickOffsetYKey, Math.Clamp(value, -80f, 60f));
	}

	public void Initialize()
	{
		_isEnabledOnPlatform = IsMobilePlatform || IsHudEnabled;
		Log.Information(
			"MobileHud: Initialize started (isMobile={IsMobile}, hudEnabledSetting={HudEnabled}, active={Active}, sessionActive={SessionActive})",
			IsMobilePlatform, IsHudEnabled, _isEnabledOnPlatform, GSessionManager.IsActive);
		if (!_isEnabledOnPlatform)
		{
			Log.Information("MobileHud: Disabled on this platform/settings");
			return;
		}
		TouchInput.IsEnabled = _isEnabledOnPlatform;

		try
		{
			InitializeInventorySystem();
			BuildUi();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "MobileHud: Failed while building UI");
			throw;
		}

		GSessionManager.SessionFailed += LaunchError;
		GSessionManager.ActionRejected += OnCorrelatedActionRejected;
		GSessionManager.SessionStarted += OnSessionStarted;
		GSessionManager.SessionStopped += OnSessionStopped;
		GSessionManager.SnapshotsFinished += OnSnapshotsFinished;
		LocalPlotChanged += OnLocalPlotChanged;
		IsLocalPlotSpawnedChanged += OnSpawnStateChanged;
		IsPlotOwnerChanged += OnSpawnStateChanged;
		MobileGraphicsSettings.SettingsChanged += RefreshSettingsButtons;

		UpdateVisibility();
		Log.Information("MobileHud: Initialize completed (layerVisible={LayerVisible})", _layer?.Visible);
	}

	public override void _ExitTree()
	{
		CleanupChat();
		CleanupTemplateHooks();
		GSessionManager.SessionFailed -= LaunchError;
		GSessionManager.ActionRejected -= OnCorrelatedActionRejected;
		GSessionManager.SessionStarted -= OnSessionStarted;
		GSessionManager.SessionStopped -= OnSessionStopped;
		GSessionManager.SnapshotsFinished -= OnSnapshotsFinished;
		LocalPlotChanged -= OnLocalPlotChanged;
		IsLocalPlotSpawnedChanged -= OnSpawnStateChanged;
		IsPlotOwnerChanged -= OnSpawnStateChanged;
		MobileGraphicsSettings.SettingsChanged -= RefreshSettingsButtons;
		WorldMenuHooks.HooksChanged -= RefreshWorldMenuState;

		if (_root is not null && GetViewport().IsConnected(Viewport.SignalName.SizeChanged, Callable.From(FitDisplay))) GetViewport().SizeChanged -= FitDisplay;
		DisposeInventorySystem();
		ClearWorkshopLines();
		TouchInput.RemoteActive = TouchInput.Flying = false;
		WorldMenuHooks.SaveWorldHandler = null;
		WorldMenuHooks.SpawnTestVehicleHandler = null;
		WorldMenuHooks.ResetTestVehicleHandler = null;
		ResetControls();
		TouchInput.IsEnabled = false;
	}

	private double _refreshCheck;
	private System.Threading.Tasks.Task<string>? _memorySample;

	private static string ProcessMemory()
	{
		try
		{
			string rss = "?", pss = "?";
			foreach (var line in System.IO.File.ReadLines("/proc/self/smaps_rollup"))
			{
				if (!line.StartsWith("Rss:") && !line.StartsWith("Pss:")) continue;
				var value = (long.Parse(line.Split(' ',StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture)/1024).ToString();
				if (line.StartsWith("Rss:")) rss = value;
				else pss = value;
			}
			return rss + "/" + pss;
		}
		catch (Exception) { return "n/a"; }
	}
	public override void _Process(double delta)
	{
		RoadEffects();
		_refreshCheck += delta;
		if (_refreshCheck >= 2)
		{
			_refreshCheck = 0;
			if (OS.HasFeature("android"))
			{
				MobileGraphicsSettings.ApplyFrameLimit();
				if (_memorySample is { IsCompletedSuccessfully: true })
					Engine.Singleton.SetMeta("process_mb",_memorySample.Result);
				if (_memorySample == null || _memorySample.IsCompleted)
					_memorySample = System.Threading.Tasks.Task.Run(ProcessMemory);
			}
		}
		if (_layer is not { Visible: true } || _statsLabel is null)
			return;

		if (!PerfTelemetryRecorder.Shared.Enabled)
		{
			ProcessVisibleHud(delta);
			return;
		}
		var start = System.Diagnostics.Stopwatch.GetTimestamp();
		try { ProcessVisibleHud(delta); }
		finally { PerfTelemetryRecorder.Shared.SetMobileUiMs(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds); }
	}

	private void ProcessVisibleHud(double delta)
	{
		// Bake at most 1 queued 3D thumbnail per frame when inventory is visible
		if (!Main.IsHeadlessServer) _thumbnailCache?.Tick();

		// Controlled hold-to-place repeat (Single mode only, respects cooldown)
		if (_placeHeld && _driving != true && _playLayer is { Visible: true } &&
		    GToolManager.Construct.BatchMode is BatchBuildMode.Single)
		{
			_placeRepeatTimer -= delta;
			if (_placeRepeatTimer <= 0)
			{
				_placeRepeatTimer = BatchPlacementHelper.HoldRepeatCooldownSeconds;
				OnPlacePressed();
			}
		}

		if (_deleteHeld && _driving != true && _playLayer is { Visible: true } && (_deleteDelay -= delta) <= 0)
		{
			_deleteDelay = .32;
			OnDeletePressed();
		}
		WorkshopTick(delta);
		TelemetryTick(delta);
		ChatTick(delta);
		TemplatesTick();
		AudioTick(delta);
		UpdateDriveMode();
		_statsTimer += delta;
		if (_statsTimer < 0.5)
			return;

		_statsTimer = 0;
		var fpsInt = (int)Math.Round(Engine.GetFramesPerSecond(), MidpointRounding.AwayFromZero);
		var res = MobileLanguage.T(MobileGraphicsSettings.GetResolutionLabel(MobileGraphicsSettings.Resolution));
		if (fpsInt != _lastStatsFps || !string.Equals(res, _lastStatsRes, StringComparison.Ordinal))
		{
			_lastStatsFps = fpsInt;
			_lastStatsRes = res;
			if (_statsLabel is not null) _statsLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{fpsInt} FPS | {res}");
		}
		RefreshBuildAuxState();
	}

	private static void ApplyTickRate()
	{
		Engine.PhysicsTicksPerSecond = MobileGraphicsSettings.ValidRate(MobileGraphicsSettings.SoloHz,
			!GSessionManager.IsActive || EnsembleRoot.Scripts.Plots.PlotHandle.IsStreaming);
	}

	private void OnSessionStarted()
	{
		ApplyTickRate();
		_assetsLoaded = false;
		ResetControls();
		TouchInput.IsEnabled = _isEnabledOnPlatform;
		UpdateVisibility();
		TryPopulateHotbar();
		RefreshLanguage();
	}

	private void OnSessionStopped()
	{
		Engine.PhysicsTicksPerSecond = 120;
		CancelFieldRequest();
		CleanupChat();
		_liveLift.Clear();
		_hand = true;
		ClearPendingVehicleRequests();
		StopFeedbackAudio();
		if (_guide != null) _guide.Visible=false;
		CloseGarage();
		ShowKit(false);
		SetWorkshopMode("");
		SetTelemetryVisible(false);
		TouchInput.RemoteActive = TouchInput.Flying = false;
		TouchInput.CrouchToggled = false;
		_starterOffered = false;
		SetWorldMenuVisible(false);
		ResetControls();
		SetInventoryVisible(false);
		SetPauseVisible(false);
		UpdateVisibility();
	}

	private void OnSnapshotsFinished()
	{
		_assetsLoaded = false;
		TryPopulateHotbar();
		UpdatePlotButton();
	}

	private void OnLocalPlotChanged(GdPlot? plot)
	{
		UpdatePlotButton();
		if (plot is not null && _isEnabledOnPlatform)
			Callable.From(EquipAfterClaim).CallDeferred();
	}

	private void EquipAfterClaim()
	{
		if (!_hand && IsInsideTree() && IsLocalPlotSpawned is false && _assetsLoaded && _hotbarAssetIds[_selectedHotbarSlot] >= 0)
			EquipAsset(_hotbarAssetIds[_selectedHotbarSlot]);
	}

	private void UpdateVisibility()
	{
		if (_layer is null)
			return;

		var show = GSessionManager.IsActive && _isEnabledOnPlatform;
		if (_launch != null)
		{
			_launch.Visible = !show;
			if (_leaveGame != null) _leaveGame.Visible = show;
			if (_guideStart != null) _guideStart.Visible = show;
			if (show)
			{
				_roomPassword?.Clear();
				LaunchError("");
			}
			UpdatePlayLayer();
		}
		_layer.Visible = show || _launch != null && !Main.IsHeadlessServer;
		TouchInput.IsEnabled = show;
		Log.Information(
			"MobileHud: UpdateVisibility show={Show} (sessionActive={SessionActive}, enabled={Enabled}, playLayerVisible={PlayVisible}, rootAlpha={Alpha:F2})",
			show, GSessionManager.IsActive, _isEnabledOnPlatform, _playLayer?.Visible, _playLayer?.Modulate.A);

		if (!show)
		{
			StopFeedbackAudio();
			ResetControls();
		}
	}

	private void OnSpawnStateChanged(bool? _)
	{
		UpdatePlotButton();
		RefreshWorldMenuState();
		RefreshHudModeVisibility();
	}

	private void UpdatePlotButton()
	{
		if (_claimPlotButton is null)
			return;

		_claimPlotButton.Visible = LocalPlot is null;
		RefreshWorldMenuState();
	}

	private void BuildUi()
	{
		_layer = new CanvasLayer { Name = "MobileHudLayer", Layer = 20 };
		AddChild(_layer);

		_root = new Control
		{
			Name = "MobileHudRoot",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_layer.AddChild(_root);

		_playLayer = new Control
		{
			Name = "PlayLayer",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_playLayer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_root.AddChild(_playLayer);

		BuildLookArea(_playLayer);
		BuildCrosshair(_playLayer);
		BuildContextInteract(_playLayer);
		BuildChat(_playLayer);
		BuildTopBar(_playLayer);
		BuildJoystick(_playLayer);
		BuildActionButtons(_playLayer);
		BuildBuildAuxBar(_playLayer);
		BuildHotbar(_playLayer);
		BuildQuickTools(_playLayer);
		BuildGarage(_playLayer, _root);
		BuildWorkshop(_playLayer);
		BuildTelemetryPanel(_playLayer);
		BuildRoadKit(_playLayer);
		BuildKit(_root);
		BuildInventoryOverlay(_root);
		BuildPauseOverlay(_root);
		BuildHudEditorBar(_root);
		if (IsMobilePlatform || Main.IsHeadlessServer) BuildLaunch(_root);

		FitDisplay();
		GetViewport().SizeChanged += FitDisplay;
		ApplyControlLayout();
		RefreshSettingsButtons();
		RefreshHotbarVisuals();
		RefreshBuildAuxState();
		Log.Information(
			"MobileHud: UI tree built (layer={LayerName}, children={ChildCount}, hotbarSlots={HotbarCount})",
			_layer.Name, _playLayer.GetChildCount(), _hotbarButtons.Length);
	}

	private void BuildCrosshair(Control parent)
	{
		var crosshair = new Label
		{
			Name = "Crosshair",
			Text = "+",
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		crosshair.AddThemeFontSizeOverride("font_size", 28);
		crosshair.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.85f));
		crosshair.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.7f));
		crosshair.AnchorLeft = 0.5f;
		crosshair.AnchorRight = 0.5f;
		crosshair.AnchorTop = 0.5f;
		crosshair.AnchorBottom = 0.5f;
		crosshair.OffsetLeft = -20;
		crosshair.OffsetRight = 20;
		crosshair.OffsetTop = -20;
		crosshair.OffsetBottom = 20;
		parent.AddChild(crosshair);
	}

	private void BuildLookArea(Control parent)
	{
		_lookArea = new Control
		{
			Name = "CameraLookZone",
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_lookArea.AnchorLeft = 0.32f;
		_lookArea.AnchorRight = 1.0f;
		_lookArea.AnchorTop = 0.0f;
		_lookArea.AnchorBottom = 1.0f;
		_lookArea.GuiInput += OnLookAreaInput;
		parent.AddChild(_lookArea);
	}

	private void OnLookAreaInput(InputEvent @event)
	{
		switch (@event)
		{
			case InputEventScreenTouch touch:
				if (touch.Pressed && _lookFinger == -1 && touch.Index != _joystickFinger)
					_lookFinger = touch.Index;
				else if (!touch.Pressed && touch.Index == _lookFinger)
					_lookFinger = -1;
				break;

			case InputEventScreenDrag drag when drag.Index == _lookFinger:
				TouchInput.AddLookDelta(drag.Relative);
				break;
		}
	}

	private void BuildTopBar(Control parent)
	{
		var topBar = new HBoxContainer
		{
			Name = "TopBar",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		topBar.AnchorLeft = 0.0f;
		topBar.AnchorRight = 1.0f;
		topBar.AnchorTop = 0.0f;
		topBar.AnchorBottom = 0.0f;
		topBar.OffsetLeft = 16;
		topBar.OffsetTop = 12;
		topBar.OffsetRight = -16;
		topBar.OffsetBottom = 64;
		topBar.AddThemeConstantOverride("separation", 10);
		parent.AddChild(topBar);

		var menuBtn = MakeButton("MENU", 92, 48, ButtonBg);
		menuBtn.Pressed += () =>
		{
			SetWorldMenuVisible(false);
			SetPauseVisible(true);
		};
		topBar.AddChild(menuBtn);

		BuildWorldMenu(_root!, topBar);

		Glyph(menuBtn,"menu",68);
		Glyph(_worldMenuButton!,"world",68);


		_claimPlotButton = MakeButton("CLAIM PLOT", 150, 48, AccentBg);
		_claimPlotButton.Pressed += OnClaimPlotPressed;
		topBar.AddChild(_claimPlotButton);

		topBar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });

		_cameraButton = MakeButton("CAM", 84, 48, ButtonBg);
		_cameraButton.Pressed += () =>
		{
			if (PopperCam.ActiveLocal is { } cam)
				cam.CycleMode();
			RefreshWorldMenuState();
			RefreshHudModeVisibility();
		};
		var tools = MakeButton("tools",68,68,ButtonBg);
		Glyph(tools,"tools",68);
		tools.Pressed += () => ShowKit(true);
		topBar.AddChild(tools);
		Glyph(_cameraButton,"camera",68);
		topBar.AddChild(_cameraButton);

		var statsPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		statsPanel.AddThemeStyleboxOverride("panel",Art("panels/dialog",24));
		_lastStatsFps = -1;
		_lastStatsRes = null;
		_statsLabel = new Label
		{
			Text = "...",
			VerticalAlignment = VerticalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_statsLabel.AddThemeFontSizeOverride("font_size", 15);
		_statsLabel.CustomMinimumSize = new Vector2(130, 40);
		_statsLabel.HorizontalAlignment = HorizontalAlignment.Center;
		statsPanel.AddChild(_statsLabel);
		statsPanel.Visible = false; topBar.AddChild(statsPanel);
	}

	private void BuildJoystick(Control parent)
	{
		_joystickArea = new Control
		{
			Name = "VirtualJoystick",
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_joystickArea.AnchorLeft = 0.0f;
		_joystickArea.AnchorRight = 0.0f;
		_joystickArea.AnchorTop = 1.0f;
		_joystickArea.AnchorBottom = 1.0f;
		_joystickArea.GuiInput += OnJoystickInput;
		parent.AddChild(_joystickArea);

		_joystickBase = new Panel
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_joystickArea.AddChild(_joystickBase);

		_joystickKnob = new Panel
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_joystickBase.AddChild(_joystickKnob);
	}

	private void ApplyControlLayout()
	{
		var scale = ControlScale;
		var offsetX = JoystickOffsetX;
		var offsetY = JoystickOffsetY;

		if (_joystickArea is not null && _joystickBase is not null && _joystickKnob is not null)
		{
			_joystickRadius = BaseJoystickRadius * scale;
			var pad = BaseJoystickPad * scale;
			var areaSize = _joystickRadius * 2f + pad * 2f;
			var knobSize = 90f * scale;

			var joyDrag = LoadHudOffset("joystick");
			var left = BaseJoystickLeft + offsetX + joyDrag.X;
			var bottom = BaseJoystickBottom + offsetY - joyDrag.Y;

			_joystickArea.OffsetLeft = left;
			_joystickArea.OffsetBottom = -bottom;
			_joystickArea.OffsetRight = left + areaSize;
			_joystickArea.OffsetTop = -bottom - areaSize;

			_joystickBase.Position = new Vector2(pad, pad);
			_joystickBase.Size = new Vector2(_joystickRadius * 2f, _joystickRadius * 2f);
			_joystickBase.CustomMinimumSize = _joystickBase.Size;
			_joystickBase.AddThemeStyleboxOverride("panel",
				MakeCircleStyle(new Color(1, 1, 1, 0.16f), (int)_joystickRadius));

			_joystickKnob.Size = new Vector2(knobSize, knobSize);
			_joystickKnob.Position = new Vector2(_joystickRadius - knobSize * 0.5f, _joystickRadius - knobSize * 0.5f);
			_joystickKnob.AddThemeStyleboxOverride("panel",
				MakeCircleStyle(new Color(1, 1, 1, 0.65f), (int)(knobSize * 0.5f)));

			_joystickCenter = _joystickBase.Position + new Vector2(_joystickRadius, _joystickRadius);
		}

		if (_actionGrid is null || _jump is null) return;
		var size = Math.Clamp(88f * scale,76,110);
		void Round(Button b, string key, float x, float y)
		{
			Glyph(b,key,size);
			b.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
			b.OffsetLeft = -x-size; b.OffsetTop = -y-size;
			b.OffsetRight = -x; b.OffsetBottom = -y;
		}
		var jumpOff = LoadHudOffset("jump");
		var crouchOff = LoadHudOffset("crouch");
		var actionOff = LoadHudOffset("actions");

		// Ergonomic diagonal thumb layout for Jump / Crouch and Jetpack Up / Down
		Round(_jump, TouchInput.Flying ? "up" : "jump", 34 - jumpOff.X, 42 - jumpOff.Y);
		Round(_crouchButton!, TouchInput.Flying ? "down" : "crouch", 34 + size + 18 - crouchOff.X, 42 - crouchOff.Y);

		_rotateButton!.Visible = false;
		Glyph(_deleteButton!, "bin", size);
		Glyph(_placeButton!, "block", size);
		_actionGrid.Columns = 2;
		_actionGrid.AddThemeConstantOverride("h_separation", 14);
		_actionGrid.OffsetRight = -34 + actionOff.X;
		_actionGrid.OffsetLeft = -34 - 2 * size - 14 + actionOff.X;
		_actionGrid.OffsetBottom = -56 - size - 16 + actionOff.Y;
		_actionGrid.OffsetTop = -56 - 2 * size - 16 + actionOff.Y;

		if (_rotateAxisBar is not null)
		{
			_rotateAxisBar.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
			_rotateAxisBar.AddThemeConstantOverride("separation", 10);
			_rotateAxisBar.OffsetRight = -34 + actionOff.X;
			_rotateAxisBar.OffsetLeft = -34 - 246 + actionOff.X;
			_rotateAxisBar.OffsetBottom = -56 - 2 * size - 30 + actionOff.Y;
			_rotateAxisBar.OffsetTop = -56 - 2 * size - 88 + actionOff.Y;
		}
	}

	private void OnJoystickInput(InputEvent @event)
	{
		switch (@event)
		{
			case InputEventScreenTouch touch:
				if (touch.Pressed && _joystickFinger == -1 && touch.Index != _lookFinger)
				{
					_joystickFinger = touch.Index;
					UpdateJoystickKnob(touch.Position);
				}
				else if (!touch.Pressed && touch.Index == _joystickFinger)
				{
					_joystickFinger = -1;
					ResetJoystickKnob();
				}
				break;

			case InputEventScreenDrag drag when drag.Index == _joystickFinger:
				UpdateJoystickKnob(drag.Position);
				break;
		}
	}

	private void UpdateJoystickKnob(Vector2 localPos)
	{
		if (_joystickKnob is null)
			return;

		var offset = localPos - _joystickCenter;
		var dist = offset.Length();
		var clamped = dist > _joystickRadius ? offset / dist * _joystickRadius : offset;
		_joystickKnob.Position = new Vector2(_joystickRadius, _joystickRadius) + clamped - _joystickKnob.Size * 0.5f;

		var normalized = clamped / _joystickRadius;
		TouchInput.MoveVector = normalized.Length() < JoystickDeadzone ? Vector2.Zero : normalized;
	}

	private void ResetJoystickKnob()
	{
		if (_joystickKnob is not null)
			_joystickKnob.Position = new Vector2(_joystickRadius, _joystickRadius) - _joystickKnob.Size * 0.5f;

		TouchInput.MoveVector = Vector2.Zero;
	}

	private void BuildActionButtons(Control parent)
	{
		_actionGrid = new GridContainer
		{
			Name = "ActionButtons",
			Columns = 2,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_actionGrid.AnchorLeft = 1.0f;
		_actionGrid.AnchorRight = 1.0f;
		_actionGrid.AnchorTop = 1.0f;
		_actionGrid.AnchorBottom = 1.0f;
		parent.AddChild(_actionGrid);

		// ENVANTER / INVENTORY button (clean top-left column under MENÜ)
		var invBtn = MakeButton("INVENTORY", 132, 54, ButtonBg);
		invBtn.Pressed += () => SetInventoryVisible(_inventoryOverlay is not { Visible: true });
		_inventoryKey = invBtn;
		Glyph(invBtn, "bag", 76);
		Pin(parent, invBtn, 0, 0);
		invBtn.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		invBtn.OffsetLeft = 318; invBtn.OffsetTop = -94;
		invBtn.OffsetRight = 394; invBtn.OffsetBottom = -18;

		// Crouch toggle button (compact on left-side action column)
		_crouchButton = MakeButton("CROUCH", 92, 48, ButtonBg);
		_crouchButton.ButtonDown += () =>
		{
			if (TouchInput.Flying) TouchInput.Descend = true;
			else TouchInput.CrouchToggled = !TouchInput.CrouchToggled;
		};
		_crouchButton.ButtonUp += () => TouchInput.Descend = false;

		_rotateButton = MakeButton("ROT", 106, 64, ButtonBg);
		_rotateButton.Pressed += OnRotatePressed;
		_actionGrid.AddChild(_rotateButton);

		_deleteButton = MakeButton("DEL", 106, 64, DangerBg);
		_deleteButton.ButtonDown += () => { _deleteHeld = true; _deleteDelay = .58; OnDeletePressed(); };
		_deleteButton.ButtonUp += () => _deleteHeld = false;
		

		_placeButton = MakeButton("PLACE", 106, 64, ActiveBg);
		_placeButton.ButtonDown += () =>
		{
			_placeHeld = true;
			_placeRepeatTimer = BatchPlacementHelper.HoldRepeatCooldownSeconds * 1.4;
			OnPlacePressed();
		};
		_placeButton.ButtonUp += () => _placeHeld = false;
		_actionGrid.AddChild(_placeButton);
		_actionGrid.AddChild(_deleteButton);

		var useBtn = MakeButton("EXIT SEAT", 118, 56, ButtonBg);
		useBtn.Pressed += OnUsePressed;
		_exitKey = useBtn;
		Pin(parent, useBtn, 16, 96);

		var jumpBtn = MakeButton("JUMP", 106, 64, ButtonBg);
		_jump = jumpBtn;
		jumpBtn.ButtonDown += () => {
			var now = Time.GetTicksMsec();
			if (_lastJump > 0 && now - _lastJump < 315)
			{
				TouchInput.Flying = !TouchInput.Flying;
				TouchInput.CrouchToggled = false;
				_lastJump = 0;
				RefreshHudModeVisibility();
			}
			else _lastJump = now;
			TouchInput.JumpPressed = true;
		};
		jumpBtn.ButtonUp += static () => TouchInput.JumpPressed = false;
		parent.AddChild(jumpBtn);
		parent.AddChild(_crouchButton);
		Glyph(useBtn,"exit",78);
		_actionGrid.Columns = 3;

		_rotateAxisBar = new HBoxContainer
		{
			Name = "RotateAxisBar",
			Alignment = BoxContainer.AlignmentMode.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_rotateAxisBar.AnchorLeft = 1.0f;
		_rotateAxisBar.AnchorRight = 1.0f;
		_rotateAxisBar.AnchorTop = 1.0f;
		_rotateAxisBar.AnchorBottom = 1.0f;
		parent.AddChild(_rotateAxisBar);

		var rotXBtn = MakeButton("X 90°", 76, 54, new Color(0.76f, 0.22f, 0.22f, 0.92f));
		rotXBtn.Pressed += static () => RotateConstructAxis(Vector3.Axis.X);
		_rotateAxisBar.AddChild(rotXBtn);

		var rotYBtn = MakeButton("Y 90°", 76, 54, new Color(0.20f, 0.64f, 0.28f, 0.92f));
		rotYBtn.Pressed += static () => RotateConstructAxis(Vector3.Axis.Y);
		_rotateAxisBar.AddChild(rotYBtn);

		var rotZBtn = MakeButton("Z 90°", 76, 54, new Color(0.20f, 0.44f, 0.84f, 0.92f));
		rotZBtn.Pressed += static () => RotateConstructAxis(Vector3.Axis.Z);
		_rotateAxisBar.AddChild(rotZBtn);
	}

	private void BuildBuildAuxBar(Control parent)
	{
		_lastSymmetryAxes = null;
		_lastBatchMode = null;
		_lastBuildAuxTurkish = null;
		_buildAuxBar = new HBoxContainer
		{
			Name = "BuildAuxBar",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_buildAuxBar.AddThemeConstantOverride("separation", 6);
		Pin(parent, _buildAuxBar, 160, 140);

		_symXButton = MakeButton("SYM X", 66, 38, ButtonBg);
		_symXButton.Pressed += () =>
		{
			GToolManager.Construct.ToggleSymmetryAxis(SymmetryAxes.X);
			RefreshBuildAuxState();
		};
		_buildAuxBar.AddChild(_symXButton);

		_symYButton = MakeButton("SYM Y", 66, 38, ButtonBg);
		_symYButton.Pressed += () =>
		{
			GToolManager.Construct.ToggleSymmetryAxis(SymmetryAxes.Y);
			RefreshBuildAuxState();
		};
		_buildAuxBar.AddChild(_symYButton);

		_symZButton = MakeButton("SYM Z", 66, 38, ButtonBg);
		_symZButton.Pressed += () =>
		{
			GToolManager.Construct.ToggleSymmetryAxis(SymmetryAxes.Z);
			RefreshBuildAuxState();
		};
		_buildAuxBar.AddChild(_symZButton);

		_batchModeButton = MakeButton("Batch: 1x", 104, 38, ButtonBg);
		_batchModeButton.Pressed += () =>
		{
			GToolManager.Construct.BatchMode = BatchPlacementHelper.NextMode(GToolManager.Construct.BatchMode);
			RefreshBuildAuxState();
		};
		_buildAuxBar.AddChild(_batchModeButton);
		var plane = MakeButton("SYM PLANE", 86, 38, ButtonBg);
		plane.Pressed += () => GToolManager.Construct.SetSymmetryPlaneAtPreview();
		_buildAuxBar.AddChild(plane);
	}

	private int _lastStatsFps = -1;
	private string? _lastStatsRes;
	private SymmetryAxes? _lastSymmetryAxes;
	private BatchBuildMode? _lastBatchMode;
	private bool? _lastBuildAuxTurkish;
	private StyleBox? _buildAuxNormalStyle;
	private StyleBox? _buildAuxActiveStyle;
	private StyleBox? _buildAuxDangerStyle;

	private void RefreshBuildAuxState()
	{
		if (_buildAuxBar is null || EnsembleRoot.Tooling.ToolManager.Instance?.Construct is not { } construct)
			return;

		var sym = construct.SymmetryAxes;
		var mode = construct.BatchMode;
		var isTurkish = MobileLanguage.IsTurkish;
		if (sym == _lastSymmetryAxes && mode == _lastBatchMode && isTurkish == _lastBuildAuxTurkish)
			return;

		_buildAuxNormalStyle ??= MakeStyle(ButtonBg, 6);
		_buildAuxActiveStyle ??= MakeStyle(ActiveBg, 6);
		_buildAuxDangerStyle ??= MakeStyle(DangerBg, 6);

		if (sym != _lastSymmetryAxes)
		{
			_lastSymmetryAxes = sym;
			if (_symXButton is not null)
				_symXButton.AddThemeStyleboxOverride("normal", (sym & SymmetryAxes.X) != 0 ? _buildAuxActiveStyle : _buildAuxNormalStyle);
			if (_symYButton is not null)
				_symYButton.AddThemeStyleboxOverride("normal", (sym & SymmetryAxes.Y) != 0 ? _buildAuxActiveStyle : _buildAuxNormalStyle);
			if (_symZButton is not null)
				_symZButton.AddThemeStyleboxOverride("normal", (sym & SymmetryAxes.Z) != 0 ? _buildAuxActiveStyle : _buildAuxNormalStyle);
		}
		if (_batchModeButton is not null && (mode != _lastBatchMode || isTurkish != _lastBuildAuxTurkish))
		{
			_lastBatchMode = mode;
			_lastBuildAuxTurkish = isTurkish;
			_batchModeButton.Text = MobileLanguage.T(BatchPlacementHelper.GetDisplayKey(mode));
			_batchModeButton.AddThemeStyleboxOverride("normal",
				mode is BatchBuildMode.Single ? _buildAuxNormalStyle : mode is BatchBuildMode.BulkDelete ? _buildAuxDangerStyle : _buildAuxActiveStyle);
		}
	}

	private void RefreshHudModeVisibility()
	{
		var seated = _driving == true;
		var inBuild = !seated && LocalPlot != null;
		if (_crouchButton is null || _jump is null) return;
		_crouchButton.Visible = _jump.Visible = !seated;
		_actionGrid!.Visible = inBuild && !_hand && _workshopMode.Length == 0;
		if (_quickTools != null) _quickTools.Visible = inBuild || TouchInput.RemoteActive;
		RefreshQuickTools();
		_inventoryKey.Visible = !seated;
		if (_playLayer?.GetNodeOrNull<Control>("Hotbar") is { } bar) bar.Visible = inBuild;
		if (_buildAuxBar != null) _buildAuxBar.Visible = inBuild;
		if (_rotateAxisBar != null) _rotateAxisBar.Visible = inBuild && !_hand && _workshopMode.Length == 0;
		_history.Visible = inBuild;
		_toolsKey.Visible = inBuild;
		ApplyControlLayout();
	}

	private void BuildHotbar(Control parent)
	{
		var bar = new HBoxContainer
		{
			Name = "Hotbar",
			Alignment = BoxContainer.AlignmentMode.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		bar.AddThemeConstantOverride("separation", 6);
		bar.AnchorLeft = 0.5f;
		bar.AnchorRight = 0.5f;
		bar.AnchorTop = 1.0f;
		bar.AnchorBottom = 1.0f;
		bar.OffsetLeft = -320;
		bar.OffsetRight = 320;
		bar.OffsetTop = -90;
		bar.OffsetBottom = -12;
		parent.AddChild(bar);

		_hotbarButtons = new Button[HotbarSlotCount];
		for (var i = 0; i < HotbarSlotCount; i++)
		{
			var slotIndex = i;
			var btn = MakeButton($"{i + 1}", 68, 68, ButtonBg);
			btn.AddThemeFontSizeOverride("font_size", 13);
			btn.ClipText = true;
			btn.Pressed += () => OnHotbarSlotPressed(slotIndex);
			_hotbarButtons[i] = btn;
			bar.AddChild(btn);
		}
	}

	private void BuildPauseOverlay(Control parent)
	{
		_pauseOverlay = new PanelContainer
		{
			Name = "PauseOverlay",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_pauseOverlay.AddThemeStyleboxOverride("panel",Art("panels/window_medium",24));
		_pauseOverlay.AnchorLeft = 0.14f;
		_pauseOverlay.AnchorRight = 0.86f;
		_pauseOverlay.AnchorTop = 0.08f;
		_pauseOverlay.AnchorBottom = 0.92f;
		parent.AddChild(_pauseOverlay);

		var scroll = new ScrollContainer();
		_pauseOverlay.AddChild(scroll);

		var vbox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		vbox.AddThemeConstantOverride("separation", 12);
		scroll.AddChild(vbox);

		var title = new Label { Text = MobileLanguage.T("Pause & Settings"), HorizontalAlignment = HorizontalAlignment.Center };
		title.SetMeta("mobile_text", "Pause & Settings");
		title.AddThemeFontSizeOverride("font_size", 26);
		vbox.AddChild(title);

		var resumeBtn = MakeButton("Resume", 0, 54, AccentBg);
		resumeBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		resumeBtn.Pressed += () => SetPauseVisible(false);
		vbox.AddChild(resumeBtn);
		BuildFeedback(_playLayer!,vbox);

		_languageButton = MakeButton(MobileLanguage.Choice, 0, 48, ButtonBg);
		_languageButton.Pressed += () =>
		{
			MobileLanguage.IsTurkish = !MobileLanguage.IsTurkish;
			RefreshLanguage();
		};
		vbox.AddChild(_languageButton);

		var profiles = new HFlowContainer();
		vbox.AddChild(profiles);
		foreach (var (profileName, profile) in new[] {
			(L("Düşük","Low"), GraphicsProfile.Low),
			(L("Orta","Medium"), GraphicsProfile.Medium),
			(L("Yüksek","High"), GraphicsProfile.High),
			("Ultra", GraphicsProfile.Ultra)})
		{
			var choice = MakeButton(profileName,126,58,ButtonBg);
			choice.Pressed += () =>
			{
				MobileGraphicsSettings.ApplyProfile(profile);
				RefreshSettingsButtons();
			};
			profiles.AddChild(choice);
		}
		var resLabel = new Label { Text = MobileLanguage.T("3D Render Resolution (UI stays sharp):") };
		resLabel.SetMeta("mobile_text", "3D Render Resolution (UI stays sharp):");
		resLabel.AddThemeFontSizeOverride("font_size", 18);
		vbox.AddChild(resLabel);

		var resRow = new HFlowContainer();
		resRow.AddThemeConstantOverride("h_separation", 8);
		resRow.AddThemeConstantOverride("v_separation", 8);
		foreach (var res in MobileGraphicsSettings.AllResolutions)
		{
			var btn = MakeButton(MobileGraphicsSettings.GetResolutionLabel(res), 96, 48, ButtonBg);
			btn.Pressed += () =>
			{
				MobileGraphicsSettings.Resolution = res;
				RefreshSettingsButtons();
			};
			_resButtons[res] = btn;
			resRow.AddChild(btn);
		}
		vbox.AddChild(resRow);

		var fpsLabel = new Label { Text = MobileLanguage.T("FPS Limit:") };
		fpsLabel.SetMeta("mobile_text", "FPS Limit:");
		fpsLabel.AddThemeFontSizeOverride("font_size", 18);
		vbox.AddChild(fpsLabel);

		var fpsRow = new HFlowContainer();
		fpsRow.AddThemeConstantOverride("h_separation", 8);
		fpsRow.AddThemeConstantOverride("v_separation", 8);
		foreach (var fps in MobileGraphicsSettings.AllFpsLimits)
		{
			var btn = MakeButton(MobileGraphicsSettings.GetFpsLimitLabel(fps), 112, 48, ButtonBg);
			btn.Pressed += () =>
			{
				MobileGraphicsSettings.FpsLimit = fps;
				RefreshSettingsButtons();
			};
			_fpsButtons[fps] = btn;
			fpsRow.AddChild(btn);
		}
		vbox.AddChild(fpsRow);
		var timing = new HFlowContainer();
		vbox.AddChild(timing);
		var sync = new CheckButton { Text = "VSync", ButtonPressed = MobileGraphicsSettings.SyncDisplay };
		sync.Toggled += value => MobileGraphicsSettings.SyncDisplay = value;
		if (OS.HasFeature("android"))
		{
			sync.Free();
			timing.AddChild(new Label { Text = L("VSync · Sistem", "VSync · System") });
		}
		else timing.AddChild(sync);
		timing.AddChild(new Label { Text = L("Tek oyuncu fiziği", "Solo physics") });
		var climate = new HFlowContainer();
		vbox.AddChild(climate);
		void ChooseWorld(string key, string[] choices)
		{
			var current=Math.Clamp(UserData.GetValue(Section,key,0).AsInt32(),0,2);
			Engine.Singleton.SetMeta(key,current);
			var select=MakeButton(choices[current],268,48,ButtonBg);
			climate.AddChild(select);
			select.Pressed+=()=>{
				current=(current+1)%3;
				select.Text=choices[current];
				Engine.Singleton.SetMeta(key,current);
				UserData.SetValue(Section,key,current);
			};
		}
		ChooseWorld("formnix_day",[L("Saat • Döngü","Time • Cycle"),L("Saat • Gündüz","Time • Day"),L("Saat • Gece","Time • Night")]);
		ChooseWorld("formnix_weather",[L("Hava • Otomatik","Weather • Auto"),L("Hava • Açık","Weather • Clear"),L("Hava • Yağmur","Weather • Rain")]);
		var rates = new ButtonGroup();
		foreach (var hz in new[] {60,90,120})
		{
			var rate = MakeButton($"{hz} Hz",105,48,ButtonBg);
			rate.ToggleMode = true;
			rate.ButtonGroup = rates;
			rate.ButtonPressed = hz == MobileGraphicsSettings.SoloHz;
			rate.Pressed += () => { MobileGraphicsSettings.SoloHz = hz; ApplyTickRate(); };
			timing.AddChild(rate);
		}

		(_sensitivitySlider, _sensitivityValueLabel) = AddSliderRow(
			vbox, "Camera Sensitivity:", 0.25, 3.0, 0.05, PopperCam.MouseSensitivity,
			val =>
			{
				PopperCam.MouseSensitivity = (float)val;
				if (_sensitivityValueLabel is not null)
					_sensitivityValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{val:F2}x");
			});

		(_controlScaleSlider, _controlScaleValueLabel) = AddSliderRow(
			vbox, "Control Size:", 0.8, 1.4, 0.05, ControlScale,
			val =>
			{
				ControlScale = (float)val;
				ApplyControlLayout();
				if (_controlScaleValueLabel is not null)
					_controlScaleValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{val * 100:F0}%");
			});

		(_joystickXSlider, _joystickXValueLabel) = AddSliderRow(
			vbox, "Joystick Offset X:", -60, 120, 5, JoystickOffsetX,
			val =>
			{
				JoystickOffsetX = (float)val;
				ApplyControlLayout();
				if (_joystickXValueLabel is not null)
					_joystickXValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{val:+0;-0;0} dp");
			});

		(_joystickYSlider, _joystickYValueLabel) = AddSliderRow(
			vbox, "Joystick Offset Y:", -80, 60, 5, JoystickOffsetY,
			val =>
			{
				JoystickOffsetY = (float)val;
				ApplyControlLayout();
				if (_joystickYValueLabel is not null)
					_joystickYValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{val:+0;-0;0} dp");
			});

		AddSliderRow(vbox, L("Saydamlık","Opacity"),.4,1,.05,_playLayer!.Modulate.A, value => {
			_playLayer.Modulate = Colors.White with { A = (float)value };
			UserData.SetValue(Section,"hud_alpha",value);
		});
		var vibration = MakeButton(L("Titreşim","Vibration"),180,56,ButtonBg);
		vibration.ToggleMode = true;
		vibration.ButtonPressed = Haptics;
		vibration.Toggled += on => UserData.SetValue(Section,"haptic",on);
		vbox.AddChild(vibration);
		var resetControlsBtn = MakeButton("Reset Controls", 190, 46, ButtonBg);
		resetControlsBtn.Pressed += () =>
		{
			PopperCam.MouseSensitivity = 1.0f;
			ControlScale = 1.0f;
			JoystickOffsetX = 0f;
			JoystickOffsetY = 0f;
			UserData.SetValue(Section,"hud_alpha",1f); _playLayer!.Modulate=Colors.White;
			ApplyControlLayout();
			RefreshSettingsButtons();
		};
		var hudEditorBtn = MakeButton(L("HUD Düzenleyici", "HUD Editor"), 210, 48, AccentBg);
		hudEditorBtn.Pressed += () => SetHudEditorActive(true);
		var hudBtnsRow = new HBoxContainer();
		hudBtnsRow.AddThemeConstantOverride("separation", 12);
		hudBtnsRow.AddChild(hudEditorBtn);
		hudBtnsRow.AddChild(resetControlsBtn);
		vbox.AddChild(hudBtnsRow);

		var togglesRow = new HFlowContainer();
		togglesRow.AddThemeConstantOverride("h_separation", 10);
		togglesRow.AddThemeConstantOverride("v_separation", 8);

		_shadowsButton = MakeButton("Shadows: Off", 170, 48, ButtonBg);
		_shadowsButton.Pressed += () =>
		{
			MobileGraphicsSettings.ShadowsEnabled = !MobileGraphicsSettings.ShadowsEnabled;
			RefreshSettingsButtons();
		};
		togglesRow.AddChild(_shadowsButton);

		_glowButton = MakeButton("Glow: Off", 150, 48, ButtonBg);
		_glowButton.Pressed += () =>
		{
			MobileGraphicsSettings.GlowEnabled = !MobileGraphicsSettings.GlowEnabled;
			RefreshSettingsButtons();
		};
		togglesRow.AddChild(_glowButton);

		_touchToggleButton = MakeButton("Touch HUD: On", 180, 48, ButtonBg);
		_touchToggleButton.Pressed += () =>
		{
			_isEnabledOnPlatform = !_isEnabledOnPlatform;
			IsHudEnabled = _isEnabledOnPlatform;
			RefreshSettingsButtons();
			UpdateVisibility();
		};
		togglesRow.AddChild(_touchToggleButton);
		_touchToggleButton.Visible = !IsMobilePlatform;

		_editorPanelsButton = MakeButton("Editor panels: Off", 210, 48, ButtonBg);
		_editorPanelsButton.Visible = IsMobilePlatform;
		_editorPanelsButton.Pressed += () =>
		{
			MobileEditorPanels.Toggle();
			RefreshSettingsButtons();
		};
		togglesRow.AddChild(_editorPanelsButton);

		vbox.AddChild(togglesRow);

		var quitBtn = MakeButton("Quit to Menu", 0, 54, DangerBg);
		quitBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		quitBtn.Pressed += () => _ = QuitSessionAsync();
		_leaveGame = quitBtn;
		vbox.AddChild(quitBtn);
	}

	private static (HSlider Slider, Label ValueLabel) AddSliderRow(
		VBoxContainer parent, string labelKey, double min, double max, double step, double initial,
		Action<double> onChanged)
	{
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 12);

		var label = new Label
		{
			Text = MobileLanguage.T(labelKey),
			CustomMinimumSize = new Vector2(210, 0),
			VerticalAlignment = VerticalAlignment.Center
		};
		label.SetMeta("mobile_text", labelKey);
		label.AddThemeFontSizeOverride("font_size", 17);
		row.AddChild(label);

		var slider = new HSlider
		{
			MinValue = min,
			MaxValue = max,
			Step = step,
			Value = initial,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(180, 36)
		};
		slider.ValueChanged += val => onChanged(val);
		row.AddChild(slider);

		var valueLabel = new Label
		{
			CustomMinimumSize = new Vector2(84, 0),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center
		};
		valueLabel.AddThemeFontSizeOverride("font_size", 16);
		row.AddChild(valueLabel);

		parent.AddChild(row);
		return (slider, valueLabel);
	}

	private void RefreshLanguage()
	{
		if (_root is not null)
			RefreshLocalizedText(_root);
		if (_languageButton is not null)
			_languageButton.Text = MobileLanguage.Choice;
		RefreshSettingsButtons();
		RefreshHotbarVisuals();
		RefreshWorldMenuState();
		RefreshBuildAuxState();
		UpdatePlotButton();
	}

	private static void RefreshLocalizedText(Node node)
	{
		if (node.HasMeta("mobile_text") && !node.HasMeta("glyph"))
		{
			var text = MobileLanguage.T(node.GetMeta("mobile_text").AsString());
			if (node is Button button)
				button.Text = text;
			else if (node is Label label)
				label.Text = text;
		}
		foreach (var child in node.GetChildren())
			RefreshLocalizedText(child);
	}

	private void RefreshSettingsButtons()
	{
		if (_editorPanelsButton is not null)
			_editorPanelsButton.Text = MobileLanguage.T(MobileEditorPanels.IsVisible ? "Editor panels: On" : "Editor panels: Off");
		foreach (var (res, btn) in _resButtons)
			btn.AddThemeStyleboxOverride(
				"normal", MakeStyle(res == MobileGraphicsSettings.Resolution ? ActiveBg : ButtonBg, 8));

		foreach (var (fps, btn) in _fpsButtons)
			btn.AddThemeStyleboxOverride(
				"normal", MakeStyle(fps == MobileGraphicsSettings.FpsLimit ? ActiveBg : ButtonBg, 8));

		if (_sensitivitySlider is not null)
			_sensitivitySlider.SetValueNoSignal(PopperCam.MouseSensitivity);
		if (_sensitivityValueLabel is not null)
			_sensitivityValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{PopperCam.MouseSensitivity:F2}x");

		if (_controlScaleSlider is not null)
			_controlScaleSlider.SetValueNoSignal(ControlScale);
		if (_controlScaleValueLabel is not null)
			_controlScaleValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{ControlScale * 100:F0}%");

		if (_joystickXSlider is not null)
			_joystickXSlider.SetValueNoSignal(JoystickOffsetX);
		if (_joystickXValueLabel is not null)
			_joystickXValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{JoystickOffsetX:+0;-0;0} dp");

		if (_joystickYSlider is not null)
			_joystickYSlider.SetValueNoSignal(JoystickOffsetY);
		if (_joystickYValueLabel is not null)
			_joystickYValueLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{JoystickOffsetY:+0;-0;0} dp");

		if (_shadowsButton is not null)
		{
			_shadowsButton.Text = MobileLanguage.T(MobileGraphicsSettings.ShadowsEnabled ? "Shadows: On" : "Shadows: Off");
			_shadowsButton.AddThemeStyleboxOverride(
				"normal", MakeStyle(MobileGraphicsSettings.ShadowsEnabled ? ActiveBg : ButtonBg, 8));
		}

		if (_glowButton is not null)
		{
			_glowButton.Text = MobileLanguage.T(MobileGraphicsSettings.GlowEnabled ? "Glow: On" : "Glow: Off");
			_glowButton.AddThemeStyleboxOverride(
				"normal", MakeStyle(MobileGraphicsSettings.GlowEnabled ? ActiveBg : ButtonBg, 8));
		}

		if (_touchToggleButton is not null)
		{
			_touchToggleButton.Text = MobileLanguage.T(_isEnabledOnPlatform ? "Touch HUD: On" : "Touch HUD: Off");
			_touchToggleButton.AddThemeStyleboxOverride(
				"normal", MakeStyle(_isEnabledOnPlatform ? ActiveBg : ButtonBg, 8));
		}
	}

	private void ResetControls()
	{
		_selectWorkshopRequested = false;
		_garageRequested = false;
		_deleteHeld = _placeHeld = false;
		ClearPedals();
		_lookFinger = _joystickFinger = -1;
		ResetJoystickKnob();
		_lastJump = 0;
		TouchInput.Reset();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationPaused)
			_thumbnailCache?.SetSuspended(true);
		else if (what == NotificationApplicationResumed)
			_thumbnailCache?.SetSuspended(false);
		if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
			ResetControls();
	}

	private void UpdatePlayLayer()
	{
		if (_playLayer is not null)
			_playLayer.Visible = (_hudEditorActive || (_launch?.Visible != true && !PanelOpen && _garage?.Visible != true && _pauseOverlay?.Visible != true && _inventoryOverlay?.Visible != true));
	}

	private void SetInventoryVisible(bool visible)
	{
		if (_inventoryOverlay is null)
			return;

		_inventoryOverlay.Visible = visible;
		UpdatePlayLayer();
		if (visible)
		{
			SetWorldMenuVisible(false);
			ResetControls();
			SetPauseVisible(false);
			RebuildInventory();
		}
	}

	private void SetPauseVisible(bool visible)
	{
		if (_pauseOverlay is null)
			return;

		if (_launch != null && !GSessionManager.IsActive) _launch.Visible = !visible;
		_pauseOverlay.Visible = visible;
		UpdatePlayLayer();
		if (visible)
		{
			SetWorldMenuVisible(false);
			ResetControls();
			if (_inventoryOverlay is not null)
				_inventoryOverlay.Visible = false;
			RefreshSettingsButtons();
		}
	}

	private void TryPopulateHotbar()
	{
		if (_assetsLoaded)
			return;

		var all = GAssets.GetAll().OrderBy(static a => a.Id).ToArray();
		if (all.Length == 0)
			return;

		_assetsLoaded = true;
		for (var i = 0; i < HotbarSlotCount; i++)
			_hotbarAssetIds[i] = i < all.Length ? all[i].Id : 0;

		RefreshHotbarVisuals();
	}

	private void RefreshHotbarVisuals()
	{
		for (var i = 0; i < _hotbarButtons.Length; i++)
		{
			var btn = _hotbarButtons[i];
			var id = _hotbarAssetIds[i];
			var name = _assetsLoaded && id >= 0 && GAssets.GetAsset(id) is { } asset ? ShortLabel(MobileLanguage.T(asset.Name)) : $"{i + 1}";
			btn.Text = name;
			if (_assetsLoaded && id >= 0 && !Main.IsHeadlessServer) {
				btn.Icon = _thumbnailCache?.GetCached(id);
				btn.ExpandIcon = true;
				btn.IconAlignment = HorizontalAlignment.Center;
				if (btn.Icon is null) _thumbnailCache?.Request(id);
				else btn.Text = "";
			}
			btn.AddThemeStyleboxOverride("normal", Art(!_hand && i==_selectedHotbarSlot && !_isDestructMode ? "controls/slot_selected":"controls/slot_normal",12));
		}
	}

	private void OnHotbarSlotPressed(int slot)
	{
		_selectedHotbarSlot = slot;
		_isDestructMode = false;
		RefreshHotbarVisuals();
		TryPopulateHotbar();

		var assetId = _hotbarAssetIds[slot];
		if (assetId >= 0)
			EquipAsset(assetId);
	}

	private void EquipAsset(int assetId)
	{
		_hand = false;
		if (_workshopMode.Length > 0) SetWorkshopMode("");
		RefreshHudModeVisibility();
		RefreshHotbarVisuals();
		if (PrepareBuild(() => EquipAsset(assetId))) return;
		_isDestructMode = false;
		if (LocalPlot is null)
		{
			Log.Verbose("MobileHud: Claim a plot before equipping ConstructTool");
			return;
		}

		GToolManager.Construct.SetAsset(assetId);
		if (!GToolManager.IsEnabled<ConstructTool>())
			GToolManager.Toggle<ConstructTool>();
		RefreshHotbarVisuals();
	}

	private void OnClaimPlotPressed()
	{
		var freePlot = GPlots.GetAll()
			.Where(static p => !p.IsSpawned)
			.OrderBy(static p => p.Occupants.Count).ThenBy(static p => p.Id == 2 ? -1 : p.Id)
			.FirstOrDefault(static p => p.Occupants.MaxCount < 0 || p.Occupants.Count < p.Occupants.MaxCount);

		if (freePlot is null)
		{
			Log.Warning("No available plot to claim");
			return;
		}

		// Goes through the existing server-validated plot claim action
		new SetPlotAction(freePlot.Id, false).Submit();
	}

	private void OnPlacePressed()
	{
		if (_hand || PrepareBuild(OnPlacePressed)) return;
		if (LocalPlot is null)
		{
			OnClaimPlotPressed();
			return;
		}

		TryPopulateHotbar();
		var assetId = _hotbarAssetIds[_selectedHotbarSlot];
		if (assetId >= 0 && GToolManager.Construct.AssetId != assetId)
			GToolManager.Construct.SetAsset(assetId);

		if (!GToolManager.IsEnabled<ConstructTool>())
			GToolManager.Toggle<ConstructTool>();

		_isDestructMode = false;
		RefreshHotbarVisuals();
		if (EnsembleRoot.Scripts.Players.PlayerManager.Instance?.LocalHandle?.Body is EnsembleRoot.Scripts.Players.CharacterController avatar)
			avatar.PlayBuildPose();
		GToolManager.Construct.TryPlace();
	}

	private void OnDeletePressed()
	{
		if (_hand) return;
		if (!Engine.IsInPhysicsFrame())
		{
			_queuedAim ??= OnDeletePressed;
			return;
		}
		if (PrepareBuild(OnDeletePressed)) return;
		if (LocalPlot is null)
			return;

		if (!GToolManager.IsEnabled<DestructTool>())
		{
			GToolManager.Toggle<DestructTool>();
			// DestructTool needs an updated ray. Never reuse a previous selection.
			if (AimAtInteractivePart() is { IsLive: false } hit && ToolCommon.IsHandleLocal(hit))
				_deleteTarget = hit.InstanceId;
			_isDestructMode = true;
			RefreshHotbarVisuals();
			return;
		}

		GToolManager.Destruct.TryRemoveHovered();
	}

	private void OnRotatePressed() => RotateConstructAxis(Vector3.Axis.X);

	private static void RotateConstructAxis(Vector3.Axis axis)
	{
		if (!GToolManager.IsEnabled<ConstructTool>())
			return;

		switch (axis)
		{
			case Vector3.Axis.X:
				GToolManager.Construct.RotateX();
				break;
			case Vector3.Axis.Y:
				GToolManager.Construct.RotateY();
				break;
			case Vector3.Axis.Z:
				GToolManager.Construct.RotateZ();
				break;
		}
	}

	private void OnUsePressed()
	{
		if (TouchInput.RemoteActive && !IsLocalPlayerSeated()) { TouchInput.RemoteActive = false; UpdateDriveMode(); }
		else if (IsLocalPlayerSeated() && !InputSink.IsSunk)
			EnsembleRoot.Scripts.Assets.Components.Seat.RequestLeave();
	}

	private async Task QuitSessionAsync()
	{
		SetPauseVisible(false);
		if (await Main.ConfirmEndingSessionAsync(MobileLanguage.T("End Session?"), MobileLanguage.T("Quitting the session")).ConfigureAwait(true))
			MobileEditorPanels.SetClassicMenuVisible(false);
			GSessionManager.StopSession();
	}

	private static string ShortLabel(string name) =>
		name.Length <= 8 ? name : name[..8];

	private static Button MakeButton(string text, float minWidth, float minHeight, Color bg)
	{
		var btn = new Button
		{
			Text = MobileLanguage.T(text),
			CustomMinimumSize = new Vector2(minWidth, minHeight),
			FocusMode = Control.FocusModeEnum.None
		};
		btn.SetMeta("mobile_text", text);
		btn.AddThemeFontSizeOverride("font_size", 18);
		btn.ButtonDown += Feedback;
		btn.AddThemeStyleboxOverride("normal", MakeStyle(bg, 8));
		btn.AddThemeStyleboxOverride("hover", MakeStyle(bg.Lightened(0.1f), 8));
		btn.AddThemeStyleboxOverride("pressed", Art("controls/button_pressed",16));
		btn.AddThemeStyleboxOverride("disabled",Art("controls/button_disabled",16));
		return btn;
	}

	private const string SkinRoot = "res://assets/formnix_ui/";
	private static readonly Dictionary<string, StyleBoxTexture> ArtCache = [];
	private static StyleBoxTexture Art(string name, int edge=0)
	{
		if(ArtCache.TryGetValue(name,out var old) && GodotObject.IsInstanceValid(old)) return old;
		var tex=GD.Load<Texture2D>(SkinRoot+name+".png");
		var box=new StyleBoxTexture { Texture=tex,
			TextureMarginLeft=edge,TextureMarginRight=edge,TextureMarginTop=edge,TextureMarginBottom=edge,
			ContentMarginLeft=edge>0?8:0, ContentMarginRight=edge>0?8:0,
			ContentMarginTop=edge>0?5:0, ContentMarginBottom=edge>0?5:0 };
		return ArtCache[name]=box;
	}
	private static StyleBox MakeStyle(Color color,int radius)
	{
		if (color.R>color.G*1.35f || color.B>color.G*1.6f && color.B>.58f)
			return new StyleBoxFlat { BgColor=color,CornerRadiusTopLeft=10,CornerRadiusTopRight=10,CornerRadiusBottomLeft=10,CornerRadiusBottomRight=10 };
		return Art(color.G>color.R*1.5f && color.G>.32f ? "controls/button_selected":"controls/button_normal",16);
	}
	private static StyleBox MakeCircleStyle(Color color,int radius) =>
		Art(color.A>.4f ? "driving/joystick_thumb":"driving/joystick_base");
}
