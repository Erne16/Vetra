using System.ComponentModel;
using Microsoft.Web.WebView2.Wpf;

namespace Vetra;

/// <summary>Bir sekme: başlık, kendi WebView2'si ve koruma durumu.</summary>
public sealed class BrowserTab : INotifyPropertyChanged
{
    private string _title = "Yeni sekme";

    public BrowserTab(WebView2 view) => View = view;

    public WebView2 View { get; }

    /// <summary>Sayfadan gelen kısayol mesajlarını doğrulayan, sekmeye özel gizli anahtar.</summary>
    public string Token { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Şu an yüklenen (ya da yüklenmekte olan) üst düzey sayfanın adresi; web olmayan sayfalarda null.</summary>
    public string? TopLevelUrl { get; set; }

    /// <summary>Bu sayfada engellenen istek sayısı.</summary>
    public int BlockedCount { get; set; }

    /// <summary>Üst düzey gezinmenin başladığı an (Stopwatch ticks); yalnızca ölçüm izi için.</summary>
    public long NavStartTicks { get; set; }

    /// <summary>Bu sayfanın yapmaya çalıştığı toplam istek sayısı (engellenenler dahil).</summary>
    public int TotalRequests { get; set; }

    /// <summary>HTTPS'ye yükseltilen gezinmenin hedefi ve özgün http adresi (başarısız olursa uyarı için).</summary>
    public string? UpgradeTarget { get; set; }
    public string? UpgradeOriginal { get; set; }

    /// <summary>HTTPS uyarı sayfası gösteriliyorsa, "HTTP ile devam et" düğmesinin gideceği adres.</summary>
    public string? FallbackHttpUrl { get; set; }

    /// <summary>Sayfa yükleniyor mu (yüklenme çubuğu ve yenile/durdur düğmesi için).</summary>
    public bool IsLoading { get; set; }

    /// <summary>Gezinme, adres temizleme/HTTPS yükseltme için iptal edilip yeniden başlatılıyor.</summary>
    public bool PendingRedirect { get; set; }

    private System.Windows.Media.ImageSource? _favicon;

    /// <summary>Sitenin simgesi; yoksa null (arayüzde küre simgesi gösterilir).</summary>
    public System.Windows.Media.ImageSource? Favicon
    {
        get => _favicon;
        set
        {
            if (ReferenceEquals(_favicon, value)) return;
            _favicon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Favicon)));
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
