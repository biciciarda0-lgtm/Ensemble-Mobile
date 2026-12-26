using EnsembleRoot.Common.Networking;
using EnsembleRoot.Sessions;
using EnsembleRoot.Sessions.Api;
using Godot;
using Serilog;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private ColorRect? _launch;
	private Label? _connection;
	private Button? _leaveGame, _guideStart;
	private LineEdit? _roomPassword;

	private void LaunchError(string reason)
	{
		if (_connection != null) _connection.Text = reason;
	}

	private void BuildLaunch(Control root)
	{
		MobileEditorPanels.SetClassicMenuVisible(false);

		_launch = new ColorRect
		{
			Name = "MobileLaunchMenu",
			Color = new Color(0.03f, 0.06f, 0.10f, 1.0f),
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		root.AddChild(_launch);
		_launch.SetAnchorsPreset(Control.LayoutPreset.FullRect);

		var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Stop };
		_launch.AddChild(center);
		center.SetAnchorsPreset(Control.LayoutPreset.FullRect);

		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 64);
		center.AddChild(row);

		VBoxContainer Card(float minWidth)
		{
			var panel = new PanelContainer { CustomMinimumSize = new Vector2(minWidth, 0), MouseFilter = Control.MouseFilterEnum.Stop };
			panel.AddThemeStyleboxOverride("panel", MakeStyle(new Color(0.06f, 0.10f, 0.16f, 0.96f), 20));
			row.AddChild(panel);
			var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
			box.AddThemeConstantOverride("separation", 14);
			panel.AddChild(box);
			return box;
		}

		var local = Card(470);
		var net = Card(470);

		var title = new Label { Text = "ENSEMBLE", Modulate = new Color(0.38f, 0.94f, 0.78f) };
		title.AddThemeFontSizeOverride("font_size", 58);
		local.AddChild(title);
		var versionLabel = new Label
		{
			Text = "MOBILE  ·  ALPHA 0.4.2",
			Modulate = new Color(0.68f, 0.78f, 0.90f)
		};
		versionLabel.AddThemeFontSizeOverride("font_size", 18);
		local.AddChild(versionLabel);

		var single = MakeButton(L("Tek oyunculu", "Single player"), 420, 78, AccentBg);
		local.AddChild(single);

		var options = MakeButton(L("Ayarlar", "Settings"), 420, 66, ButtonBg);
		local.AddChild(options);
		options.Pressed += () =>
		{
			MobileEditorPanels.SetClassicMenuVisible(false);
			_launch.Visible = false;
			SetPauseVisible(true);
		};

		var advanced = MakeButton(L("Klasik menü", "Classic menu"), 420, 58, new Color(0.14f, 0.18f, 0.24f, 0.7f));
		local.AddChild(advanced);
		advanced.Pressed += () =>
		{
			_launch.Visible = false;
			if (_layer != null) _layer.Visible = false;
			MobileEditorPanels.SetClassicMenuVisible(true);
		};

		var exitApp = MakeButton(L("Çıkış", "Exit"), 420, 58, DangerBg);
		local.AddChild(exitApp);
		exitApp.Pressed += () => GetTree().Quit();

		var netTitle = new Label
		{
			Text = L("ÇOK OYUNCULU  ·  Doğrudan bağlantı", "MULTIPLAYER  ·  Direct connection"),
			Modulate = new Color(0.75f, 0.85f, 0.95f)
		};
		netTitle.AddThemeFontSizeOverride("font_size", 20);
		net.AddChild(netTitle);

		var address = new LineEdit
		{
			PlaceholderText = L("Sunucu IP:7777", "Host IP:7777"),
			MaxLength = 255,
			CustomMinimumSize = new Vector2(420, 66)
		};
		net.AddChild(address);

		_roomPassword = new LineEdit
		{
			PlaceholderText = L("Oda parolası (isteğe bağlı)", "Room password (optional)"),
			Secret = true,
			MaxLength = 32,
			CustomMinimumSize = new Vector2(420, 66)
		};
		net.AddChild(_roomPassword);

		var join = MakeButton(L("Odaya katıl", "Join room"), 420, 72, AccentBg);
		net.AddChild(join);

		var host = MakeButton(L("Oda kur  ·  UDP 7777", "Host room  ·  UDP 7777"), 420, 66, ButtonBg);
		net.AddChild(host);

		_connection = new Label
		{
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(420, 56),
			Modulate = new Color(0.95f, 0.85f, 0.45f)
		};
		net.AddChild(_connection);

		void Start(Action action)
		{
			if (GSessionManager.Mode != SessionMode.Inactive) return;
			MobileEditorPanels.SetClassicMenuVisible(false);
			_connection.Text = L("Bağlanıyor…", "Connecting…");
			try { action(); }
			catch (Exception e)
			{
				Log.Warning(e, "Session launch failed");
				_connection.Text = L("Bağlantı kurulamadı", "Connection failed");
			}
		}

		single.Pressed += () => Start(() => GSessionManager.StartSinglePlayer());
		host.Pressed += () => Start(() => GSessionManager.HostMultiPlayer(
			new HostConfig(7777, _roomPassword.Text, 1, false, false, null, null)));
		join.Pressed += () =>
		{
			if (!HostEndPoint.TryParse(address.Text.Trim(), out var endpoint))
			{
				_connection.Text = L("IP ve portu kontrol et", "Check address and port");
				return;
			}
			Start(() => GSessionManager.JoinMultiPlayer(new JoinConfig(endpoint.Host, endpoint.Port, _roomPassword.Text)));
		};
	}
}
