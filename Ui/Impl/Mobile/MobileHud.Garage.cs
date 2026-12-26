using EnsembleCoreRoot.Api.Assets;
using EnsembleRoot.Common.Input;
using EnsembleRoot.Common.Utils;
using EnsembleRoot.GdCore.Assets;
using EnsembleRoot.GdCore.Utils;
using EnsembleRoot.Scripts.Assets;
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

	// Take ownership only on a press inside a driving button. Other fingers keep
	// controlling the camera, menus or their own pedals.
	public override void _Input(InputEvent input)
	{
		if (PanelOpen || _driving != true || _playLayer?.IsVisibleInTree() != true) return;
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
				if (!button.IsVisibleInTree() || !button.GetGlobalRect().HasPoint(_root!.GetGlobalTransform().AffineInverse() * touch.Position)) continue;
				_driveFingers[touch.Index] = button;
				TouchInput.HeldKeys.Add(key);
				button.SetPressedNoSignal(true);
				GetViewport().SetInputAsHandled();
				break;
			}
		}
		else if (input is InputEventScreenDrag drag && _driveFingers.TryGetValue(drag.Index, out var held))
		{
			if (!held.GetGlobalRect().Grow(12).HasPoint(_root!.GetGlobalTransform().AffineInverse() * drag.Position))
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
		_garage = new PanelContainer { Visible = false };
		_garage.AddThemeStyleboxOverride("panel", MakeStyle(new Color(.055f, .08f, .12f, .98f), 16));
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

	private void UpdateDriveMode() => SetDriving(IsLocalPlayerSeated() || TouchInput.RemoteActive && CanRemote);

	private void SetDriving(bool seated)
	{
		if (_driving == seated || _playLayer is null) return;
		if (seated && IsLocalPlotSpawned is true && ToolCommon.LocalHandle?.Creation is { } live)
			foreach (var (b,k) in _pedals) b.Visible = k is Key.W or Key.S or Key.A or Key.D || live.BoundKeys.Contains(k);
		_driving = seated;
		ResetControls();
		if (seated) TouchInput.Flying = false;
		SetWorldMenuVisible(false);
		if (_exitKey is not null)
		{
			_exitKey.Visible = seated;
			_exitKey.Text = "";
		}
		if (_drive is not null) _drive.Visible = seated;
		_steering.Visible = seated;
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
			var value = new Label { CustomMinimumSize = new Vector2(235, 56), VerticalAlignment = VerticalAlignment.Center };
			row.AddChild(value);
			var slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = initial,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(200, 56) };
			void Display(double v) => value.Text = $"  {label}   {v:0.##}";
			Display(slider.Value);
			slider.ValueChanged += Display;
			row.AddChild(slider);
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
				b.ToggleMode = true;
				b.ButtonGroup = group;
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
			if (Has("forwardKey") && Has("torque"))
			{
				var speed = Number("speed");
				var sign = speed < 0 ? -1 : 1;
				rows.AddChild(new Label { Text = L("  Mil ucundan bakınca • ileri komutu", "  Looking at shaft • forward input") });
				var rpm = Slider("RPM", Math.Abs(speed), 0, 1000, 1);
				rpm.ValueChanged += v => changes["speed"] = sign * v;
				Options([L("Saat yönü", "Clockwise"), L("Saat yönünün tersi", "Counterclockwise")], sign < 0 ? 0 : 1,
					i => { sign = i == 0 ? -1 : 1; changes["speed"] = sign * rpm.Value; });
				Slider(L("Tork", "Torque") + " (Nm)", Number("torque"), 0, 20000, 25).ValueChanged += v => changes["torque"] = v;
				if (Has("maxAngle"))
					Slider(L("Açı", "Angle") + " °", Number("maxAngle"), 0, 180, 1).ValueChanged += v => changes["maxAngle"] = v;
				Toggle("returnsToCenter", L("Merkeze dön", "Return to center"));
				Toggle("brakesWhenIdle", L("Boşta fren", "Brake when idle"));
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
				Options([L("Gaz", "Throttle"), L("Direksiyon", "Steer"), "1  T/G", "2  R/F"],
					Array.FindIndex(plus, key => key == (Key)props.GetValue(f).AsInt64() &&
						minus[Array.IndexOf(plus, key)] == (Key)props.GetValue(r).AsInt64()),
					i => { changes[f] = (long)plus[i]; changes[r] = (long)minus[i]; });
				Toggle("toggles", L("Tek basışla aç / kapat", "Toggle on press"));
			}
			Toggle("hasControls", L("Sürücü koltuğu", "Driver seat"));
			Toggle("ghost", L("Çarpışmasız • simülasyonda", "No collision during simulation"));
			if (Has("_colorHex"))
			{
				string[] colors = ["FFFFFF", "E64A40", "F5AC36", "36B692", "408BE5", "354056"];
				string current = props.GetValue("_colorHex").AsString();
				var row = Row();
				foreach (var hex in colors)
				{
					var swatch = MakeButton("", 82, 58, new Color(hex));
					swatch.Pressed += () => { changes["_colorHex"] = hex + (current.Length == 8 ? current[6..] : ""); title.Text = "  #" + hex; };
					row.AddChild(swatch);
				}
			}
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
