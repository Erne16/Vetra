using System.ComponentModel;
using Vetra.Cef;

namespace Vetra;

/// <summary>Bir sekme: başlık, kendi WebView2'si ve koruma durumu.</summary>
public sealed class BrowserTab : INotifyPropertyChanged
{
    private string _title = Loc.T("Yeni sekme");

    public BrowserTab(VetraWebView view) => View = view;

    public VetraWebView View { get; }

    /// <summary>İstek korumasının bağlandığı motor; uykudan uyanan sekmenin motoru yenidir.</summary>
    internal VetraWebCore? HookedCore { get; set; }

    /// <summary>Ayarlar, geçmiş gibi uygulamanın kendi sayfaları: doluysa sekme web sayfası yerine bunu gösterir (View hiç başlatılmaz).</summary>
    public System.Windows.FrameworkElement? Page { get; init; }

    /// <summary>Uygulama sayfasının anahtarı ("ayarlar", "gecmis" ...); aynı sayfa ikinci kez açılmasın diye.</summary>
    public string? InternalKey { get; init; }

    /// <summary>Sekmede yerel başlangıç sayfası gösteriliyor (ayarlar değişince yeniden çizilir).</summary>
    private bool _isStartPage;
    public bool IsStartPage
    {
        get => _isStartPage;
        set
        {
            if (_isStartPage == value) return;
            _isStartPage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Favicon)));
        }
    }

    /// <summary>Yeni sekme (ana sayfa) için Vetra'nın kendi simgesi; rengi temaya uyar.</summary>
    private static System.Windows.Media.ImageSource? VetraIcon => System.Windows.Application.Current?.TryFindResource("BrandLogo") as System.Windows.Media.ImageSource;

    /// <summary>Tema değişince ana sayfa sekmesinin simgesi yeniden okunur.</summary>
    public void RefreshThemeIcon() { if (_favicon is null && IsStartPage) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Favicon))); }

    /// <summary>Sekmeden en son ayrıldığınız an (uyutma sayacı için).</summary>
    public DateTime LastActiveUtc { get; set; } = DateTime.UtcNow;

    private bool _sleeping;
    /// <summary>Sekme uyutuldu (sayfa donduruldu, bellek geri verildi); seçilince kaldığı yerden devam eder.</summary>
    public bool IsSleeping { get => _sleeping; set { if (_sleeping == value) return; _sleeping = value; Raise(nameof(IsSleeping)); } }

    /// <summary>Oturum geri yüklenirken henüz web motoru başlatılmamış sekmenin adresi; sekme seçilince yüklenir (açılış hızlı olsun).</summary>
    public string? LazyUrl { get; set; }

    /// <summary>Uyutulurken sayfanın kaydırıldığı yer; uyanınca oraya dönülür.</summary>
    public int WakeScroll { get; set; }

    /// <summary>Bu sekmede korumalı yayın (DRM) uyarısı gösterilen site; aynı sitede yeniden gösterilmez.</summary>
    public string? DrmNotice { get; set; }

    /// <summary>Sayfanın bildirdiği dil (iki harf); hedef dilden farklıysa adres çubuğunda çeviri simgesi çıkar.</summary>
    public string? PageLanguage { get; set; }

    /// <summary>Sayfa içi çeviri bu belgede açık mı (gezinince sıfırlanır) ve hangi dile.</summary>
    public bool InPageTranslated { get; set; }
    public string? TranslatedTo { get; set; }

    private bool _pinned, _audible, _muted;

    /// <summary>Sabitlenmiş sekme: solda, yalnızca simgesiyle durur.</summary>
    public bool IsPinned { get => _pinned; set { if (_pinned == value) return; _pinned = value; Raise(nameof(IsPinned)); } }

    /// <summary>Sekmede ses çalıyor (başlıkta hoparlör simgesi).</summary>
    public bool IsAudible { get => _audible; set { if (_audible == value) return; _audible = value; Raise(nameof(IsAudible)); Raise(nameof(ShowAudio)); } }

    /// <summary>Sekmenin sesi kapatıldı.</summary>
    public bool IsMuted { get => _muted; set { if (_muted == value) return; _muted = value; Raise(nameof(IsMuted)); Raise(nameof(ShowAudio)); } }

    public bool ShowAudio => _audible || _muted;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Sayfadan gelen kısayol mesajlarını doğrulayan, sekmeye özel gizli anahtar.</summary>
    public string Token { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Yalnızca yerel başlangıç sayfasının kullanabileceği ayrı anahtar.</summary>
    public string StartToken { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Şu an yüklenen (ya da yüklenmekte olan) üst düzey sayfanın adresi; web olmayan sayfalarda null.</summary>
    private string? _topLevelUrl;
    public string? TopLevelUrl
    {
        get => _topLevelUrl;
        set
        {
            if (_topLevelUrl == value) return;
            _topLevelUrl = value;
            Raise(nameof(TopLevelUrl));
            Raise(nameof(HostLabel));
            Raise(nameof(TooltipText));
        }
    }

    public string HostLabel => Uri.TryCreate(_topLevelUrl, UriKind.Absolute, out var u) ? u.Host : "";

    /// <summary>Bu sayfada engellenen istek sayısı.</summary>
    public int BlockedCount { get; set; }

    /// <summary>Bu sayfanın istek attığı üçüncü taraf alan adları (kayıtlı alan adı → toplam, engellenen). Gezinince sıfırlanır.</summary>
    public Dictionary<string, (int Total, int Blocked)> ThirdParty { get; } = new();

    /// <summary>Üst düzey gezinmenin başladığı an (Stopwatch ticks); yalnızca ölçüm izi için.</summary>
    public long NavStartTicks { get; set; }

    /// <summary>Bu sayfanın yapmaya çalıştığı toplam istek sayısı (engellenenler dahil).</summary>
    public int TotalRequests { get; set; }

    /// <summary>HTTPS'ye yükseltilen gezinmenin hedefi ve özgün http adresi (başarısız olursa uyarı için).</summary>
    public string? UpgradeTarget { get; set; }
    public string? UpgradeOriginal { get; set; }

    /// <summary>HTTPS uyarı sayfası gösteriliyorsa, "HTTP ile devam et" düğmesinin gideceği adres.</summary>
    public string? FallbackHttpUrl { get; set; }

    /// <summary>Oltalama/zararlı site uyarısı gösteriliyorsa engellenen adres.</summary>
    public string? PhishingBlockedUrl { get; set; }

    public readonly SemaphoreSlim ProtectionGate = new(1, 1);
    /// <summary>Bu sekmede etkin olan koruma betiği ve motordaki kimliği (değişince eskisini kaldırmak için).</summary>
    public string? ProtectionScriptId { get; set; }
    /// <summary>Ana sayfada şu an duran fotoğraf: değişmediyse canlı güncellemede yeniden gönderilmez (birkaç yüz KB).</summary>
    public string? StartPhotoKey { get; set; }
    /// <summary>Giriş kutularını izleyen betik; Vetra'nın şifreleri kapalıysa null.</summary>
    public string? VaultScriptId { get; set; }
    public string? ProtectionScript { get; set; }

    /// <summary>Sayfa yükleniyor mu (yüklenme çubuğu ve yenile/durdur düğmesi için).</summary>
    public bool IsLoading { get; set; }

    /// <summary>Gezinme, adres temizleme/HTTPS yükseltme için iptal edilip yeniden başlatılıyor.</summary>
    public bool PendingRedirect { get; set; }

    private System.Windows.Media.ImageSource? _favicon;

    /// <summary>Sitenin simgesi; yoksa null (arayüzde küre simgesi gösterilir).</summary>
    public System.Windows.Media.ImageSource? Favicon
    {
        get => _favicon ?? (IsStartPage ? VetraIcon : null);
        set
        {
            if (ReferenceEquals(_favicon, value)) return;
            _favicon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Favicon)));
        }
    }

    private System.Windows.Media.ImageSource? _preview;

    /// <summary>Sekme önizleme kartında gösterilen küçük sayfa görüntüsü.</summary>
    public System.Windows.Media.ImageSource? Preview
    {
        get => _preview;
        set
        {
            if (ReferenceEquals(_preview, value)) return;
            _preview = value;
            Raise(nameof(Preview));
        }
    }

    public DateTime LastPreviewUtc { get; set; }

    /// <summary>Tek kullanımlık sekme: kendine ait, yalnızca bellekte tutulan ayrı bir profili vardır; geçmişe, oturuma ve "kapatılan sekmeler"e yazılmaz.</summary>
    public bool IsDisposable { get; set; }

    /// <summary>Bölünmüş ekranda yan yana gösterilen eş sekme (karşılıklı). Null = bölünmemiş.</summary>
    public BrowserTab? SplitPartner { get; set; }

    /// <summary>Konteyner sekmesi: adlı, kalıcı ve diğerlerinden yalıtılmış bir profil (ör. "İş", "Banka"). Null = normal sekme.</summary>
    public string? ContainerName { get; set; }

    /// <summary>Geçmişe, oturum geri yüklemeye ve kapatılan sekmeler listesine yazılmayan sekme.</summary>
    public bool NoTrace => IsDisposable || ContainerName is not null;
    public string? DisposableProfile { get; set; }

    /// <summary>Sekme çubuğunda gösterilen ad (tek kullanımlıkta işaretli).</summary>
    public string DisplayTitle => IsDisposable ? "◐ " + _title : ContainerName is not null ? "◆ " + ContainerName + " · " + _title : _title;

    public static readonly (string Name, string Hex)[] GroupColors =
    {
        ("Mavi", "#4C8BF5"),
        ("Mor", "#A16BFF"),
        ("Yeşil", "#3FB97C"),
        ("Turuncu", "#F09436"),
        ("Kırmızı", "#E55353"),
        ("Pembe", "#E36BAE"),
    };

    private string? _groupName;
    private string? _groupColor;
    private string? _groupBadge;
    private bool _isHiddenByGroup;
    private string _workspace = "default";
    private bool _isHiddenByWorkspace;
    private System.Windows.Media.Brush? _groupBrush;

    /// <summary>Bu sekmenin ait olduğu çalışma alanı kimliği ("default", "work", ...).</summary>
    public string Workspace
    {
        get => _workspace;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? "default" : value;
            if (_workspace == normalized) return;
            _workspace = normalized;
            Raise(nameof(Workspace));
        }
    }

    /// <summary>Başka bir çalışma alanına ait olduğu için şeritte gizlenip gizlenmediği.</summary>
    public bool IsHiddenByWorkspace
    {
        get => _isHiddenByWorkspace;
        set
        {
            if (_isHiddenByWorkspace == value) return;
            _isHiddenByWorkspace = value;
            Raise(nameof(IsHiddenByWorkspace));
            Raise(nameof(IsHiddenInStrip));
        }
    }

    /// <summary>Grup daraltması veya çalışma alanı filtresi yüzünden sekme şeridinde gizli.</summary>
    public bool IsHiddenInStrip => _isHiddenByGroup || _isHiddenByWorkspace;

    /// <summary>Bu sekmede etkin olan fare hareketleri betiğinin kimliği (kapatıldığında kaldırmak için).</summary>
    public string? GestureScriptId { get; set; }

    public string? GroupName
    {
        get => _groupName;
        set
        {
            if (_groupName == value) return;
            _groupName = value;
            Raise(nameof(GroupName));
            Raise(nameof(HasGroup));
            Raise(nameof(GroupBrush));
            Raise(nameof(TooltipText));
        }
    }

    public string? GroupColor
    {
        get => _groupColor;
        set
        {
            if (_groupColor == value) return;
            _groupColor = value;
            _groupBrush = ParseGroupBrush(value);
            Raise(nameof(GroupColor));
            Raise(nameof(GroupBrush));
        }
    }

    /// <summary>Grup başındaki sekmede gösterilen etiket (ör. "İş (3)" veya "▸ İş (3)").</summary>
    public string? GroupBadge
    {
        get => _groupBadge;
        set
        {
            if (_groupBadge == value) return;
            _groupBadge = value;
            Raise(nameof(GroupBadge));
            Raise(nameof(HasGroupBadge));
        }
    }

    public bool HasGroupBadge => !string.IsNullOrEmpty(_groupBadge);

    /// <summary>Daraltılmış gruptaki etkin olmayan sekmeler şeritte gizlenir.</summary>
    public bool IsHiddenByGroup
    {
        get => _isHiddenByGroup;
        set
        {
            if (_isHiddenByGroup == value) return;
            _isHiddenByGroup = value;
            Raise(nameof(IsHiddenByGroup));
            Raise(nameof(IsHiddenInStrip));
        }
    }

    public string TooltipText
    {
        get
        {
            var s = DisplayTitle;
            if (!string.IsNullOrEmpty(_topLevelUrl)) s += "\n" + _topLevelUrl;
            if (HasGroup) s += "\n[" + _groupName + "]";
            return s;
        }
    }

    public bool HasGroup => !string.IsNullOrEmpty(_groupName);
    public System.Windows.Media.Brush? GroupBrush => HasGroup ? (_groupBrush ??= ParseGroupBrush(_groupColor ?? GroupColors[0].Hex)) : null;

    private static System.Windows.Media.Brush? ParseGroupBrush(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try
        {
            var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            var b = new System.Windows.Media.SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayTitle)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TooltipText)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
