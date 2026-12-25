using System.Globalization;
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
///     Lightweight, native Godot Control HUD for mobile sandbox play:
///     multi-touch virtual joystick, right-side camera look zone, ergonomic action buttons,
///     8-slot hotbar, categorized part inventory, center crosshair, and pause/settings menu
///     with camera sensitivity and control layout customization.
///     Runs independently of Avalonia so 3D render scaling keeps UI crisp and overhead minimal.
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

	// Moved ~50 dp right (24 -> 74), ~40 dp up (-24 -> -64), and enlarged ~20% (86 -> 103)
	private const float BaseJoystickRadius = 103f;
	private const float BaseJoystickPad = 27f;
	private const float BaseJoystickLeft = 74f;
	private const float BaseJoystickBottom = 64f;
	private const float BaseActionRight = 28f;
	private const float BaseActionBottom = 40f;
	private const float JoystickDeadzone = 0.12f;

	private static readonly Color PanelBg = new(0.08f, 0.10f, 0.14f, 0.78f);
	private static readonly Color ButtonBg = new(0.14f, 0.18f, 0.24f, 0.85f);
	private static readonly Color ActiveBg = new(0.20f, 0.52f, 0.90f, 0.95f);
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
	private Control? _lookArea;
	private Label? _statsLabel;
	private Button? _claimPlotButton;
	private Button? _spawnButton;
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
	private string _selectedCategory = "All";
	private int _joystickFinger = -1;
	private Vector2 _joystickCenter;
	private float _joystickRadius = BaseJoystickRadius;
	private int _lookFinger = -1;
	private double _statsTimer;
	private bool _assetsLoaded;
	private bool _isDestructMode;
	private bool _isEnabledOnPlatform;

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
			BuildUi();
		}
		catch (Exception ex)
		{
			Log.Error(ex, "MobileHud: Failed while building UI");
			throw;
		}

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
		GSessionManager.SessionStarted -= OnSessionStarted;
		GSessionManager.SessionStopped -= OnSessionStopped;
		GSessionManager.SnapshotsFinished -= OnSnapshotsFinished;
		LocalPlotChanged -= OnLocalPlotChanged;
		IsLocalPlotSpawnedChanged -= OnSpawnStateChanged;
		IsPlotOwnerChanged -= OnSpawnStateChanged;
		MobileGraphicsSettings.SettingsChanged -= RefreshSettingsButtons;

		ResetControls();
		TouchInput.IsEnabled = false;
	}

	public override void _Process(double delta)
	{
		if (_layer is not { Visible: true } || _statsLabel is null)
			return;

		UpdateDriveMode();
		_statsTimer += delta;
		if (_statsTimer < 0.5)
			return;

		_statsTimer = 0;
		var fps = Engine.GetFramesPerSecond();
		var res = MobileLanguage.T(MobileGraphicsSettings.GetResolutionLabel(MobileGraphicsSettings.Resolution));
		_statsLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{fps:F0} FPS | {res}");
	}

	private void OnSessionStarted()
	{
		_assetsLoaded = false;
		ResetControls();
		TouchInput.IsEnabled = _isEnabledOnPlatform;
		UpdateVisibility();
		TryPopulateHotbar();
		RefreshLanguage();
	}

	private void OnSessionStopped()
	{
		CloseGarage();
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
		if (IsInsideTree() && IsLocalPlotSpawned is false && _assetsLoaded && _hotbarAssetIds[_selectedHotbarSlot] >= 0)
			EquipAsset(_hotbarAssetIds[_selectedHotbarSlot]);
	}

	private void UpdateVisibility()
	{
		if (_layer is null)
			return;

		var show = GSessionManager.IsActive && _isEnabledOnPlatform;
		_layer.Visible = show;
		TouchInput.IsEnabled = show;
		Log.Information(
			"MobileHud: UpdateVisibility show={Show} (sessionActive={SessionActive}, enabled={Enabled}, playLayerVisible={PlayVisible}, rootAlpha={Alpha:F2})",
			show, GSessionManager.IsActive, _isEnabledOnPlatform, _playLayer?.Visible, _playLayer?.Modulate.A);

		if (!show)
			ResetControls();
	}

	private void OnSpawnStateChanged(bool? _) => UpdatePlotButton();

	private void UpdatePlotButton()
	{
		if (_claimPlotButton is null)
			return;

		_claimPlotButton.Visible = LocalPlot is null;
		if (_spawnButton is not null)
		{
			_spawnButton.Visible = LocalPlot is not null && IsPlotOwner is true;
			_spawnButton.Text = MobileLanguage.T(IsLocalPlotSpawned is true ? "STOP" : "START");
		}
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
		BuildTopBar(_playLayer);
		BuildJoystick(_playLayer);
		BuildActionButtons(_playLayer);
		BuildHotbar(_playLayer);
		BuildGarage(_playLayer, _root);
		BuildInventoryOverlay(_root);
		BuildPauseOverlay(_root);

		ApplyControlLayout();
		RefreshSettingsButtons();
		RefreshHotbarVisuals();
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
		crosshair.AddThemeFontSizeOverride("font_size", 32);
		crosshair.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.9f));
		crosshair.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.75f));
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
		topBar.OffsetBottom = 68;
		topBar.AddThemeConstantOverride("separation", 12);
		parent.AddChild(topBar);

		var menuBtn = MakeButton("MENU", 110, 52, ButtonBg);
		menuBtn.Pressed += () => SetPauseVisible(true);
		topBar.AddChild(menuBtn);

		_claimPlotButton = MakeButton("CLAIM PLOT", 170, 52, AccentBg);
		_claimPlotButton.Pressed += OnClaimPlotPressed;
		topBar.AddChild(_claimPlotButton);

		_spawnButton = MakeButton("START", 130, 52, AccentBg);
		_spawnButton.Visible = false;
		_spawnButton.Pressed += () =>
		{
			if (LocalPlot is not null && IsPlotOwner is true)
				new SetPlotSpawnedAction(IsLocalPlotSpawned is not true).Submit();
		};
		topBar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
		topBar.AddChild(_spawnButton);

		var spacer = new Control
		{
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		topBar.AddChild(spacer);

		var statsPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
		statsPanel.AddThemeStyleboxOverride("panel", MakeStyle(PanelBg, 8));
		_statsLabel = new Label
		{
			Text = "...",
			VerticalAlignment = VerticalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_statsLabel.AddThemeFontSizeOverride("font_size", 18);
		_statsLabel.CustomMinimumSize = new Vector2(150, 44);
		_statsLabel.HorizontalAlignment = HorizontalAlignment.Center;
		statsPanel.AddChild(_statsLabel);
		topBar.AddChild(statsPanel);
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

			var left = BaseJoystickLeft + offsetX;
			var bottom = BaseJoystickBottom + offsetY;

			_joystickArea.OffsetLeft = left;
			_joystickArea.OffsetBottom = -bottom;
			_joystickArea.OffsetRight = left + areaSize;
			_joystickArea.OffsetTop = -bottom - areaSize;

			_joystickBase.Position = new Vector2(pad, pad);
			_joystickBase.Size = new Vector2(_joystickRadius * 2f, _joystickRadius * 2f);
			_joystickBase.CustomMinimumSize = _joystickBase.Size;
			_joystickBase.AddThemeStyleboxOverride("panel",
				MakeCircleStyle(new Color(1, 1, 1, 0.18f), (int)_joystickRadius));

			_joystickKnob.Size = new Vector2(knobSize, knobSize);
			_joystickKnob.Position = new Vector2(_joystickRadius - knobSize * 0.5f, _joystickRadius - knobSize * 0.5f);
			_joystickKnob.AddThemeStyleboxOverride("panel",
				MakeCircleStyle(new Color(1, 1, 1, 0.68f), (int)(knobSize * 0.5f)));

			_joystickCenter = _joystickBase.Position + new Vector2(_joystickRadius, _joystickRadius);
		}

		if (_actionGrid is not null)
		{
			var btnW = 110f * scale;
			var btnH = 70f * scale;
			var sep = 14f * scale;
			var totalW = btnW * 2f + sep;
			var totalH = btnH * 2f + sep;

			_actionGrid.AddThemeConstantOverride("h_separation", (int)sep);
			_actionGrid.AddThemeConstantOverride("v_separation", (int)sep);
			_actionGrid.OffsetRight = -BaseActionRight;
			_actionGrid.OffsetBottom = -BaseActionBottom;
			_actionGrid.OffsetLeft = -BaseActionRight - totalW;
			_actionGrid.OffsetTop = -BaseActionBottom - totalH;

			foreach (var child in _actionGrid.GetChildren())
			{
				if (child is Button btn)
					btn.CustomMinimumSize = new Vector2(btnW, btnH);
			}

			if (_rotateAxisBar is not null)
			{
				var axisH = 44f * scale;
				var axisSep = 8f * scale;
				var axisW = (totalW - axisSep * 2f) / 3f;
				_rotateAxisBar.AddThemeConstantOverride("separation", (int)axisSep);
				_rotateAxisBar.OffsetRight = -BaseActionRight;
				_rotateAxisBar.OffsetLeft = -BaseActionRight - totalW;
				_rotateAxisBar.OffsetBottom = -BaseActionBottom - totalH - sep * 0.7f;
				_rotateAxisBar.OffsetTop = _rotateAxisBar.OffsetBottom - axisH;

				foreach (var child in _rotateAxisBar.GetChildren())
				{
					if (child is Button btn)
						btn.CustomMinimumSize = new Vector2(axisW, axisH);
				}
			}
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

		var invBtn = MakeButton("INV", 110, 70, ButtonBg);
		invBtn.Pressed += () => SetInventoryVisible(_inventoryOverlay is not { Visible: true });
		_inventoryKey = invBtn;
		Pin(parent, invBtn, 18, 96);

		_rotateButton = MakeButton("ROT", 110, 70, ButtonBg);
		_rotateButton.Pressed += OnRotatePressed;
		_actionGrid.AddChild(_rotateButton);

		_deleteButton = MakeButton("DEL", 110, 70, DangerBg);
		_deleteButton.Pressed += OnDeletePressed;
		_actionGrid.AddChild(_deleteButton);

		_placeButton = MakeButton("PLACE", 110, 70, ActiveBg);
		_placeButton.Pressed += OnPlacePressed;
		_actionGrid.AddChild(_placeButton);

		var useBtn = MakeButton("EXIT SEAT", 110, 70, ButtonBg);
		useBtn.Pressed += OnUsePressed;
		_exitKey = useBtn;
		Pin(parent, useBtn, 18, 96);

		var jumpBtn = MakeButton("JUMP", 110, 70, ButtonBg);
		jumpBtn.ButtonDown += static () => TouchInput.JumpPressed = true;
		jumpBtn.ButtonUp += static () => TouchInput.JumpPressed = false;
		_actionGrid.AddChild(jumpBtn);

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

		var rotUpBtn = MakeButton("YATAY", 72, 44, ButtonBg);
		rotUpBtn.Pressed += static () => RotateConstructAxis(Vector3.Axis.X);
		_rotateAxisBar.AddChild(rotUpBtn);

		var rotPitchBtn = MakeButton("EĞ", 72, 44, ButtonBg);
		rotPitchBtn.Pressed += static () => RotateConstructAxis(Vector3.Axis.Y);
		_rotateAxisBar.AddChild(rotPitchBtn);

		var rotRollBtn = MakeButton("YAN", 72, 44, ButtonBg);
		rotRollBtn.Pressed += static () => RotateConstructAxis(Vector3.Axis.Z);
		_rotateAxisBar.AddChild(rotRollBtn);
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
		bar.OffsetTop = -78;
		bar.OffsetBottom = -12;
		parent.AddChild(bar);

		_hotbarButtons = new Button[HotbarSlotCount];
		for (var i = 0; i < HotbarSlotCount; i++)
		{
			var slotIndex = i;
			var btn = MakeButton($"{i + 1}", 72, 62, ButtonBg);
			btn.AddThemeFontSizeOverride("font_size", 13);
			btn.ClipText = true;
			btn.Pressed += () => OnHotbarSlotPressed(slotIndex);
			_hotbarButtons[i] = btn;
			bar.AddChild(btn);
		}
	}

	private void BuildInventoryOverlay(Control parent)
	{
		_inventoryOverlay = new PanelContainer
		{
			Name = "InventoryOverlay",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_inventoryOverlay.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.06f, 0.08f, 0.12f, 0.94f), 12));
		_inventoryOverlay.AnchorLeft = 0.10f;
		_inventoryOverlay.AnchorRight = 0.90f;
		_inventoryOverlay.AnchorTop = 0.12f;
		_inventoryOverlay.AnchorBottom = 0.88f;
		parent.AddChild(_inventoryOverlay);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 10);
		_inventoryOverlay.AddChild(vbox);

		var header = new HBoxContainer();
		var title = new Label { Text = MobileLanguage.T("Part Inventory"), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		title.SetMeta("mobile_text", "Part Inventory");
		title.AddThemeFontSizeOverride("font_size", 24);
		header.AddChild(title);

		var closeBtn = MakeButton("X", 60, 48, DangerBg);
		closeBtn.Pressed += () => SetInventoryVisible(false);
		header.AddChild(closeBtn);
		vbox.AddChild(header);

		var catScroll = new ScrollContainer
		{
			CustomMinimumSize = new Vector2(0, 52),
			VerticalScrollMode = ScrollContainer.ScrollMode.Disabled
		};
		_categoryBar = new HBoxContainer();
		_categoryBar.AddThemeConstantOverride("separation", 8);
		catScroll.AddChild(_categoryBar);
		vbox.AddChild(catScroll);

		var partScroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		_partGrid = new GridContainer { Columns = 4 };
		_partGrid.AddThemeConstantOverride("h_separation", 10);
		_partGrid.AddThemeConstantOverride("v_separation", 10);
		partScroll.AddChild(_partGrid);
		vbox.AddChild(partScroll);
	}

	private void BuildPauseOverlay(Control parent)
	{
		_pauseOverlay = new PanelContainer
		{
			Name = "PauseOverlay",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_pauseOverlay.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.06f, 0.08f, 0.12f, 0.96f), 12));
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

		_languageButton = MakeButton(MobileLanguage.Choice, 0, 48, ButtonBg);
		_languageButton.Pressed += () =>
		{
			MobileLanguage.IsTurkish = !MobileLanguage.IsTurkish;
			RefreshLanguage();
		};
		vbox.AddChild(_languageButton);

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

		var resetControlsBtn = MakeButton("Reset Controls", 190, 46, ButtonBg);
		resetControlsBtn.Pressed += () =>
		{
			PopperCam.MouseSensitivity = 1.0f;
			ControlScale = 1.0f;
			JoystickOffsetX = 0f;
			JoystickOffsetY = 0f;
			ApplyControlLayout();
			RefreshSettingsButtons();
		};
		vbox.AddChild(resetControlsBtn);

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
		UpdatePlotButton();
	}

	private static void RefreshLocalizedText(Node node)
	{
		if (node.HasMeta("mobile_text"))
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
		_garageRequested = false;
		ClearPedals();
		_lookFinger = _joystickFinger = -1;
		ResetJoystickKnob();
		TouchInput.Reset();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
			ResetControls();
	}

	private void UpdatePlayLayer()
	{
		if (_playLayer is not null)
			_playLayer.Visible = _garage?.Visible != true && _pauseOverlay?.Visible != true && _inventoryOverlay?.Visible != true;
	}

	private void SetInventoryVisible(bool visible)
	{
		if (_inventoryOverlay is null)
			return;

		_inventoryOverlay.Visible = visible;
		UpdatePlayLayer();
		if (visible)
		{
			ResetControls();
			SetPauseVisible(false);
			RebuildInventory();
		}
	}

	private void SetPauseVisible(bool visible)
	{
		if (_pauseOverlay is null)
			return;

		_pauseOverlay.Visible = visible;
		UpdatePlayLayer();
		if (visible)
		{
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
			var bg = i == _selectedHotbarSlot && !_isDestructMode ? ActiveBg : ButtonBg;
			btn.AddThemeStyleboxOverride("normal", MakeStyle(bg, 8));
		}
	}

	private void RebuildInventory()
	{
		if (_categoryBar is null || _partGrid is null)
			return;

		foreach (var child in _categoryBar.GetChildren())
			child.QueueFree();
		foreach (var child in _partGrid.GetChildren())
			child.QueueFree();

		var allAssets = GAssets.GetAll().OrderBy(static a => a.Name, StringComparer.OrdinalIgnoreCase).ToArray();
		var categories = new List<string> { "All" };
		foreach (var asset in allAssets)
		{
			var cat = GAssetManager.GetCategory(asset.Id);
			var topCat = string.IsNullOrWhiteSpace(cat)
				? "General"
				: cat.Split('/', StringSplitOptions.RemoveEmptyEntries)[0];
			if (!categories.Contains(topCat, StringComparer.OrdinalIgnoreCase))
				categories.Add(topCat);
		}

		foreach (var cat in categories)
		{
			var currentCat = cat;
			var btn = MakeButton(cat, 110, 44, string.Equals(cat, _selectedCategory, StringComparison.OrdinalIgnoreCase) ? ActiveBg : ButtonBg);
			btn.Pressed += () =>
			{
				_selectedCategory = currentCat;
				RebuildInventory();
			};
			_categoryBar.AddChild(btn);
		}

		foreach (var asset in allAssets)
		{
			var cat = GAssetManager.GetCategory(asset.Id);
			var topCat = string.IsNullOrWhiteSpace(cat)
				? "General"
				: cat.Split('/', StringSplitOptions.RemoveEmptyEntries)[0];
			if (!string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase) &&
			    !string.Equals(topCat, _selectedCategory, StringComparison.OrdinalIgnoreCase))
				continue;

			var assetId = asset.Id;
			var partBtn = MakeButton(asset.Name, 170, 68, ButtonBg);
			partBtn.ClipText = true;
			partBtn.Pressed += () =>
			{
				_hotbarAssetIds[_selectedHotbarSlot] = assetId;
				EquipAsset(assetId);
				RefreshHotbarVisuals();
				SetInventoryVisible(false);
			};
			_partGrid.AddChild(partBtn);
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
			.OrderBy(static p => p.Id == 2 ? -1 : p.Id)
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
		GToolManager.Construct.TryPlace();
	}

	private void OnDeletePressed()
	{
		if (LocalPlot is null)
			return;

		if (!GToolManager.IsEnabled<DestructTool>())
		{
			GToolManager.Toggle<DestructTool>();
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

	private static void OnUsePressed()
	{
		if (IsLocalPlayerSeated() && !InputSink.IsSunk)
			EnsembleRoot.Scripts.Assets.Components.Seat.RequestLeave();
	}

	private async Task QuitSessionAsync()
	{
		SetPauseVisible(false);
		if (await Main.ConfirmEndingSessionAsync(MobileLanguage.T("End Session?"), MobileLanguage.T("Quitting the session")).ConfigureAwait(true))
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
		btn.AddThemeFontSizeOverride("font_size", 16);
		btn.AddThemeStyleboxOverride("normal", MakeStyle(bg, 8));
		btn.AddThemeStyleboxOverride("hover", MakeStyle(bg.Lightened(0.1f), 8));
		btn.AddThemeStyleboxOverride("pressed", MakeStyle(bg.Darkened(0.18f), 8));
		return btn;
	}

	private static StyleBoxFlat MakeStyle(Color color, int radius) =>
		new()
		{
			BgColor = color,
			CornerRadiusTopLeft = radius,
			CornerRadiusTopRight = radius,
			CornerRadiusBottomLeft = radius,
			CornerRadiusBottomRight = radius,
			ContentMarginLeft = 8,
			ContentMarginRight = 8,
			ContentMarginTop = 6,
			ContentMarginBottom = 6
		};

	private static StyleBoxFlat MakeCircleStyle(Color color, int radius) =>
		new()
		{
			BgColor = color,
			CornerRadiusTopLeft = radius,
			CornerRadiusTopRight = radius,
			CornerRadiusBottomLeft = radius,
			CornerRadiusBottomRight = radius
		};
}
