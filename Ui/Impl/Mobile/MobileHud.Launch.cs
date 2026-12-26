using EnsembleRoot.Sessions;
using EnsembleRoot.Common.Networking;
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
		_launch = new ColorRect { Color=new Color(.03f,.07f,.105f,.99f), MouseFilter=Control.MouseFilterEnum.Stop };
		root.AddChild(_launch);
		_launch.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		var center = new CenterContainer();
		_launch.AddChild(center);
		center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation",70);
		center.AddChild(row);
		VBoxContainer Stack()
		{
			var box = new VBoxContainer { CustomMinimumSize=new Vector2(480,0), Alignment=BoxContainer.AlignmentMode.Center };
			box.AddThemeConstantOverride("separation",16);
			row.AddChild(box);
			return box;
		}
		var local = Stack();
		var net = Stack();
		var title = new Label { Text="ENSEMBLE", Modulate=new Color(.44f,.96f,.8f) };
		title.AddThemeFontSizeOverride("font_size",64);
		local.AddChild(title);
		local.AddChild(new Label { Text="MOBILE    /    ALPHA  0.4.1" });
		var single = MakeButton(L("Tek oyunculu","Single player"),480,86,AccentBg);
		local.AddChild(single);
		var options = MakeButton(L("Ayarlar","Settings"),480,74,ButtonBg);
		local.AddChild(options);
		options.Pressed += () => { _launch.Visible=false; SetPauseVisible(true); };
		var advanced = MakeButton(L("Klasik menü","Classic menu"),480,64,ButtonBg);
		local.AddChild(advanced);
		advanced.Pressed += () => { _launch.Visible=false; _layer!.Visible=false; };
		net.AddChild(new Label { Text=L("İKİ OYUNCU   /   Doğrudan bağlantı","TWO PLAYERS   /   Direct connection") });
		var address = new LineEdit { PlaceholderText=L("Sunucu IP:7777","Host IP:7777"), MaxLength=255, CustomMinimumSize=new Vector2(480,72) };
		net.AddChild(address);
		_roomPassword = new LineEdit { PlaceholderText=L("Oda parolası","Room password"), Secret=true, MaxLength=32, CustomMinimumSize=new Vector2(480,72) };
		net.AddChild(_roomPassword);
		var join = MakeButton(L("Odaya katıl","Join room"),480,78,AccentBg);
		net.AddChild(join);
		var host = MakeButton(L("Oda kur • UDP 7777","Host room • UDP 7777"),480,72,ButtonBg);
		net.AddChild(host);
		_connection = new Label { AutowrapMode=TextServer.AutowrapMode.WordSmart, CustomMinimumSize=new Vector2(480,60) };
		net.AddChild(_connection);
		void Start(Action action)
		{
			if (GSessionManager.Mode != SessionMode.Inactive) return;
			_connection.Text = L("Bağlanıyor…","Connecting…");
			try { action(); }
			catch (Exception e)
			{
				Log.Warning(e,"Session launch failed");
				_connection.Text=L("Bağlantı kurulamadı","Connection failed");
			}
		}
		single.Pressed += () => Start(() => GSessionManager.StartSinglePlayer());
		host.Pressed += () => Start(() => GSessionManager.HostMultiPlayer(
			new HostConfig(7777,_roomPassword.Text,1,false,false,null,null)));
		join.Pressed += () =>
		{
			if (!HostEndPoint.TryParse(address.Text.Trim(),out var endpoint))
			{
				_connection.Text=L("IP ve portu kontrol et","Check address and port");
				return;
			}
			Start(() => GSessionManager.JoinMultiPlayer(new JoinConfig(endpoint.Host,endpoint.Port,_roomPassword.Text)));
		};
	}
}
