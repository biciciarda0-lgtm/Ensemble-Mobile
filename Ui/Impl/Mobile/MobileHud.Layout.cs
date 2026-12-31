using EnsembleRoot.Common.Utils;
using EnsembleRoot.Common.Input;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

public partial class MobileHud
{
	private PanelContainer? _kit;
	private Button? _jump;
	private ulong _lastJump;
	private bool PanelOpen => _worldMenuPopup?.Visible == true || _kit?.Visible == true;
	private static bool Haptics => UserData.GetValue(Section,"haptic",false).AsBool();
	private static void Feedback()
	{
		if (IsMobilePlatform && Haptics) Input.VibrateHandheld(16);
	}

	private void FitDisplay()
	{
		if (_root is null) return;
		var size = GetViewport().GetVisibleRect().Size;
		var origin = Vector2.Zero;
		if (OS.HasFeature("android"))
		{
			var screen = (Vector2)DisplayServer.ScreenGetSize();
			var safe = DisplayServer.GetDisplaySafeArea();
			if (screen.X>0 && screen.Y>0 && safe.HasArea())
			{
				origin = (Vector2)safe.Position / screen * size;
				size = (Vector2)safe.Size / screen * size;
			}
		}
		if (size.X<=0 || size.Y<=0) return;
		float scale = Math.Min(size.X/1600f,size.Y/800f);
		_root.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
		_root.Position = origin;
		_root.Size = size/scale;
		_root.Scale = Vector2.One*scale;
	}

	private void ShowKit(bool open)
	{
		if (_kit is null) return;
		_kit.Visible = open;
		if (open) RefreshWorldMenuState();
		ResetControls();
		UpdatePlayLayer();
	}

	private void BuildKit(Control root)
	{
		_kit = new PanelContainer { Visible=false, MouseFilter=Control.MouseFilterEnum.Stop };
		root.AddChild(_kit);
		_kit.SetAnchorsPreset(Control.LayoutPreset.Center);
		_kit.OffsetLeft=-335; _kit.OffsetRight=335; _kit.OffsetTop=-310; _kit.OffsetBottom=310;
		_kit.AddThemeStyleboxOverride("panel",Art("panels/dialog",24));
		var col=new VBoxContainer { Alignment=BoxContainer.AlignmentMode.Center };
		col.AddThemeConstantOverride("separation",14);
		_kit.AddChild(col);
		void Move(Control c)
		{
			c.Reparent(col,false);
			c.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
			if (c is HBoxContainer row) row.Alignment=BoxContainer.AlignmentMode.Center;
		}
		Move(_toolsKey);
		_toolsKey.Pressed += () => { ShowKit(false); RequestGarage(); };
		Move(_history);
		Move(_buildAuxBar!);
		foreach (var row in new Control[]{_history,_buildAuxBar!})
			foreach (var b in row.GetChildren().OfType<Button>())
				b.CustomMinimumSize=new Vector2(Math.Max(86,b.CustomMinimumSize.X),62);
		var grid=new GridContainer {Columns=2};
		grid.AddThemeConstantOverride("h_separation",12);
		grid.AddThemeConstantOverride("v_separation",12);
		col.AddChild(grid);
		void Item(Button button,string icon)
		{
			button.Reparent(grid,false);
			button.CustomMinimumSize=new Vector2(290,70);
			button.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
			button.Icon=Symbol(icon);
			button.Pressed+=()=>ShowKit(false);
		}
		Item(_worldLift!,"lift"); Item(_worldWire!,"wire"); Item(_worldRemote!,"pad");
		var library = MakeButton(L("Araçlarım","Blueprints"),290,70,ButtonBg);
		grid.AddChild(library);
		library.Pressed += () => { ShowKit(false); if (!PrepareBuild(() => Templates())) Templates(); };
		var pick = MakeButton(L("Parçayı al","Pick part"),290,70,ButtonBg);
		grid.AddChild(pick);
		pick.Pressed += () => { ShowKit(false); _pickPart = true; };
		var regionBtn = MakeButton(L("Alan Seç","Region Select"),290,70,ButtonBg);
		grid.AddChild(regionBtn);
		regionBtn.Pressed += () => { ShowKit(false); SetWorkshopMode("region"); };
		var teleBtn = MakeButton(L("Telemetri","Telemetry"),290,70,ButtonBg);
		grid.AddChild(teleBtn);
		teleBtn.Pressed += () => { ShowKit(false); ToggleTelemetry(); };
		_toolsKey.Icon=Symbol("tools");
		((Button)_history.GetChild(0)).Icon=Symbol("undo");
		((Button)_history.GetChild(1)).Icon=Symbol("redo");
		var close=MakeButton(L("Kapat","Close"),0,66,AccentBg);
		close.Pressed+=()=>ShowKit(false);
		col.AddChild(close);
		RefreshHudModeVisibility();
	}

	private readonly Dictionary<string, Texture2D> _symbols = [];
	private Texture2D Symbol(string key)
	{
		if (_symbols.TryGetValue(key,out var tex)) return tex;
		var asset=key switch {
			"world"=>"multiplayer","tools"=>"mechanics","pad"=>"remote","block"=>"place_block",
			"bag"=>"inventory","bin"=>"remove_block","exit"=>"exit_seat","rotate"=>"rotate_block",
			_=>key };
		var file=SkinRoot+"icons/"+asset+".png";
		if (ResourceLoader.Exists(file))
		{
			var icon=GD.Load<Texture2D>(file).GetImage();
			if(icon.IsCompressed()) icon.Decompress();
			icon.Resize(48,48,Image.Interpolation.Lanczos);
			return _symbols[key]=ImageTexture.CreateFromImage(icon);
		}
		string path=key switch
		{
			"menu"=>"M5 7H27 M5 16H27 M5 25H27",
			"world"=>"M16 3A13 13 0 1 1 15.99 3 M3 16H29 M16 3Q5 16 16 29Q27 16 16 3",
			"check"=>"M6 16L13 23L27 8",
			"play"=>"M9 4L27 16 9 28Z",
			"stop"=>"M7 7H25V25H7Z",
			"tools"=>"M19 4A7 7 0 0 0 11 13L3 22 9 28 18 19A8 8 0 0 0 28 9L22 14 17 9 22 4Z",
			"camera"=>"M3 10H9L12 6H20L23 10H29V26H3Z M16 13A5 5 0 1 0 16.01 13",
			"bag"=>"M6 28V13Q6 8 12 8H20Q26 8 26 13V28Z M12 8V4H20V8 M11 27V18H21V27 M12 13H20",
			"jump"=>"M16 3A3 3 0 1 0 16.01 3 M4 13L11 16 16 11 23 10 28 4 M16 11L14 20 22 20 25 26 M14 20L9 27 4 24",
			"crouch"=>"M22 4A3 3 0 1 0 22.01 4 M19 12L10 18 21 21 15 28H22 M16 14L22 17 28 15 M10 18L6 25H11",
			"rotate"=>"M25 11A11 11 0 1 0 26 21 M26 4V12H18",
			"bin"=>"M5 8H27 M12 8V4H20V8 M8 11L10 28H22L24 11 M14 14V23 M18 14V23",
			"block"=>"M16 3L28 10V22L16 29 4 22V10Z M4 10L16 17 28 10 M16 17V29",
			"exit"=>"M15 4H5V28H15 M13 16H29L22 9 M29 16L22 23",
			"up"=>"M5 17L16 6 27 17 M5 27L16 16 27 27",
			"down"=>"M5 5L16 16 27 5 M5 15L16 26 27 15",
			"left"=>"M22 5L10 16 22 27",
			"right"=>"M10 5L22 16 10 27",
			"hand"=>"M7 16V8Q9 5 11 8V15V5Q13 2 15 5V14V4Q17 1 19 4V15V7Q21 4 23 7V19L26 15Q31 14 28 20L22 28H12L4 19Q3 15 7 16Z",
			"lift"=>"M4 27H28 M6 21H26 M16 21V4 M9 11L16 4 23 11",
			"wire"=>"M5 5H11V11H5Z M21 21H27V27H21Z M8 11V16H24V21",
			"pad"=>"M4 12Q5 8 11 9H21Q27 8 28 12L30 23 27 25 21 20H11L5 25 2 23Z M8 15H14 M11 12V18 M21 16H22 M24 13H25",
			"undo"=>"M12 5L4 13 12 21 M4 13H20Q28 13 27 26",
			_=>"M20 5L28 13 20 21 M28 13H12Q4 13 5 26"
		};
		using var img=new Image();
		var svg=$"<svg xmlns='http://www.w3.org/2000/svg' width='40' height='40' viewBox='0 0 32 32'><path fill='none' stroke='white' stroke-width='2.3' stroke-linecap='round' stroke-linejoin='round' d='{path}'/></svg>";
		if (img.LoadSvgFromString(svg)!=Error.Ok) throw new InvalidOperationException(key);
		return _symbols[key]=ImageTexture.CreateFromImage(img);
	}

	private void Glyph(Button b,string key,float size)
	{
		b.Text="";
		b.SetMeta("glyph",key);
		b.Icon=Symbol(key);
		b.IconAlignment=HorizontalAlignment.Center;
		b.CustomMinimumSize=Vector2.One*size;
		b.Size=Vector2.One*size;
		b.AddThemeStyleboxOverride("normal",MakeStyle(key switch {
			"play" or "check" or "block"=>new Color(.04f,.49f,.41f,.91f),
			"stop" or "bin"=>new Color(.67f,.18f,.15f,.86f),
			_=>new Color(.045f,.09f,.14f,.73f)},80));
		b.AddThemeStyleboxOverride("hover",MakeStyle(new Color(.16f,.33f,.46f,.78f),80));
		b.AddThemeStyleboxOverride("pressed",MakeStyle(ActiveBg,80));
	}
}
