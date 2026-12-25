using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Cameras;
using EnsembleRoot.Sessions.Actions;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _worldMenuButton;
	private PanelContainer? _worldMenuPopup;
	private Button? _worldSimButton;
	private Button? _worldSaveButton;
	private Button? _worldCamButton;
	private Button? _worldSpawnVehicleButton;
	private Button? _worldResetVehicleButton;
	private Label? _worldStatusLabel;

	private void BuildWorldMenu(Control parent, HBoxContainer topBar)
	{
		_worldMenuButton = MakeButton("WORLD", 96, 48, ButtonBg);
		_worldMenuButton.Pressed += () => SetWorldMenuVisible(_worldMenuPopup is not { Visible: true });
		topBar.AddChild(_worldMenuButton);

		_worldMenuPopup = new PanelContainer
		{
			Name = "WorldMenuPopup",
			Visible = false,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_worldMenuPopup.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.07f, 0.09f, 0.14f, 0.96f), 12));
		_worldMenuPopup.AnchorLeft = 0.0f;
		_worldMenuPopup.AnchorTop = 0.0f;
		_worldMenuPopup.OffsetLeft = 112;
		_worldMenuPopup.OffsetTop = 68;
		_worldMenuPopup.OffsetRight = 382;
		_worldMenuPopup.OffsetBottom = 356;
		parent.AddChild(_worldMenuPopup);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 6);
		_worldMenuPopup.AddChild(vbox);

		_worldSimButton = MakeButton("Start Simulation", 0, 44, AccentBg);
		_worldSimButton.Pressed += () =>
		{
			if (LocalPlot is not null && IsPlotOwner is true)
				new SetPlotSpawnedAction(IsLocalPlotSpawned is not true).Submit();
			SetWorldMenuVisible(false);
		};
		vbox.AddChild(_worldSimButton);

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

		// Round 2 (GPT) integration hooks — explicitly disabled/honest until wired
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

		_worldMenuPopup.Visible = visible;
		if (visible)
		{
			if (_worldStatusLabel is not null)
				_worldStatusLabel.Text = "";
			RefreshWorldMenuState();
		}
	}

	private void RefreshWorldMenuState()
	{
		if (_worldSimButton is not null)
		{
			var canToggle = LocalPlot is not null && IsPlotOwner is true;
			_worldSimButton.Disabled = !canToggle;
			_worldSimButton.Text = MobileLanguage.T(IsLocalPlotSpawned is true ? "Stop Simulation" : "Start Simulation");
		}

		if (_worldCamButton is not null)
		{
			var modeKey = PopperCam.ActiveLocal is { } cam
				? CameraModeHelper.GetDisplayKey(cam.Mode)
				: "Switch Camera";
			_worldCamButton.Text = MobileLanguage.T(modeKey);
		}

		if (_worldSpawnVehicleButton is not null)
		{
			var ready = WorldMenuHooks.CanSpawnTestVehicle;
			_worldSpawnVehicleButton.Disabled = !ready;
			_worldSpawnVehicleButton.Text = MobileLanguage.T(ready ? "Spawn Test Vehicle" : "Spawn Test Vehicle (Phase 2)");
		}

		if (_worldResetVehicleButton is not null)
		{
			var ready = WorldMenuHooks.CanResetTestVehicle;
			_worldResetVehicleButton.Disabled = !ready;
			_worldResetVehicleButton.Text = MobileLanguage.T(ready ? "Reset Test Vehicle" : "Reset Test Vehicle (Phase 2)");
		}
	}
}
