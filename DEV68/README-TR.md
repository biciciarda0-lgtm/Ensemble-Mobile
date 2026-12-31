# FORMNIX • Alpha 0.6.0 Dev6.8 • Part 1 test sürümü

Taban Dev6.7.2 kaynak arşivi. Proje sürümü 0.68.0-alpha.1, Android kodu 680, paket io.github.biciciarda.ensemblemobile.dev68. Dev6.7.2 ile yan yana kurulabilir. Eski uygulama verileri ayrı tutulur. Teste başlamadan önce kayıtları yedekleyin. Tüm oyuncular aynı sürümü kullanmalı. Eski kayıtların araziye göre konumu değişebilir.

## Değişiklikler

- 3 × 3 km haritada su, yol, merkez ve sanayi tesviyesinden önce bölgesel iki ölçekli engebe eklendi. Görsel yüzey ve fizik aynı yükseklik fonksiyonunu kullanır. Örnekleme aralıkları farklıdır.
- Ana asfalt 16 m, tali asfalt 12 m, toprak yollar 8 m ve banketler 1,8 m. Toprak yollar eski 9,5–10 m genişlikten daraltıldı. 15 güzergâhın kavşakları ve şeritleri tekrar üretildi. Köprüler aynı genişlik verisini kullanır. Vinç ve çarpışması taşındı. Ek nesnelerde yol açıklığı kontrolü var.
- Ultra ağaç ayrıntısı 50 m küme merkezine göre yaklaşık 125 m'ye kadar yüksek. Aynı MultiMesh verisinin orta ayrıntılı, gölgesiz gösterimi 250 m'ye kadar sürer. Uzakta tür başına sekiz açılı görüntü atlası ve iki üçgen kullanılır. Gerçek geçiş uzaklığı kameraya ve küme merkezine bağlıdır. Çimler biyom ve yol kenarlarında daha az boşluk bırakır.
- Arazi görsellerinin kare başına yükleme işi sınırlandırıldı. Fizik karoları önceliğini koruyor. Üç ve üzeri uygun rijit blok 12 m hücrelerde gruplanabilir. Kablo çizgileri için liste yeniden kullanılıyor. Motor sesinde uzaktaki kaynaklar daha erken eleniyor ve aynı sesin perdesi yumuşatılıyor.
- Kablolamanın iptal düğmesi solda sabittir. Diğer araçlar yatay kaydırılabilir. Şanzıman envantere ve ilk otomobil şablonuna döndü. T ve G tek basışta tek vites değiştirir. 3,00 / 1,95 / 1,35 / 0,96 örnek oranları ilk oran 3 iken geçerlidir. Geri ve boş vites vardır. ID 200 bulunan eski araçlarda gerçek vites artık hareketi etkiler.
- Sekiz mekanik gövde aynı dış ölçüde tek yüzeyli mesh ile yenilendi. Var olan karaktere yerel jetpack ve inşa pozu ile oturuş geçişi eklendi. Mevcut karakterin atıf ve kullanım notları DEV64/README.txt içinde. Ticari kullanım hakkı ayrıca doğrulanmalı.
- Test şeritlerinde fizik yüzeyi merkez zeminle aynı yüksekliğe getirildi. Referans tekerlek deneyi 60, 90 ve 120 Hz için validation/wheel68.gd içinde.

## Sınırlar ve cihaz kontrolü

Bu sürüm ilk bölümün ara test paketidir. Android gerçek cihaz performansı, görüntü ve termal davranış ölçülmedi. Jolt tek teker testinde 90 ve 120 Hz geçişlerinde hâlâ düşey hareket var. Tam araç ve kullanıcı kaydı ile tekrar gerekir. İki kişilik düzenleme, tüm parça yönleri, yarım grid ve eski kayıt aktarımı uçtan uca doğrulanmadı. Direksiyon ve pedal IK, tüm araç parçalarının yeniden modellenmesi, özel LOD geçiş karışımı, ayrı 600 m katmanı, tam motor ve redüktör dengesi ile yakındaki çok araç için yeni fizik sistemi tamamlanmadı. Yeni occlusion baking, tüm shaderların ön ısıtılması ve genel mesh sıkıştırması yapılmadı. VSync, 60/90/120 Hz ayarları ve sunucu sahiplik kuralları korundu.

Xiaomi 14T Pro üzerinde aynı kamera ve Ultra 900p ile önce tek araç, sonra 5 ve 10 araç denenmeli. 125 ve 250 m eşiklerini, çim boşluklarını, kablo iptalini, şeride yandan girişi ve ilk şablonun viteslerini kontrol edin. Oturumdan çıkıp dönerek FPS sınırını da karşılaştırın.
