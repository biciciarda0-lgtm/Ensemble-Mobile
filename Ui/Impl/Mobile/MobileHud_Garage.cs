using EnsembleCoreRoot.Api.Assets;
using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.GdCore.Utils;
using EnsembleRoot.Scripts.Assets;
using EnsembleRoot.Scripts.Creations;
using EnsembleRoot.Scripts.Players;
using EnsembleRoot.Tooling.Tools;
using Serilog;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button _inventoryKey = null!, _exitKey = null!, _toolsKey = null!;
	private PanelContainer? _garage;
	private GridContainer _drive = null!;
	private Control _history = null!;
	private bool? _driving;
	private HBoxContainer _steering = null!;
	private readonly Dictionary<Button, Key> _pedals = [];
	private readonly Dictionary<int, Button> _driveFingers = [];
	private Label? _speedometerLabel;
	private Label? _gearIndicatorLabel;
	private Button? _brakePedal;
	private DynamicDrivingCapabilities? _activeDriveCaps;
	private ScrollContainer? _dynamicAuxScroll;
	private HBoxContainer? _dynamicAuxBar;
	private readonly List<Button> _dynamicButtons = [];
	private int _activeVehicleGroup = -1;
	private readonly List<int> _driveAssetIdsBuffer = [];
	private int _lastSpeedKmh = -1;
	private bool _lastSpeedTurkish;
	private int? _lastGear;
	private bool _lastGearTurkish;
	private ulong _driveCreationId;
	private AssetHandle? _gearboxHandle;
	private static Dictionary<string, CoreVariant>? _copiedPartSettings;
	private static string? _copiedPartCategory;

	// Take ownership only on a press inside a driving button. Other fingers keep
	// controlling the camera, menus or their own pedals.
	public override void _Input(InputEvent input)
	{
		if (HandleHudEditorInput(input)) return;
		if (input is InputEventKey { Pressed: true, Echo: false } keyEvent && !_hudEditorActive && !PanelOpen &&
		    _quickTools?.IsVisibleInTree() == true && GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit) &&
		    keyEvent.Keycode is Key.F6 or Key.F7 or Key.F8)
		{
			QuickTool(keyEvent.Keycode == Key.F6 ? 0 : keyEvent.Keycode == Key.F7 ? 1 : 2);
			GetViewport().SetInputAsHandled();
			return;
		}
		if (_hudEditorActive || PanelOpen || _driving != true || _playLayer?.IsVisibleInTree() != true) return;
		if (input is InputEventScreenTouch touch)
		{
			if (_driveFingers.Remove(touch.Index, out var old))
			{
				ReleasePedal(old);
				GetViewport().SetInputAsHandled();
			}
			if (!touch.Pressed || touch.Canceled) return;
			foreach (var (button, key) in _pedals)
			{
				if (!button.IsVisibleInTree() || !button.GetGlobalRect().HasPoint(touch.Position)) continue;
				_driveFingers[touch.Index] = button;
				TouchInput.HeldKeys.Add(key);
				button.SetPressedNoSignal(true);
				GetViewport().SetInputAsHandled();
				break;
			}
		}
		else if (input is InputEventScreenDrag drag && _driveFingers.TryGetValue(drag.Index, out var held))
		{
			if (!held.GetGlobalRect().Grow(12).HasPoint(drag.Position))
			{
				_driveFingers.Remove(drag.Index);
				ReleasePedal(held);
			}
			GetViewport().SetInputAsHandled();
		}
	}

	private void ReleasePedal(Button button)
	{
		if (_driveFingers.ContainsValue(button)) return;
		button.SetPressedNoSignal(false);
		TouchInput.HeldKeys.Remove(_pedals[button]);
	}

	private void ClearPedals()
	{
		_driveFingers.Clear();
		foreach (var button in _pedals.Keys)
			if (IsInstanceValid(button)) button.SetPressedNoSignal(false);
	}

	private readonly List<int> _fingerRemovalBuffer = [];

	private void ClearDynamicAuxButtons()
	{
		foreach (var btn in _dynamicButtons)
		{
			if (_pedals.Remove(btn, out var key))
				TouchInput.HeldKeys.Remove(key);
			_fingerRemovalBuffer.Clear();
			foreach (var kv in _driveFingers)
				if (kv.Value == btn) _fingerRemovalBuffer.Add(kv.Key);
			for (var i = 0; i < _fingerRemovalBuffer.Count; i++)
				_driveFingers.Remove(_fingerRemovalBuffer[i]);
			if (IsInstanceValid(btn)) btn.QueueFree();
		}
		_dynamicButtons.Clear();
		if (_dynamicAuxScroll is not null) _dynamicAuxScroll.Visible = false;
	}

	private void RebuildDynamicAuxButtons(long controlBus)
	{
		ClearDynamicAuxButtons();
		if (_dynamicAuxBar is null || _dynamicAuxScroll is null) return;
		if (!_controlGroups.TryGetProfile(controlBus, out var profile) || profile is null) return;
		var shown = 0;
		foreach (var group in profile.Groups)
		{
			if (group.Kind is ControlGroupKind.Throttle or ControlGroupKind.Steering or ControlGroupKind.Brake)
				continue;
			var (fwd, rev) = group.GetEffectiveKeys();
			var baseColor = Color.FromHtml(group.ColorHex).Darkened(0.28f);
			foreach (var (suffix, key) in new[] { ("+", fwd), ("−", rev) })
			{
				var b = MakeButton($"{group.Name} {suffix}", 104, 58, baseColor);
				b.ToggleMode = true;
				b.AddThemeStyleboxOverride("pressed", MakeStyle(ActiveBg, 8));
				_pedals[b] = key;
				_dynamicButtons.Add(b);
				b.ButtonDown += () => TouchInput.HeldKeys.Add(key);
				b.ButtonUp += () => ReleasePedal(b);
				b.Pressed += () => b.SetPressedNoSignal(_driveFingers.ContainsValue(b));
				_dynamicAuxBar.AddChild(b);
				shown++;
			}
		}
		_dynamicAuxScroll.Visible = shown > 0;
	}

	private static string L(string tr, string en) => MobileLanguage.IsTurkish ? tr : en;

	private static void Pin(Control parent, Control child, float x, float y)
	{
		parent.AddChild(child);
		child.Position = new Vector2(x, y);
	}

	private void BuildGarage(Control parent, Control root)
	{
		_toolsKey = MakeButton("TUNE", 132, 54, AccentBg);
		_toolsKey.Pressed += () => _garageRequested = true;
		Pin(parent, _toolsKey, 16, 140);
		var history = new HBoxContainer();
		_history = history;
		Pin(parent, history, 160, 76);
		var undo = MakeButton("Undo", 84, 54, ButtonBg);
		var redo = MakeButton("Redo", 84, 54, ButtonBg);
		undo.Pressed += () => { if (GToolManager.UndoRedo.CanUndo) GToolManager.UndoRedo.Undo(); };
		redo.Pressed += () => { if (GToolManager.UndoRedo.CanRedo) GToolManager.UndoRedo.Redo(); };
		history.AddChild(undo);
		history.AddChild(redo);

		_drive = new GridContainer { Columns = 3 };
		parent.AddChild(_drive);
		_drive.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
		_drive.OffsetLeft = -390;
		_drive.OffsetTop = -230;
		_drive.OffsetRight = -24;
		_drive.OffsetBottom = -38;
		_steering = new HBoxContainer();
		parent.AddChild(_steering);
		_steering.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
		_steering.OffsetLeft = 32;
		_steering.OffsetTop = -164;
		_steering.OffsetRight = 336;
		_steering.OffsetBottom = -38;
		_steering.AddThemeConstantOverride("separation", 16);
		void Pedal(string label, Key key, Color color, bool steering = false)
		{
			var button = MakeButton(label, 100, 90, color);
			button.ToggleMode = true;
			button.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
			button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
			button.AddThemeStyleboxOverride("pressed", MakeStyle(ActiveBg, 8));
			_pedals.Add(button, key);
			if (key is Key.A or Key.D or Key.W or Key.S)
				Glyph(button,key switch { Key.A=>"left", Key.D=>"right", Key.W=>"up", _=>"down" },96);
			var image=key switch {Key.A=>"left",Key.D=>"right",Key.W=>"accelerator",Key.S=>"reverse",Key.Space=>"brake",_=>""};
			if(image!="")
			{
				button.Icon=null;
				button.Text="";
				button.SetMeta("glyph",image);
				foreach(var state in new[]{"normal","hover","pressed","hover_pressed"})
					button.AddThemeStyleboxOverride(state,Art("driving/"+image+(state.EndsWith("pressed",StringComparison.Ordinal)?"_pressed":"_normal")));
			}
			button.ButtonDown += () => TouchInput.HeldKeys.Add(key);
			button.ButtonUp += () => ReleasePedal(button);
			button.Pressed += () => button.SetPressedNoSignal(_driveFingers.ContainsValue(button));
			if (steering) _steering.AddChild(button);
			else _drive.AddChild(button);
		}
		Pedal("LEFT", Key.A, ButtonBg, true);
		Pedal("RIGHT", Key.D, ButtonBg, true);
		Pedal("1 +", Key.T, ButtonBg);
		Pedal("2 +", Key.R, ButtonBg);
		Pedal("GAS", Key.W, AccentBg);
		Pedal("1 −", Key.G, ButtonBg);
		Pedal("2 −", Key.F, ButtonBg);
		Pedal("REV", Key.S, DangerBg);
		Pedal(L("FREN", "BRAKE"), Key.Space, new Color(0.58f, 0.14f, 0.16f, 0.92f));
		_brakePedal = _pedals.FirstOrDefault(kv => kv.Value == Key.Space).Key;
		_speedometerLabel = new Label
		{
			Name = "Speedometer",
			Text = "0 km/h",
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_speedometerLabel.AddThemeFontSizeOverride("font_size", 28);
		_speedometerLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.98f, 1f));
		_speedometerLabel.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
		parent.AddChild(_speedometerLabel);
		_speedometerLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		_speedometerLabel.OffsetLeft = -90;
		_speedometerLabel.OffsetRight = 90;
		_speedometerLabel.OffsetTop = -84;
		_speedometerLabel.OffsetBottom = -30;
		_gearIndicatorLabel = new Label
		{
			Name = "GearIndicator",
			Text = "N",
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_gearIndicatorLabel.AddThemeFontSizeOverride("font_size", 24);
		_gearIndicatorLabel.AddThemeColorOverride("font_color", Colors.LimeGreen);
		_gearIndicatorLabel.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
		parent.AddChild(_gearIndicatorLabel);
		_gearIndicatorLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		_gearIndicatorLabel.OffsetLeft = -42;
		_gearIndicatorLabel.OffsetRight = 42;
		_gearIndicatorLabel.OffsetTop = -124;
		_gearIndicatorLabel.OffsetBottom = -84;
		_dynamicAuxScroll = new ScrollContainer
		{
			Name = "DynamicControlGroupsScroll",
			Visible = false,
			VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Auto
		};
		parent.AddChild(_dynamicAuxScroll);
		_dynamicAuxScroll.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		_dynamicAuxScroll.OffsetLeft = -270;
		_dynamicAuxScroll.OffsetRight = 270;
		_dynamicAuxScroll.OffsetTop = -202;
		_dynamicAuxScroll.OffsetBottom = -132;
		_dynamicAuxBar = new HBoxContainer { Name = "DynamicControlGroups" };
		_dynamicAuxBar.AddThemeConstantOverride("separation", 8);
		_dynamicAuxScroll.AddChild(_dynamicAuxBar);
		_garage = new PanelContainer { Visible = false };
		_garage.AddThemeStyleboxOverride("panel",Art("panels/window_large",24));
		root.AddChild(_garage);
		_garage.AnchorLeft = .15f;
		_garage.AnchorRight = .85f;
		_garage.AnchorTop = .06f;
		_garage.AnchorBottom = .94f;
		var hudAlpha = Math.Clamp(UserData.GetValue(Section, "hud_alpha", 1f).AsSingle(), 0.4f, 1f);
		parent.Modulate = new Color(1, 1, 1, hudAlpha);
		Log.Information("MobileHud: Garage controls built (hudAlpha={HudAlpha:F2})", hudAlpha);
		UpdateDriveMode();
	}

	private static bool IsLocalPlayerSeated() =>
		GSessionManager.IsActive && PlayerManager.Instance?.LocalHandle?.Seat is not null;

	// Cache positive results only; validate ownership, group and parent on each read.
	private ITelemetrySource? FindGearboxSource(LiveCreation live, int group)
	{
		if (group < 0) return null;
		if (IsInstanceValid(_gearboxHandle) && _gearboxHandle is ITelemetrySource cached &&
		    _gearboxHandle.Assembly is { IsKilled: false } body && IsInstanceValid(body) &&
		    body.Creation == live && body.ControlGroup == group && _gearboxHandle.GetParent() == body)
			return cached;
		_gearboxHandle = null;
		foreach (var asm in live.Assemblies)
		{
			if (asm.IsKilled || asm.ControlGroup != group) continue;
			var count = asm.GetChildCount();
			for (var i = 0; i < count; i++)
				if (asm.GetChild(i) is AssetHandle h && IsInstanceValid(h) && h.AssetId == 200 && h is ITelemetrySource source)
				{
					_gearboxHandle = h;
					return source;
				}
		}
		return null;
	}

	private void UpdateDriveMode()
	{
		var seated = IsLocalPlayerSeated() || TouchInput.RemoteActive && CanRemote;
		SetDriving(seated);
		var isTurkish = MobileLanguage.IsTurkish;
		if (_speedometerLabel is not null)
		{
			var showSpeed = seated && !_hudEditorActive;
			if (_speedometerLabel.Visible != showSpeed)
				_speedometerLabel.Visible = showSpeed;
			if (showSpeed)
			{
				var vel = 0f;
				if (PlayerManager.Instance?.LocalHandle?.Seat?.Handle.Assembly is { IsKilled: false } asm)
					vel = asm.LinearVelocity.Length();
				else if (ToolCommon.LocalHandle?.Creation is { RemoteGroup: >= 0 } live)
				{
					var maxMass = -1f;
					for (var i = 0; i < live.Assemblies.Count; i++)
					{
						var candidate = live.Assemblies[i];
						if (!candidate.IsKilled && candidate.ControlGroup == live.RemoteGroup && candidate.Mass > maxMass)
						{
							maxMass = candidate.Mass;
							vel = candidate.LinearVelocity.Length();
						}
					}
				}
				var kmhInt = (int)MathF.Round(vel * 3.6f, MidpointRounding.AwayFromZero);
				if (kmhInt != _lastSpeedKmh || isTurkish != _lastSpeedTurkish)
				{
					_lastSpeedKmh = kmhInt;
					_lastSpeedTurkish = isTurkish;
					_speedometerLabel.Text = isTurkish ? $"{kmhInt} km/sa" : $"{kmhInt} km/h";
				}
			}
		}
		if (_gearIndicatorLabel is not null)
		{
			var showGear = seated && !_hudEditorActive && _activeDriveCaps?.HasGearbox == true;
			var hasReading = false;
			if (showGear && DrivenCreation is { } liveGear)
			{
				var activeGroup = _activeVehicleGroup >= 0 ? _activeVehicleGroup : liveGear.RemoteGroup;
				if (FindGearboxSource(liveGear, activeGroup) is { } ts)
				{
					hasReading = true;
					TelemetrySample s = default;
					ts.ReadTelemetry(ref s);
					if (_lastGear != s.IntValue || _lastGearTurkish != isTurkish)
					{
						_lastGear = s.IntValue;
						_lastGearTurkish = isTurkish;
						var gearLabel = DynamicDrivingCapabilities.FormatGearIndicator(s.IntValue, isTurkish);
						_gearIndicatorLabel.Text = isTurkish ? $"Vites {gearLabel}" : $"Gear {gearLabel}";
					}
				}
			}
			if (!hasReading) _lastGear = null;
			if (_gearIndicatorLabel.Visible != hasReading)
				_gearIndicatorLabel.Visible = hasReading;
		}
	}

	private static LiveCreation? DrivenCreation =>
		PlayerManager.Instance?.LocalHandle?.Seat?.Handle.Assembly?.Creation ?? ToolCommon.LocalHandle?.Creation;

	private void SetDriving(bool seated)
	{
		if (_playLayer is null) return;
		var currentGroup = seated && DrivenCreation is { } curLive
			? (PlayerManager.Instance?.LocalHandle?.Seat?.Handle.Assembly?.ControlGroup ?? curLive.RemoteGroup)
			: -1;
		var creationId = seated ? DrivenCreation?.GetInstanceId() ?? 0UL : 0UL;
		if (_driving == seated && _activeVehicleGroup == currentGroup && _driveCreationId == creationId) return;
		_driveCreationId = creationId;
		_gearboxHandle = null;
		_activeVehicleGroup = currentGroup;
		_lastGear = null;
		_lastSpeedKmh = -1;
		ClearDynamicAuxButtons();
		if (seated && DrivenCreation is { } live)
		{
			var activeGroup = currentGroup;
			_driveAssetIdsBuffer.Clear();
			for (var i = 0; i < live.Assemblies.Count; i++)
			{
				var asm = live.Assemblies[i];
				if (asm.IsKilled || (activeGroup >= 0 && asm.ControlGroup != activeGroup)) continue;
				var childCount = asm.GetChildCount();
				for (var c = 0; c < childCount; c++)
					if (asm.GetChild(c) is AssetHandle ah && IsInstanceValid(ah)) _driveAssetIdsBuffer.Add(ah.AssetId);
			}
			var caps = DynamicDrivingCapabilities.DetectFromAssetIds(_driveAssetIdsBuffer);
			_activeDriveCaps = caps;
			long activeBus = PlayerManager.Instance?.LocalHandle?.Seat?.Handle is { } seatHandle ? Bus(seatHandle.Instance) : WiringHelper.RemoteBus;
			if (activeBus != 0 && ReferenceEquals(live, ToolCommon.LocalHandle?.Creation)) RebuildDynamicAuxButtons(activeBus);
			foreach (var (b, k) in _pedals)
			{
				if (k is Key.T or Key.G && !_dynamicButtons.Contains(b))
					b.Text = caps.HasGearbox ? (k == Key.T ? L("Vites +", "Gear +") : L("Vites −", "Gear −")) : (k == Key.T ? "1 +" : "1 −");
				if (_dynamicButtons.Contains(b))
				{
					b.Visible = true;
					continue;
				}
				b.Visible = k switch
				{
					Key.W or Key.S => caps.HasThrottle || live.BoundKeys.Contains(k),
					Key.A or Key.D => caps.HasSteering || live.BoundKeys.Contains(k),
					Key.Space => caps.HasBrake || live.BoundKeys.Contains(k),
					Key.T or Key.G => _dynamicButtons.Count == 0 && (caps.HasGearbox || live.BoundKeys.Contains(k)),
					Key.R or Key.F => _dynamicButtons.Count == 0 && (caps.HasClutch || caps.HasDiffLock || live.BoundKeys.Contains(k)),
					_ => live.BoundKeys.Contains(k)
				};
			}
		}
		else if (!seated)
		{
			_activeDriveCaps = null;
		}
		_driving = seated;
		ResetControls();
		if (seated) TouchInput.Flying = false;
		SetWorldMenuVisible(false);
		if (_exitKey is not null)
		{
			_exitKey.Visible = seated;
			_exitKey.Text = "";
		}
		if (_drive is not null) _drive.Visible = seated && PlayerManager.Instance?.LocalHandle?.Seat?.HasControls != false;
		_steering.Visible = seated && PlayerManager.Instance?.LocalHandle?.Seat?.HasControls != false;
		if (_joystickArea is not null) _joystickArea.Visible = !seated;
		if (_inventoryKey is not null) _inventoryKey.Visible = !seated;
		if (_toolsKey is not null) _toolsKey.Visible = !seated;
		if (_history is not null) _history.Visible = !seated;
		if (_actionGrid is not null) _actionGrid.Visible = !seated;
		if (_rotateAxisBar is not null) _rotateAxisBar.Visible = !seated;
		if (_playLayer.GetNodeOrNull<Control>("Hotbar") is { } hotbar)
			hotbar.Visible = !seated;
		RefreshHudModeVisibility();
		Log.Information("MobileHud: Drive mode updated (seated={Seated})", seated);
	}

	private void CloseGarage()
	{
		if (_garage is null) return;
		_garage.Visible = false;
		foreach (var child in _garage.GetChildren())
		{
			_garage.RemoveChild(child);
			child.QueueFree();
		}
		UpdatePlayLayer();
	}

	private bool _garageRequested;

	public override void _PhysicsProcess(double delta)
	{
		if (_layer is { Visible: true } && GSessionManager.IsActive)
		{
            // Resolve a seat change before the next render update can clear newly pressed pedals.
            SetDriving(IsLocalPlayerSeated() || TouchInput.RemoteActive && CanRemote);
			PlaceQueuedVehicle();
			FieldPhysics();
			ContextInteractTick(delta);
		}
		WorkshopPhysics();
		if (!_garageRequested) return;
		_garageRequested = false;
		if (_layer?.Visible != true || _playLayer?.Visible != true || _garage is null ||
		    !GSessionManager.IsActive || IsLocalPlayerSeated() || IsLocalPlotSpawned is true) return;
		var hit = ToolCommon.CastCursorRay(GetViewport());
		var handle = ToolCommon.FindInHierarchy<AssetHandle>(hit?.Collider);
		var target = handle != null && !handle.IsQueuedForDeletion() && ToolCommon.IsHandleLocal(handle) && IsLocalPlotSpawned is false
			? handle.Instance : null;
		ResetControls();
		SetWorldMenuVisible(false);
		_garage.Visible = true;
		UpdatePlayLayer();
		var column = new VBoxContainer();
		_garage.AddChild(column);
		var header = new HBoxContainer();
		column.AddChild(header);
		var title = new Label { Text = "  " + (target == null ? L("Parçaya nişan al", "Aim at a part") :
			MobileLanguage.T(target.Asset.Name)), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		header.AddChild(title);
		var cancel = MakeButton(L("İptal", "Cancel"), 110, 60, ButtonBg);
		cancel.Pressed += CloseGarage;
		header.AddChild(cancel);
		var apply = MakeButton(L("Uygula", "Apply"), 140, 60, AccentBg);
		header.AddChild(apply);
		var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		column.AddChild(scroll);
		var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		scroll.AddChild(rows);
		var changes = new Dictionary<string, CoreVariant>();
		HBoxContainer Row()
		{
			var row = new HBoxContainer();
			rows.AddChild(row);
			return row;
		}
		HSlider Slider(string label, double initial, double min, double max, double step)
		{
			var row = Row();
			var rangeHint = min < max ? $" [{min:0.##}..{max:0.##}]" : "";
			var value = new Label { Text = "  " + label + rangeHint, CustomMinimumSize = new Vector2(255, 52), VerticalAlignment = VerticalAlignment.Center };
			row.AddChild(value);
			var slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = Math.Clamp(initial, min, max),
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(180, 52) };
			var box = new SpinBox { MinValue = min, MaxValue = max, Step = step, Value = Math.Clamp(initial, min, max),
				CustomMinimumSize = new Vector2(126, 48) };
			var syncing = false;
			slider.ValueChanged += v => { if (syncing) return; syncing = true; box.Value = v; syncing = false; };
			box.ValueChanged += v => { if (syncing) return; syncing = true; slider.Value = v; syncing = false; };
			row.AddChild(slider);
			row.AddChild(box);
			return slider;
		}
		void Options(string[] labels, int initial, Action<int> selected)
		{
			var row = Row();
			var group = new ButtonGroup();
			for (int i = 0; i < labels.Length; i++)
			{
				int index = i;
				var b = MakeButton(labels[i], 90, 58, ButtonBg);
				b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
				b.ToggleMode = initial >= 0;
				if (initial >= 0) b.ButtonGroup = group;
				b.AddThemeStyleboxOverride("pressed", MakeStyle(ActiveBg, 8));
				b.ButtonPressed = initial == i;
				b.Pressed += () => selected(index);
				row.AddChild(b);
			}
		}
		if (target != null)
		{
			var props = target.Properties;
			bool Has(string k) => props.Source.All.ContainsKey(k);
			double Number(string k) => props.GetValue(k).AsDouble();
			void Toggle(string key, string label)
			{
				if (!Has(key)) return;
				var check = new CheckButton { Text = label, ButtonPressed = props.GetValue(key).AsBool(),
					CustomMinimumSize = new Vector2(0, 56) };
				check.Toggled += on => changes[key] = on;
				rows.AddChild(check);
			}
			void Adjust(string key, string label, double min, double max, double step)
			{
				if (Has(key)) Slider(label, Number(key), min, max, step).ValueChanged += v => changes[key] = v;
			}
			if (Has("stopMin"))
			{
				Adjust("stopMin", L("Alt sınır (blok)","Min travel (blocks)"),0,8,.05);
				Adjust("maxLength", L("Üst sınır (blok)","Max travel (blocks)"),0,8,.05);
				Adjust("speed", L("Uzama (blok/sn)","Extend (blocks/s)"),0,32,.1);
				Adjust("pullSpeed", L("Kısalma (−1 eşit)","Retract (−1 same)"),-1,32,.1);
				Adjust("force", L("İtme N","Push N"),0,20000,50);
				Adjust("pullForce", L("Çekme N (−1 eşit)","Pull N (−1 same)"),-1,20000,1);
				Adjust("idleTarget", L("Hedef (−1 otomatik)","Target (−1 auto)"),-1,8,.05);
				Toggle("floatIdle", L("Boşta serbest","Float when idle"));
				Toggle("autoRetract", L("Otomatik kısal","Auto retract"));
			}
			if (Has("capacityNm"))
			{
				var id = target.Asset.Id;
				Adjust("capacityNm", L("Tork sınırı Nm","Torque limit Nm"),0,20000,10);
				if (id is 200 or 202) Adjust("ratio", L("Dişli oranı","Gear ratio"),.1,20,.1);
				if (id == 200) Adjust("gear", L("Vites −1 geri, 0 boş","Gear −1 reverse, 0 neutral"),-1,4,1);
				if (id == 201) Adjust("lockFactor", L("Kilit 0 açık, 1 tam","Lock 0 open, 1 full"),0,1,.05);
				if (id is 200 or 202) Adjust("efficiency", L("Verim","Efficiency"),.1,1,.01);
				if (id is 205 or 206) Adjust("engagement", L("Kavrama / el freni","Clutch / parking brake"),0,1,.05);
			}
			if (Has("forwardKey") && Has("torque"))
			{
				var isServo = Has("maxAngle");
				var speed = Number("speed");
				var sign = speed < 0 ? -1 : 1;
				rows.AddChild(new Label { Text = isServo
					? L("  Direksiyon rulmanı ayarları", "  Steering bearing settings")
					: L("  Mil ucundan bakınca • ileri komutu", "  Looking at shaft • forward input") });
				var advancedStart = rows.GetChildCount();
				var rpm = Slider(L("Dönüş hızı", "Speed") + " RPM", Math.Abs(speed), 0, 1000, 1);
				rpm.ValueChanged += v => changes["speed"] = sign * v;
				Options([L("Saat yönü", "Clockwise"), L("Saat yönünün tersi", "Counterclockwise")], sign < 0 ? 0 : 1,
					i => { sign = i == 0 ? -1 : 1; changes["speed"] = sign * rpm.Value; });
				var torqueSlider = Slider(L("Maks. tork", "Max Torque") + " (Nm)", Number("torque"), 0, 20000, 50);
				torqueSlider.ValueChanged += v => changes["torque"] = v;
				if (!isServo)
				{
					// Presets write normal replicated properties. The direction and manual controls stay independent.
					void Preset(int index)
					{
						var (speedRpm, peakNm) = index switch
						{
							0 => (350, 300),
							1 => (200, 1000),
							2 => (650, 1500),
							3 => (220, 3200),
							4 => (145, 6000),
							_ => (75, 10000)
						};
						rpm.Value = speedRpm;
						torqueSlider.Value = peakNm;
					}
					Options(["Mini", L("Standart", "Standard"), L("Spor", "Sport")], -1, Preset);
					Options([L("Arazi", "Off-road"), L("Ağır dizel", "Heavy diesel"), L("Sanayi", "Industrial")], -1, i => Preset(i + 3));
				}
				if (isServo)
				{
					var advanced = new List<Control>();
					void CollapseFrom(int first)
					{
						for (var i = first; i < rows.GetChildCount(); i++)
							if (rows.GetChild(i) is Control row) { row.Hide(); advanced.Add(row); }
					}
					CollapseFrom(advancedStart);
					rows.AddChild(new Label { Text = L("  Servo dönüş yönü", "  Servo rotation direction") });
					var inverted = Has("invertDirection") && props.GetValue("invertDirection").AsBool();
					// Keep the signed speed and automatic mount alignment of existing builds.
					var clockwise = (sign < 0) ^ inverted;
					Options([L("Saat yönü", "Clockwise"), L("Saat yönünün tersi", "Counterclockwise")],
						clockwise ? 0 : 1, i => changes["invertDirection"] = (i == 0) ^ (sign < 0));
					Slider(L("Servo dönüş hızı", "Servo rotation speed") + " RPM", Math.Abs(speed), 0, 1000, 1)
						.ValueChanged += v =>
						{
							changes["speed"] = sign * v;
							changes["fullTurnTime"] = 0.0;
						};
					var fallbackDeg = Number("maxAngle");
					var useAsym = Has("useAsymmetricAngles") && props.GetValue("useAsymmetricAngles").AsBool();
					var leftDeg = useAsym && Has("leftAngle") ? Number("leftAngle") : fallbackDeg;
					var rightDeg = useAsym && Has("rightAngle") ? Number("rightAngle") : fallbackDeg;
					var turnTime = Has("fullTurnTime") ? Number("fullTurnTime") : 0.0;
					Slider(L("Sol açı", "Left angle") + " °", leftDeg, 0, 180, 1).ValueChanged += v => { leftDeg = v; changes["useAsymmetricAngles"] = true; changes["leftAngle"] = v; changes["rightAngle"] = rightDeg; changes["maxAngle"] = Math.Max(v, rightDeg); };
					Slider(L("Sağ açı", "Right angle") + " °", rightDeg, 0, 180, 1).ValueChanged += v => { rightDeg = v; changes["useAsymmetricAngles"] = true; changes["rightAngle"] = v; changes["leftAngle"] = leftDeg; changes["maxAngle"] = Math.Max(leftDeg, v); };
					Slider(L("Dönüş süresi", "Turn time") + " (s)", turnTime > 0 ? turnTime : .3, .1, 10, 0.05).ValueChanged += v => changes["fullTurnTime"] = v;
					// Direction bindings are retained from the asset or saved vehicle.
				}
				if (!isServo)
				{
					Toggle("brakesWhenIdle", L("Boştayken frenle", "Brake when idle"));
					var bfrCheck = new CheckButton { Text = L("Geri öncesi kontrollü fren", "Brake before reverse"),
						ButtonPressed = !Has("brakeBeforeReverse") || props.GetValue("brakeBeforeReverse").AsBool(), CustomMinimumSize = new Vector2(0, 54) };
					bfrCheck.Toggled += on => changes["brakeBeforeReverse"] = on;
					rows.AddChild(bfrCheck);
					var bMult = Has("brakeMultiplier") ? Number("brakeMultiplier") : 1.5;
					Slider(L("Fren gücü çarpanı", "Brake multiplier"), bMult, 0.5, 3.0, 0.1).ValueChanged += v => changes["brakeMultiplier"] = v;
					var tcsCheck = new CheckButton { Text = L("Çekiş kontrolü (TCS - patinaj önleme)", "Traction control (TCS)"),
						ButtonPressed = !Has("tractionControl") || props.GetValue("tractionControl").AsBool(), CustomMinimumSize = new Vector2(0, 54) };
					tcsCheck.Toggled += on => changes["tractionControl"] = on;
					rows.AddChild(tcsCheck);
					var tcsSlip = Has("tcsSlipLimit") ? Number("tcsSlipLimit") : 0.18;
					Slider(L("İzin verilen kayma (TCS)", "Allowed slip (TCS)"), tcsSlip, 0.08, 0.80, 0.02).ValueChanged += v => changes["tcsSlipLimit"] = v;
				}
			}
			if (Has("stiffness") && Has("damping") && Has("targetLength") && Has("minLength") && Has("maxLength"))
			{
				var spring = Slider(L("Sertlik", "Stiffness") + " N/m", Number("stiffness"), 0, 100000, 50);
				var damper = Slider(L("Sönüm", "Damping") + " Ns/m", Number("damping"), 0, 10000, 10);
				spring.ValueChanged += v => changes["stiffness"] = v;
				damper.ValueChanged += v => changes["damping"] = v;
				var presets = Row();
				void Preset(string label, double k, double c)
				{
					var button = MakeButton(label, 140, 54, ButtonBg);
					button.Pressed += () => { spring.Value = k; damper.Value = c; };
					presets.AddChild(button);
				}
				Preset(L("Hafif", "Light"), 5000, 500);
				Preset(L("Orta", "Medium"), 15000, 1500);
				Preset(L("Ağır", "Heavy"), 40000, 4000);

				// Existing save and replication fields use grid units. Zero means the physical stop.
				var min = Math.Clamp(Number("minLength") * GridToWorldScale, .30, 1);
				var max = Number("maxLength") == 0 ? 4 : Math.Clamp(Number("maxLength") * GridToWorldScale, min, 4);
				var lower = Slider(L("En kısa", "Minimum") + " (m)", min, .30, 1, .01);
				var upper = Slider(L("En uzun", "Maximum") + " (m)", max, .30, 4, .01);
				var rest = Slider(L("Serbest boy", "Rest length") + " (m)", Number("targetLength") * GridToWorldScale, min, max, .01);
				void UpdateStops()
				{
					rest.MinValue = lower.Value;
					rest.MaxValue = upper.Value;
					changes["minLength"] = lower.Value / GridToWorldScale;
					changes["maxLength"] = upper.Value / GridToWorldScale;
					changes["targetLength"] = rest.Value / GridToWorldScale;
				}
				lower.ValueChanged += v => { if (upper.Value < v) upper.Value = v; UpdateStops(); };
				upper.ValueChanged += v => { if (lower.Value > v) lower.Value = v; UpdateStops(); };
				rest.ValueChanged += v => changes["targetLength"] = v / GridToWorldScale;
				rows.AddChild(new Label { Text = L("  Ön yük için serbest boyu montaj boyundan uzun seç.",
					"  Set rest length above installed length for preload.") });
			}
			if (Has("forwardKey") || Has("extendKey"))
			{
				string f = Has("forwardKey") ? "forwardKey" : "extendKey";
				string r = f == "forwardKey" ? "reverseKey" : "retractKey";
				Key[] plus = [Key.W, Key.A, Key.T, Key.R], minus = [Key.S, Key.D, Key.G, Key.F];
				rows.AddChild(new Label { Text = L("  Koltuk kumandası", "  Driver controls") });
				Options([L("Gaz", "Throttle"), L("Direksiyon", "Steer"), L("Yardımcı 1", "Aux 1"), L("Yardımcı 2", "Aux 2")],
					Array.FindIndex(plus, key => key == (Key)props.GetValue(f).AsInt64() &&
						minus[Array.IndexOf(plus, key)] == (Key)props.GetValue(r).AsInt64()),
					i => { changes[f] = (long)plus[i]; changes[r] = (long)minus[i]; });
				Toggle("toggles", L("Tek basışla aç / kapat", "Toggle on press"));
			}
			if (target.Asset.Id == 14) Toggle("hasControls", L("Sürücü (kapalı = yolcu)", "Driver (off = passenger)"));
			if (Has("hasControls"))
			{
				rows.AddChild(new Label { Text = L("  Araç ön yönü (yeşil ok)", "  Vehicle forward direction (green arrow)") });
				var curDir = Has("forwardDirection") ? (int)props.GetValue("forwardDirection").AsInt64() % 4 : 0;
				Options([L("Ön (+Z)", "Front (+Z)"), L("Sağ (+X)", "Right (+X)"), L("Arka (-Z)", "Back (-Z)"), L("Sol (-X)", "Left (-X)")],
					curDir, i => changes["forwardDirection"] = (long)i);
			}
			Toggle("ghost", L("Çarpışmasız • simülasyonda", "No collision during simulation"));
			if (Has("_colorHex"))
			{
				string[] colors = ["FFFFFF", "E64A40", "F5AC36", "36B692", "408BE5", "354056", "22262E", "7D4AE0"];
				string current = props.GetValue("_colorHex").AsString();
				var row = Row();
				foreach (var hex in colors)
				{
					var swatch = MakeButton("", 64, 54, new Color(hex));
					swatch.Pressed += () => { changes["_colorHex"] = hex + (current.Length == 8 ? current[6..] : ""); title.Text = "  #" + hex; };
					row.AddChild(swatch);
				}
				var paintAll = MakeButton(L("Tüm yapıyı boya", "Paint connected build"), 220, 48, ButtonBg);
				paintAll.Pressed += () =>
				{
					if (!changes.TryGetValue("_colorHex", out var colorVal) || LocalPlot is not { } plot || IsLocalPlotSpawned is true) return;
					var ids = EnsembleRoot.Scripts.Creations.LiveCreation.ConnectedParts(plot.Instances.GetAll(), target.Id);
					var edits = ids.Select(id => plot.Instances.GetInstance(id)).OfType<GdInstance>()
						.Where(p => p.Properties.Source.All.ContainsKey("_colorHex"))
						.Select(p => (p, (IReadOnlyDictionary<string, CoreVariant>)new Dictionary<string, CoreVariant> { ["_colorHex"] = colorVal })).ToArray();
					if (edits.Length > 0) GToolManager.UndoRedo.SetProperties(edits);
					title.Text = L("  Yapı boyandı", "  Build painted");
				};
				rows.AddChild(paintAll);
			}
			var clipRow = Row();
			var partKind = PartSettingsRegistry.GetCompatibilityKind(props.Source.All.Keys.ToArray(), target.Asset.Id, target.Asset.Name);
			var copyBtn = MakeButton(L("Ayarları kopyala", "Copy settings"), 200, 48, ButtonBg);
			copyBtn.Pressed += () =>
			{
				var snap = new Dictionary<string, CoreVariant>();
				foreach (var key in PartSettingsRegistry.CopyableKeys)
				{
					if (changes.TryGetValue(key, out var v)) snap[key] = v;
					else if (Has(key)) snap[key] = props.GetValue(key).FromGodot();
				}
				_copiedPartSettings = snap;
				_copiedPartCategory = partKind;
				title.Text = L("  Ayarlar kopyalandı", "  Settings copied");
			};
			var pasteBtn = MakeButton(L("Ayarları yapıştır", "Paste settings"), 200, 48, AccentBg);
			pasteBtn.Disabled = _copiedPartSettings == null || _copiedPartCategory != partKind;
			pasteBtn.Pressed += () =>
			{
				if (_copiedPartSettings == null || _copiedPartCategory != partKind) return;
				foreach (var (k, v) in _copiedPartSettings)
					if (Has(k) || k is "leftAngle" or "rightAngle" or "fullTurnTime" or "invertDirection" or "brakesWhenIdle")
						changes[k] = v;
				title.Text = L("  Yapıştırıldı — Uygula", "  Pasted — tap Apply");
			};
			clipRow.AddChild(copyBtn);
			clipRow.AddChild(pasteBtn);
			var multiApplyBtn = MakeButton(L("Aynı tür bağlılara uygula", "Apply to same-type connected"), 260, 48, ButtonBg);
			multiApplyBtn.Pressed += () =>
			{
				if (changes.Count == 0 || LocalPlot is not { } plot || IsLocalPlotSpawned is true) return;
				var ids = EnsembleRoot.Scripts.Creations.LiveCreation.ConnectedParts(plot.Instances.GetAll(), target.Id);
				var edits = ids.Select(id => plot.Instances.GetInstance(id)).OfType<GdInstance>()
					.Where(p => PartSettingsRegistry.AreCompatible(partKind,
						PartSettingsRegistry.GetCompatibilityKind(p.Properties.Source.All.Keys.ToArray(), p.Asset.Id, p.Asset.Name)))
					.Select(p =>
					{
						var compatibleChanges = changes
							.Where(kv => p.Properties.Source.All.ContainsKey(kv.Key))
							.ToDictionary(kv => kv.Key, kv => kv.Value);
						return (p, (IReadOnlyDictionary<string, CoreVariant>)compatibleChanges);
					})
					.Where(e => e.Item2.Count > 0)
					.ToArray();
				if (edits.Length > 0) GToolManager.UndoRedo.SetProperties(edits);
				title.Text = L($"  {edits.Length} parçaya uygulandı", $"  Applied to {edits.Length} parts");
			};
			clipRow.AddChild(multiApplyBtn);
		}
		var alpha = Slider(L("Arayüz %", "HUD %"), _playLayer.Modulate.A * 100, 40, 100, 5);
		apply.Pressed += () =>
		{
			if (target != null && changes.Count > 0 && IsLocalPlotSpawned is false &&
			    ReferenceEquals(LocalPlot?.Instances.GetInstance(target.Id), target))
				GToolManager.UndoRedo.SetProperties([(target, changes)]);
			var opacity = (float)alpha.Value / 100;
			UserData.SetValue(Section, "hud_alpha", opacity);
			_playLayer.Modulate = new Color(1, 1, 1, opacity);
			CloseGarage();
		};
	}
}
