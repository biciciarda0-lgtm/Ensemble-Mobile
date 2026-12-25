using EnsembleRoot.Common.Utils;
using Godot;

namespace EnsembleRoot.Ui.Mobile;

/// <summary>Persistent UI language, independent of the culture used to parse game data.</summary>
internal static class MobileLanguage
{
	private static bool? _turkish;

	public static bool IsTurkish
	{
		get
		{
			_turkish ??= UserData.GetValue("mobile", "language_tr",
				MobileHud.IsMobilePlatform && OS.GetLocaleLanguage() == "tr").AsBool();
			return _turkish.Value;
		}
		set
		{
			_turkish = value;
			UserData.SetValue("mobile", "language_tr", value);
		}
	}

	public static string Choice => IsTurkish ? "Türkçe / English" : "English / Türkçe";

	private static readonly Dictionary<string, string> Turkish = new(StringComparer.OrdinalIgnoreCase)
	{
		["MENU"] = "MENÜ",
		["CLAIM PLOT"] = "ALAN SEÇ",
		["INV"] = "PARÇA",
		["ROT"] = "DÖNDÜR",
		["DEL"] = "SİL",
		["PLACE"] = "YERLEŞTİR",
		["EXIT SEAT"] = "KALK",
		["JUMP"] = "ZIPLA",
		["START"] = "BAŞLAT",
		["STOP"] = "DURDUR",
		["Part Inventory"] = "Parça envanteri",
		["Pause & Settings"] = "Duraklatma ve ayarlar",
		["Resume"] = "Devam et",
		["3D Render Resolution (UI stays sharp):"] = "3B görüntü çözünürlüğü",
		["FPS Limit:"] = "FPS sınırı",
		["Native"] = "Doğal",
		["Unlimited"] = "Sınırsız",
		["Shadows: On"] = "Gölgeler: Açık",
		["Shadows: Off"] = "Gölgeler: Kapalı",
		["Glow: On"] = "Parlama: Açık",
		["Glow: Off"] = "Parlama: Kapalı",
		["Touch HUD: On"] = "Dokunmatik: Açık",
		["Touch HUD: Off"] = "Dokunmatik: Kapalı",
		["Editor panels: On"] = "Editör panelleri: Açık",
		["Editor panels: Off"] = "Editör panelleri: Kapalı",
		["Quit to Menu"] = "Ana menüye dön",
		["End Session?"] = "Oturum sonlandırılsın mı?",
		["Quitting the session"] = "Oturumdan çıkılıyor",
		["All"] = "Tümü",
		["General"] = "Genel",
		["Blocks"] = "Bloklar",
		["Shapes"] = "Şekiller",
		["Mechanical"] = "Mekanik",
		["Mechanics"] = "Mekanik",
		["Electronics"] = "Elektronik",
		["Cube"] = "Küp",
		["Sphere"] = "Küre",
		["Wedge"] = "Kama",
		["Prism"] = "Prizma",
		["Cylinder"] = "Silindir",
		["Cone"] = "Koni",
		["Half Cylinder"] = "Yarım silindir",
		["Hemisphere"] = "Yarım küre",
		["Wheel"] = "Tekerlek",
		["Motor"] = "Motor",
		["Seat"] = "Koltuk",
		["Piston"] = "Piston",
		["Hinge"] = "Menteşe",
		["Spring"] = "Yay",
		["Play (Esc)"] = "Oyna (Esc)",
		["Doc-Files"] = "Belgeler",
		["Settings"] = "Ayarlar",
		["Web Browser"] = "Tarayıcı",
		["Quit (2x)"] = "Çıkış (2x)",
		["Session Mode:"] = "Oturum türü",
		["Single-Player (Offline)"] = "Tek oyunculu (çevrimdışı)",
		["Multi-Player (Online)"] = "Çok oyunculu (çevrimiçi)",
		["<- Back"] = "<- Geri",
		["Single-Player Config:"] = "Tek oyunculu ayarları",
		["Display Name (Alphanumeric, ≤24):"] = "Görünen ad (harf/rakam, en fazla 24)",
		["<Short GUID>"] = "<Otomatik ad>",
		["Start!"] = "Başlat!",
		["Multi-Player Role:"] = "Çok oyunculu oturum",
		["Join (Client)"] = "Katıl (istemci)",
		["Host (Server)"] = "Kur (sunucu)",
		["Multi-Player Host Config:"] = "Sunucu kurma ayarları",
		["Port Number (1024–65,535):"] = "Port numarası (1024–65535)",
		["<Default>"] = "<Varsayılan>",
		["Auto Forward Port (UPnP)"] = "Otomatik port yönlendirme (UPnP)",
		["Password (Optional):"] = "Şifre (isteğe bağlı)",
		["<Not Enforced>"] = "<Şifre yok>",
		["Show"] = "Göster",
		["Max Clients (1–4,095):"] = "En fazla oyuncu (1–4095)",
		["<Unlimited>"] = "<Sınırsız>",
		["Profanity Filter"] = "Küfür filtresi",
		["Host!"] = "Sunucu kur!",
		["Multi-Player Join Config:"] = "Oturuma katılma ayarları",
		["Method:"] = "Yöntem",
		["Manual"] = "Manuel",
		["Code"] = "Kod",
		["Address:"] = "Adres",
		["<Address>"] = "<Adres>",
		["<Port>"] = "<Port>",
		["Code:"] = "Kod",
		["<Address>:<Port>"] = "<Adres>:<Port>",
		["Password:"] = "Şifre",
		["Join!"] = "Katıl!",
	};

	public static string T(string key)
	{
		if (!IsTurkish)
			return key;
		if (Turkish.TryGetValue(key, out var translated))
			return translated;
		var sizeIndex = key.IndexOf(" x", StringComparison.OrdinalIgnoreCase);
		if (sizeIndex > 0 && Turkish.TryGetValue(key[..sizeIndex], out translated))
			return translated + key[sizeIndex..];
		return key;
	}
}
