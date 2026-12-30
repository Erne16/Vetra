using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Vetra.Cef;

namespace Vetra;

/// <summary>Diske yazılan indirme kaydı (yalnızca dosya adı, yeri, kaynağı ve durumu; dosyanın kendisi değil).</summary>
public sealed class DownloadRecord
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>"done", "canceled", "failed" ya da "paused" (yarım kaldı, sürdürülebilir).</summary>
    public string State { get; set; } = "done";
    /// <summary>Yarım kalan ("paused") indirmelerde toplam bayt; yoksa 0.</summary>
    public long Total { get; set; }
}

/// <summary>Web motorunun kendi indirmesini <see cref="ILiveDownload"/> olarak sarar.</summary>
public sealed class WebViewLive : ILiveDownload
{
    private readonly VetraDownloadOperation _op;
    public WebViewLive(VetraDownloadOperation op)
    {
        _op = op;
        op.BytesReceivedChanged += (_, _) => Changed?.Invoke();
        op.StateChanged += (_, _) => Changed?.Invoke();
    }
    public long BytesReceived { get { try { return _op.BytesReceived; } catch { return 0; } } }
    public long Total { get { try { return (long)(_op.TotalBytesToReceive ?? 0); } catch { return 0; } } }
    public LiveState State
    {
        get
        {
            try
            {
                return _op.State switch
                {
                    VetraDownloadState.Completed => LiveState.Completed,
                    VetraDownloadState.Interrupted => _op.InterruptReason switch
                    {
                        VetraDownloadInterruptReason.UserPaused => LiveState.Paused,
                        VetraDownloadInterruptReason.UserCanceled => LiveState.Canceled,
                        _ => LiveState.Failed,
                    },
                    _ => LiveState.InProgress,
                };
            }
            catch { return LiveState.Failed; }
        }
    }
    public bool CanResume { get { try { return _op.CanResume; } catch { return false; } } }
    public string? Error => null;
    /// <summary>Motorun yazdığı dosyanın yolu.</summary>
    public string FinalPath => _op.ResultFilePath;
    public void Pause() { try { _op.Pause(); } catch { } }
    public void Resume() { try { _op.Resume(); } catch { } }
    public void Cancel() { try { _op.Cancel(); } catch { } }
    public event Action? Changed;
}

/// <summary>Bir indirme: bu oturumda canlı bir işlem ya da önceki oturumlardan kalan kayıt.</summary>
public sealed class DownloadItem : INotifyPropertyChanged
{
    private string _final = "";            // kayıt ya da bitmiş indirme: done / canceled / failed / paused (yarım, sürdürülebilir)
    private long _size;
    private long _recordTotal;
    private DateTime _lastSample = DateTime.UtcNow;
    private long _lastBytes;
    private long _lastRaise;
    private LiveState _lastState = LiveState.InProgress;
    private double _speed;                  // bayt/sn, yumuşatılmış

    /// <summary>Bu oturumda başlayan, canlı indirme. <paramref name="persist"/> false ise (gizli pencere) diske kaydedilmez.</summary>
    public DownloadItem(ILiveDownload live, string path, string url, bool persist)
    {
        Persist = persist;
        Path = path;
        Url = url;
        Time = DateTime.Now;
        Attach(live);
    }

    /// <summary>Önceki bir oturumdan kalan kayıt.</summary>
    public DownloadItem(DownloadRecord r)
    {
        Path = r.Path; Url = r.Url; Time = r.Time; _size = r.Size; _recordTotal = r.Total; Persist = true;
        _final = r.State == "paused" && SegmentedDownload.HasPartial(r.Path) ? "paused" : (r.State == "paused" ? "failed" : r.State);
    }

    /// <summary>Canlı bir indirmeyi bu kayda bağlar (yeni indirme ya da yarım kalanın sürdürülmesi).</summary>
    public void Attach(ILiveDownload live)
    {
        Live = live;
        _final = "";
        _lastState = live.State;
        _lastBytes = live.BytesReceived;
        live.Changed += OnLiveChanged;
        RaiseAll();
    }

    private void OnLiveChanged()
    {
        var live = Live;
        if (live is null) return;
        Sample();
        var state = live.State;
        if (state != _lastState)
        {
            _lastState = state;
            CaptureFinal();
            RaiseAll();
            // Biten, iptal olan, duraklayan çok bağlantılı indirmeler kayda geçer (yarım kalan sürdürülebilsin).
            if (_final.Length > 0 || live is SegmentedDownload) DownloadsPanel.OnFinished(this);
            return;
        }
        // Veri parçası geldikçe arayüzü her seferinde yenilemek arayüz iş parçacığını boğar; saniyede en çok 4 kez yenilenir.
        var now = Environment.TickCount64;
        if (now - _lastRaise < 250) return;
        _lastRaise = now;
        RaiseAll();
    }

    public ILiveDownload? Live { get; private set; }
    public bool Persist { get; }
    public string Path { get; private set; }
    public string Url { get; }
    public DateTime Time { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Host
    {
        get
        {
            if (!Uri.TryCreate(Url, UriKind.Absolute, out var u)) return "";
            return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
        }
    }

    /// <summary>Çok bağlantılı (hızlandırılmış) indirme mi?</summary>
    public bool IsSegmented => Live is SegmentedDownload || _final == "paused";
    public bool IsLive => Live is not null;
    private LiveState? State => Live?.State;
    public bool IsPaused => Live is not null ? Live.State == LiveState.Paused : _final == "paused";
    public bool InProgress => State == LiveState.InProgress;
    /// <summary>İndirme sürüyor ya da duraklatılmış (henüz bitmemiş).</summary>
    public bool IsActive => InProgress || IsPaused;
    public bool IsDone => !IsActive && (_final == "done" || State == LiveState.Completed);
    public bool IsFailed => !IsActive && !IsDone;
    public bool FileExists { get { try { return File.Exists(Path); } catch { return false; } } }
    public bool CanResume => Live is not null ? Live.CanResume : _final == "paused";
    /// <summary>İptal edilmiş, yarıda kalmış ya da dosyası artık yerinde olmayan indirme aynı adresten yeniden başlatılabilir.</summary>
    public bool CanRetry => (IsFailed || IsDone && !FileExists) && (Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
    public bool HasUnknownTotal => InProgress && (Live?.Total ?? 0) == 0;

    private long Received => Live?.BytesReceived ?? _size;
    private long TotalBytes => Live is not null ? Live.Total : _recordTotal;

    public double Progress
    {
        get
        {
            if (IsDone) return 1;
            var total = TotalBytes;
            return total > 0 ? Math.Min(1, (double)Received / total) : 0;
        }
    }

    public long SizeBytes => IsDone ? (Live is { } l && l.BytesReceived > 0 ? l.BytesReceived : _size) : (TotalBytes > 0 ? TotalBytes : Received);

    /// <summary>Satırın ikinci satırı: sürerken "12 MB / 48 MB · saniyede 2 MB · 17 saniye kaldı", bitince boyut, olmadıysa sebebi.</summary>
    public string Status
    {
        get
        {
            try
            {
                if (IsPaused)
                {
                    var s = Loc.Fmt("Duraklatıldı · {0}", ReceivedText());
                    if (Live?.Error is { Length: > 0 } err) s += " · " + Loc.T(err);
                    return s;
                }
                if (InProgress)
                {
                    var s = ReceivedText();
                    if (_speed > 1024) s += " · " + Loc.Fmt("saniyede {0}", FormatSize((long)_speed));
                    var total = TotalBytes;
                    if (_speed > 1024 && total > 0)
                    {
                        var left = ((double)total - Received) / _speed;
                        s += " · " + Loc.Fmt("{0} kaldı", FormatDuration(left));
                    }
                    return s;
                }
                if (IsDone)
                    return FileExists ? FormatSize(SizeBytes) : Loc.T("Dosya silinmiş ya da taşınmış");
                if (Live?.Error is { Length: > 0 } e2) return Loc.T(e2);
                return _final == "canceled" || State == LiveState.Canceled ? Loc.T("İptal edildi") : Loc.T("Yarıda kaldı");
            }
            catch { return ""; }
        }
    }

    private string ReceivedText()
    {
        var total = TotalBytes;
        return total > 0 ? $"{FormatSize(Received)} / {FormatSize(total)}" : FormatSize(Received);
    }

    private void Sample()
    {
        try
        {
            var live = Live;
            var now = DateTime.UtcNow;
            var dt = (now - _lastSample).TotalSeconds;
            if (dt < 0.5 || live is null) return;
            var bytes = live.BytesReceived;
            var inst = (bytes - _lastBytes) / dt;
            _speed = _speed <= 0 ? inst : _speed * 0.7 + inst * 0.3;
            _lastSample = now; _lastBytes = bytes;
        }
        catch { }
    }

    private void CaptureFinal()
    {
        var live = Live;
        if (live is null) return;
        switch (live.State)
        {
            case LiveState.Completed:
                _final = "done"; _size = live.Total > 0 ? live.Total : live.BytesReceived;
                var written = live switch { SegmentedDownload s => s.FinalPath, WebViewLive w => w.FinalPath, _ => null };
                if (!string.IsNullOrEmpty(written)) Path = written;
                break;
            case LiveState.Canceled: _final = "canceled"; _size = live.BytesReceived; break;
            case LiveState.Failed: _final = "failed"; _size = live.BytesReceived; break;
            case LiveState.Paused: _final = live is SegmentedDownload ? "paused" : ""; _size = live.BytesReceived; _speed = 0; break;
            default: _final = ""; break;
        }
    }

    public DownloadRecord ToRecord()
    {
        var partial = Live is SegmentedDownload && !IsDone && State != LiveState.Canceled && State != LiveState.Failed || _final == "paused";
        return new()
        {
            Name = Name, Path = Path, Url = Url, Size = partial ? Received : SizeBytes, Total = TotalBytes, Time = Time,
            State = IsDone ? "done" : partial ? "paused" : (_final == "canceled" ? "canceled" : "failed"),
        };
    }

    // ---- Dosya türü (simge kutusu için)
    public string Ext { get { var e = System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant(); return e.Length == 0 ? "?" : (e.Length > 4 ? e[..4] : e); } }

    public string TileColorKey => Ext.ToLowerInvariant() switch
    {
        "pdf" or "doc" or "docx" or "xls" or "xlsx" or "ppt" or "pptx" or "txt" or "odt" or "rtf" or "csv" or "epub" => "#4C8BF5",
        "zip" or "rar" or "7z" or "tar" or "gz" or "iso" or "bz2" or "xz" => "#E0A23C",
        "exe" or "msi" or "bat" or "cmd" or "ps1" or "scr" or "msix" or "dll" or "jar" => "#E05A6D",
        "jpg" or "jpeg" or "png" or "gif" or "webp" or "bmp" or "svg" or "ico" or "avif" or "tif" => "#3FB97C",
        "mp4" or "mkv" or "avi" or "mov" or "webm" or "wmv" or "flv" => "#7C6BFF",
        "mp3" or "wav" or "flac" or "ogg" or "m4a" or "aac" => "#E070B0",
        _ => "#6B7280",
    };

    // ---- Biçimlendirme
    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B",
    };

    public static string FormatDuration(double seconds) => seconds switch
    {
        < 60 => Loc.Fmt("{0} saniye", (int)Math.Max(1, Math.Round(seconds))),
        < 3600 => Loc.Fmt("{0} dakika", (int)Math.Ceiling(seconds / 60)),
        _ => Loc.Fmt("{0} saat {1} dakika", (int)(seconds / 3600), (int)(seconds % 3600 / 60)),
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void RaiseAll() => Application.Current?.Dispatcher.BeginInvoke(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)));
}

/// <summary>İndirilen bir dosyayı açar; çalıştırılabilir ya da betik türündeyse önce sorar (varsayılan: Hayır).</summary>
public static class DownloadOpener
{
    public static void Open(Window? owner, string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            if (SafePaths.IsRisky(path))
            {
                var answer = Msg.Show(owner,
                    Loc.Fmt("“{0}” çalıştırılabilir bir dosya. Çalıştırırsanız bilgisayarınızda istediğini yapabilir.\n\n", System.IO.Path.GetFileName(path)) +
                    Loc.T("Yalnızca güvendiğiniz bir kaynaktan indirdiyseniz çalıştırın. Devam edilsin mi?"),
                    Loc.T("Dosya açılıyor"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { /* açılamadı */ }
    }
}

/// <summary>İndirme listesi (bellekte + downloads.json) ve araç çubuğundaki indirme paneli.</summary>
public static class DownloadsPanel
{
    private const string FileName = "downloads.json";
    private const int MaxRecords = 500;
    public static readonly ObservableCollection<DownloadItem> Items = new();
    private static bool _loaded;

    /// <summary>Önceki oturumların kayıtları bir kez yüklenir (en eski başta, yeni indirmeler sona eklenir).</summary>
    public static void LoadRecords()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var records = AppData.Load<List<DownloadRecord>>(FileName);
            foreach (var r in records.OrderBy(r => r.Time)) Items.Insert(Items.Count(i => !i.IsLive), new DownloadItem(r));
        }
        catch { }
    }

    /// <summary>Yarım kalan (önceki oturumdan) bir indirmeyi sürdürme isteği; MainWindow dinler (çerezleri o verir).</summary>
    public static Action<DownloadItem>? ResumeHandler;
    public static void ResumeRecord(DownloadItem item) => ResumeHandler?.Invoke(item);

    /// <summary>Olmayan ya da silinen bir indirmeyi aynı adresten baştan başlatma isteği; öndeki pencere karşılar.</summary>
    public static Action<DownloadItem>? RetryHandler;

    /// <summary>Bir canlı indirme bitti: kayıt diske yazılır.</summary>
    public static void OnFinished(DownloadItem item) => Persist();

    public static void Persist()
    {
        try
        {
            var records = Items.Where(i => i.Persist && (!i.IsActive || i.IsSegmented)).OrderByDescending(i => i.Time).Take(MaxRecords).Select(i => i.ToRecord()).ToList();
            AppData.Save(FileName, records);
        }
        catch { }
    }

    /// <summary>Kaydı listeden kaldırır. false: dosya silinemedi (başka bir program kullanıyor); kayıt da listede kalır.</summary>
    public static bool Remove(DownloadItem item, bool deleteFile)
    {
        if (deleteFile)
        {
            try { if (File.Exists(item.Path)) File.Delete(item.Path); }
            catch { return false; }
        }
        if (item.Live is { } live && item.IsActive) live.Cancel();
        if (item.Live is null && item.IsSegmented)
        {
            // Önceki oturumdan kalan yarım indirme: kısmi dosya ve kayıt silinir.
            try { File.Delete(SegmentedDownload.PartPath(item.Path)); } catch { }
            try { File.Delete(SegmentedDownload.MetaPath(item.Path)); } catch { }
        }
        Items.Remove(item);
        Persist();
        return true;
    }

    public static void ClearFinished()
    {
        foreach (var i in Items.Where(i => !i.IsActive).ToList()) Items.Remove(i);
        Persist();
    }

    public static void OpenFolder(string? file)
    {
        try
        {
            if (file is not null && File.Exists(file)) Process.Start("explorer.exe", $"/select,\"{file}\"");
            else
            {
                var dir = file is not null ? System.IO.Path.GetDirectoryName(file) : null;
                if (dir is null || !Directory.Exists(dir)) dir = KnownFolders.Downloads;
                Process.Start("explorer.exe", $"\"{dir}\"");
            }
        }
        catch { }
    }

    private static PopupWindow? _panel;

    /// <summary>Araç çubuğundaki indirme düğmesinin altında açılan panel: son indirmeler + "tümünü göster". Açıkken liste kendini yeniler.</summary>
    public static Task ShowAsync(Window owner, FrameworkElement anchor, Action openPage)
    {
        if (_panel is { IsVisible: true } open && ReferenceEquals(open.Owner, owner)) return Task.CompletedTask; // zaten açık: yeni indirme listeye eklendi
        Brush Res(string key) => (Brush)Application.Current.FindResource(key);
        PopupWindow popup = null!;
        var root = new StackPanel { Margin = new Thickness(0, 12, 0, 4) };

        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(16, 0, 10, 8) };
        header.Children.Add(new TextBlock { Text = Loc.T("İndirmeler"), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center });
        var clear = DownloadRow.TextBtn("Temizle", _ => ClearFinished());
        var folder = DownloadRow.TextBtn("Klasörü aç", _ => OpenFolder(Items.LastOrDefault()?.Path));
        foreach (var b in new[] { clear, folder }) { DockPanel.SetDock(b, Dock.Right); header.Children.Add(b); }
        root.Children.Add(header);

        var empty = new StackPanel { Margin = new Thickness(0, 22, 0, 22), HorizontalAlignment = HorizontalAlignment.Center };
        empty.Children.Add(new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource("IconDownload"), Fill = Res("FgDim"), Width = 32, Height = 32, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });
        empty.Children.Add(new TextBlock { Text = Loc.T("Henüz indirme yok."), Foreground = Res("FgMuted"), HorizontalAlignment = HorizontalAlignment.Center });
        root.Children.Add(empty);

        var list = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 430, Content = list };
        root.Children.Add(scroll);

        var footer = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        footer.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(0, 0, 0, 4) });
        var all = new Button { Style = (Style)Application.Current.FindResource("RowButton"), Margin = new Thickness(4, 0, 4, 0), Padding = new Thickness(12, 8, 12, 8), Foreground = Res("Fg"), Content = Loc.T("Tümünü göster") };
        all.Click += (_, _) => { popup.CloseOnce(); openPage(); };
        footer.Children.Add(all);
        root.Children.Add(footer);

        var rows = new Dictionary<DownloadItem, FrameworkElement>(); // satırlar yeniden kullanılır: açık doğrulama kutusu liste değişince kapanmasın
        void Fill()
        {
            var recent = Items.Reverse().Take(6).ToList();
            list.Children.Clear();
            foreach (var gone in rows.Keys.Except(recent).ToList()) rows.Remove(gone);
            foreach (var item in recent)
            {
                if (!rows.TryGetValue(item, out var row)) rows[item] = row = DownloadRow.Create(item, () => popup, showDay: true, () => popup.CloseOnce());
                list.Children.Add(row);
            }
            empty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            scroll.Visibility = footer.Visibility = clear.Visibility = recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        System.Collections.Specialized.NotifyCollectionChangedEventHandler changed = (_, _) => Fill();

        popup = new PopupWindow(owner, anchor, root, 420);
        Fill();
        Items.CollectionChanged += changed;
        _panel = popup;
        popup.Closed += (_, _) => { Items.CollectionChanged -= changed; if (ReferenceEquals(_panel, popup)) _panel = null; };
        return popup.ShowAsync();
    }
}

/// <summary>Bir indirme satırı (panelde ve indirmeler sayfasında aynı görünüm ve eylemler).</summary>
public static class DownloadRow
{
    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    internal static Button IconBtn(string iconKey, string tip, Action<Button> click)
    {
        var size = iconKey is "IconClose" or "IconUp" ? 11 : 14; // çizimi kutuyu tam doldurduğu için diğerlerinden büyük görünürdü
        var path = new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource(iconKey), Stretch = Stretch.Uniform, Width = size, Height = size };
        var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Width = 30, Height = 30, Margin = new Thickness(1, 0, 0, 0), ToolTip = Loc.T(tip), Content = path, Focusable = false };
        path.SetBinding(Shape.FillProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
        System.Windows.Automation.AutomationProperties.SetName(b, Loc.T(tip));
        b.Click += (_, e) => { e.Handled = true; click(b); };
        return b;
    }

    /// <summary>Ne yaptığı yazıyla okunan eylem düğmesi.</summary>
    internal static Button TextBtn(string label, Action<Button> click)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("TextButton"), Content = Loc.T(label), FontSize = 12.5, Padding = new Thickness(8, 4, 8, 4), Focusable = false };
        System.Windows.Automation.AutomationProperties.SetName(b, Loc.T(label));
        b.Click += (_, e) => { e.Handled = true; click(b); };
        return b;
    }

    /// <summary>"14:05"; gün başlığı olmayan listede (panel) "Dün 14:05" ya da "21 Ara".</summary>
    private static string When(DateTime time, bool showDay)
    {
        var t = time.ToLocalTime();
        var today = DateTime.Now.Date;
        if (!showDay || t.Date == today) return t.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (t.Date == today.AddDays(-1)) return Loc.T("Dün") + " " + t.ToString("HH:mm", CultureInfo.InvariantCulture);
        return t.ToString(t.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-US" : "tr-TR"));
    }

    /// <param name="showDay">Satırların üstünde tarih başlığı yoksa true: gün de satırda yazılır.</param>
    public static FrameworkElement Create(DownloadItem item, Func<Window?> owner, bool showDay = false, Action? closePopup = null)
    {
        var card = new Border { Background = Brushes.Transparent, CornerRadius = (CornerRadius)Application.Current.FindResource("ControlCornerRadius"), Padding = new Thickness(10, 9, 6, 9), Margin = new Thickness(4, 2, 4, 2), DataContext = item };
        card.MouseEnter += (_, _) => card.Background = Res("BgHover");
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        var stack = new StackPanel();
        var grid = new Grid { Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Dosyanın Windows'taki simgesi. Alınamazsa tür kutusu: rengin açık tonu zeminde, kendisi yazıda.
        var color = (Color)ColorConverter.ConvertFromString(item.TileColorKey);
        var ext = new TextBlock { Text = item.Ext, Foreground = new SolidColorBrush(color), FontSize = item.Ext.Length > 3 ? 10.5 : 11.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x2E, color.R, color.G, color.B)), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Child = ext };
        grid.Children.Add(tile);
        var picture = new Image { Width = 36, Height = 36, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var iconFor = ""; // simgesi gösterilen dosya; ilerleme güncellemeleri simgeyi yeniden almasın
        async void UpdateIcon()
        {
            var own = item.IsDone && ShellIcons.HasOwnIcon(item.Path) && item.FileExists;
            var key = item.Path + (own ? "|own" : "");
            if (key == iconFor) return;
            iconFor = key;
            Show(ShellIcons.ForType(item.Name));
            if (own && await ShellIcons.ForFileAsync(item.Path) is { } real && key == iconFor) Show(real);
        }
        void Show(ImageSource? image)
        {
            if (image is null) return;
            picture.Source = image;
            tile.Child = picture;
            tile.Background = Brushes.Transparent;
        }

        // Ad, durum, ilerleme
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        var name = new TextBlock { Text = item.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.Path };
        var status = new TextBlock { FontSize = 12, Foreground = Res("FgMuted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        var bar = new ProgressBar { Height = 3, Margin = new Thickness(0, 7, 0, 0), Maximum = 1, Foreground = Res("Accent"), Background = Res("BgPressed"), BorderThickness = new Thickness(0) };
        info.Children.Add(name); info.Children.Add(status); info.Children.Add(bar);
        grid.Children.Add(info);

        // Bütün eylemler sağ tık menüsünde; satırda yalnızca en sık gerekenler durur, "..." aynı menüyü açar.
        var menu = new ContextMenu();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        if (showDay) { actions.Margin = new Thickness(-8, 4, 0, 0); info.Children.Insert(2, actions); } // dar panel: eylemler adın altında
        else { Grid.SetColumn(actions, 2); grid.Children.Add(actions); }
        void Retry() { DownloadsPanel.RetryHandler?.Invoke(item); }
        var pause = TextBtn("Duraklat", _ => item.Live?.Pause());
        var resume = TextBtn("Sürdür", _ => { if (item.Live is { } l) l.Resume(); else DownloadsPanel.ResumeRecord(item); });
        var cancel = TextBtn("İptal et", _ => { if (item.Live is { } l) l.Cancel(); else DownloadsPanel.Remove(item, deleteFile: false); });
        var retry = TextBtn("Yeniden indir", _ => Retry());
        var folder = TextBtn("Klasörde göster", _ => DownloadsPanel.OpenFolder(item.Path));
        var more = IconBtn("IconMore", "Diğer işlemler", b => { menu.PlacementTarget = b; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; });
        foreach (var b in new[] { pause, resume, cancel, retry, folder, more }) actions.Children.Add(b);
        stack.Children.Add(grid);

        void Update()
        {
            static Visibility On(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
            var active = item.IsActive;
            var openable = item.IsDone && item.FileExists;
            var missing = item.IsDone && !openable; // açıklaması uzun: site adı yerine sığsın
            status.Text = active ? item.Status : string.Join(" · ", new[] { item.Status, missing ? "" : item.Host, When(item.Time, showDay) }.Where(t => t.Length > 0));
            bar.Value = item.Progress;
            bar.Visibility = On(active);
            bar.IsIndeterminate = item.HasUnknownTotal;
            pause.Visibility = On(item.InProgress);
            resume.Visibility = On(item.IsPaused && item.CanResume);
            cancel.Visibility = On(active);
            retry.Visibility = On(item.CanRetry);
            folder.Visibility = On(openable);
            more.Visibility = On(!active);
            card.Cursor = openable ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
            name.Text = item.Name; // aynı adda dosya varsa bitince "ad (1)" olabilir
            name.Foreground = Res(openable || active ? "Fg" : "FgMuted");
            tile.Opacity = openable || active ? 1 : 0.55;
            UpdateIcon();
        }
        PropertyChangedEventHandler changed = (_, _) => Update();
        card.Loaded += (_, _) => { item.PropertyChanged -= changed; item.PropertyChanged += changed; Update(); };
        card.Unloaded += (_, _) => item.PropertyChanged -= changed;
        Update();

        void OpenIt()
        {
            if (!item.IsDone || !item.FileExists) return;
            var window = owner() is PopupWindow panel ? panel.Owner : owner(); // panel birazdan kapanıyor: uyarı ana pencerenin önünde çıkmalı
            closePopup?.Invoke();
            DownloadOpener.Open(window, item.Path);
        }
        grid.MouseLeftButtonUp += (_, _) => OpenIt();

        FrameworkElement? hash = null;
        void ToggleHash()
        {
            if (hash is not null) { stack.Children.Remove(hash); hash = null; return; }
            hash = HashPanel(item, ToggleHash);
            stack.Children.Add(hash);
        }

        MenuItem Mi(string header, Action action, Func<bool>? enabled = null)
        {
            var mi = new MenuItem { Header = Loc.T(header), MinWidth = 190 };
            mi.Click += (_, _) => action();
            menu.Opened += (_, _) => mi.IsEnabled = enabled?.Invoke() ?? true;
            menu.Items.Add(mi);
            return mi;
        }
        Mi("Aç", OpenIt, () => item.IsDone && item.FileExists);
        Mi("Klasörde göster", () => DownloadsPanel.OpenFolder(item.Path));
        Mi("Yeniden indir", Retry, () => item.CanRetry);
        Mi("Bağlantıyı kopyala", () => { try { if (item.Url.Length > 0) Clipboard.SetText(item.Url); } catch { } }, () => item.Url.Length > 0);
        Mi("Dosya sağlam mı, denetle", ToggleHash, () => item.IsDone && item.FileExists);
        menu.Items.Add(new Separator());
        Mi("Listeden kaldır", () => DownloadsPanel.Remove(item, deleteFile: false), () => !item.IsActive);
        Mi("Dosyayı sil", () =>
        {
            var answer = Msg.Show(owner(), Loc.Fmt("“{0}” dosyası bilgisayarınızdan silinsin mi?", item.Name), "Dosyayı sil", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes && !DownloadsPanel.Remove(item, deleteFile: true))
                Msg.Show(owner(), Loc.T("Dosya silinemedi: başka bir program kullanıyor olabilir."), "Dosyayı sil", MessageBoxButton.OK, MessageBoxImage.Warning);
        }, () => item.IsDone && item.FileExists); // iptal edilen kaydın yolunda, sonradan inen aynı adlı başka bir dosya durabilir
        card.ContextMenu = menu;

        card.Child = stack;
        return card;
    }

    /// <summary>
    /// Satırın altında açılan doğrulama kutusu: dosyanın SHA-256 kodu ve sitede yazan kodla karşılaştırma. Ayrı pencere açılmaz.
    /// Panoda böyle bir kod varsa (sitede kopyalanmışsa) karşılaştırma kutusu onunla dolu gelir.
    /// </summary>
    private static FrameworkElement HashPanel(DownloadItem item, Action close)
    {
        var mono = new FontFamily("Consolas");
        var root = new StackPanel { Margin = new Thickness(0, 10, 4, 2), Cursor = System.Windows.Input.Cursors.Arrow };
        root.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(0, 0, 0, 10) });

        var head = new DockPanel { LastChildFill = true };
        var hide = IconBtn("IconUp", "Gizle", _ => close());
        DockPanel.SetDock(hide, Dock.Right);
        head.Children.Add(hide);
        head.Children.Add(new TextBlock { Text = Loc.T("Bazı siteler dosyanın yanına bir denetim kodu yazar. Aşağıdaki kod onunla aynıysa dosya eksiksiz inmiş ve değiştirilmemiştir."), Foreground = Res("FgMuted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(head);

        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var copy = new Button { Content = Loc.T("Kopyala"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(copy, Dock.Right);
        var actual = new TextBox { Text = Loc.T("Hesaplanıyor…"), IsReadOnly = true, FontFamily = mono, FontSize = 12, Padding = new Thickness(8, 5, 8, 5), TextWrapping = TextWrapping.Wrap };
        System.Windows.Automation.AutomationProperties.SetName(actual, Loc.T("Dosyanın denetim kodu"));
        row.Children.Add(copy); row.Children.Add(actual);
        root.Children.Add(row);

        root.Children.Add(new TextBlock { Text = Loc.T("Sitede yazan kod (isteğe bağlı)"), Foreground = Res("FgMuted"), FontSize = 12, Margin = new Thickness(0, 10, 0, 4) });
        var expected = new TextBox { FontFamily = mono, FontSize = 12, Padding = new Thickness(8, 5, 8, 5), TextWrapping = TextWrapping.Wrap };
        System.Windows.Automation.AutomationProperties.SetName(expected, Loc.T("Sitede yazan kod (isteğe bağlı)"));
        try { if (Clipboard.ContainsText() && Clipboard.GetText().Trim() is { Length: 64 } copied && copied.All(char.IsAsciiHexDigit)) expected.Text = copied; } catch { /* pano başka uygulamada açık */ }
        root.Children.Add(expected);
        var result = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        root.Children.Add(result);

        string? computed = null;
        void Check()
        {
            var typed = expected.Text.Trim();
            result.Visibility = computed is null || typed.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (computed is null) return;
            var same = Updater.CompareHash(computed, typed);
            result.Text = Loc.T(same ? "Eşleşti: dosya sağlam." : "Eşleşmedi: dosya bozuk, farklı ya da kod yanlış.");
            result.Foreground = Res(same ? "Accent" : "Danger");
        }
        expected.TextChanged += (_, _) => Check();
        copy.Click += (_, e) => { e.Handled = true; try { if (computed is not null) { Clipboard.SetText(computed); copy.Content = Loc.T("Kopyalandı"); } } catch { } };
        _ = ComputeAsync();
        return root;

        async Task ComputeAsync()
        {
            try
            {
                computed = await Task.Run(() => Updater.Sha256Hex(item.Path)); // büyük dosyada saniyeler sürebilir, arayüz beklemez
                actual.Text = computed;
                copy.IsEnabled = true;
                Check();
            }
            catch (Exception ex) { actual.Text = Loc.Fmt("Hesaplanamadı: {0}", ex.Message); }
        }
    }
}

/// <summary>Tarih grupları için ortak başlık metni (geçmiş ve indirmeler sayfası): Bugün, Dün, sonra "15 Aralık Pazartesi".</summary>
public static class DateGroups
{
    public static string Header(DateTime time, DateTime today)
    {
        var d = time.ToLocalTime().Date;
        if (d == today) return Loc.T("Bugün");
        if (d == today.AddDays(-1)) return Loc.T("Dün");
        var culture = CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-US" : "tr-TR");
        return d.ToString(d.Year == today.Year ? "d MMMM dddd" : "d MMMM yyyy", culture);
    }
}
