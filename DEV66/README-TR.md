# FORMNIX • Alpha 0.6.0 Dev6.6

## Android deneme paketi

ARM64, sürüm kodu 66, Android 10 ve üzeri. ZIP içindeki APK'yı çıkarıp kur. Ayrı paket adı `io.github.biciciarda.ensemblemobile.dev66` sayesinde Dev6.5 telefonda kalabilir. Önceki sürümdeki dünyalar bu kurulumda otomatik görünmez. Test imzası farklıdır. Aynı sürümü yeniden derlerken farklı anahtar kullanılırsa yerinde güncelleme yapılamaz.

APK SHA-256
`3dcb1f1acf1f91a3c0764ef01ebcfe44f58bdb1c74e19bbee867a44bf131be19`

## Yeni sürümde

- Açık dünya 3 × 3 km. Konut dizisi kaldırıldı. Sanayi, merkez, göl, orman, kanyon ve dağ yollarına bağlanan 13 asfalt ve 2 toprak güzergâh var. Su geçişlerindeki köprüler ve kenar korkulukları yol ağıyla birlikte oluşturuluyor.
- Mini haritaya dokunarak genişlet. Bir yere dokunarak hedef koy. Aynı noktanın yakınına yeniden dokunarak kaldır. Gösterilen mesafe kuş uçuşu.
- Ultra ayarında çim çizim sınırı 218 metre. Görünen miktar yüklü arazi parçalarına göre değişir. Daha yoğun orman, su altında derinliğe bağlı sis ve renk, gün ve hava seçimi eklendi.
- Açılış, yükleme, menü ve dokunmatik kontrollerde yeni görseller kullanılıyor. Menü için gerçek oyun arazisinde ayrı bir kamera çalışıyor. Arayüz paketinin tamamı kaynakta, bazı alt ekranlar mevcut düzenlerini koruyor.
- Sürücüde far, fren lambası, korna, zemin efektleri ve karakter hareketleri güncellendi. Görsel sürüş efektleri yerel çalışır.
- Redüktör ve motorun bağlı güç hattındaki tork hesabı, bazı hazır araçların oran ve hız eşleşmesi, servo ve süspansiyon ayarları değişti. Kaldırıcıya seçim toleransı ve boyamaya tek parça seçeneği eklendi. Çok oyunculu modda tüm yapıların eşzamanlı ve bağımsız düzenlenmesi henüz tamamlanmadı.
- Android ekran modu isteği ve sınırlı yeniden denemeler eklendi. Android'in kabul edeceği ekran modu ve sürdürülebilir kare hızı cihaza bağlı. Watchdog ilk gecikmeyi kayda geçiriyor, art arda kaçırılan kontrollerde uyarı gösteriyor.

## Doğrulama

- C# derlemesi 0 hata ve 0 uyarıyla bitti. 358 testten 357 geçti. Godot ortamı gerektiren tek kontrol atlandı. Ayrı Godot mobil arayüz testinde hazır araçların koltuk kontrol grupları ve aktarma tezgâhı kontrol edildi. MOBILE_HUD_SMOKE_OK alındı. Redüktörün ölçülen giriş ve çıkış değerleri 62,85 ve 52,37 oldu.
- Godot 4.8 Mono ile validation/dev64.gd, dev65.gd ve dev66.gd kontrolleri geçti. 797 örnek noktada 15 güzergâhın bağlantısı doğrulandı. 15.767 ağaç konumu tarandı, testte yol yüzeyinde gövde çıkmadı. 600 arazi döşemesi kümesi karşılaştırıldı.
- Android derlemesinde editör kapanırken ADB ayarıyla ilgili kayıt oluştu. Üretilen pakette ARM64 dosyaları, FramePolicy, ZIP bütünlüğü, 16 KiB ZIP hizası ve APK v3 imzası kontrol edildi. Android için HarfBuzzSharp kitaplığı önceki test APK'sından alındı. Yeniden derleme için .github/workflows/android-arm64.yml içindeki Android bağımlılığı adımlarını kullan.
- Fiziksel telefon ve iki cihazlı ağ testi yapılmadı. Önce aynı düz yolda 4×4 ve kamyonu sür. Kaldırıcıyı yan yatmış boş araçta dene. Ardından Ultra ayarında kıyı ve köprü geçişlerini ve 120 FPS isteğini karşılaştır. Ekran görüntüsünde Hz, req, cap ve P95 değerlerini birlikte tut.
- Kaynaklar özel test içindir. Önceki sürümdeki varlık lisansları ve dağıtım notları geçerlidir. Kaynak arşivine derleme önbelleği veya imza anahtarı dahil edilmedi.
