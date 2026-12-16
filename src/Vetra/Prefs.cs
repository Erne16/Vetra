namespace Vetra;

/// <summary>Gizlilik ayarları. Hepsi yerelde, settings.json içinde saklanır.</summary>
public sealed class Prefs
{
    public bool BlockAds { get; set; } = true;
    /// <summary>Engellenen reklamların bıraktığı boş kutuları gizle (kozmetik filtreleme). BlockAds açıkken geçerlidir.</summary>
    public bool HideAdPlaceholders { get; set; } = true;
    public bool UpgradeToHttps { get; set; } = true;
    /// <summary>Sitelere "verilerimi satmayın" sinyali gönderir (Sec-GPC başlığı ve navigator.globalPrivacyControl).</summary>
    public bool SendGpc { get; set; } = true;
    public bool StripTrackingParams { get; set; } = true;
    public bool StrictTrackingPrevention { get; set; } = true;

    /// <summary>"google", "duckduckgo", "bing", "startpage" ya da "custom".</summary>
    public string SearchEngine { get; set; } = "google";
    public string CustomSearchTemplate { get; set; } = "";

    // Vetra'dan çıkarken silinecekler (kapalıysa hiçbir şey silinmez).
    public bool ClearCookiesOnExit { get; set; }
    public bool ClearCacheOnExit { get; set; }
    public bool ClearHistoryOnExit { get; set; }

    /// <summary>"newtab": yeni sekme sayfasıyla aç. "restore": kapanırken açık olan sekmeleri geri yükle.</summary>
    public string StartupMode { get; set; } = "restore";

    /// <summary>Ayar dosyasının biçim sürümü (eski dosyalar bir kez yeni varsayılanlara taşınır).</summary>
    public int SettingsVersion { get; set; }

    /// <summary>Şifre kasası boşta bu kadar dakika sonra kilitlenir. 0: otomatik kilit yok (önerilmez).</summary>
    public int VaultAutoLockMinutes { get; set; } = 5;

    /// <summary>Giriş yaptığınızda şifreyi kasaya kaydetmeyi teklif et.</summary>
    public bool OfferToSavePasswords { get; set; } = true;

    /// <summary>Kayıtlı hesabı olan bir sitede giriş formu görününce doldurmayı öner.</summary>
    public bool OfferAutofill { get; set; } = true;

    /// <summary>Çerez kasası: çerezler yalnızca ana parolayla şifreli dosyada saklanır; çalışırken profil geçici klasördedir.</summary>
    public bool EncryptCookies { get; set; }

    /// <summary>Açılır pencere, sekme ve sayfa geçiş animasyonları.</summary>
    public bool Animations { get; set; } = true;

    /// <summary>Uzun süre kullanılmayan arka plan sekmeleri uyutulur (bellek ve işlemci kazancı).</summary>
    public bool SleepingTabs { get; set; } = true;

    /// <summary>Reklam/izleyici listeleri ilk açılışta ve haftada bir kendiliğinden indirilir.</summary>
    public bool AutoUpdateLists { get; set; } = true;

    /// <summary>Mutlak Sessizlik Modu: açıkken Vetra'nın kendi kodu, kullanıcı bir düğmeye basmadıkça hiçbir dış bağlantı kurmaz.</summary>
    public bool SilentMode { get; set; }
    public bool ShowBookmarksBar { get; set; }
    public bool VerticalTabs { get; set; }
    public bool VerticalTabsCompact { get; set; }
    public double VerticalTabsWidth { get; set; } = 230;

    /// <summary>Son sekmesi kapanınca çerezleri ve site verileri silinen siteler (kayıtlı alan adı, ör. ornek.com).</summary>
    public List<string> ClearOnCloseSites { get; set; } = new();

    /// <summary>İlk açılış karşılama penceresi gösterildi.</summary>
    public bool FirstRunDone { get; set; }

    /// <summary>Dikkat kalkanı: otomatik oynatmayı ve bülten/çerez/uygulama örtülerini engeller. Varsayılan kapalı (yanlış pozitif riski).</summary>
    public bool AttentionShield { get; set; }

    /// <summary>Tuzak dosyalar: bilinen tarayıcı yollarına sahte veri dosyaları konur, değişirse uyarılır (varsayılan kapalı).</summary>
    public bool DecoyFiles { get; set; }

    /// <summary>"Her zaman izin ver" denen dış uygulama açma istekleri ("site|şema", ör. https://ornek.com|zoommtg).</summary>
    public List<string> ExternalAllowed { get; set; } = new();

    /// <summary>Konteyner (adlı profil) adları. Her biri ayrı çerez/depolama alanıdır.</summary>
    public List<string> Containers { get; set; } = new();

    /// <summary>Konteyner adı → rastgele profil kimliği. Silinen bir konteyneri aynı adla yeniden açmak yeni (boş) bir profil verir.</summary>
    public Dictionary<string, string> ContainerIds { get; set; } = new();

    public string ContainerProfile(string name)
    {
        if (!ContainerIds.TryGetValue(name, out var id) || id.Length < 8)
        {
            id = "kon" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            ContainerIds[name] = id;
        }
        return id;
    }

    /// <summary>Arayüz dili: "auto" (Windows diline göre), "tr" ya da "en". Yeniden başlatınca geçerli olur.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>İsteğe bağlı filtre listeleri: AdGuard Türkçe filtresi ve EasyList çerez bildirimi listesi.</summary>
    public bool TurkishList { get; set; } = true;
    public bool CookieNoticeList { get; set; }

    /// <summary>Her indirmede nereye kaydedileceği sorulur.</summary>
    public bool AskDownloadLocation { get; set; }

    /// <summary>İndirmelerin kaydedileceği klasör; boşsa Windows'un İndirilenler klasörü.</summary>
    public string DownloadFolder { get; set; } = "";

    /// <summary>Büyük dosyalar çok bağlantıyla indirilir (site tek bağlantıyı yavaşlatıyorsa hız artar).</summary>
    public bool FastDownloads { get; set; } = true;
    public int DownloadConnections { get; set; } = 8;

    /// <summary>Vekil sunucu: "host:port", "http://host:port" ya da "socks5://host:port". Boşsa kullanılmaz. Yeniden başlatınca geçerli olur.</summary>
    public string ProxyServer { get; set; } = "";

    /// <summary>Vekil adresini doğrular ve normalleştirir; geçersizse null. Kimlik bilgisi (kullanıcı:parola@) kabul edilmez.</summary>
    public static string? NormalizeProxy(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.Length == 0 || s.Length > 200 || s.Any(c => char.IsWhiteSpace(c) || c == '"' || c == ';' || c == ',')) return null;
        if (!s.Contains("://")) s = "http://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "socks5" or "socks4")) return null;
        if (u.UserInfo.Length > 0 || u.Host.Length == 0 || u.IsDefaultPort && !text!.Contains(':') || u.AbsolutePath != "/" || u.Query.Length > 0 || u.Fragment.Length > 0) return null;
        return $"{u.Scheme}://{u.Host}:{u.Port}";
    }

    /// <summary>Site başına yakınlaştırma: alan adı → oran (1.0 olanlar tutulmaz). En çok 500 site.</summary>
    public Dictionary<string, double> SiteZoom { get; set; } = new();

    /// <summary>Yerel form doldurma profili (şifre dışı adres ve iletişim bilgileri; yalnızca kullanıcı isteyince doldurulur).</summary>
    public AutofillProfile Profile { get; set; } = new();

    /// <summary>Sunucusuz, şifreli klasör eşitlemesi için seçilen yerel/bulut klasörü (OneDrive, Syncthing vb.).</summary>
    public string SyncFolder { get; set; } = "";

    /// <summary>Adres çubuğunda yazarken arama motorundan öneri al (yazılanlar motora gider; gizli pencerede kapalı).</summary>
    public bool SearchSuggestions { get; set; } = true;

    // ---- Çeviri
    /// <summary>Sayfa başka dildeyse çevirmeyi öner.</summary>
    public bool OfferTranslate { get; set; } = true;
    /// <summary>Çevrilecek dil (ISO kodu).</summary>
    public string TranslateTarget { get; set; } = "tr";
    /// <summary>Sormadan, kendiliğinden çevrilen diller.</summary>
    public List<string> AlwaysTranslateLanguages { get; set; } = new();
    /// <summary>Çeviri hiç önerilmeyen diller.</summary>
    public List<string> NeverTranslateLanguages { get; set; } = new();

    // ---- Pencere: en son nasıl kapatıldıysa öyle açılır (ilk açılışta ekranı kaplar)
    public bool WindowMaximized { get; set; } = true;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 800;

    /// <summary>Videoların üzerinde "Küçült" (resim içinde resim) düğmesi ve Alt+P kısayolu.</summary>
    public bool PipButton { get; set; } = true;

    // ---- Görünüm
    /// <summary>"dark" (koyu), "black" (gece) ya da "light" (açık).</summary>
    public string ThemeName { get; set; } = "dark";

    /// <summary>Vurgu rengi, "#RRGGBB".</summary>
    public string AccentColor { get; set; } = "#7C9CFF";

    public bool ShowShieldButton { get; set; } = true;
    public bool ShowVaultButton { get; set; } = true;
    public bool ShowBookmarkStar { get; set; } = true;
    public bool ShowHomeButton { get; set; }
    public bool ShowHistoryButton { get; set; }
    public bool ShowBookmarksButton { get; set; }
    public bool ShowDownloadsButton { get; set; }
    public bool ShowExtensionsButton { get; set; } = true;
    public bool ShowTranslateButton { get; set; }
    public bool ShowPipButton { get; set; }
    public bool ShowScreenshotButton { get; set; }
    public bool ShowPrivateButton { get; set; }

    // ---- Ana sayfa (yeni sekme)
    /// <summary>"gradient" (hafif geçiş), "solid" (düz renk) ya da "image" (kendi fotoğrafınız).</summary>
    public string StartBackground { get; set; } = "gradient";
    public string StartBackgroundColor { get; set; } = "#17181C";
    public bool StartShowLogo { get; set; } = true;
    public bool StartShowSearch { get; set; } = true;
    public bool StartShowShortcuts { get; set; } = true;
    public bool StartShowTopSites { get; set; } = true;
    public bool StartShowFooter { get; set; } = true;

    /// <summary>Kullanıcının eklediği kısayollar (ana sayfadaki kutucuklar).</summary>
    public List<SiteShortcut> StartShortcuts { get; set; } = new();

    /// <summary>Ana sayfada gizlenen "en çok gezilen" siteler (adres).</summary>
    public List<string> StartHiddenSites { get; set; } = new();

    /// <summary>Yüklü uzantılar.</summary>
    public List<InstalledExtension> Extensions { get; set; } = new();

    /// <summary>Açılışta, Vetra varsayılan tarayıcı değilse sor.</summary>
    public bool AskDefaultBrowser { get; set; } = true;

    /// <summary>Şifre kaydetme teklifinin bir daha yapılmayacağı siteler ("https://ornek.com").</summary>
    public List<string> NeverSavePasswordOrigins { get; set; } = new();

    /// <summary>Çalıştırılabilir ve şifresiz (http) indirmelerde indirmeden önce sor.</summary>
    public bool WarnRiskyDownloads { get; set; } = true;

    /// <summary>
    /// Site izinleri: "camera", "microphone", "geolocation", "notifications" için "ask" (sor), "allow" ya da "block".
    /// Listede olmayan izin "ask" sayılır.
    /// </summary>
    public Dictionary<string, string> SitePermissions { get; set; } = new();

    public string GetPermission(string key)
        => SitePermissions.TryGetValue(key, out var value) && (value == "allow" || value == "block") ? value : "ask";

    public void SetPermission(string key, string value)
    {
        if (value == "allow" || value == "block") SitePermissions[key] = value;
        else SitePermissions.Remove(key);
    }

    /// <summary>Başka bir ayar nesnesinin tüm değerlerini bu nesneye kopyalar ("varsayılana döndür" için).</summary>
    public void CopyFrom(Prefs other)
    {
        foreach (var property in typeof(Prefs).GetProperties())
        {
            if (property.CanRead && property.CanWrite) property.SetValue(this, property.GetValue(other));
        }
    }

    /// <summary>Koruması kullanıcı tarafından kapatılmış siteler (ana bilgisayar adı).</summary>
    public List<string> DisabledHosts { get; set; } = new();

    private const string FileName = "settings.json";

    public static Prefs Load()
    {
        var prefs = AppData.Load<Prefs>(FileName);
        if (prefs.SettingsVersion < 2)
        {
            // 2. sürüm: Vetra kapanınca açık sekmeler varsayılan olarak geri gelir.
            prefs.StartupMode = "restore";
            prefs.SettingsVersion = 2;
            try { prefs.Save(); } catch { /* yazılamazsa bir sonraki açılışta yeniden denenir */ }
        }
        return prefs;
    }
    public void Save() => AppData.Save(FileName, this);

    public bool IsDisabledFor(string? host)
        => host is not null && DisabledHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    public void SetDisabledFor(string host, bool disabled)
    {
        DisabledHosts.RemoveAll(h => h.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (disabled) DisabledHosts.Add(host.ToLowerInvariant());
    }
}

/// <summary>Ana sayfadaki bir site kısayolu.</summary>
public sealed class SiteShortcut
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>Vetra'nın yüklediği bir uzantı (klasörü veri klasöründe durur; açılışta profile yeniden eklenir).</summary>
public sealed class InstalledExtension
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    public string? WebViewId { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class AutofillProfile
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string City { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Country { get; set; } = "";

    public bool HasAny =>
        !string.IsNullOrWhiteSpace(FullName) || !string.IsNullOrWhiteSpace(Email) ||
        !string.IsNullOrWhiteSpace(Phone) || !string.IsNullOrWhiteSpace(Address) ||
        !string.IsNullOrWhiteSpace(City) || !string.IsNullOrWhiteSpace(PostalCode) ||
        !string.IsNullOrWhiteSpace(Country);
}
