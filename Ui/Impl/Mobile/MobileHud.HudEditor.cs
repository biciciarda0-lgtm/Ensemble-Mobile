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
	private Vector2 _dragGrabOffset;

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
		_hudEditorBar.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.05f, 0.08f, 0.14f, 0.94f), 14));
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
		_hudEditorActive = active;
		_draggingControl = null;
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

		if (_hudEditorBar?.GetGlobalRect().HasPoint(input is InputEventScreenTouch t ? t.Position :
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
					_dragGrabOffset = touch.Position - ctrl.GlobalPosition;
					GetViewport().SetInputAsHandled();
					return true;
				}
			}
			else if (_draggingControl is not null)
			{
				_draggingControl = null;
				GetViewport().SetInputAsHandled();
				return true;
			}
		}
		else if (input is InputEventScreenDrag drag && _draggingControl is not null && _root is not null)
		{
			var scale = _root.Scale.X > 0.01f ? _root.Scale.X : 1f;
			var delta = drag.Relative / scale;
			_draggingControl.OffsetLeft += delta.X;
			_draggingControl.OffsetRight += delta.X;
			_draggingControl.OffsetTop += delta.Y;
			_draggingControl.OffsetBottom += delta.Y;

			if (_draggingControl.HasMeta("hud_key"))
			{
				var key = _draggingControl.GetMeta("hud_key").AsString();
				var cur = LoadHudOffset(key);
				SaveHudOffset(key, cur + delta);
			}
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
