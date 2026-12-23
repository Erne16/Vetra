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

    /// <summary>Satırın ikinci satırı: sürerken "12 MB / 48 MB · 2 MB/sn · 17 sn kaldı", bitince boyut ve durum.</summary>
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
                    if (Live is SegmentedDownload { Connections: var c }) s += " · " + Loc.Fmt("{0} bağlantı", c);
                    if (_speed > 1024) s += " · " + Loc.Fmt("{0}/sn", FormatSize((long)_speed));
                    var total = TotalBytes;
                    if (_speed > 1024 && total > 0)
                    {
                        var left = ((double)total - Received) / _speed;
                        s += " · " + Loc.Fmt("{0} kaldı", FormatDuration(left));
                    }
                    return s;
                }
                if (IsDone)
                    return FileExists ? FormatSize(SizeBytes) + " · " + Loc.T("Tamamlandı") : Loc.T("Dosya silinmiş ya da taşınmış");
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
                if (live is SegmentedDownload { FinalPath: { } fp } && !string.Equals(fp, Path, StringComparison.OrdinalIgnoreCase)) { Path = fp; }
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
        < 60 => Loc.Fmt("{0} sn", (int)Math.Max(1, Math.Round(seconds))),
        < 3600 => Loc.Fmt("{0} dk", (int)Math.Ceiling(seconds / 60)),
        _ => Loc.Fmt("{0} sa {1} dk", (int)(seconds / 3600), (int)(seconds % 3600 / 60)),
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

    public static void Remove(DownloadItem item, bool deleteFile)
    {
        if (item.Live is { } live && item.IsActive) live.Cancel();
        if (item.Live is null && item.IsSegmented)
        {
            // Önceki oturumdan kalan yarım indirme: kısmi dosya ve kayıt silinir.
            try { File.Delete(SegmentedDownload.PartPath(item.Path)); } catch { }
            try { File.Delete(SegmentedDownload.MetaPath(item.Path)); } catch { }
        }
        if (deleteFile) { try { if (File.Exists(item.Path)) File.Delete(item.Path); } catch { } }
        Items.Remove(item);
        Persist();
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
                if (dir is null || !Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + System.IO.Path.DirectorySeparatorChar + "Downloads";
                Process.Start("explorer.exe", $"\"{dir}\"");
            }
        }
        catch { }
    }

    /// <summary>Araç çubuğundaki indirme düğmesinin altında açılan panel: son indirmeler + "tümünü göster".</summary>
    public static Task ShowAsync(Window owner, FrameworkElement anchor, Action openPage)
    {
        Brush Res(string key) => (Brush)Application.Current.FindResource(key);
        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };

        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(2, 0, 0, 10) };
        header.Children.Add(new TextBlock { Text = Loc.T("İndirmeler"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center });
        var all = new Button { Content = Loc.T("Tümünü göster"), Padding = new Thickness(12, 5, 12, 5) };
        DockPanel.SetDock(all, Dock.Right);
        all.Click += (_, _) => { popup?.CloseOnce(); openPage(); };
        header.Children.Add(all);
        root.Children.Add(header);

        var recent = Items.Reverse().Take(6).ToList();
        if (recent.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 22, 0, 22), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource("IconDownload"), Fill = Res("FgDim"), Width = 32, Height = 32, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });
            empty.Children.Add(new TextBlock { Text = Loc.T("Henüz indirme yok."), Foreground = Res("FgMuted"), HorizontalAlignment = HorizontalAlignment.Center });
            root.Children.Add(empty);
        }
        else
        {
            var list = new StackPanel();
            foreach (var item in recent) list.Children.Add(DownloadRow.Create(item, () => Window.GetWindow(list), Res("BgField"), () => popup?.CloseOnce()));
            root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420, Content = list });

            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 0) };
            var folder = new Button { Content = Loc.T("Klasörü aç"), Padding = new Thickness(12, 5, 12, 5) };
            folder.Click += (_, _) => OpenFolder(Items.LastOrDefault()?.Path);
            footer.Children.Add(folder);
            var clear = new Button { Content = Loc.T("Listeyi temizle"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0) };
            clear.Click += (_, _) => { ClearFinished(); popup?.CloseOnce(); };
            footer.Children.Add(clear);
            root.Children.Add(footer);
        }
        popup = new PopupWindow(owner, anchor, root, 480);
        return popup.ShowAsync();
    }
}

/// <summary>Bir indirme satırı (panelde ve indirmeler sayfasında aynı görünüm ve eylemler).</summary>
public static class DownloadRow
{
    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static Button IconBtn(string iconKey, string tip, Action click)
    {
        var path = new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource(iconKey), Stretch = Stretch.Uniform, Width = 15, Height = 15 };
        var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Width = 30, Height = 30, Margin = new Thickness(1, 0, 0, 0), ToolTip = Loc.T(tip), Content = path, Focusable = false };
        path.SetBinding(Shape.FillProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
        System.Windows.Automation.AutomationProperties.SetName(b, Loc.T(tip));
        b.Click += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    public static FrameworkElement Create(DownloadItem item, Func<Window?> owner, Brush background, Action? closePopup = null)
    {
        var card = new Border { Background = background, BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 10, 10), Margin = new Thickness(0, 0, 0, 6), DataContext = item };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Dosya türü kutusu
        var tileBrush = (Brush)new BrushConverter().ConvertFromString(item.TileColorKey)!;
        var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(9), Background = tileBrush, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = item.Ext, Foreground = Brushes.White, FontSize = item.Ext.Length > 3 ? 10.5 : 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        grid.Children.Add(tile);

        // Ad, durum, ilerleme
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        var name = new TextBlock { Text = item.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.Path };
        var status = new TextBlock { FontSize = 12, Foreground = Res("FgMuted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 7, 0, 0), Maximum = 1, Foreground = Res("Accent"), Background = Res("BgPressed"), BorderThickness = new Thickness(0) };
        info.Children.Add(name); info.Children.Add(status); info.Children.Add(bar);
        grid.Children.Add(info);

        // Eylem düğmeleri
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(actions, 2);
        var pause = IconBtn("IconPause", "Duraklat", () => item.Live?.Pause());
        var resume = IconBtn("IconPlay", "Sürdür", () => { if (item.Live is { } l) l.Resume(); else DownloadsPanel.ResumeRecord(item); });
        var cancel = IconBtn("IconClose", "İptal", () => { if (item.Live is { } l) l.Cancel(); else DownloadsPanel.Remove(item, deleteFile: false); });
        var folder = IconBtn("IconFolder", "Klasörde göster", () => DownloadsPanel.OpenFolder(item.Path));
        var verify = IconBtn("IconShield", "SHA-256 doğrula", () => ShowHashDialog(owner(), item));
        var remove = IconBtn("IconTrash", "Listeden kaldır", () => DownloadsPanel.Remove(item, deleteFile: false));
        foreach (var b in new[] { pause, resume, cancel, verify, folder, remove }) actions.Children.Add(b);
        grid.Children.Add(actions);

        void Update()
        {
            status.Text = item.Status;
            bar.Value = item.Progress;
            var active = item.IsActive;
            bar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            bar.IsIndeterminate = item.HasUnknownTotal;
            pause.Visibility = item.InProgress ? Visibility.Visible : Visibility.Collapsed;
            resume.Visibility = item.IsPaused && item.CanResume ? Visibility.Visible : Visibility.Collapsed;
            cancel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            folder.Visibility = item.IsDone && item.FileExists ? Visibility.Visible : Visibility.Collapsed;
            verify.Visibility = item.IsDone && item.FileExists ? Visibility.Visible : Visibility.Collapsed;
            remove.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            var openable = item.IsDone && item.FileExists;
            card.Cursor = openable ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
            name.Foreground = Res(item.IsFailed ? "FgMuted" : "Fg");
        }
        PropertyChangedEventHandler changed = (_, _) => Update();
        item.PropertyChanged += changed;
        card.Unloaded += (_, _) => item.PropertyChanged -= changed;
        Update();

        void OpenIt() { if (item.IsDone && item.FileExists) { closePopup?.Invoke(); DownloadOpener.Open(owner(), item.Path); } }
        card.MouseLeftButtonUp += (_, _) => OpenIt();

        // Sağ tık menüsü
        var menu = new ContextMenu();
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
        Mi("SHA-256 doğrula…", () => ShowHashDialog(owner(), item), () => item.IsDone && item.FileExists);
        Mi("Bağlantıyı kopyala", () => { try { if (item.Url.Length > 0) Clipboard.SetText(item.Url); } catch { } }, () => item.Url.Length > 0);
        menu.Items.Add(new Separator());
        Mi("Listeden kaldır", () => DownloadsPanel.Remove(item, deleteFile: false), () => !item.IsActive);
        Mi("Dosyayı sil", () =>
        {
            var answer = Msg.Show(owner(), Loc.Fmt("“{0}” dosyası bilgisayarınızdan silinsin mi?", item.Name), "Dosyayı sil", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) DownloadsPanel.Remove(item, deleteFile: true);
        }, () => item.FileExists && !item.IsActive);
        card.ContextMenu = menu;

        card.Child = grid;
        return card;
    }

    private static void ShowHashDialog(Window? owner, DownloadItem item)
    {
        if (!item.FileExists) return;
        var win = new Window
        {
            Title = Loc.T("SHA-256 doğrula"),
            Width = 540, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)Application.Current.FindResource("AppWindow"),
        };
        if (owner is not null && owner.IsVisible) win.Owner = owner;

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = item.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(new TextBlock { Text = Loc.T("Hesaplanan SHA-256 özeti"), Foreground = Res("FgMuted"), FontSize = 12, Margin = new Thickness(0, 12, 0, 4) });

        var row = new DockPanel();
        var copyBtn = new Button { Content = Loc.T("Kopyala"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        DockPanel.SetDock(copyBtn, Dock.Right);
        var actualBox = new TextBox { Text = Loc.T("Hesaplanıyor…"), IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, Padding = new Thickness(8, 6, 8, 6) };
        row.Children.Add(copyBtn);
        row.Children.Add(actualBox);
        root.Children.Add(row);

        root.Children.Add(new TextBlock { Text = Loc.T("Beklenen SHA-256 (isteğe bağlı)"), Foreground = Res("FgMuted"), FontSize = 12, Margin = new Thickness(0, 12, 0, 4) });
        var expectedBox = new TextBox { FontFamily = new FontFamily("Consolas"), FontSize = 12, Padding = new Thickness(8, 6, 8, 6) };
        root.Children.Add(expectedBox);

        var status = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = Res("FgMuted") };
        root.Children.Add(status);

        var close = new Button { Content = Loc.T("Kapat"), IsCancel = true, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => win.Close();
        root.Children.Add(close);
        win.Content = root;

        string? computed = null;
        void Check()
        {
            var inp = expectedBox.Text.Trim();
            if (computed is null || inp.Length == 0) { status.Text = ""; return; }
            if (Updater.CompareHash(computed, inp))
            {
                status.Text = Loc.T("Eşleşti — dosya sağlam.");
                status.Foreground = Res("Accent");
            }
            else
            {
                status.Text = Loc.T("Uyuşmuyor — dosya farklı veya bozuk olabilir.");
                status.Foreground = Res("Danger");
            }
        }
        expectedBox.TextChanged += (_, _) => Check();
        copyBtn.Click += (_, _) => { try { if (computed is not null) Clipboard.SetText(computed); } catch { } };

        win.Loaded += async (_, _) =>
        {
            try
            {
                computed = await Task.Run(() => Updater.Sha256Hex(item.Path));
                actualBox.Text = computed;
                copyBtn.IsEnabled = true;
                Check();
            }
            catch (Exception ex)
            {
                actualBox.Text = Loc.Fmt("Hesaplanamadı: {0}", ex.Message);
            }
        };
        win.ShowDialog();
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
