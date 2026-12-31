using EnsembleRoot.Common.Input;
using EnsembleRoot.Tooling.Tools;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private bool _hand = true;
	private HBoxContainer? _quickTools;

	private void BuildQuickTools(Control parent)
	{
		_quickTools = new HBoxContainer { Name = "QuickTools", Alignment = BoxContainer.AlignmentMode.Center,
			AnchorLeft = .5f, AnchorRight = .5f, AnchorTop = 1, AnchorBottom = 1,
			OffsetLeft = -120, OffsetRight = 120, OffsetTop = -163, OffsetBottom = -100 };
		parent.AddChild(_quickTools);
		_quickTools.AddThemeConstantOverride("separation", 8);
		var index = 0;
		foreach (var symbol in new[] {"hand", "pad", "lift"})
		{
			var slot = index++;
			var button = MakeButton("", 68, 60, ButtonBg);
			button.Icon = GD.Load<Texture2D>(SkinRoot+"controls/equipment_"+(symbol=="pad"?"remote":symbol)+".png");
			button.ExpandIcon=true;
			button.IconAlignment = HorizontalAlignment.Center;
			button.Pressed += () => QuickTool(slot);
			_quickTools.AddChild(button);
		}
	}

	private void RefreshQuickTools()
	{
		if (_quickTools == null) return;
		var selected = TouchInput.RemoteActive ? 1 : _workshopMode == "lift" ? 2 :
			_hand && _workshopMode.Length == 0 ? 0 : -1;
		for (var i = 0; i < 3; i++)
			_quickTools.GetChild<Button>(i).AddThemeStyleboxOverride("normal", Art(i==selected?"controls/slot_selected":"controls/slot_normal",12));
	}

	private void StowBlock()
	{
		_placeHeld = _deleteHeld = _isDestructMode = false;
		_hand = true;
		_queuedAim = null;
		_deleteTarget = null;
		if (GToolManager.IsEnabled<ConstructTool>()) GToolManager.Toggle<ConstructTool>();
		if (GToolManager.IsEnabled<DestructTool>()) GToolManager.Toggle<DestructTool>();
		RefreshHotbarVisuals();
	}

	private void QuickTool(int index)
	{
		if (IsLocalPlayerSeated() || _awaitingField != null || _pendingBuild != null || _editRequested != null) return;
		StowBlock();
		if (TouchInput.RemoteActive)
		{
			ToggleRemote();
			if (index == 1) index = 0;
		}
		if (_workshopMode == "lift" && index == 2) index = 0;
		if (_workshopMode != "") SetWorkshopMode("");
		if (index == 2) SetWorkshopMode("lift");
		else if (CanEditWorkshop && IsPlotOwner is true && LocalPlot is { Instances.Count: > 0 })
		{
			_releaseRequested = ToolCommon.LocalHandle;
			if (index == 1) _afterRelease = ToggleRemote;
		}
		else if (index == 1) ToggleRemote();
		RefreshHudModeVisibility();
	}
}
