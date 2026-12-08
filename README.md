# Uzak İzle

**Chrome Uzaktan Masaüstü'ne bağlı bütün bilgisayarlarını tek pencerede, canlı izle ve kullan.**

> *English:* Uzak İzle shows all your Chrome Remote Desktop machines live in one window (Windows, .NET 8 + Edge WebView2).
> Click a tile to control that PC, click its title to fill the window (resized to fit without reconnecting). On first run it
> finds your online machines from your Remote Desktop list; add more with "+ PC ekle", drag a title onto another tile to
> swap them, right-click a title to rename. Nothing is installed on the remote PCs.

## Özellikler
- **Tek pencere, hepsi canlı.** Bilgisayar sayısına göre ızgara kendiliğinden dizilir (6 → 3x2, 9 → 3x3 …).
- **Hangi kutuya tıklarsan fare ve klavye o bilgisayara gider.** O kutunun başlık şeridi renklenir.
- **Başlığa tıkla → o bilgisayar pencereyi kaplar**, yeniden bağlanmadan pencereye sığdırılır (~1 sn). Tekrar tıkla → ızgaraya dön.
- **İlk açılışta bilgisayarların kendiliğinden bulunur** (Uzak Masaüstü listendeki çevrimiçi bilgisayarlar).
- **Uygulamanın içinden düzenle:** üstteki **+ PC ekle** ile listenden yeni bilgisayar ekle, başlığı sürükleyip başka kutunun üstüne bırakarak yer değiştir, başlığa sağ tıklayıp yeniden adlandır. Hepsi kendiliğinden kaydedilir, bağlantılar kopmaz.
- **Sırayla bağlanma.** Bilgisayarlar 2,5 sn arayla bağlanır. Google kısa sürede çok bağlanma görünce geçici sınır (HTTP 429) koyuyor; uygulama bunu görünce bekler, başlıkta geri sayım gösterir.
- **Başka yerden bağlanılırsa** kutu bunu yazar ve "Yeniden bağlan" düğmesi gösterir; iki yer birbirini düşürüp durmaz.
- Ses kapalı, pano izni kendiliğinden verilir, tek kopya çalışır.
- **Uzak bilgisayarlara hiçbir şey kurulmaz.** Her bağlantı, normal tarayıcıdaki Uzak Masaüstü sayfasının aynısıdır.

## Kurulum
1. [Releases](../../releases/latest) sayfasından `UzakIzle.exe`'yi indir (tek dosya, .NET kurmaya gerek yok). Windows 10/11.
2. Çalıştır, açılan pencerede Google hesabınla giriş yap.
3. Uzak Masaüstü listen açılınca çevrimiçi bilgisayarların kendiliğinden eklenir.
4. Her bilgisayar için PIN'i bir kez gir ve **PIN'i hatırla**'yı işaretle.

Uzak bilgisayarlarda [Chrome Uzaktan Masaüstü](https://remotedesktop.google.com/access) kurulu ve açık olmalı.

## Kullanım
| Ne | Nasıl |
|---|---|
| Bir bilgisayarı kullan | Kutusuna tıkla (fare ve klavye ona gider) |
| Büyüt / geri | Kutunun başlık şeridine tıkla |
| Bilgisayar ekle | Üstteki **+ PC ekle** → listede açık bir bilgisayara tıkla (soluk olanlar zaten ekli) |
| Yer değiştir | Başlığı basılı tut, başka kutunun üstüne sürükleyip bırak |
| Yeniden adlandır | Başlığa sağ tıkla → **Yeniden adlandır** → yaz, Enter (yalnız uygulamadaki ad değişir) |
| Bağlantı koptuysa | Kutudaki "Yeniden bağlan" / "Şimdi dene" |
| Büyütünce çözünürlük değişmesin | `hosts.json`'da o bilgisayara `"sigdir": false` |

Büyütünce uzak bilgisayar pencereye göre yeniden boyutlanır. Kendi çözünürlüğü bu boyutla aynıysa (ör. 1600x900) ekran hiç kararmaz.

## Dosyalar
- `%LOCALAPPDATA%\UzakIzle\hosts.json`: bilgisayar listesi (`ad`, `url`, isteğe bağlı `sigdir`). Ekleme, sıra ve ad değişiklikleri buraya kendiliğinden yazılır. Silersen bir sonraki açılışta yeniden bulunur. Sıra = ızgara sırası.
- `%LOCALAPPDATA%\UzakIzle\wv2`: gömülü tarayıcının profili (Google girişin, PIN kaydı). **Kimseyle paylaşma.**

Komut satırı:
```
UzakIzle.exe --liste <dosya.json>   başka bağlantı listesi (yoksa keşifle oluşturulur)
UzakIzle.exe --veri <klasör>        başka tarayıcı profili
UzakIzle.exe --vitrin               tanıtım görüntüsü: başlıklar "PC 1..n", ekranlar koyu ve bulanık
UzakIzle.exe --port 9334            geliştirme: uzaktan yönetim portu (CDP)
```

## Bilinen sınırlar
- Bir bilgisayara aynı anda tek bağlantı olur (Uzak Masaüstü kuralı). Başka yerden bağlanırsan o kutu düşer.
- Uygulamayı çalıştırdığın bilgisayar da listende çevrimiçiyse kendine bağlanır; `hosts.json`'dan silebilirsin.
- Google Uzak Masaüstü sayfasını değiştirirse `Betik.cs`'deki seçicilerin güncellenmesi gerekebilir.

## Derleme
.NET 8 SDK gerekir.
```
dotnet build -c Release
dotnet publish UzakIzle.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o yayin
```
Yeni sürüm yayınlandığında `UzakIzle.exe` GitHub Actions ile derlenip sürüme eklenir.

## Katkı
Hata bildirimi ve çekme isteği (pull request) açıktır.
- `Program.cs`: pencere, kutular, bağlanma sırası, keşif, ekleme / sürükleme / yeniden adlandırma
- `Betik.cs`: Uzak Masaüstü sayfasına giden küçük betikler (menü gizleme, sığdırma, durum okuma, keşif, ekleme listesi)

## Lisans
MIT. Bu proje Google ile resmî bir bağı olmayan bağımsız bir araçtır; "Chrome Uzaktan Masaüstü" Google'ın ürünüdür.
