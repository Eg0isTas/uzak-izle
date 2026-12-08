// UZAK İZLE: Chrome Uzaktan Masaüstü bağlantılarının hepsi TEK pencerede, canlı.
// Tarayıcı açmaya gerek yok: her bağlantı bu pencerenin içinde gömülü bir Edge WebView2 (Windows'ta hazır).
// Uzak PC'lere bir şey kurulmaz. Kutuya tıkla = fare/klavye o bilgisayara; başlığa tıkla = tüm pencere / geri.
//   UzakIzle.exe                  normal (ilk açılışta bilgisayarlar Uzak Masaüstü listesinden bulunur)
//   UzakIzle.exe --liste x.json   başka bağlantı listesi (yoksa keşifle oluşturulur)
//   UzakIzle.exe --veri <klasör>  gömülü tarayıcının profili (varsayılan %LOCALAPPDATA%\UzakIzle\wv2)
//   UzakIzle.exe --vitrin         tanıtım görüntüsü: başlıklar "PC 1..n", ekranlar koyu ve bulanık
//   UzakIzle.exe --port 9334      geliştirme: uzaktan yönetim portu (CDP)
using System.Text.Encodings.Web;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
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
    public string url { get; set; } = "";
    public string ad { get; set; } = "";
    /// <summary>false: büyütünce de "Sığacak şekilde yeniden boyutlandır" açılmaz, bilgisayar kendi çözünürlüğünde
    /// kalır (çözünürlük değişiminin kısa siyah ekranı olmaz). hosts.json'da yazılmazsa true.</summary>
    public bool sigdir { get; set; } = true;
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
    public bool Canli { get; private set; }
    readonly Label durumEt, baslik;
    readonly Panel ust;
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
        foreach (var c in new Control[] { ust, baslik, durumEt })
            c.Click += (_, _) => BaslikTiklandi?.Invoke(this);
        Controls.Add(Web);
        Controls.Add(ust);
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
        if (Vitrin) await c.AddScriptToExecuteOnDocumentCreatedAsync(Betik.Vitrin(B.ad, sembol));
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
        boyutId = await c.AddScriptToExecuteOnDocumentCreatedAsync(Betik.Boyut(hostId, tek && B.sigdir));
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
            var r = JsonSerializer.Deserialize<string>(await Web.CoreWebView2.ExecuteScriptAsync(Betik.Sigdir(tek && B.sigdir)));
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
    void Odak(bool var)
    {
        ust.BackColor = var ? Renk.Odak : Renk.Kart;
        baslik.ForeColor = var ? Renk.OdakYazi : Renk.Yazi;
        durumEt.BackColor = ust.BackColor;
        baslik.BackColor = ust.BackColor;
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
                    Durum(tek && B.sigdir ? "canlı · pencereye sığdırıldı" : "canlı", Renk.Yesil);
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
    static readonly string KOK = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UzakIzle");
    const string BAYRAK = "--disable-backgrounding-occluded-windows --disable-renderer-backgrounding "
                        + "--disable-background-timer-throttling --disable-features=CalculateNativeWinOcclusion";

    readonly List<Kutu> kutular = new();
    readonly string[] args;
    readonly string listeYolu, veri;     // bağlantı listesi; gömülü tarayıcının profili (Google girişi, PIN kaydı)
    readonly bool kesif;                 // liste yok: ilk açılışta Uzak Masaüstü listesinden bulunacak
    readonly System.Windows.Forms.Timer zaman = new() { Interval = 2000 };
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
        if (!kesif) Kur(JsonSerializer.Deserialize<List<Baglanti>>(File.ReadAllText(listeYolu)));
        Resize += (_, _) => Yerlestir();
        zaman.Tick += async (_, _) =>
        {
            foreach (var k in kutular) await k.Denetle();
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

    void Kur(List<Baglanti> liste)
    {
        foreach (var b in liste)
        {
            var k = new Kutu(b, kutular.Count + 1);
            k.BaslikTiklandi += Sec;
            kutular.Add(k);
            Controls.Add(k);
        }
    }

    /// <summary>İlk açılış (liste yok): Uzak Masaüstü cihaz listesi açılır; kullanıcı Google'a girince
    /// bilgisayarlar sayfadan okunur (iki okuma aynı çıkınca), listeye yazılır.</summary>
    async Task<List<Baglanti>> Kesfet(CoreWebView2Environment env)
    {
        Text = $"{BASLIK} · bilgisayarlar aranıyor…";
        var web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Renk.Zemin };
        var bilgi = new Label
        {
            Dock = DockStyle.Top, Height = 34, BackColor = Renk.Kart, ForeColor = Renk.Yazi, Font = new Font("Segoe UI", 10f),
            TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0),
            Text = "İlk açılış: Google hesabınla giriş yap. Uzak Masaüstü listen açılınca bilgisayarların kendiliğinden eklenecek.",
        };
        Controls.Add(web);
        Controls.Add(bilgi);
        await web.EnsureCoreWebView2Async(env);
        web.CoreWebView2.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { }
        };
        web.CoreWebView2.Navigate("https://remotedesktop.google.com/access");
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
        Controls.Remove(web);
        Controls.Remove(bilgi);
        web.Dispose();
        bilgi.Dispose();
        Text = BASLIK;
        return bulunan;
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Yerlestir();
        var bayrak = BAYRAK;
        var i = Array.IndexOf(args, "--port");
        if (i >= 0 && i + 1 < args.Length) bayrak += " --remote-debugging-port=" + args[i + 1];
        var env = await CoreWebView2Environment.CreateAsync(null, veri, new CoreWebView2EnvironmentOptions(bayrak));
        if (kesif)
        {
            var bulunan = await Kesfet(env);
            if (bulunan == null || bulunan.Count == 0) return;
            Directory.CreateDirectory(Path.GetDirectoryName(listeYolu));
            File.WriteAllText(listeYolu, JsonSerializer.Serialize(bulunan, new JsonSerializerOptions
                { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Kur(bulunan);
            Yerlestir();
        }
        foreach (var k in kutular)                          // hazırla; bağlanma Kota sırasıyla (2,5 sn arayla)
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

    void Yerlestir()
    {
        var r = ClientRectangle;
        if (r.Width < 50 || r.Height < 50 || kutular.Count == 0) return;
        SuspendLayout();
        if (solo != null)
        {
            foreach (var k in kutular) k.Visible = k == solo;
            solo.Bounds = new Rectangle(3, 3, r.Width - 6, r.Height - 6);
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
                k.Bounds = new Rectangle((j % sutun) * bw + 3, (j / sutun) * bh + 3, bw - 6, bh - 6);
            }
        }
        ResumeLayout();
    }
}
