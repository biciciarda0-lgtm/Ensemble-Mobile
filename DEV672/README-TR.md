# FORMNIX Dev6.7.2 — Dev6.6 tabanlı kurtarma

## Başlangıç çökmesi incelemesi
Cihazın exit-info raporunda dört çıkış SIGNALED, status=6 (SIGABRT). Native backtrace yok; kesin tetikleyici kanıtlanamadı. Dev6.6 ve Dev6.7.1 APK karşılaştırmasında tüm yerel kütüphaneler, DEX dosyaları ve 285 .NET yayın girdisi CRC düzeyinde aynı bulundu. Farklar ağırlıklı olarak oyun kaynakları, shader, önceden hazırlanmış mesh ve uygulama paket kimliği/manifest ile ilgiliydi. Bu tek başına GPU sürücüsü, shader veya managed FailFast olasılıklarını ayıramaz.

Temiz Dev6.6 kaynakları üzerine Dev6.7'nin çim, yol, su, arazi ve görünürlük optimizasyonları aktarıldı. Android başlangıcında canlı menü SubViewport'u devre dışı: dünya açılışı ve masaüstü menüsü korunuyor. Çim görünürlük ayarı yeni oluşturulan gruplara da uygulanıyor. GDScript, C# ve Android Activity başlangıç aşamaları ayrı ayrı kaydediliyor; önceki açılış kaydı korunuyor. Menüde Açılış kaydını kopyala düğmesi bulunuyor. Native hata daha erken oluşursa Android Activity kaydı/logcat yardımcı olur.

Temiz .NET ARM64 yayınının bağımlılık seçimi ayrıca incelendi: varsayılan transitive HarfBuzz varlığı glibc gerektirebiliyordu. Android Bionic varlığı derleme seviyesinde seçiliyor; Android'de kullanılmayan masaüstü PTY kütüphanesi ve terminal açma yolu kaldırıldı/engellendi. Eski iki APK'da HarfBuzz zaten Android sürümüydü; bu değişiklik önceki SIGABRT'nin nedeni olarak gösterilemez.

## Uyumluluk
Kayıt şeması, mekanik blok ID'leri ve multiplayer wire protokolü değiştirilmedi. Oyun sürümü eşleşme kontrolü korunuyor: iki eş de Dev6.7.2 kullanmalı. Ayrı uygulama kimliği (io.github.biciciarda.ensemblemobile.dev672) sayesinde Dev6.6 silmeden test edilebilir. Android uygulama verileri ayrı olduğundan kayıtlar otomatik taşınmaz; oyunun mevcut aktarım yöntemini kullanın ve eski kurulumu silmeyin. Main dalına veya uzak repoya yazılmadı.

## Yerel regresyon sonuçları
- C# testleri: 358 toplam, 357 başarılı, 1 atlanan native Variant testi, 0 hata.
- Godot Dev64 / Dev65 / Dev66 / Dev67: başarılı.
- Terrain regresyonu: 600 kesin karo seti, 0 eksik/fazla.
- Baked yol mesh: 25.038 üçgen; bağlı yollar ve çakışmasız ağaç testleri geçti.
- ENet host/client aynı sürüm oturumu; oturum ve snapshot akışı başarılı.
- Dev672 açılış autoload ve kalıcı günlük testi: başarılı.
- Java BootTrace yardımcı sınıfı Android SDK 36 ile derlendi.

Testler Linux/headless ortamında gerçekleşti. Gerçek Xiaomi cihazında açılış ve grafik doğrulaması henüz yapılmadı. Dosya içindeki loglar testlerin çıktılarıdır; Android export durumuna ayrıca teslim raporunda bakın.

## Temiz Android derleme
Godot 4.8 Mono, .NET SDK 11.0.100, Android SDK ve JDK 21 kullanın. Resmi Godot Android Gradle şablonuyla .github/scripts/install-android-boot-trace.py çalıştırın. .github/workflows/android-arm64.yml temiz export ve APK kontrollerini tanımlar. Android ARM64 presetini kullanın. Yerel NuGet/Gradle önbellekleri ve imza anahtarları kaynak paketine dahil edilmez.
