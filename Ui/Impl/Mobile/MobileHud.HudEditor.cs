using System.Globalization;
using EnsembleRoot.Common.Utils;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private const string HudEditorOffsetsPrefix = "hud_pos_";
	private PanelContainer? _hudEditorBar;
	private bool _hudEditorActive;
	private Control? _draggingControl;
	private Vector2 _dragPosition;
	private int _dragFinger = -1;
	private void FinishHudDrag()
	{
		if (_draggingControl is { } ctrl && IsInstanceValid(ctrl) && ctrl.HasMeta("hud_key"))
			SaveHudOffset(ctrl.GetMeta("hud_key").AsString(), _dragPosition);
		_draggingControl = null;
		_dragFinger = -1;
	}

	private Vector2 LoadHudOffset(string key) => new(
		UserData.GetValue(Section, HudEditorOffsetsPrefix + key + "_x", 0f).AsSingle(),
		UserData.GetValue(Section, HudEditorOffsetsPrefix + key + "_y", 0f).AsSingle());

	private void SaveHudOffset(string key, Vector2 offset)
	{
		UserData.SetValue(Section, HudEditorOffsetsPrefix + key + "_x", offset.X);
		UserData.SetValue(Section, HudEditorOffsetsPrefix + key + "_y", offset.Y);
	}

	private void ClearSavedHudOffsets()
	{
		foreach (var key in new[] { "joystick", "jump", "crouch", "drive", "steering", "actions" })
			SaveHudOffset(key, Vector2.Zero);
	}

	private void BuildHudEditorBar(Control root)
	{
		_hudEditorBar = new PanelContainer
		{
			Name = "HudEditorBar",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_hudEditorBar.AddThemeStyleboxOverride("panel",Art("panels/status_bar",24));
		_hudEditorBar.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		_hudEditorBar.OffsetLeft = -380;
		_hudEditorBar.OffsetRight = 380;
		_hudEditorBar.OffsetTop = 18;
		_hudEditorBar.OffsetBottom = 148;
		root.AddChild(_hudEditorBar);

		var col = new VBoxContainer();
		col.AddThemeConstantOverride("separation", 8);
		_hudEditorBar.AddChild(col);

		var top = new HBoxContainer();
		top.AddThemeConstantOverride("separation", 10);
		col.AddChild(top);

		var title = new Label
		{
			Text = L("HUD Düzenleyici — Düğmeleri sürükle", "HUD Editor — Drag controls"),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			VerticalAlignment = VerticalAlignment.Center
		};
		title.AddThemeFontSizeOverride("font_size", 18);
		top.AddChild(title);

		var resetBtn = MakeButton(L("Sıfırla", "Reset"), 110, 44, DangerBg);
		resetBtn.Pressed += () =>
		{
			ControlScale = 1.0f;
			JoystickOffsetX = 0f;
			JoystickOffsetY = 0f;
			ClearSavedHudOffsets();
			UserData.SetValue(Section, "hud_alpha", 1f);
			if (_playLayer is not null) _playLayer.Modulate = Colors.White;
			ApplyControlLayout();
			RefreshSettingsButtons();
		};
		top.AddChild(resetBtn);

		var doneBtn = MakeButton(L("Kaydet", "Done"), 120, 44, AccentBg);
		doneBtn.Pressed += () => SetHudEditorActive(false);
		top.AddChild(doneBtn);

		var sliders = new HBoxContainer();
		sliders.AddThemeConstantOverride("separation", 16);
		col.AddChild(sliders);

		var sizeLbl = new Label { Text = string.Create(CultureInfo.InvariantCulture, $"{L("Boyut", "Size")}: {ControlScale * 100:F0}%") };
		sliders.AddChild(sizeLbl);
		var sizeSlider = new HSlider
		{
			MinValue = 0.8, MaxValue = 1.4, Step = 0.05, Value = ControlScale,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(140, 32)
		};
		sizeSlider.ValueChanged += v =>
		{
			ControlScale = (float)v;
			sizeLbl.Text = string.Create(CultureInfo.InvariantCulture, $"{L("Boyut", "Size")}: {v * 100:F0}%");
			ApplyControlLayout();
		};
		sliders.AddChild(sizeSlider);

		var alphaVal = _playLayer?.Modulate.A ?? 1f;
		var alphaLbl = new Label { Text = string.Create(CultureInfo.InvariantCulture, $"{L("Saydamlık", "Opacity")}: {alphaVal * 100:F0}%") };
		sliders.AddChild(alphaLbl);
		var alphaSlider = new HSlider
		{
			MinValue = 0.4, MaxValue = 1.0, Step = 0.05, Value = alphaVal,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(140, 32)
		};
		alphaSlider.ValueChanged += v =>
		{
			if (_playLayer is not null) _playLayer.Modulate = Colors.White with { A = (float)v };
			UserData.SetValue(Section, "hud_alpha", v);
			alphaLbl.Text = string.Create(CultureInfo.InvariantCulture, $"{L("Saydamlık", "Opacity")}: {v * 100:F0}%");
		};
		sliders.AddChild(alphaSlider);
	}

	private void SetHudEditorActive(bool active)
	{
		FinishHudDrag();
		_hudEditorActive = active;
		if (_hudEditorBar is not null)
			_hudEditorBar.Visible = active;

		if (active)
		{
			SetPauseVisible(false);
			SetWorldMenuVisible(false);
			SetInventoryVisible(false);
			ShowKit(false);
		}
		ResetControls();
		UpdatePlayLayer();
		RefreshHudModeVisibility();
	}

	private bool HandleHudEditorInput(InputEvent input)
	{
		if (!_hudEditorActive || _playLayer is null)
			return false;

		if (_draggingControl != null && input is InputEventScreenTouch finger)
		{
			if (finger.Index == _dragFinger && !finger.Pressed) FinishHudDrag();
			return true;
		}
		if (_draggingControl == null && _hudEditorBar?.GetGlobalRect().HasPoint(input is InputEventScreenTouch t ? t.Position :
			input is InputEventScreenDrag d ? d.Position : Vector2.Zero) == true)
			return false;

		if (input is InputEventScreenTouch touch)
		{
			if (touch.Pressed)
			{
				foreach (var (key, ctrl) in GetEditableHudControls())
				{
					if (ctrl is null || !ctrl.IsVisibleInTree() || !ctrl.GetGlobalRect().HasPoint(touch.Position))
						continue;

					_draggingControl = ctrl;
					_draggingControl.SetMeta("hud_key", key);
					_dragPosition = LoadHudOffset(key);
					_dragFinger = touch.Index;
					GetViewport().SetInputAsHandled();
					return true;
				}
			}

		}
		else if (input is InputEventScreenDrag drag && drag.Index == _dragFinger && _draggingControl is not null && _root is not null)
		{
			var scale = _root.Scale.X > 0.01f ? _root.Scale.X : 1f;
			var delta = drag.Relative / scale;
			_draggingControl.OffsetLeft += delta.X;
			_draggingControl.OffsetRight += delta.X;
			_draggingControl.OffsetTop += delta.Y;
			_draggingControl.OffsetBottom += delta.Y;

			_dragPosition += delta;
			GetViewport().SetInputAsHandled();
			return true;
		}
		return false;
	}

	private (string Key, Control? Control)[] GetEditableHudControls() =>
	[
		("joystick", _joystickArea),
		("jump", _jump),
		("crouch", _crouchButton),
		("drive", _drive),
		("steering", _steering),
		("actions", _actionGrid)
	];
}
