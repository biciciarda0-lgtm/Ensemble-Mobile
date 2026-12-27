using EnsembleRoot.Sessions;
using EnsembleRoot.Sessions.Api;
using EnsembleRoot.Tooling.Tools;
using EnsembleRoot.Replication.Actions;
using EnsembleRoot.Scripts.Cameras;
using EnsembleRoot.Sessions.Actions;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private Button? _worldMenuButton;
	private PanelContainer? _worldMenuPopup;
	private Button? _fieldButton;
	private Button? _worldSimButton;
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
		_worldMenuPopup.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.07f, 0.09f, 0.14f, 0.96f), 12));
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
		_worldSimButton = MakeButton("Start Simulation", 0, 44, AccentBg);
		_worldSimButton.Pressed += () =>
		{
			if (LocalPlot is not null && IsPlotOwner is true)
			{
				if (IsLocalPlotSpawned is true && GSessionManager.Mode == SessionMode.SinglePlayer &&
				    ToolCommon.LocalHandle is { Creation: { } live } plot && live.Assemblies.Count > 0)
				{
					// Capture the edit frame BEFORE despawn. Never move unrelated groups together.
					if (IsLocalPlayerSeated() || !plot.CaptureParkedGroups())
					{
						var confirm = new ConfirmationDialog
						{
							DialogText = L("Yerinde düzenleme için araçları durdur ve in. Eski inşa konumlarına dönerek durdurulsun mu?",
								"Stop all vehicles and exit for in-place editing. Stop and restore previous build positions?")
						};
						AddChild(confirm);
						var epoch = plot.SimulationEpoch;
						confirm.Confirmed += () =>
						{
							if (ToolCommon.LocalHandle == plot && IsPlotOwner is true &&
							    IsLocalPlotSpawned is true && plot.SimulationEpoch == epoch)
								new SetPlotSpawnedAction(false).Submit();
						};
						confirm.VisibilityChanged += () => { if (!confirm.Visible) confirm.QueueFree(); };
						confirm.PopupCentered();
						return;
					}
				}
				new SetPlotSpawnedAction(IsLocalPlotSpawned is not true).Submit();
			}
			SetWorldMenuVisible(false);
		};
		vbox.AddChild(_worldSimButton);
		_fieldButton = MakeButton("", 0, 48, ButtonBg);
		_fieldButton.Pressed += () =>
		{
			if (!GSessionManager.IsActive || GSessionManager.Mode != SessionMode.SinglePlayer ||
			    IsPlotOwner is not true || IsLocalPlayerSeated() || ToolCommon.LocalHandle is not { } plot) return;
			if (IsLocalPlotSpawned is true)
			{
				if (!plot.BeginService())
				{
					if (_worldStatusLabel != null) _worldStatusLabel.Text = L("Tek araçla durup tekrar dene", "Stop with a single vehicle");
					return;
				}
				new SetPlotSpawnedAction(false).Submit();
			}
			else if (plot.InField) plot.ReturnToGarage();
			SetWorldMenuVisible(false);
		};
		vbox.AddChild(_fieldButton);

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
		if (_worldLift is not null) { _worldLift.Disabled = !CanEditWorkshop; _worldLift.Text = L("Kaldırıcı", "Lift tool"); }
		if (_worldWire is not null) { _worldWire.Disabled = !CanEditWorkshop; _worldWire.Text = L("Kablolama", "Wiring"); }
		if (_worldRemote is not null) { _worldRemote.Disabled = !CanRemote || IsLocalPlayerSeated(); _worldRemote.Text = L("Kumanda", "Remote"); }
		if (_worldLoad is not null) { _worldLoad.Disabled = !CanEditWorkshop || LocalPlot?.Instances.Count != 0; _worldLoad.Text = L("Kaydı yükle (boş alan)", "Load save (empty plot)"); }
		if (_worldSaveButton is not null) _worldSaveButton.Disabled = IsPlotOwner is not true;
		if (_fieldButton != null)
		{
			_fieldButton.Visible = GSessionManager.IsActive && GSessionManager.Mode == SessionMode.SinglePlayer &&
				IsPlotOwner is true && !IsLocalPlayerSeated() &&
				(IsLocalPlotSpawned is true || ToolCommon.LocalHandle?.InField == true);
			_fieldButton.Text = IsLocalPlotSpawned is true
				? L("Yerinde düzenle", "Edit in place") : L("Garaja taşı", "Move to garage");
		}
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
