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
		["WORLD"] = "DÜNYA",
		["SYM PLANE"] = "DÜZLEM",
		["CLAIM PLOT"] = "ALAN SEÇ",
		["INV"] = "ENVANTER",
		["INVENTORY"] = "ENVANTER",
		["ROT"] = "DÖNDÜR",
		["DEL"] = "SİL",
		["PLACE"] = "YERLEŞTİR",
		["EXIT SEAT"] = "KALK",
		["JUMP"] = "ZIPLA",
		["CROUCH"] = "EĞİL",
		["STAND"] = "KALK",
		["CAM"] = "KAM",
		["START"] = "BAŞLAT",
		["STOP"] = "DURDUR",
		["TUNE"] = "AYARLA",
		["Undo"] = "Geri",
		["Redo"] = "Yinele",
		["LEFT"] = "SOL",
		["RIGHT"] = "SAĞ",
		["GAS"] = "GAZ",
		["REV"] = "GERİ",
		["Part Inventory"] = "ENVANTER",
		["Search parts..."] = "Parça ara...",
		["Select a part"] = "Bir parça seç",
		["Assign & Equip"] = "Slota Ata ve Seç",
		["Favorite"] = "Favori",
		["Unfavorite"] = "Favoriden Çıkar",
		["Save World"] = "Dünyayı Kaydet",
		["Start Simulation"] = "Simülasyonu Başlat",
		["Stop Simulation"] = "Simülasyonu Durdur",
		["Switch Camera"] = "Kamera Değiştir",
		["Spawn Test Vehicle (Phase 2)"] = "Test Aracı Oluştur (Aşama 2)",
		["Reset Test Vehicle (Phase 2)"] = "Test Aracını Sıfırla (Aşama 2)",
		["Spawn Test Vehicle"] = "Test Aracını Oluştur",
		["Reset Test Vehicle"] = "Test Aracını Sıfırla",
		["Not yet implemented"] = "Henüz eklenmedi (Tur 2)",
		["Save not connected"] = "Kayıt sistemi Tur 2'de bağlanacak",
		["Cam: 1st Person"] = "Kam: 1. Şahıs",
		["Cam: 3rd Person"] = "Kam: 3. Şahıs",
		["Cam: Vehicle"] = "Kam: Araç",
		["Cam: Free Build"] = "Kam: Serbest",
		["Batch: 1x"] = "Toplu: 1x",
		["Batch: Line"] = "Toplu: Çizgi",
		["Batch: Rect"] = "Toplu: Yüzey",
		["Batch: Del"] = "Toplu: Sil",
		["Batch limit reached (64)"] = "Mobil sınır (64 blok)",
		["Symmetry"] = "Simetri",
		["Plane"] = "Düzlem",
		["Pause & Settings"] = "Duraklatma ve ayarlar",
		["Resume"] = "Devam et",
		["3D Render Resolution (UI stays sharp):"] = "3B görüntü çözünürlüğü:",
		["FPS Limit:"] = "FPS sınırı:",
		["Camera Sensitivity:"] = "Kamera hassasiyeti:",
		["Control Size:"] = "Kontrol boyutu:",
		["Joystick Offset X:"] = "Joystick yatay konum:",
		["Joystick Offset Y:"] = "Joystick dikey konum:",
		["Reset Controls"] = "Kontrolleri sıfırla",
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
		// Inventory Categories
		["All"] = "Tümü",
		["Favorites"] = "Favoriler",
		["Recent"] = "Son Kullanılanlar",
		["Blocks"] = "Yapı Blokları",
		["Wheels"] = "Tekerlekler",
		["Motors"] = "Motorlar",
		["Servos"] = "Servolar",
		["Suspensions"] = "Süspansiyonlar",
		["Pistons"] = "Pistonlar",
		["Joints"] = "Mekanik Bağlantılar",
		["Seats"] = "Koltuklar",
		["Decorative"] = "Dekoratif",
		["General"] = "Genel",
		["Shapes"] = "Şekiller",
		["Mechanical"] = "Mekanik",
		["Mechanics"] = "Mekanik",
		["Electronics"] = "Elektronik",
		["Cuboids"] = "Prizmalar",
		["Beams"] = "Kirişler",
		["RoundShapes"] = "Yuvarlaklar",
		["Cylinders"] = "Silindirler",
		["Wedges"] = "Kamalar",
		["Hinges"] = "Menteşeler",
		["PrismaticJoints"] = "Piston ve yaylar",
		["Thrusters"] = "İticiler",
		["Airfoils"] = "Kanatlar",
		// Build parts
		["Cube"] = "Küp",
		["Cube x0.95"] = "Küp x0.95",
		["Half Slab"] = "Yarım Blok",
		["Plate"] = "Plaka",
		["Beam x4"] = "Kiriş x4",
		["Beam x7"] = "Kiriş x7",
		["Post"] = "Direk",
		["Sphere"] = "Küre",
		["Hemisphere"] = "Yarım Küre",
		["Capsule (Pill)"] = "Kapsül",
		["Wedge"] = "Kama",
		["Wedge x2"] = "Kama x2",
		["Prism"] = "Prizma",
		["Cylinder"] = "Silindir",
		["Cylinder 3x3"] = "Silindir 3x3",
		["Cylinder 5x5"] = "Silindir 5x5",
		["Half Cylinder"] = "Yarım Silindir",
		["Half Cylinder 3x3"] = "Yarım Silindir 3x3",
		["Cone"] = "Koni",
		["Wheel"] = "Tekerlek",
		["Gearbox"] = "Şanzıman",
		["Differential"] = "Diferansiyel",
		["Reducer"] = "Redüktör",
		["Driveshaft"] = "Şaft",
		["Angle drive"] = "Açılı aktarma",
		["Clutch"] = "Kavrama",
		["Disc brake"] = "Disk fren",
		["Long shaft"] = "Uzun şaft",
		["Motor"] = "Motor",
		["Servo (Motor2)"] = "Servo Motor",
		["Beam 2"] = "Kiriş 2",
		["Beam 3"] = "Kiriş 3",
		["Beam 4"] = "Kiriş 4",
		["Beam 5"] = "Kiriş 5",
		["Beam 7"] = "Kiriş 7",
		["Beam 9"] = "Kiriş 9",
		["Deck 2x2"] = "Tabla 2x2",
		["Deck 3x2"] = "Tabla 3x2",
		["Deck 3x3"] = "Tabla 3x3",
		["Deck 5x3"] = "Tabla 5x3",
		["Deck 5x5"] = "Tabla 5x5",
		["Ballast"] = "Ağırlık",
		["Heavy Beam"] = "Ağır kiriş",
		["Bumper"] = "Tampon",
		["Glass"] = "Cam",
		["Windshield"] = "Ön cam",
		["Ghost"] = "Hayalet",
		["Ghost Beam"] = "Hayalet kiriş",
		["Ghost Panel"] = "Hayalet panel",
		["Timber"] = "Kalas",
		["Tire 2x1"] = "Standart Lastik 2x1",
		["Tire 3x2"] = "Arazi Lastiği 3x2",
		["Tire 4x1"] = "Traktör Lastiği 4x1",
		["Tire 5x2"] = "Monster Truck 5x2",
		["Tire Sport"] = "Spor Lastik",
		["Tire Dual"] = "Çift Tekerlek",
		["Tire Kart"] = "Karting Lastiği",
		["Free Hinge"] = "Serbest rulman",
		["Vehicle Lift"] = "Sarı Kaldırıcı",
		["Hinge"] = "Menteşe",
		["Seat"] = "Koltuk",
		["Piston"] = "Piston",
		["Suspension"] = "Süspansiyon",
		["Spring"] = "Yay",
		["Anchor"] = "Çapa",
		["Hover Thruster"] = "Hava İticisi",
		["Wing Panel"] = "Kanat Paneli",
		// Materials
		["Aluminum"] = "Alüminyum",
		["Carbon Fiber"] = "Karbon Fiber",
		["Grippy Rubber"] = "Kauçuk",
		["Slick Ice"] = "Buz",
		["Tungsten"] = "Tungsten",
		["Wood"] = "Ahşap",
		["Plastic"] = "Plastik",
		["Debug"] = "Hata Ayıklama",
		// Menus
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


	private static readonly Dictionary<int, string> TurkishDescriptions = new()
	{
		[13] = "Kompakt sürekli dönen motor. Gaz verildikçe veya aç/kapa modunda döner. Boşta frenleme ve elektrikli tork düşüşü destekler.",
		[14] = "Sürücü veya yolcu koltuğu. Ayarlardan aracın ön yönünü seçebilirsin; inşa modunda yeşil ok ile gösterilir.",
		[15] = "Kompakt direksiyon rulmanı (Servo). Bağımsız sol/sağ açı (0-180°), tam dönüş süresi, ters yön, merkeze dönüş ve boşta frenleme destekler.",
		[16] = "Motorsuz serbest rulman. Yalnızca fiziksel kuvvetlerle döner, kendi kendine güç üretmez.",
		[12] = "Ayarlanabilir süspansiyon yayı ve amortisörü. Sertlik, sönüm, en kısa/en uzun ve serbest boy ayarlanabilir.",
		[20] = "Doğrusal piston. İleri/geri uzayarak kapı, rampa ve mekanizmaları hareket ettirir.",
		[120] = "Standart 2x1 lastik. Günlük araçlar için dengeli yol tutuşu.",
		[121] = "Arazi lastiği 3x2. Engebeli ve toprak arazide yüksek çekiş.",
		[122] = "Traktör lastiği 4x1. Dik yokuş ve ağır yükler için.",
		[123] = "Dev arazi lastiği 5x2. Yüksek yerden geçiş ve güçlü görünüm.",
		[124] = "Spor lastik. Hızlı asfalt ve düz zemin sürüşü.",
		[125] = "Çift tekerlek. Ağır araçlar için ekstra denge ve yol tutuşu.",
		[126] = "Karting lastiği. Küçük ve çevik araçlar için."
	};

	public static string DescribePart(int assetId, string fallback) =>
		IsTurkish && TurkishDescriptions.TryGetValue(assetId, out var tr) ? tr : fallback;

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
