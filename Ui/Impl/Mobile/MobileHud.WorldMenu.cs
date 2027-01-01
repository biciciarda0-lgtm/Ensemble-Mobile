using EnsembleRoot.Scripts.Cameras;
using Godot;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Sessions.Actions;
using EnsembleRoot.Tooling.Tools;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _worldMenuButton, _shareBuild, _joinBuild, _guestDrive;
	private bool _joinTarget;
	private PanelContainer? _worldMenuPopup;

	private Button? _worldSaveButton;
	private Button? _worldCamButton;
	private Button? _worldSpawnVehicleButton;
	private Button? _worldResetVehicleButton;
	private Label? _worldStatusLabel;
	private Button? _worldLift, _worldWire, _worldRemote, _worldLoad;

	private void BuildWorldMenu(Control parent, HBoxContainer topBar)
	{
		_worldMenuButton = MakeButton("WORLD", 96, 48, ButtonBg);
		_worldMenuButton.Pressed += () => SetWorldMenuVisible(_worldMenuPopup is not { Visible: true });
		topBar.AddChild(_worldMenuButton);

		_worldMenuPopup = new PanelContainer
		{
			Name = "WorldMenuPopup",
			ZIndex = 10,
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_worldMenuPopup.AddThemeStyleboxOverride("panel",Art("panels/dialog",24));
		_worldMenuPopup.AnchorLeft = 0.0f;
		_worldMenuPopup.AnchorTop = 0.0f;
		_worldMenuPopup.OffsetLeft = 36;
		_worldMenuPopup.OffsetTop = 68;
		_worldMenuPopup.OffsetRight = 396;
		_worldMenuPopup.OffsetBottom = 356;
		parent.AddChild(_worldMenuPopup);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 6);
		_worldMenuPopup.AddChild(vbox);

		var close = MakeButton(L("Kapat","Close"),0,58,ButtonBg);
		close.Pressed += () => SetWorldMenuVisible(false);
		vbox.AddChild(close);
		_shareBuild = MakeButton("",0,48,ButtonBg);
		_shareBuild.Pressed += () =>
		{
			if (ToolCommon.LocalHandle is { } handle && IsPlotOwner == true)
				new ShareBuildAction(handle.Id, !handle.Shared).Submit();
			SetWorldMenuVisible(false);
		};
		vbox.AddChild(_shareBuild);
		_guestDrive = MakeButton("",0,48,ButtonBg);
		_guestDrive.Pressed += () =>
		{
			if (ToolCommon.LocalHandle is { } handle && IsPlotOwner == true)
				new GuestDrivingAction(handle.Id,!handle.GuestDriving).Submit();
			SetWorldMenuVisible(false);
		};
		vbox.AddChild(_guestDrive);
		_joinBuild = MakeButton(L("Hedef yapının ekibine katıl","Join aimed build"),0,48,ButtonBg);
		_joinBuild.Pressed += () => { _joinTarget = true; SetWorldMenuVisible(false); };
		vbox.AddChild(_joinBuild);
		_worldSaveButton = MakeButton("Save World", 0, 44, ButtonBg);
		_worldSaveButton.Pressed += () =>
		{
			if (WorldMenuHooks.SaveWorldHandler is { } save)
			{
				save();
				SetWorldMenuVisible(false);
			}
			else if (_worldStatusLabel is not null)
			{
				_worldStatusLabel.Text = MobileLanguage.T("Save not connected");
			}
		};
		vbox.AddChild(_worldSaveButton);

		_worldCamButton = MakeButton("Switch Camera", 0, 44, ButtonBg);
		_worldCamButton.Pressed += () =>
		{
			if (PopperCam.ActiveLocal is { } cam)
				cam.CycleMode();
			RefreshWorldMenuState();
			RefreshHudModeVisibility();
		};
		vbox.AddChild(_worldCamButton);

		_worldSpawnVehicleButton = MakeButton("Spawn Test Vehicle (Phase 2)", 0, 42, ButtonBg);
		_worldSpawnVehicleButton.Pressed += () =>
		{
			if (WorldMenuHooks.SpawnTestVehicleHandler is { } spawn)
			{
				spawn();
				SetWorldMenuVisible(false);
			}
			else if (_worldStatusLabel is not null)
			{
				_worldStatusLabel.Text = MobileLanguage.T("Not yet implemented");
			}
		};
		vbox.AddChild(_worldSpawnVehicleButton);

		_worldResetVehicleButton = MakeButton("Reset Test Vehicle (Phase 2)", 0, 42, ButtonBg);
		_worldResetVehicleButton.Pressed += () =>
		{
			if (WorldMenuHooks.ResetTestVehicleHandler is { } reset)
			{
				reset();
				SetWorldMenuVisible(false);
			}
			else if (_worldStatusLabel is not null)
			{
				_worldStatusLabel.Text = MobileLanguage.T("Not yet implemented");
			}
		};
		vbox.AddChild(_worldResetVehicleButton);

		Button AddTool(string tr, string en, Action activate)
		{
			var button = MakeButton(L(tr, en), 0, 56, ButtonBg);
			button.Pressed += () => { SetWorldMenuVisible(false); activate(); };
			vbox.AddChild(button);
			return button;
		}
		_worldLift = AddTool("Kaldırıcı", "Lift tool", () => SetWorkshopMode("lift"));
		_worldWire = AddTool("Kablolama", "Wiring", () => SetWorkshopMode("wire"));
		_worldRemote = AddTool("Kumanda", "Remote", ToggleRemote);
		_worldLoad = AddTool("Kaydı yükle (boş alan)", "Load save (empty plot)", () => _ = LoadWorkshopAsync());

		_worldStatusLabel = new Label
		{
			Text = "",
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		_worldStatusLabel.AddThemeFontSizeOverride("font_size", 12);
		_worldStatusLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.78f, 0.38f));
		vbox.AddChild(_worldStatusLabel);

		WorldMenuHooks.HooksChanged += RefreshWorldMenuState;
		RefreshWorldMenuState();
	}

	private void SetWorldMenuVisible(bool visible)
	{
		if (_worldMenuPopup is null)
			return;

		if (visible) ShowKit(false);
		_worldMenuPopup.Visible = visible;
		UpdatePlayLayer();
		if (visible)
		{
			ResetControls();
			if (_worldStatusLabel is not null)
				_worldStatusLabel.Text = "";
			RefreshWorldMenuState();
		}
	}

	private void RefreshWorldMenuState()
	{
		if (_shareBuild != null && _joinBuild != null)
		{
			var multi = EnsembleRoot.Scripts.Plots.PlotHandle.IsStreaming;
			_joinBuild.Visible = multi && !IsLocalPlayerSeated();
			_shareBuild.Visible = multi && IsPlotOwner is true;
			if (_guestDrive != null)
			{
				_guestDrive.Visible = _shareBuild.Visible;
				_guestDrive.Text = ToolCommon.LocalHandle?.GuestDriving == true
					? L("Misafir sürüşünü kapat","Disable guest driving")
					: L("Misafir sürüşüne izin ver","Allow guest driving");
			}
			_shareBuild.Disabled = LocalPlot == null || LocalPlot.Occupants.Count < 2;
			_shareBuild.Text = ToolCommon.LocalHandle?.Shared == true
				? L("Ortak izni kaldır","Revoke editing") : L("Mevcut ekibe inşa izni ver","Allow current team to edit");
		}
		if (_worldLift is not null) { _worldLift.Disabled = !CanStartBuild; _worldLift.Text = L("Kaldırıcı", "Lift tool"); }
		if (_worldWire is not null) { _worldWire.Disabled = !CanStartBuild; _worldWire.Text = L("Kablolama", "Wiring"); }
		if (_worldRemote is not null) { _worldRemote.Disabled = !CanRemote || IsLocalPlayerSeated(); _worldRemote.Text = L("Kumanda", "Remote"); }
		if (_worldLoad is not null) { _worldLoad.Disabled = !CanEditWorkshop || LocalPlot?.Instances.Count != 0; _worldLoad.Text = L("Kaydı yükle (boş alan)", "Load save (empty plot)"); }
		if (_worldSaveButton is not null) _worldSaveButton.Disabled = IsPlotOwner is not true;
		if (_worldCamButton is not null)
		{
			var modeKey = PopperCam.ActiveLocal is { } cam
				? CameraModeHelper.GetDisplayKey(cam.Mode)
				: "Switch Camera";
			_worldCamButton.Text = MobileLanguage.T(modeKey);
		}

		if (_worldSpawnVehicleButton is not null)
		{
			var ready = WorldMenuHooks.CanSpawnTestVehicle && CanEditWorkshop;
			_worldSpawnVehicleButton.Disabled = !ready;
			_worldSpawnVehicleButton.Text = MobileLanguage.T("Spawn Test Vehicle");
		}

		if (_worldResetVehicleButton is not null)
		{
			var ready = WorldMenuHooks.CanResetTestVehicle && SelectedVehicle() >= 0;
			_worldResetVehicleButton.Disabled = !ready;
			_worldResetVehicleButton.Text = L("Seçili aracı sıfırla","Reset selected vehicle");
		}
	}
}
