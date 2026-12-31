# StatMonitor

Windows için gerçek zamanlı sistem izleme ve yerel sistem tanılaması paneli. CPU ve mantıksal çekirdekler, RAM, disk, ağ adaptörleri, TCP/UDP bağlantıları, dinleme portları, süreçler ve kullanılabiliyorsa donanım sıcaklıklarını tek bir profesyonel WPF arayüzünde toplar.

> **Phase 1 doğrulaması:** Provider ayrımı, ölçüm güvenilirliği, SQLite telemetri deposu ve kurtarma altyapısı eklendi. GitHub Actions Windows 2022 runner’da Release build, 8 MSTest testi, publish ve WPF startup smoke testi başarıyla tamamlandı. Geliştirici makinesinde etkileşimli kullanım testi henüz yapılmadı.

## Özellikler

- **Yönetici Genel Bakışı:** CPU, RAM, disk ve sıcaklık kartlarına ek olarak sistem sağlık durumu, süreç/ağ/güvenlik özetleri, hızlı gezinme, ilk beş yüksek kaynak tüketen süreç ve öne çıkan uzak hedefler.
- **Provider güvenilirliği:** CPU, RAM, disk, sensör, ağ, süreç, bağlantı ve sistem bilgisi okumaları ayrı provider sözleşmeleriyle yürütülür. Provider timeout, retry, hata izolasyonu ve provider bazlı sağlık geçmişi dashboard’da gösterilir.
- **Eski veri koruması:** Başarısız provider fallback değerlerinden yeni grafik noktası veya eşik uyarısı üretmez; provider hata metni ve son başarılı ölçüm zamanı görünür.
- **Sistem bilgileri:** Bilgisayar adı, işletim sistemi, mimari, OS sürümü/build, cihaz modeli, işlemci adı, fiziksel RAM, mantıksal işlemci sayısı ve çalışma süresi; WMI bilgileri başarılı okunduğunda önbelleğe alınır.
- **Ağ izleme:** Adaptör bazında indirme/yükleme hızı, paket sayacı, bağlantı hızı, kullanım yüzdesi ve otomatik ölçekli trafik grafikleri.
- **Süreç listesi, ağacı ve detayları:** Süreç adı, PID, CPU, bellek, thread ve durum sütunlarına tıklayarak sıralama; ebeveyn/çocuk hiyerarşisini gösteren süreç ağacı sekmesi; seçili süreç için komut satırı, yol, başlangıç zamanı ve öncelik detayları.
- **Süreç özeti ve raporu:** Listelenen süreçlerin arka plan/etkileşimli/bilinmeyen dağılımı; filtreli süreç listesinden komut satırı ve yol bilgileriyle CSV dışa aktarma.
- **Süreç–bağlantı çapraz gezinme:** Seçili sürecin “Bağlantıları görüntüle” düğmesiyle bağlantı sayfasını tam PID filtresiyle açma; süreç sayfasında ayrıca seçili sürecin tüm bağlantılarını gösteren ayrı sekme bulunur.
- **Süreç ilişkileri:** Seçili sürecin ebeveyn adını, çocuk süreç sayısını ve bağlantı kayıt sayısını detay kartında gösterme.
- **Arka plan uygulamaları:** Pencere durumuna göre arka plan/etkileşimli sınıflandırma ve yalnızca arka plan filtresi. Bilinmeyen süreçler ayrıca işaretlenir.
- **Bağlantılar ve portlar:** TCP/UDP yerel ve uzak IP:port uç noktaları, bağlantı durumu, dinleme portları ve bağlantı sahibi süreç/PID eşleştirmesi.
- **Uzak hedef özeti:** Aktif bağlantıları protokole ve sayısal uzak IP:porta göre gruplama; kayıt sayısı, süreç sayısı, süreç adları ve durum özeti. DNS çözümü yapılmaz.
- **Filtreli bağlantı raporu:** IP, port, durum, süreç veya PID araması; protokol, dinleme/aktif bağlantı, socket durumu ve tam PID filtreleri; filtreli CSV dışa aktarma.
- **Geçmiş grafikleri:** CPU, RAM ve ağ için kayan pencereli, harici grafik kütüphanesi gerektirmeyen özel WPF çizgi grafikleri.
- **Disk telemetrisi:** Sürücü adı, dosya sistemi, toplam/boş alan, doluluk oranı ve okuma/yazma hızı.
- **Sıcaklık sensörleri:** `Win32_TemperatureProbe` öncelikli, ACPI thermal zone yedekli okuma. Sensör sağlanamıyorsa `N/A` gösterilir ve diğer metrikler çalışmaya devam eder.
- **Eşik uyarıları:** CPU, RAM, disk ve sıcaklık eşikleri; aynı durum için tekrar eden uyarı gürültüsünü önleyen aktif eşik takibi.
- **Güvenlik olayları:** İlk geçerli ağ örneği baz alınarak yeni dinleme portları ve isteğe bağlı olarak bilinmeyen süreç bağlantıları için tek seferlik uyarılar; sağlayıcı hatasında boş liste uyarıya dönüştürülmez.
- **Kalıcı ve filtrelenebilir uyarı geçmişi:** JSON Lines dosyasında en fazla 500 kayıt; uygulama yeniden açıldığında geçmiş yüklenir. Mesaj/tarih araması ve hata/uyarı/bilgi şiddet filtresi, filtreli CSV dışa aktarma ve ayrı “geçmişi temizle” işlemi desteklenir.
- **Kalıcı telemetri deposu:** SQLite `telemetry.db`; sistem, CPU, RAM, disk, ağ ve süreç örnekleri transaction içinde batch olarak yazılır. Tarihe göre recent-sample sorgusu, saklama süresi, eski kayıt temizliği, `PRAGMA integrity_check` ve bozuk veritabanı için backup’lı recovery desteklenir.
- **CSV dışa aktarma:** Sistem, çekirdek, disk, ağ, süreç ve sensör kayıtlarını kapsayan genişletilmiş rapor; ayrı filtreli bağlantı/port CSV’si, detaylı filtreli süreç CSV’si ve filtreli uyarı geçmişi CSV’si. UTF-8 ve Excel uyumlu noktalı virgül ayracı.
- **Kalıcı ayarlar:** Örnekleme aralığı, grafik geçmişi uzunluğu, süreç liste limiti, uyarı eşikleri, güvenlik olayları anahtarları, SQLite yazma/saklama ayarları, provider timeout/retry ve tema.
- **Koyu/aydınlık tema:** Tüm yüzeyler dinamik kaynaklarla güncellenir.
- **Dayanıklı veri katmanı:** WMI sağlayıcılarından biri hata verirse diğer metrikler çalışmaya devam eder; okumalar UI thread’ini bloke etmez.

## Teknoloji ve mimari

- .NET 8, WPF ve C# 12
- MVVM: `MainViewModel` + `ObservableObject` + `RelayCommand`
- Windows telemetry: `System.Management` üzerinden WMI
- Kalıcı telemetri: `Microsoft.Data.Sqlite`
- Ayarlar: `%APPDATA%\StatMonitor\settings.json`
- Grafik: özel `LineChart` kontrolü
- Test: MSTest; CI: GitHub Actions Windows runner

### Klasör yapısı

```text
StatMonitor.sln
.github/workflows/ci.yml                 # Windows restore/build/test/publish
src/StatMonitor/
├── App.xaml / App.xaml.cs                 # Uygulama kaynakları ve tema başlangıcı
├── MainWindow.xaml(.cs)                   # Ana pencere ve navigasyon kabuğu
├── Controls/LineChart.cs                  # Özel gerçek zamanlı çizgi grafik
├── Converters/                            # Byte ve yüzde biçimlendirme
├── Models/                                # Snapshot, sensör, süreç, ayar ve provider sağlık modelleri
├── Telemetry/                             # Bağımsız WMI provider’lar ve provider seçenekleri
│   ├── CpuTelemetryProvider.cs
│   ├── MemoryTelemetryProvider.cs
│   ├── DiskTelemetryProvider.cs
│   ├── SensorTelemetryProvider.cs
│   ├── NetworkTelemetryProvider.cs
│   ├── ProcessTelemetryProvider.cs
│   ├── ConnectionTelemetryProvider.cs
│   └── SystemInfoTelemetryProvider.cs
├── Services/
│   ├── WmiSystemMonitor.cs                # Provider orchestrator, timeout/retry ve sağlık takibi
│   ├── ProviderHealthTracker.cs           # Provider bazlı sağlık durumu
│   ├── TelemetryProviderExecutor.cs       # Timeout, cancellation, retry ve fallback yürütmesi
│   ├── SqliteTelemetryRepository.cs       # Batch SQLite yazma, retention ve integrity kontrolü
│   ├── SettingsService.cs                 # JSON ayar kalıcılığı
│   ├── AlertHistoryService.cs             # Kalıcı JSONL uyarı geçmişi
│   ├── CsvExporter.cs                     # CSV dışa aktarma
│   └── ThemeManager.cs                    # Dinamik tema kaynakları
├── ViewModels/MainViewModel.cs            # Durum, zamanlayıcı, uyarılar, komutlar ve depolama entegrasyonu
├── Views/                                 # Dashboard, Processes, Network, Connections, Sensors, Alerts, Settings
└── Themes/Styles.xaml                     # Ortak kart, düğme ve DataGrid stilleri
tests/StatMonitor.Tests/                   # Provider, netstat ve SQLite testleri
```

### Veri akışı

```text
DispatcherTimer
    -> MainViewModel.RefreshAsync()
    -> WmiSystemMonitor.ReadAsync()
    -> bağımsız ITelemetryProvider<T> okumaları
    -> timeout / retry / hata izolasyonu
    -> SystemSnapshot + ProviderHealth
    -> ObservableCollection'lara aktarım
    -> WPF binding + özel grafik invalidation
    -> belirli aralıkta SqliteTelemetryRepository.AppendAsync()
```

Zamanlayıcı tetiklendiğinde yeni bir okuma zaten devam ediyorsa ikinci okuma başlatılmaz. Pencere kapandığında zamanlayıcı durdurulur, iptal token’ı yayınlanır ve telemetri deposu kapatılır. SQLite yazımı her iki saniyelik canlı örnekleme yerine ayrı `TelemetryStorageIntervalSeconds` aralığında yapılır.

Klavye kısayolları: **F5** ile anlık yenileme, **Ctrl+1…7** ile Genel Bakış, Süreçler, Ağ, Bağlantılar ve portlar, Sensörler, Uyarılar ve Ayarlar arasında geçiş.

## Derleme, test ve çalıştırma

Bu proje Windows hedeflidir. Windows 10/11 ve .NET 8 Desktop Runtime gerekir; geliştirme için .NET 8 SDK veya Visual Studio 2022 önerilir.

`.github/workflows/ci.yml`, Windows runner üzerinde şu adımları çalıştırır:

```text
restore -> Release build -> MSTest (8 test) -> publish -> artifact -> WPF startup smoke test
```

Visual Studio 2022’de `StatMonitor.sln` dosyasını açabilirsiniz. Komut satırından ise:

```powershell
dotnet restore StatMonitor.sln
dotnet build StatMonitor.sln -c Release
dotnet test tests/StatMonitor.Tests/StatMonitor.Tests.csproj -c Release
dotnet run --project src/StatMonitor/StatMonitor.csproj
```

Yukarıdaki komutlar kullanım talimatıdır; bu çalışma sırasında yerel olarak çalıştırılmamıştır. CI workflow’u Restore, Release build, Tests, Publish, Upload publish artifact ve WPF startup smoke test adımlarını başarıyla tamamlamıştır.

## Ayarlar

Varsayılan değerler:

| Ayar | Varsayılan |
| --- | ---: |
| Örnekleme aralığı | 2 saniye |
| Geçmiş grafik noktası | 60 |
| Süreç liste limiti | 0 (tümü) |
| SQLite yazma aralığı | 30 saniye |
| Telemetri saklama süresi | 7 gün |
| Provider timeout | 10.000 ms |
| Provider retry | 1 |
| CPU uyarı eşiği | %85 |
| RAM uyarı eşiği | %85 |
| Disk uyarı eşiği | %90 |
| Sıcaklık uyarı eşiği | 85 °C |
| Yeni dinleme portu uyarısı | Açık |
| Bilinmeyen süreç bağlantısı uyarısı | Kapalı |
| Tema | Koyu |

Ayarlar `%APPDATA%\StatMonitor\settings.json` dosyasında saklanır. Uyarı geçmişi `%APPDATA%\StatMonitor\alert-history.jsonl`, kalıcı telemetri `%APPDATA%\StatMonitor\telemetry.db` dosyasında tutulur. Bozuk veya okunamayan ayarlar dosyası varsa uygulama varsayılanlarla açılır. SQLite hatası canlı izlemeyi durdurmaz; dashboard’da depolama durumu gösterilir.

## Sıcaklık ve izin notları

Windows bazı donanımlarda sıcaklık sensörlerini WMI üzerinden açmaz. Bu bir uygulama hatası değildir; sürücü veya firmware sınırı olabilir. Böyle bir durumda sıcaklık kartı `N/A`, diğer kartlar normal çalışmaya devam eder. Bazı WMI performans sayaçları veya donanım sorguları yönetici izni isteyebilir; uygulama varsayılan olarak yönetici istemez.

Proses CPU değeri, çok çekirdekli sistemlerde toplam işlemci kapasitesine göre normalize edilir. Ağ değerleri TCP/IP performans sayaçlarından alınır; loopback, ISATAP ve Teredo sanal arayüzleri liste dışında tutulur. Disk, ağ ve süreç verileri anlık örneklerdir; kalıcı telemetri SQLite deposunda saklanır ve CSV dışa aktarma bağımsız olarak kullanılabilir.

Bağlantı ve dinleme portları Windows `netstat -a -n -o` çıktısından sayısal adreslerle okunur ve PID’ler `Win32_Process` kaydıyla eşleştirilir. UDP `*:*` kayıtları dinleme/uç nokta olarak, belirli uzak uç noktaya sahip UDP kayıtları ise aktif bağlantı olarak ayrıştırılır. Uzak hedef özeti yalnızca aktif kayıtları gruplar; dinleme kayıtlarını ve DNS çözümünü kapsamaz. Güvenlik olaylarında ilk geçerli bağlantı örneği baz alınır; bağlantı sağlayıcısı hatalıysa önceki baz korunur. Yönetici izni olmadan bazı bağlantıların sahibi görünmeyebilir. Arka plan sınıflandırması pencere durumuna dayanır ve kesin bir uygulama kimliği garantisi vermez. Bu sürüm paket yakalama, trafik değiştirme veya yıkıcı sistem işlemi gerçekleştirmez.
