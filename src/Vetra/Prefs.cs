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
    public bool BlockFingerprinting { get; set; } = true;
    /// <summary>WebRTC yerel (ağ içi) IP adresini sitelere sızdırmasın. Vetra yeniden başlayınca geçerli olur.</summary>
    public bool BlockWebRtcLeak { get; set; } = true;
    /// <summary>Donanım ivmesini (GPU) kapatır: bazı ekran kartı sürücülerindeki siyah ekran/titremeyi giderir. Vetra yeniden başlayınca geçerli olur.</summary>
    public bool DisableGpu { get; set; }

    /// <summary>Korumalı içerik (DRM): Google'ın Widevine parçası. Kapalı kaynaklıdır ve Google'dan iner, bu yüzden varsayılan kapalıdır. Yeniden başlatınca geçerli olur.</summary>
    public bool DrmEnabled { get; set; }
    /// <summary>Sıkı Referer: üçüncü taraf alt kaynak isteklerine (resim, betik vb.) hiç Referer gönderilmez.</summary>
    public bool StrictReferer { get; set; }
    public bool PhishingProtection { get; set; } = true;
    public bool BlockPopups { get; set; } = true;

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

    /// <summary>
    /// Vetra'nın şifreleri kullanılsın mı? Kapalıyken (başka bir şifre uygulaması kullanan kişi) giriş kutularına hiçbir şey eklenmez,
    /// kaydetme ve doldurma önerilmez, anahtar düğmesi ve menüdeki yeri gizlenir. Kayıtlı şifreler durur; Ayarlar'dan ulaşılır.
    /// </summary>
    public bool UsePasswords { get; set; } = true;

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

    /// <summary>Sekme uyutma süresi (dakika): 15, 30, 60, 120 veya 240. Uyuyan sekme dönünce baştan yüklenir, bu yüzden varsayılan uzundur.</summary>
    public int SleepTabsMinutes { get; set; } = 120;

    /// <summary>Asla uyutulmayacak siteler (ör. music.youtube.com, web.whatsapp.com).</summary>
    public List<string> SleepExcludedHosts { get; set; } = new();

    /// <summary>Tüm siteler için varsayılan sayfa yakınlaştırma oranı (0.75 – 1.50, varsayılan 1.0).</summary>
    public double DefaultZoom { get; set; } = 1.0;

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
    /// <summary>İndirme hız sınırı (KB/sn); 0 ise sınırsız.</summary>
    public int DownloadSpeedLimitKBps { get; set; }

    /// <summary>Özel klavye kısayolları: komut adı → tuş bileşimi ("Ctrl+Shift+D").</summary>
    public Dictionary<string, string> CustomShortcuts { get; set; } = new();

    /// <summary>Vekil sunucu: "host:port", "http://host:port" ya da "socks5://host:port". Boşsa kullanılmaz. Yeniden başlatınca geçerli olur.</summary>
    public string ProxyServer { get; set; } = "";

    /// <summary>DNS-over-HTTPS kipi: "cloudflare", "quad9", "custom" ya da "off". Yeniden başlatınca geçerli olur.</summary>
    public string DohMode { get; set; } = "cloudflare";
    public string DohCustomTemplate { get; set; } = "";

    public string EffectiveDohTemplate() => (DohMode ?? "cloudflare").Trim().ToLowerInvariant() switch
    {
        "off" => "",
        "quad9" => "https://dns.quad9.net/dns-query",
        "custom" => NormalizeDohTemplate(DohCustomTemplate) ?? "https://cloudflare-dns.com/dns-query",
        _ => "https://cloudflare-dns.com/dns-query",
    };

    public static string? NormalizeDohTemplate(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.Length == 0 || s.Length > 300 || s.Any(char.IsWhiteSpace)) return null;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host)
            ? u.AbsoluteUri
            : null;
    }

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
    /// <summary>"system", "dark", "black", "light" veya hazır renk temaları ("nord", "midnight", "cyber", vb.).</summary>
    public string ThemeName { get; set; } = "dark";

    /// <summary>Vurgu rengi, "#RRGGBB".</summary>
    public string AccentColor { get; set; } = "#7C9CFF";

    /// <summary>Hazır düzen stili: "vetra", "studio", "compact" veya "classic".</summary>
    public string UiStyle { get; set; } = "vetra";

    /// <summary>Sekme biçimi: "rounded", "pill" veya "sharp".</summary>
    public string TabShape { get; set; } = "rounded";

    /// <summary>Adres çubuğu biçimi: "pill", "rounded" veya "square".</summary>
    public string AddressBarStyle { get; set; } = "pill";

    /// <summary>Arayüz yoğunluğu: "compact", "normal" veya "comfortable".</summary>
    public string UiDensity { get; set; } = "normal";

    /// <summary>Arayüz ölçeği (yüzde): 90, 100, 110, 125 veya 150. Sayfa içeriğini değil Vetra'nın kendi arayüzünü büyütür.</summary>
    public int UiScale { get; set; } = 100;

    /// <summary>En geniş sekme genişliği: "narrow", "normal" veya "wide".</summary>
    public string TabWidth { get; set; } = "normal";

    /// <summary>Özel tema renkleri: arka plan, araç çubuğu ve yazı. Tema adı "custom" iken kullanılır.</summary>
    public string CustomBg { get; set; } = "#1B1D26";
    public string CustomSurface { get; set; } = "#252836";
    public string CustomText { get; set; } = "#E8EAF2";

    /// <summary>Sayfa alanını yüzen yuvarlatılmış bir çerçeve içine alır (Stüdyo görünümü).</summary>
    public bool ContentFrame { get; set; }

    /// <summary>Arayüz yazı tipi: "default", "geometric", "mono" veya "serif".</summary>
    public string UiFont { get; set; } = "default";

    /// <summary>Otomatik güncelleme: "auto" (arka planda indir ve hazırla), "notify" (yalnızca bildir) veya "off" (kapalı).</summary>
    public string AutoUpdateMode { get; set; } = "auto";

    /// <summary>Son otomatik güncelleme denetimi (UTC). En az 12 saatte bir denetlenir.</summary>
    public DateTime LastUpdateCheckUtc { get; set; }
    /// <summary>Sürüm sorusuna en son yanıt alınan zaman (UTC); internet yokken yapılan deneme sayılmaz. Kalkanda gösterilir.</summary>
    public DateTime LastUpdateAnswerUtc { get; set; }

    /// <summary>Mağazadan yüklenen uzantılar günde bir kendiliğinden güncellensin mi?</summary>
    public bool AutoUpdateExtensions { get; set; } = true;
    public DateTime LastExtensionCheckUtc { get; set; }
    public DateTime LastExtensionAnswerUtc { get; set; }

    /// <summary>Kullanıcının "bu sürümü atla" dediği sürüm; yalnızca bu sürüm için sorulmaz.</summary>
    public string? SkippedUpdateVersion { get; set; }

    /// <summary>Sağ kenar çubuğu (hızlı notlar ve web panelleri) görünür mü?</summary>
    public bool ShowSideRail { get; set; }

    /// <summary>Sağ kenar çekmecesinin genişliği (piksel: 320, 380 veya 460).</summary>
    public int SideDrawerWidth { get; set; } = 380;

    /// <summary>Sekme şeridinin solunda çalışma alanı düğmesini gösterir.</summary>
    public bool ShowWorkspaces { get; set; }

    /// <summary>Alt + Sol Tık ile bağlantıların hızlı önizlemesini (Glance) açar.</summary>
    public bool GlanceEnabled { get; set; } = true;

    /// <summary>Sağ tıkla sürükleyerek fare hareketleriyle gezinme (geri, ileri, yeni sekme, kapat, üste git).</summary>
    public bool MouseGestures { get; set; }

    /// <summary>Çalışma alanları: sekmeleri ayrı gruplarda düzenli tutar.</summary>
    public List<WorkspaceDef> Workspaces { get; set; } = new();

    /// <summary>Etkin çalışma alanı kimliği.</summary>
    public string ActiveWorkspace { get; set; } = "default";

    /// <summary>Sağ kenar çubuğunda sabitlenen web panelleri (WhatsApp, Spotify, vb.).</summary>
    public List<SidePanelItem> SidePanels { get; set; } = new();

    public void EnsureWorkspaces()
    {
        if (Workspaces.Count == 0)
        {
            Workspaces.Add(new WorkspaceDef { Id = "default", Name = "Genel", Color = "#7C9CFF" });
            Workspaces.Add(new WorkspaceDef { Id = "work", Name = "İş", Color = "#3FB97C" });
            Workspaces.Add(new WorkspaceDef { Id = "play", Name = "Oyun", Color = "#F09436" });
        }
        if (string.IsNullOrWhiteSpace(ActiveWorkspace) || !Workspaces.Any(w => w.Id == ActiveWorkspace))
            ActiveWorkspace = Workspaces[0].Id;
    }

    public void ResetWorkspacesToDefaults()
    {
        Workspaces.Clear();
        EnsureWorkspaces();
        ActiveWorkspace = "default";
    }

    public void EnsureSidePanels()
    {
        if (SidePanels.Count > 0) return;
        SidePanels.Add(new SidePanelItem { Id = "whatsapp", Title = "WhatsApp", Url = "https://web.whatsapp.com" });
        SidePanels.Add(new SidePanelItem { Id = "spotify", Title = "Spotify", Url = "https://open.spotify.com" });
        SidePanels.Add(new SidePanelItem { Id = "telegram", Title = "Telegram", Url = "https://web.telegram.org" });
        SidePanels.Add(new SidePanelItem { Id = "chatgpt", Title = "ChatGPT", Url = "https://chatgpt.com" });
    }

    public void ResetSidePanelsToDefaults()
    {
        SidePanels.Clear();
        EnsureSidePanels();
    }

    public int EffectiveSideDrawerWidth()
        => SideDrawerWidth is 320 or 380 or 460
            ? SideDrawerWidth
            : Math.Clamp(SideDrawerWidth <= 0 ? 380 : SideDrawerWidth, 280, 640);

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
    /// <summary>"gradient" (hafif geçiş), "solid" (düz renk), "wallpaper" (hazır fotoğraf) ya da "image" (kendi fotoğrafınız).</summary>
    public string StartBackground { get; set; } = "gradient";
    public string StartBackgroundColor { get; set; } = "#17181C";
    /// <summary>Arka plan deseni ("theme", "aurora", "sunset", "mesh", "grid").</summary>
    public string StartGradientStyle { get; set; } = "theme";
    /// <summary>Hazır duvar kağıdı kimliği (StartBackground == "wallpaper" iken kullanılır).</summary>
    public string StartWallpaper { get; set; } = "alpine-dusk";
    public bool StartShowClock { get; set; }

    /// <summary>Başlangıç sayfası saatinin tasarımı: thin, bold, mono, neon, date veya analog.</summary>
    public string StartClockStyle { get; set; } = "thin";

    /// <summary>Saat 24 saat biçiminde mi (false: 12 saat, ÖÖ/ÖS).</summary>
    public bool StartClock24h { get; set; } = true;

    /// <summary>Saatte saniye de gösterilsin mi.</summary>
    public bool StartClockSeconds { get; set; }

    /// <summary>Saatin altında tarih de gösterilsin mi (analog hariç).</summary>
    public bool StartClockDate { get; set; }
    public int StartBgDim { get; set; } = 38;
    public int StartBgBlur { get; set; }
    public bool StartShowLogo { get; set; } = true;
    public bool StartShowSearch { get; set; } = true;
    public bool StartShowShortcuts { get; set; } = true;
    public bool StartShowTopSites { get; set; } = true;
    public bool StartShowFooter { get; set; } = true;

    // Ana sayfa kutuları: sayfa sade kalsın diye hepsi baştan kapalı.
    public bool StartShowTodo { get; set; }
    public bool StartShowNotes { get; set; }
    public bool StartShowCalendar { get; set; }
    public bool StartShowCountdown { get; set; }
    public bool StartShowFocus { get; set; }
    public bool StartShowClosed { get; set; }
    public bool StartShowReading { get; set; }
    /// <summary>Kutuların soldan sağa sırası (kutu kimlikleri); eksik olanlar sona eklenir.</summary>
    public List<string> StartBoxOrder { get; set; } = new();
    /// <summary>Geri sayılan günün adı ve tarihi ("yyyy-MM-dd").</summary>
    public string StartCountdownName { get; set; } = "";
    public string StartCountdownDate { get; set; } = "";

    /// <summary>"Günaydın, ..." satırı ve isteğe bağlı ad; ad yalnızca bu bilgisayarda durur.</summary>
    public bool StartShowGreeting { get; set; }
    public string StartName { get; set; } = "";
    /// <summary>Ana sayfanın vurgu rengi arka plandaki fotoğraftan seçilsin (Vetra'nın kalanı kendi renginde kalır).</summary>
    public bool StartAutoAccent { get; set; }
    /// <summary>Kutuların zemini: "glass", "solid", "outline" ya da "clear".</summary>
    public string StartBoxLook { get; set; } = "glass";
    /// <summary>Kısayol simgelerinin biçimi: "soft", "round" ya da "square".</summary>
    public string StartTileShape { get; set; } = "soft";
    public bool StartTileLabels { get; set; } = true;
    /// <summary>"Benim düzenim": kişinin sakladığı ana sayfa; saklanmadıysa null.</summary>
    public StartLayout? StartMine { get; set; }
    /// <summary>"Yeni" etiketleri: yeniliğin ilk görüldüğü an; kullanıldıysa en küçük tarih.</summary>
    public Dictionary<string, DateTime> StartNewSeen { get; set; } = new();
    /// <summary>Ana sayfadakilerin boyutu: "s", "m" ya da "l".</summary>
    public string StartSize { get; set; } = "m";
    /// <summary>Hazır manzaralar her gün sırayla değişsin (StartBackground == "wallpaper" iken).</summary>
    public bool StartWallpaperDaily { get; set; }
    /// <summary>Şehir Open-Meteo'ya gider; yalnızca kullanıcı basınca bağlanılır.</summary>
    public bool StartShowWeather { get; set; }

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
    /// Site izinleri: "camera", "microphone", "geolocation", "notifications", "downloads" (arka arkaya indirme) için "ask" (sor), "allow" ya da "block".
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

    /// <summary>Zorla koyu mod açılan siteler (ana bilgisayar adı).</summary>
    public List<string> ForceDarkHosts { get; set; } = new();

    /// <summary>JavaScript'i kapatılmış siteler (ana bilgisayar adı).</summary>
    public List<string> JsDisabledHosts { get; set; } = new();

    /// <summary>Açılır pencerelere (pop-up) izin verilmiş siteler (ana bilgisayar adı).</summary>
    public List<string> PopupAllowedHosts { get; set; } = new();

    private const string FileName = "settings.json";

    public static Prefs Load()
    {
        var prefs = AppData.Load<Prefs>(FileName);
        if (prefs.SettingsVersion < 2)
        {
            // 2. sürüm: Vetra kapanınca açık sekmeler varsayılan olarak geri gelir.
            prefs.StartupMode = "restore";
            prefs.SettingsVersion = 2;
        }
        if (prefs.SettingsVersion < 3)
        {
            // 3. sürüm: 5 dakika sonra uyutulan sekmeler her dönüşte baştan yükleniyordu; eski varsayılan yenisiyle değişir, seçilmiş süreler kalır.
            if (prefs.SleepTabsMinutes <= 5) prefs.SleepTabsMinutes = 120;
            prefs.SettingsVersion = 3;
            try { prefs.Save(); } catch { /* yazılamazsa bir sonraki açılışta yeniden denenir */ }
        }
        return prefs;
    }
    public void Save() => AppData.Save(FileName, this);

    /// <summary>Kalkan bu adreste kapalı mı? Kayıtlı site bütün alt alanlarını kapsar: "site.com" kapalıysa www.site.com ve haber.site.com da kapalıdır.</summary>
    public bool IsDisabledFor(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        foreach (var site in DisabledHosts)
            if (Covers(SiteScope(site), host)) return true;
        return false;
    }

    /// <summary>Kalkanı sitenin tamamında kapatır ya da açar. İstekler sürerken başka iş parçacıkları okuduğu için liste yerinde değiştirilmez.</summary>
    public void SetDisabledFor(string host, bool disabled)
    {
        if (disabled && IsDisabledFor(host)) return;
        var site = SiteScope(host);
        var list = DisabledHosts.Where(h => !Covers(SiteScope(h), host) && !(disabled && Covers(site, h))).ToList();
        if (disabled) list.Add(site);
        DisabledHosts = list;
    }

    private static bool Covers(string site, string host)
        => host.EndsWith(site, StringComparison.OrdinalIgnoreCase) && (host.Length == site.Length || host[host.Length - site.Length - 1] == '.');

    private static readonly string[] SameSitePrefixes = { "www.", "m.", "mobil.", "mobile.", "amp." };

    /// <summary>Sitenin kapsamı: aynı sitenin "www" ve mobil adresleri tek sitedir (www.site.com.tr ve m.site.com.tr → site.com.tr).</summary>
    public static string SiteScope(string host)
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        foreach (var prefix in SameSitePrefixes)
            if (host.StartsWith(prefix, StringComparison.Ordinal) && host.IndexOf('.', prefix.Length) > 0 && !ThirdParties.IsSharedSuffix(host[prefix.Length..]))
                return host[prefix.Length..];
        return host;
    }

    public bool IsForceDarkFor(string? host)
        => host is not null && ForceDarkHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    public void SetForceDarkFor(string host, bool enabled)
    {
        ForceDarkHosts.RemoveAll(h => h.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (enabled && ForceDarkHosts.Count < 500) ForceDarkHosts.Add(host.ToLowerInvariant());
    }

    public bool IsJsDisabledFor(string? host)
        => host is not null && JsDisabledHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    public void SetJsDisabledFor(string host, bool disabled)
    {
        JsDisabledHosts.RemoveAll(h => h.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (disabled && JsDisabledHosts.Count < 500) JsDisabledHosts.Add(host.ToLowerInvariant());
    }

    public bool IsPopupAllowedFor(string? host)
        => host is not null && PopupAllowedHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    public void SetPopupAllowedFor(string host, bool allowed)
    {
        PopupAllowedHosts.RemoveAll(h => h.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (allowed && PopupAllowedHosts.Count < 500) PopupAllowedHosts.Add(host.ToLowerInvariant());
    }

    public int EffectiveSleepMinutes() => SleepTabsMinutes <= 0 ? 120 : Math.Clamp(SleepTabsMinutes, 1, 1440);

    public static string? NormalizeSleepHost(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0 || text.Length > 2000) return null;
        string host;
        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                return null;
            host = u.Host;
        }
        else
        {
            var cut = text.IndexOfAny(new[] { '/', '?', '#' });
            host = cut >= 0 ? text[..cut] : text;
        }
        host = host.Trim().ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        if (host.Length == 0 || host.Length > 253 || host.Any(char.IsWhiteSpace)) return null;
        if (!host.Contains('.') && host != "localhost") return null;
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown) return null;
        return host;
    }

    public bool IsSleepExcludedFor(string? host)
    {
        var normalized = host?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized)) return false;
        return SleepExcludedHosts.Any(ex =>
            normalized.Equals(ex, StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith("." + ex, StringComparison.OrdinalIgnoreCase));
    }

    public bool SetSleepExcludedFor(string? input, bool excluded)
    {
        var host = NormalizeSleepHost(input);
        if (host is null) return false;
        SleepExcludedHosts.RemoveAll(h => h.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (excluded && SleepExcludedHosts.Count < 500)
            SleepExcludedHosts.Add(host);
        return true;
    }

    public double EffectiveDefaultZoom()
        => DefaultZoom is >= 0.5 and <= 2.0 ? Math.Round(DefaultZoom, 2) : 1.0;

    public double ZoomFor(string? host)
        => host is not null && SiteZoom.TryGetValue(host, out var z) && z is >= 0.25 and <= 5.0
            ? z
            : EffectiveDefaultZoom();
}

/// <summary>Ana sayfanın saklanan bir hâli ("Benim düzenim"): görünenler, arka plan ve biçimler. Notlar, kısayollar gibi içerik saklanmaz.</summary>
public sealed class StartLayout
{
    public List<string> On { get; set; } = new();
    public string Background { get; set; } = "gradient";
    public string Wallpaper { get; set; } = "";
    public bool Daily { get; set; }
    public bool AutoAccent { get; set; }
    public string BoxLook { get; set; } = "glass";
    public string TileShape { get; set; } = "soft";
    public bool TileLabels { get; set; } = true;
    public string ClockStyle { get; set; } = "thin";
    public string Size { get; set; } = "m";
    public List<string> BoxOrder { get; set; } = new();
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

/// <summary>Bir çalışma alanı tanımı (sekme havuzu).</summary>
public sealed class WorkspaceDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#7C9CFF";
}

/// <summary>Sağ kenar çubuğundaki bir web paneli.</summary>
public sealed class SidePanelItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}
