// UZAK İZLE: Chrome Uzaktan Masaüstü bağlantılarının hepsi TEK pencerede, canlı.
// Tarayıcı açmaya gerek yok: her bağlantı bu pencerenin içinde gömülü bir Edge WebView2 (Windows'ta hazır).
// Uzak PC'lere bir şey kurulmaz. Kutuya tıkla = fare/klavye o bilgisayara; başlığa tıkla = tüm pencere / geri;
// başlığı sürükle = iki kutu yer değiştirir; başlığa sağ tık = yeniden adlandır; üstteki "+ PC ekle" = listeden ekle.
// Sıra, adlar ve eklenenler bağlantı listesine (hosts.json) kendiliğinden kaydedilir.
//   UzakIzle.exe                  normal (ilk açılışta bilgisayarlar Uzak Masaüstü listesinden bulunur)
//   UzakIzle.exe --liste x.json   başka bağlantı listesi (yoksa keşifle oluşturulur)
//   UzakIzle.exe --veri <klasör>  gömülü tarayıcının profili (varsayılan %LOCALAPPDATA%\UzakIzle\wv2)
//   UzakIzle.exe --vitrin         tanıtım görüntüsü: başlıklar "PC 1..n", ekranlar koyu ve bulanık
//   UzakIzle.exe --port 9334      geliştirme: uzaktan yönetim portu (CDP)
using System.Text.Encodings.Web;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UzakIzle;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int komut);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

    [STAThread]
    static void Main(string[] args)
    {
        // Tek kopya: ikinci kopya aynı PC'lere bağlanıp ilkini düşürürdü → açık olanı öne getir, çık.
        using var kilit = new Mutex(true, "UzakIzle-tek-kopya", out bool ilk);
        if (!ilk)
        {
            foreach (var p in Process.GetProcessesByName("UzakIzle"))
            {
                if (p.Id == Environment.ProcessId || p.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);
                SetForegroundWindow(p.MainWindowHandle);
            }
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new Izgara(args));
    }
}

sealed class Baglanti
{
    public string ad { get; set; } = "";
    public string url { get; set; } = "";
    /// <summary>false: büyütünce de "Sığacak şekilde yeniden boyutlandır" açılmaz, bilgisayar kendi çözünürlüğünde
    /// kalır (çözünürlük değişiminin kısa siyah ekranı olmaz). hosts.json'da yazılmazsa açık.</summary>
    public bool? sigdir { get; set; }
    /// <summary>Uzak Masaüstü'ndeki asıl adı: uygulamada yeniden adlandırılınca saklanır (--vitrin bu adı gizler).</summary>
    public string crdAd { get; set; }
    [JsonIgnore] public bool Sigdir => sigdir != false;
    [JsonIgnore] public string HostId => url.TrimEnd('/').Split('/').Last().ToLowerInvariant();
}

static class Renk
{
    public static readonly Color Zemin = Color.FromArgb(15, 17, 21);
    public static readonly Color Kart = Color.FromArgb(26, 30, 38);
    public static readonly Color Yazi = Color.FromArgb(230, 233, 239);
    public static readonly Color Soluk = Color.FromArgb(139, 147, 167);
    public static readonly Color Yesil = Color.FromArgb(74, 222, 128);
    public static readonly Color Sari = Color.FromArgb(250, 204, 21);
    public static readonly Color Odak = Color.FromArgb(49, 46, 129);
    public static readonly Color OdakYazi = Color.FromArgb(165, 243, 252);
    public static readonly Color Hedef = Color.FromArgb(92, 64, 14);      // sürüklerken bırakılacak kutu
}

/// <summary>Google'ın bağlantı sınırına (HTTP 429) karşı TÜM kutular için ortak bağlanma sırası.
/// 2026-12-09: art arda onlarca bağlanma + 6 kutunun aynı anda yeniden denemesi, CRD'nin giriş isteğini
/// (instantmessaging-pa .../Registration/SignInGaia) 429'a soktu. Sayfa 1 sn'de cihaz listesine dönüyor,
/// tarayıcıdaki Uzak Masaüstü'nde de "Sunucu hatasından dolayı kimlik doğrulanamıyor" çıkıyor (hesap geneli).
/// Kural: iki bağlanma arası en az 2,5 sn; 429 görülünce herkes bekler (1-2-5-10-15 dk), sonra tek deneme.</summary>
static class Kota
{
    static readonly int[] BEKLE = { 60, 120, 300, 600, 900 };
    const double ARALIK = 2.5;
    public static DateTime Serbest = DateTime.MinValue;      // bu ana kadar yeni bağlanma yok
    static DateTime sonBaslangic = DateTime.MinValue;
    static int seviye;

    public static bool Sinirli => DateTime.Now < Serbest;
    public static bool IzinVar => !Sinirli && (DateTime.Now - sonBaslangic).TotalSeconds >= ARALIK;
    public static void Basladi() => sonBaslangic = DateTime.Now;
    public static DateTime SonCanli = DateTime.MinValue;    // herhangi bir kutu en son ne zaman canlıydı
    public static void Basarili() { seviye = 0; SonCanli = DateTime.Now; }

    public static void SinirGoruldu()
    {
        if (Sinirli) return;                                 // aynı dalga için bir kez say
        Serbest = DateTime.Now.AddSeconds(BEKLE[Math.Min(seviye, BEKLE.Length - 1)]);
        seviye++;
    }
}

/// <summary>Bir uzak bilgisayar: başlık şeridi + gömülü tarayıcı.</summary>
sealed class Kutu : Panel
{
    const int YENIDEN_SN = 60;                       // oturum sayfasında bu kadar süre görüntü yoksa baştan bağlanır
    static readonly int[] TEKRAR = { 10, 30, 60, 120, 300 };   // sınır dışı bağlanamama: kutunun kendi beklemesi

    public readonly Baglanti B;
    public readonly WebView2 Web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Renk.Zemin };
    public event Action<Kutu> BaslikTiklandi;
    public event Action<Kutu, Point> Suruklendi, Birakildi;      // başlık sürükleniyor / bırakıldı (ekran noktası)
    public event Action<Kutu> Degisti;                           // ad değişti: listeye kaydedilsin
    public bool Canli { get; private set; }
    readonly Label durumEt, baslik;
    readonly Panel ust;
    Point basNokta;
    bool basili, surukleniyor, odak, hedef;
    TextBox adKutusu;
    DateTime sonCanli = DateTime.Now, sonraki = DateTime.MinValue, son429 = DateTime.MinValue, girisAni = DateTime.MaxValue;
    bool denetleniyor, buBaglantidaCanli, tek, bekliyor;
    int basarisiz;
    string boyutId;

    /// <summary>Tanıtım görüntüsü için (--vitrin): başlıklar "PC 1..n", uzak ekranlar bulanık + koyu
    /// (karakter adları, sohbet, pazar okunmasın).</summary>
    public static bool Vitrin;

    readonly string sembol;

    public Kutu(Baglanti b, int sira)
    {
        B = b;
        sembol = $"PC {sira}";
        BackColor = Renk.Kart;
        ust = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = Renk.Kart, Cursor = Cursors.Hand };
        baslik = new Label
        {
            Dock = DockStyle.Fill, Text = Vitrin ? sembol : b.ad, ForeColor = Renk.Yazi, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 10f), Padding = new Padding(6, 0, 0, 0), Cursor = Cursors.Hand,
        };
        durumEt = new Label
        {
            Dock = DockStyle.Right, Width = 280, Text = "sırada…", ForeColor = Renk.Soluk,
            TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f),
            Padding = new Padding(0, 0, 8, 0), Cursor = Cursors.Hand,
        };
        ust.Controls.Add(baslik);
        ust.Controls.Add(durumEt);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Yeniden adlandır", null, (_, _) => BeginInvoke(AdDuzenle));   // menü kapandıktan sonra
        foreach (var c in new Control[] { ust, baslik, durumEt })
        {
            c.MouseDown += FareBas;
            c.MouseMove += FareKaydir;
            c.MouseUp += FareBirak;
            c.ContextMenuStrip = menu;
        }
        Controls.Add(Web);
        Controls.Add(ust);
    }

    /// <summary>Başlıkta sol tuş: fare kımıldamadan bırakılırsa tık (büyüt / geri), birkaç pikselden fazla
    /// kayarsa sürükleme (bırakılan yerdeki kutuyla yer değiştirir).</summary>
    void FareBas(object s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || adKutusu != null) return;
        var c = (Control)s;
        c.Capture = true;                                   // kutudan çıkınca da fare olayları buraya gelsin
        basili = true;
        surukleniyor = false;
        basNokta = c.PointToScreen(e.Location);
    }

    void FareKaydir(object s, MouseEventArgs e)
    {
        if (!basili) return;
        var p = ((Control)s).PointToScreen(e.Location);
        if (!surukleniyor)
        {
            var esik = SystemInformation.DragSize;
            if (Math.Abs(p.X - basNokta.X) <= esik.Width * 2 && Math.Abs(p.Y - basNokta.Y) <= esik.Height * 2) return;
            surukleniyor = true;
        }
        Cursor.Current = Cursors.SizeAll;
        Suruklendi?.Invoke(this, p);
    }

    void FareBirak(object s, MouseEventArgs e)
    {
        if (!basili || e.Button != MouseButtons.Left) return;
        var c = (Control)s;
        basili = false;
        c.Capture = false;
        if (!surukleniyor) { BaslikTiklandi?.Invoke(this); return; }
        surukleniyor = false;
        Cursor.Current = Cursors.Default;
        Birakildi?.Invoke(this, c.PointToScreen(e.Location));
    }

    /// <summary>Başlıkta ad kutusu: Enter / başka yere tıklamak = kaydet, Esc = vazgeç.
    /// Yalnız bu uygulamadaki ad değişir; Uzak Masaüstü'ndeki ad aynı kalır.</summary>
    void AdDuzenle()
    {
        if (adKutusu != null) return;
        adKutusu = new TextBox
        {
            Dock = DockStyle.Fill, Text = B.ad, BorderStyle = BorderStyle.None, BackColor = Renk.Zemin,
            ForeColor = Renk.Yazi, Font = baslik.Font,
        };
        adKutusu.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
            e.SuppressKeyPress = true;
            AdBitir(e.KeyCode == Keys.Enter);
        };
        adKutusu.LostFocus += (_, _) => AdBitir(true);
        baslik.Visible = false;
        ust.Controls.Add(adKutusu);
        adKutusu.BringToFront();
        adKutusu.Focus();
        adKutusu.SelectAll();
    }

    void AdBitir(bool kaydet)
    {
        var t = adKutusu;
        if (t == null) return;
        adKutusu = null;
        var yeni = t.Text.Trim();
        baslik.Visible = true;
        BeginInvoke(() => { ust.Controls.Remove(t); t.Dispose(); });
        if (!kaydet || yeni.Length == 0 || yeni == B.ad) return;
        B.crdAd ??= B.ad;
        B.ad = yeni;
        if (!Vitrin) baslik.Text = yeni;
        Degisti?.Invoke(this);
    }

    /// <summary>Tarayıcıyı hazırlar; bağlanma Kota sırasıyla Denetle()'den başlar.</summary>
    public async Task Basla(CoreWebView2Environment env)
    {
        await Web.EnsureCoreWebView2Async(env);
        var c = Web.CoreWebView2;
        c.IsMuted = true;                                   // 6 bilgisayarın sesi üst üste binmesin
        c.Settings.IsStatusBarEnabled = false;
        c.Settings.IsZoomControlEnabled = false;
        c.Settings.AreBrowserAcceleratorKeysEnabled = false; // tuşlar uzak bilgisayara gitsin
        await c.AddScriptToExecuteOnDocumentCreatedAsync(Betik.Gizle);
        if (Vitrin) await c.AddScriptToExecuteOnDocumentCreatedAsync(Betik.Vitrin(B.crdAd ?? B.ad, sembol));
        await BoyutBetigi();
        c.PermissionRequested += (_, e) =>                  // pano eşitleme izni sorulmasın
        {
            if (e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead)
                e.State = CoreWebView2PermissionState.Allow;
        };
        c.NewWindowRequested += (_, e) =>                   // açılır pencere yok: varsayılan tarayıcıda
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { }
        };
        c.NavigationCompleted += async (_, _) =>            // yeni sayfa: ızgara/tek modu yeniden
        {
            try { await c.ExecuteScriptAsync(Betik.Mod(tek)); } catch { }
        };
        c.WebResourceResponseReceived += (_, e) =>          // Google bağlantı sınırı
        {
            if (e.Response?.StatusCode == 429 && e.Request.Uri.Contains("instantmessaging"))
            {
                son429 = DateTime.Now;
                Kota.SinirGoruldu();
            }
        };
        c.WebMessageReceived += (_, e) =>
        {
            var m = e.TryGetWebMessageAsString();
            if (m == "baglan") Baglan();                              // "Yeniden bağlan" / "Şimdi dene"
            else if (m == "odak" || m == "odaksiz") Odak(m == "odak");  // fare/klavye bu kutuda mı
            else if (m == "tek") BaslikTiklandi?.Invoke(this);        // deneme: başlığa tıklamakla aynı
        };
        bekliyor = true;                                    // ilk bağlanma sırayla
    }

    /// <summary>Bu kutunun bilgisayarı için resizeToClient: yalnız tek (büyük) modda açık.</summary>
    async Task BoyutBetigi()
    {
        var c = Web.CoreWebView2;
        if (boyutId != null) c.RemoveScriptToExecuteOnDocumentCreated(boyutId);
        var hostId = B.url.TrimEnd('/').Split('/').Last();
        boyutId = await c.AddScriptToExecuteOnDocumentCreatedAsync(Betik.Boyut(hostId, tek && B.Sigdir));
    }

    /// <summary>Izgara (menü gizli, kendi çözünürlüğü) / tek (büyük, menü görünür, pencereye sığacak şekilde
    /// yeniden boyutlandırılır). YENİDEN BAĞLANMADAN: CRD'nin onay kutusu bağlıyken tıklanır (Betik.Sigdir);
    /// bağlı değilse ilk canlı anda uygulanır. Bağlanırken okunan ayar da (BoyutBetigi) moda göre güncellenir.</summary>
    public async void TekMod(bool deger)
    {
        if (tek == deger) return;
        tek = deger;
        sigdirBekliyor = true;
        if (Web.CoreWebView2 == null) return;
        try
        {
            await Web.CoreWebView2.ExecuteScriptAsync(Betik.Mod(tek));
            await BoyutBetigi();
            await SigdirUygula();
        }
        catch { }
    }

    bool sigdirBekliyor = true;

    async Task SigdirUygula()
    {
        if (!sigdirBekliyor || Web.CoreWebView2 == null) return;
        try
        {
            var r = JsonSerializer.Deserialize<string>(await Web.CoreWebView2.ExecuteScriptAsync(Betik.Sigdir(tek && B.Sigdir)));
            if (r == "tamam") sigdirBekliyor = false;
        }
        catch { }
    }

    /// <summary>Oturumu baştan açar (kullanıcı isteği ya da sıra geldi). Açık oturum önce about:blank ile
    /// kapatılır (bilgisayar eski bağlantının gittiğini hemen anlasın).</summary>
    async void Baglan()
    {
        var c = Web.CoreWebView2;
        if (c == null) return;
        Kota.Basladi();
        bekliyor = false;
        girisAni = DateTime.MaxValue;
        sigdirBekliyor = true;
        sonCanli = DateTime.Now;
        buBaglantidaCanli = false;
        Canli = false;
        Durum("bağlanıyor…", Renk.Soluk);
        if (c.Source.Contains("/session/"))
        {
            c.Navigate("about:blank");
            await Task.Delay(1000);
        }
        c.Navigate(B.url);
    }

    /// <summary>Kendiliğinden yeniden bağlanma: kutunun beklemesi + ortak Kota sırası dolunca.</summary>
    void Sirala(int saniye)
    {
        bekliyor = true;
        sonraki = DateTime.Now.AddSeconds(saniye);
    }

    /// <summary>Kapanışta: oturumu düzgün kapat (bir sonraki açılış hızlı bağlansın).</summary>
    public void Kapat()
    {
        try { Web.CoreWebView2?.Navigate("about:blank"); } catch { }
    }

    public void Hata(string yazi) => Durum("hata: " + yazi, Renk.Sari);

    /// <summary>Fare ve klavye bu kutudaki bilgisayara gidiyorsa başlık şeridi renklenir.</summary>
    void Odak(bool var) { odak = var; Boya(); }

    /// <summary>Sürüklenen kutu bunun üstüne bırakılırsa yer değiştirecek: başlık sarı.</summary>
    public void Hedef(bool var)
    {
        if (hedef == var) return;
        hedef = var;
        Boya();
    }

    void Boya()
    {
        ust.BackColor = baslik.BackColor = durumEt.BackColor = hedef ? Renk.Hedef : odak ? Renk.Odak : Renk.Kart;
        baslik.ForeColor = hedef ? Renk.Sari : odak ? Renk.OdakYazi : Renk.Yazi;
    }

    void Durum(string yazi, Color renk)
    {
        durumEt.Text = yazi;
        durumEt.ForeColor = renk;
    }

    /// <summary>2 sn'de bir:
    /// - Sırası gelen (bekliyor) kutu Kota izin verince bağlanır; Google sınırındaysa geri sayım gösterir.
    /// - Canlıyken sayfa cihaz listesine düştüyse = başka yerden (başka tarayıcı vb.) bağlanıldı → kendiliğinden bağlanmaz
    ///   (birbirini düşürmesinler), "Yeniden bağlan" düğmesi.
    /// - Hiç bağlanamadan listeye düştüyse → Google sınırı (429) ise ortak bekleme, değilse 10-30-60-120-300 sn
    ///   sonra kendisi dener.
    /// - Oturum sayfasında 60 sn görüntü yoksa baştan bağlanır.</summary>
    public async Task Denetle()
    {
        var c = Web.CoreWebView2;
        if (c == null || denetleniyor) return;
        denetleniyor = true;
        try
        {
            if (bekliyor)
            {
                var kalan = (Kota.Sinirli ? Kota.Serbest : sonraki) - DateTime.Now;
                if (DateTime.Now >= sonraki && Kota.IzinVar) Baglan();
                else if (Kota.Sinirli) Durum($"Google geçici sınır · {Math.Ceiling(kalan.TotalSeconds)} sn", Renk.Sari);
                else if (kalan.TotalSeconds > 0) Durum($"bağlanamadı · {Math.Ceiling(kalan.TotalSeconds)} sn sonra", Renk.Sari);
                else Durum("sırada…", Renk.Soluk);
                return;
            }
            string d;
            try { d = JsonSerializer.Deserialize<string>(await c.ExecuteScriptAsync(Betik.Durum)) ?? "yok"; }
            catch { return; }
            Canli = d == "canli";
            switch (d)
            {
                case "canli":
                    sonCanli = DateTime.Now; buBaglantidaCanli = true; basarisiz = 0;
                    Kota.Basarili();
                    await SigdirUygula();
                    Durum(tek && B.Sigdir ? "canlı · pencereye sığdırıldı" : "canlı", Renk.Yesil);
                    break;
                case "pin": sonCanli = DateTime.Now; Durum("PIN bekliyor", Renk.Sari); break;
                case "giris":                               // bir kutuda girilince ötekiler sırayla bağlanır
                    sonCanli = DateTime.Now;
                    if (girisAni == DateTime.MaxValue) girisAni = DateTime.Now;
                    if (Kota.SonCanli > girisAni) Sirala(0);
                    else Durum("Google girişi gerekli · bir kutuda gir", Renk.Sari);
                    break;
                case "kopuk": break;                        // "Yeniden bağlan" düğmesi bekliyor
                case "liste":
                    if (buBaglantidaCanli)
                    {
                        Durum("başka yerden bağlanıldı", Renk.Sari);
                        c.NavigateToString(Betik.Kopuk("Bu bilgisayara başka yerden bağlanıldı.", "Yeniden bağlan"));
                    }
                    else if ((DateTime.Now - son429).TotalSeconds < 60)
                    {
                        Kota.SinirGoruldu();
                        Sirala(0);
                        c.NavigateToString(Betik.Kopuk("Google bu hesabın bağlantı isteklerini geçici olarak sınırladı "
                            + "(çok fazla deneme). Sınır kalkınca kendiliğinden yeniden denenecek.", "Şimdi dene"));
                    }
                    else
                    {
                        Sirala(TEKRAR[Math.Min(basarisiz, TEKRAR.Length - 1)]);
                        basarisiz++;
                        c.NavigateToString(Betik.Kopuk("Bu bilgisayara bağlanılamadı. Kendiliğinden yeniden denenecek.", "Şimdi dene"));
                    }
                    break;
                default:                                    // oturum sayfası ama görüntü yok
                    if ((DateTime.Now - sonCanli).TotalSeconds > YENIDEN_SN)
                    {
                        Durum("görüntü gelmedi, sırada…", Renk.Sari);
                        Sirala(0);
                    }
                    break;
            }
        }
        finally { denetleniyor = false; }
    }
}

sealed class Izgara : Form
{
    const string BASLIK = "Uzak bilgisayarlar";
    const string LISTE = "https://remotedesktop.google.com/access";
    const string IPUCU = "Başlık:  tıkla = büyüt / geri   ·   sürükle = yer değiştir   ·   sağ tık = yeniden adlandır";
    static readonly string KOK = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UzakIzle");
    const string BAYRAK = "--disable-backgrounding-occluded-windows --disable-renderer-backgrounding "
                        + "--disable-background-timer-throttling --disable-features=CalculateNativeWinOcclusion";
    static readonly JsonSerializerOptions JSON = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    readonly List<Kutu> kutular = new();
    readonly string[] args;
    readonly string listeYolu, veri;     // bağlantı listesi; gömülü tarayıcının profili (Google girişi, PIN kaydı)
    readonly bool kesif;                 // liste yok: ilk açılışta Uzak Masaüstü listesinden bulunacak
    readonly System.Windows.Forms.Timer zaman = new() { Interval = 2000 };
    readonly Panel cubuk = new() { Dock = DockStyle.Top, Height = 28, BackColor = Renk.Zemin };
    readonly Label ipucu, ekle;
    CoreWebView2Environment env;
    WebView2 secici;                     // Uzak Masaüstü cihaz listesi: ilk açılış keşfi ya da "+ PC ekle"
    Kutu solo;
    bool kapaniyor;

    public Izgara(string[] args)
    {
        this.args = args;
        Text = BASLIK;
        BackColor = Renk.Zemin;
        WindowState = FormWindowState.Maximized;
        Kutu.Vitrin = args.Contains("--vitrin");
        veri = Arguman("--veri") ?? Path.Combine(KOK, "wv2");
        var l = Arguman("--liste");
        listeYolu = l != null ? Path.GetFullPath(l) : Bul("hosts.json") ?? Path.Combine(KOK, "hosts.json");
        kesif = !File.Exists(listeYolu);

        ipucu = new Label
        {
            Dock = DockStyle.Fill, Text = IPUCU, ForeColor = Renk.Soluk, Font = new Font("Segoe UI", 9f),
            TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0),
        };
        ekle = new Label
        {
            Dock = DockStyle.Right, Width = 130, Text = "+ PC ekle", ForeColor = Renk.OdakYazi,
            Font = new Font("Segoe UI Semibold", 9.5f), TextAlign = ContentAlignment.MiddleCenter,
            Cursor = Cursors.Hand, Visible = false,
        };
        ekle.MouseEnter += (_, _) => ekle.BackColor = Renk.Kart;
        ekle.MouseLeave += (_, _) => ekle.BackColor = Renk.Zemin;
        ekle.Click += (_, _) => EkleTiklandi();
        cubuk.Controls.Add(ipucu);
        cubuk.Controls.Add(ekle);
        Controls.Add(cubuk);

        if (!kesif)
            foreach (var b in JsonSerializer.Deserialize<List<Baglanti>>(File.ReadAllText(listeYolu))) YeniKutu(b);
        Resize += (_, _) => Yerlestir();
        zaman.Tick += async (_, _) =>
        {
            foreach (var k in kutular.ToList()) await k.Denetle();     // kopya: bu arada eklenen / taşınan olabilir
            Text = $"{BASLIK} · {kutular.Count(k => k.Canli)}/{kutular.Count} canlı";
        };
    }

    string Arguman(string ad)
    {
        var i = Array.IndexOf(args, ad);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>Uygulamanın yanında ya da üst klasörlerinde (geliştirme düzeni) bağlantı listesi.</summary>
    static string Bul(string ad)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, ad);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    Kutu YeniKutu(Baglanti b)
    {
        var k = new Kutu(b, kutular.Count + 1);
        k.BaslikTiklandi += Sec;
        k.Suruklendi += Suruklendi;
        k.Birakildi += Birakildi;
        k.Degisti += _ => Kaydet();
        kutular.Add(k);
        Controls.Add(k);
        return k;
    }

    /// <summary>Bağlantı listesi (sıra = ızgara sırası) diske: ekleme, yer değiştirme, yeniden adlandırma sonrası.</summary>
    void Kaydet()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(listeYolu));
            File.WriteAllText(listeYolu, JsonSerializer.Serialize(kutular.Select(k => k.B).ToList(), JSON));
        }
        catch (Exception ex) { Ipucu("Liste kaydedilemedi: " + ex.Message, Renk.Sari); }
    }

    void Ipucu(string yazi, Color renk)
    {
        ipucu.Text = yazi;
        ipucu.ForeColor = renk;
    }

    /// <summary>Kutuların alanı: üst şeridin altı.</summary>
    Rectangle Alan => new(0, cubuk.Height, ClientSize.Width, Math.Max(0, ClientSize.Height - cubuk.Height));

    /// <summary>Uzak Masaüstü cihaz listesi, kutuların üstünde (aynı profil: Google girişi hazır).
    /// Listede bir bilgisayara tıklanınca oturum açılmaz.</summary>
    async Task<WebView2> SeciciAc()
    {
        var web = new WebView2 { DefaultBackgroundColor = Renk.Zemin, Bounds = Alan };
        secici = web;
        Controls.Add(web);
        web.BringToFront();
        try { await web.EnsureCoreWebView2Async(env); }
        catch { return null; }
        if (secici != web) return null;                     // bu arada vazgeçildi
        var c = web.CoreWebView2;
        c.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { }
        };
        c.NavigationStarting += (_, e) => { if (e.Uri.Contains("/access/session/")) e.Cancel = true; };
        return web;
    }

    void SeciciKapat()
    {
        var web = secici;
        if (web == null) return;
        secici = null;
        Controls.Remove(web);
        web.Dispose();
        Ipucu(IPUCU, Renk.Soluk);
        ekle.Text = "+ PC ekle";
    }

    /// <summary>İlk açılış (liste yok): Uzak Masaüstü cihaz listesi açılır; kullanıcı Google'a girince
    /// bilgisayarlar sayfadan okunur (iki okuma aynı çıkınca).</summary>
    async Task<List<Baglanti>> Kesfet()
    {
        Text = $"{BASLIK} · bilgisayarlar aranıyor…";
        Ipucu("İlk açılış: Google hesabınla giriş yap. Uzak Masaüstü listen açılınca bilgisayarların kendiliğinden eklenecek.", Renk.Yazi);
        var web = await SeciciAc();
        if (web == null) return null;
        web.CoreWebView2.Navigate(LISTE);
        List<Baglanti> bulunan = null;
        string onceki = null;
        while (!kapaniyor && bulunan == null)
        {
            await Task.Delay(1500);
            string json;
            try { json = JsonSerializer.Deserialize<string>(await web.CoreWebView2.ExecuteScriptAsync(Betik.Cihazlar)); }
            catch { continue; }
            if (string.IsNullOrEmpty(json) || json == "[]") { onceki = null; continue; }
            if (json == onceki) bulunan = JsonSerializer.Deserialize<List<Baglanti>>(json);
            onceki = json;
        }
        SeciciKapat();
        Text = BASLIK;
        return bulunan;
    }

    /// <summary>"+ PC ekle": cihaz listesi açılır, tıklanan (açık) bilgisayar yeni kutu olur ve sırayla bağlanır.
    /// Liste açıkken düğme "Vazgeç" olur.</summary>
    async void EkleTiklandi()
    {
        if (secici != null) { SeciciKapat(); return; }
        if (env == null) return;
        if (solo != null) Sec(solo);
        ekle.Text = "Vazgeç";
        Ipucu("Eklemek istediğin bilgisayara tıkla  (yalnız açık bilgisayarlar; soluk olanlar zaten ekli)", Renk.Yazi);
        var web = await SeciciAc();
        if (web == null) return;
        var c = web.CoreWebView2;
        await c.AddScriptToExecuteOnDocumentCreatedAsync(Betik.Secici(kutular.Select(k => k.B.HostId)));
        if (secici != web) return;
        c.WebMessageReceived += (_, e) =>
        {
            Baglanti b;
            try { b = JsonSerializer.Deserialize<Baglanti>(e.TryGetWebMessageAsString()); }
            catch { return; }
            if (b == null || !b.url.Contains("/access/session/") || kutular.Any(k => k.B.HostId == b.HostId)) return;
            BeginInvoke(async () =>                         // tarayıcı kendi olayının içinde kapatılmasın
            {
                SeciciKapat();
                var k = YeniKutu(b);
                Yerlestir();
                Kaydet();
                try { await k.Basla(env); }
                catch (Exception ex) { k.Hata(ex.Message); }
            });
        };
        c.Navigate(LISTE);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Yerlestir();
        var bayrak = BAYRAK;
        var port = Arguman("--port");
        if (port != null) bayrak += " --remote-debugging-port=" + port;
        env = await CoreWebView2Environment.CreateAsync(null, veri, new CoreWebView2EnvironmentOptions(bayrak));
        if (kesif)
        {
            var bulunan = await Kesfet();
            if (bulunan == null) return;                    // pencere kapanıyor
            foreach (var b in bulunan) YeniKutu(b);
            Kaydet();
            Yerlestir();
        }
        ekle.Visible = true;
        foreach (var k in kutular.ToList())                 // hazırla; bağlanma Kota sırasıyla (2,5 sn arayla)
        {
            try { await k.Basla(env); }
            catch (Exception ex) { k.Hata(ex.Message); }
        }
        zaman.Start();
    }

    /// <summary>Kapanırken oturumlar düzgün kapatılır, sonra pencere kapanır.</summary>
    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        if (kapaniyor) { base.OnFormClosing(e); return; }
        e.Cancel = true;
        kapaniyor = true;
        zaman.Stop();
        foreach (var k in kutular) k.Kapat();
        await Task.Delay(1500);
        Close();
    }

    void Sec(Kutu k)
    {
        solo = solo == k ? null : k;
        foreach (var x in kutular) x.TekMod(x == solo);
        Yerlestir();
    }

    /// <summary>Ekran noktasının altındaki kutu (yalnız ızgarada).</summary>
    Kutu Altindaki(Point ekran)
    {
        if (solo != null) return null;
        var p = PointToClient(ekran);
        return kutular.FirstOrDefault(x => x.Visible && x.Bounds.Contains(p));
    }

    void Suruklendi(Kutu k, Point ekran)
    {
        var h = Altindaki(ekran);
        foreach (var x in kutular) x.Hedef(x == h && x != k);
    }

    /// <summary>Başlık başka bir kutunun üstüne bırakıldı: ikisi yer değiştirir (bağlantılar kopmaz).</summary>
    void Birakildi(Kutu k, Point ekran)
    {
        var h = Altindaki(ekran);
        foreach (var x in kutular) x.Hedef(false);
        if (h == null || h == k) return;
        int i = kutular.IndexOf(k), j = kutular.IndexOf(h);
        (kutular[i], kutular[j]) = (kutular[j], kutular[i]);
        Yerlestir();
        Kaydet();
    }

    void Yerlestir()
    {
        var r = Alan;
        if (secici != null) secici.Bounds = r;
        if (r.Width < 50 || r.Height < 50 || kutular.Count == 0) return;
        SuspendLayout();
        if (solo != null)
        {
            foreach (var k in kutular) k.Visible = k == solo;
            solo.Bounds = new Rectangle(r.X + 3, r.Y + 3, r.Width - 6, r.Height - 6);
        }
        else
        {
            int n = kutular.Count;
            int sutun = n <= 3 ? n : (int)Math.Ceiling(Math.Sqrt(n * (double)r.Width / r.Height * 0.5625));
            sutun = Math.Clamp(sutun, 1, n);
            int satir = (int)Math.Ceiling(n / (double)sutun);
            int bw = r.Width / sutun, bh = r.Height / satir;
            for (int j = 0; j < n; j++)
            {
                var k = kutular[j];
                k.Visible = true;
                k.Bounds = new Rectangle(r.X + (j % sutun) * bw + 3, r.Y + (j / sutun) * bh + 3, bw - 6, bh - 6);
            }
        }
        ResumeLayout();
    }
}
