namespace UzakIzle;

/// <summary>Uzak masaüstü sayfasına giden betikler (sınıf adları 2026-12 sürümünden; Google sayfayı değiştirirse buradan güncellenir).</summary>
static class Betik
{
    /// <summary>Her sayfa açılışında, sayfa betiklerinden önce: ızgara modunda sağ kenardaki menü düğmesi
    /// gizli (tek/büyük modda görünür); uzak ekranın çevresindeki gri boşluk koyu.</summary>
    public const string Gizle = """
        (() => {
          const css = 'html:not([data-uzak="tek"]) [jsname="rD5bXc"], html:not([data-uzak="tek"]) .pvfOd { display: none !important }'
                    + ' [role="main"] { background: #0f1115 !important }';
          const ekle = () => {
            const k = document.documentElement;
            if (!k.dataset.uzak) k.dataset.uzak = 'izgara';
            if (document.getElementById('uzak-izle')) return;
            const s = document.createElement('style'); s.id = 'uzak-izle'; s.textContent = css;
            (document.head || k).appendChild(s);
          };
          if (document.documentElement) ekle(); else document.addEventListener('DOMContentLoaded', ekle);
          if (window.top === window && window.chrome && chrome.webview) {
            addEventListener('focus', () => chrome.webview.postMessage('odak'));
            addEventListener('blur', () => chrome.webview.postMessage('odaksiz'));
          }
        })();
        """;

    /// <summary>Keşif: Uzak Masaüstü cihaz listesindeki ÇEVRİMİÇİ bilgisayarlar → JSON [{ad, url}] (henüz yoksa "[]").
    /// Liste öğesi role="listitem"; çevrimiçi olanın içinde a[href="./access/session/&lt;hostId&gt;"] var, çevrimdışında
    /// bağlantı yok. İlk satır = bilgisayar adı (2026-12-09'da 22 kayıtlı listede denendi).</summary>
    public const string Cihazlar = """
        JSON.stringify([...document.querySelectorAll('[role="listitem"] a[href*="/access/session/"]')].map(a => {
          const id = ((a.getAttribute('href') || '').match(/session\/([0-9a-f-]{36})/i) || [])[1];
          const li = a.closest('[role="listitem"]') || a;
          const ad = (li.innerText || '').trim().split('\n')[0].trim();
          return id ? { ad: ad || id, url: 'https://remotedesktop.google.com/access/session/' + id } : null;
        }).filter(Boolean))
        """;

    /// <summary>"+ PC ekle": cihaz listesinde açık bir bilgisayara tıklanınca oturum AÇILMAZ, {ad, url} uygulamaya gider.
    /// Listede zaten olanlar soluk ("Zaten ekli"), tıklanınca bir şey olmaz. Satırdaki ayrı düğmeler (yeniden adlandır,
    /// sil vb.) CRD'de kendi işini yapar.</summary>
    public static string Secici(IEnumerable<string> mevcut) => """
        (() => {
          const mevcut = new Set(__MEVCUT__);
          const idAl = a => (((a.getAttribute('href') || '').match(/session\/([0-9a-f-]{36})/i) || [])[1] || '').toLowerCase();
          addEventListener('click', e => {
            const li = e.target.closest && e.target.closest('[role="listitem"]');
            const a = li && li.querySelector('a[href*="/access/session/"]');
            if (!a) return;
            const dugme = e.target.closest('button, [role="button"]');
            if (dugme && !dugme.contains(a)) return;
            const id = idAl(a);
            if (!id) return;
            e.preventDefault(); e.stopImmediatePropagation();
            if (mevcut.has(id)) return;
            const ad = (li.innerText || '').trim().split('\n')[0].trim() || id;
            chrome.webview.postMessage(JSON.stringify({ ad, url: 'https://remotedesktop.google.com/access/session/' + id }));
          }, true);
          const isaretle = () => document.querySelectorAll('[role="listitem"] a[href*="/access/session/"]').forEach(a => {
            const li = a.closest('[role="listitem"]');
            if (!li || li.dataset.uzakEkli || !mevcut.has(idAl(a))) return;
            li.dataset.uzakEkli = '1'; li.style.opacity = '0.35'; li.title = 'Zaten ekli';
          });
          new MutationObserver(isaretle).observe(document, { childList: true, subtree: true });
        })();
        """.Replace("__MEVCUT__", System.Text.Json.JsonSerializer.Serialize(mevcut));

    /// <summary>Vitrin (--vitrin): uzak ekran neredeyse siyah ve bulanık (tanıtım görüntüsünde ad, sohbet okunmasın);
    /// sayfadaki gerçek bilgisayar adı (CRD'nin "Bağlanıyor…" kartı yazıyor) sembolik adla ("PC 3") değiştirilir.
    /// Tek (büyük) modda yazılar ~3 kat büyük olduğu için daha çok bulanıklık.
    /// Ayar 2026-12-09'da 6 PC'nin gerçek ekranında denendi: ad, sohbet, pazar listesi okunmuyor.</summary>
    public static string Vitrin(string gercekAd, string sembol) => """
        (() => {
          const css = 'canvas { filter: blur(8px) brightness(0.18) !important }'
                    + ' html[data-uzak="tek"] canvas { filter: blur(22px) brightness(0.18) !important }';
          const ekle = () => {
            if (document.getElementById('uzak-vitrin')) return;
            const s = document.createElement('style'); s.id = 'uzak-vitrin'; s.textContent = css;
            (document.head || document.documentElement).appendChild(s);
          };
          if (document.documentElement) ekle(); else document.addEventListener('DOMContentLoaded', ekle);
          const gercek = __GERCEK__, sembol = __SEMBOL__;
          const duzelt = (n) => { if (n && n.nodeValue && n.nodeValue.includes(gercek)) n.nodeValue = n.nodeValue.split(gercek).join(sembol); };
          const tara = (kok) => {
            if (!kok) return;
            if (kok.nodeType === 3) { duzelt(kok); return; }
            const w = document.createTreeWalker(kok, NodeFilter.SHOW_TEXT);
            for (let n = w.nextNode(); n; n = w.nextNode()) duzelt(n);
          };
          new MutationObserver(ms => {
            for (const m of ms) {
              if (m.type === 'characterData') duzelt(m.target);
              for (const x of m.addedNodes) tara(x);
            }
          }).observe(document, { subtree: true, childList: true, characterData: true });
          tara(document.documentElement);
        })();
        """.Replace("__GERCEK__", System.Text.Json.JsonSerializer.Serialize(gercekAd))
           .Replace("__SEMBOL__", System.Text.Json.JsonSerializer.Serialize(sembol));

    /// <summary>"Masaüstünü sığacak şekilde yeniden boyutlandır" (resizeToClient) bağlanırken okunur:
    /// ızgarada KAPALI (açıkken uzak PC'nin çözünürlüğü küçük kutu boyutuna iniyor, ekran yakınlaşmış görünüyor),
    /// tek (büyük) modda o bilgisayar için AÇIK (tam pencereye sığar).</summary>
    public static string Boyut(string hostId, bool ac) => """
        (() => {
          try {
            const id = '__ID__', ac = __AC__;
            for (const k of Object.keys(localStorage).filter(x => x.startsWith('remoting-host-options$'))) {
              const o = JSON.parse(localStorage.getItem(k) || '{}');
              for (const [h, v] of Object.entries(o)) if (v) v.resizeToClient = ac && h === id;
              if (ac && !o[id]) o[id] = { resizeToClient: true };
              localStorage.setItem(k, JSON.stringify(o));
            }
          } catch (e) {}
        })();
        """.Replace("__ID__", hostId).Replace("__AC__", ac ? "true" : "false");

    /// <summary>Bağlantı durumu: canli | pin | giris | liste (başka yerden bağlanıldı) | kopuk (bizim sayfa) | yok.</summary>
    public const string Durum = """
        (() => {
          if (location.protocol === 'about:' || location.protocol === 'data:') return 'kopuk';
          if (location.hostname.startsWith('accounts.')) return 'giris';
          if (!location.pathname.includes('/session/')) return 'liste';
          const hepsi = [];
          const gez = r => { for (const e of r.querySelectorAll('*')) { hepsi.push(e); if (e.shadowRoot) gez(e.shadowRoot); } };
          gez(document);
          if (hepsi.some(e => e.tagName === 'CANVAS' && e.width >= 200 && e.getBoundingClientRect().width > 50)) return 'canli';
          if (hepsi.some(e => e.tagName === 'INPUT' && e.type === 'password' && e.getClientRects().length)) return 'pin';
          return 'yok';
        })()
        """;

    /// <summary>Bağlıyken CRD'nin kendi seçenekleri, yeniden bağlanmadan (menü kapalıyken onay kutusuna tıklanır):
    /// "Sığacak şekilde yeniden boyutlandır" = istenen (tek modda açık), "Sığacak şekilde ölçekle" = hep açık.
    /// Denendi 2026-12-09: 1 sn'de uzak çözünürlük değişiyor, bağlantı kopmuyor. Dönüş: 'tamam' | 'yok' (seçenek yok).</summary>
    public static string Sigdir(bool ac) => """
        (() => {
          const hepsi = [];
          const gez = r => { for (const e of r.querySelectorAll('*')) { hepsi.push(e); if (e.shadowRoot) gez(e.shadowRoot); } };
          gez(document);
          const kutu = re => hepsi.find(e => e.getAttribute('role') === 'checkbox' && re.test((e.getAttribute('aria-label') || '').trim()));
          const ayarla = (k, deger) => { if (k && (k.getAttribute('aria-checked') === 'true') !== deger) k.click(); };
          const boyut = kutu(/^(sığacak şekilde yeniden boyutlandır|resize (desktop )?to fit)$/i);
          const olcek = kutu(/^(sığacak şekilde ölçekle|(shrink|scale) to fit)$/i);
          if (!boyut) return 'yok';
          ayarla(boyut, __AC__);
          ayarla(olcek, true);
          return 'tamam';
        })()
        """.Replace("__AC__", ac ? "true" : "false");

    /// <summary>Izgara / tek modu (menü düğmesi yalnız tek modda).</summary>
    public static string Mod(bool tek) => $"document.documentElement.dataset.uzak = '{(tek ? "tek" : "izgara")}'";

    /// <summary>Başka yerden bağlanılınca / bağlanılamayınca kutuda gösterilen sayfa: kendiliğinden bağlanmaz
    /// (başka tarayıcıyla birbirini düşürmesinler), düğmeye basınca bağlanır.</summary>
    public static string Kopuk(string mesaj, string dugme) => KOPUK.Replace("__MESAJ__", mesaj).Replace("__DUGME__", dugme);

    const string KOPUK = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><style>
          html,body{margin:0;height:100%;background:#0f1115;color:#e6e9ef;font:15px "Segoe UI",sans-serif}
          body{display:flex;flex-direction:column;align-items:center;justify-content:center;gap:16px}
          p{margin:0;color:#8b93a7;text-align:center;padding:0 16px;max-width:520px;line-height:1.5}
          button{font:600 15px "Segoe UI",sans-serif;color:#0f1115;background:#4ade80;border:0;border-radius:8px;
                 padding:10px 22px;cursor:pointer}
          button:hover{background:#86efac}
        </style></head><body>
          <p>__MESAJ__</p>
          <button onclick="chrome.webview.postMessage('baglan')">__DUGME__</button>
        </body></html>
        """;
}
