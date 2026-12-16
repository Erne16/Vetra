using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Web.WebView2.Core;

namespace Vetra;

/// <summary>Diske yazılan indirme kaydı (yalnızca dosya adı, yeri, kaynağı ve durumu; dosyanın kendisi değil).</summary>
public sealed class DownloadRecord
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>"done", "canceled" ya da "failed".</summary>
    public string State { get; set; } = "done";
}

/// <summary>Bir indirme: bu oturumda canlı bir işlem ya da önceki oturumlardan kalan kayıt.</summary>
public sealed class DownloadItem : INotifyPropertyChanged
{
    private string _final = "";            // kayıt ya da bitmiş canlı indirme: done / canceled / failed
    private long _size;
    private DateTime _lastSample = DateTime.UtcNow;
    private long _lastBytes;
    private double _speed;                  // bayt/sn, yumuşatılmış

    /// <summary>Bu oturumda başlayan, canlı indirme. <paramref name="persist"/> false ise (gizli pencere) diske kaydedilmez.</summary>
    public DownloadItem(CoreWebView2DownloadOperation operation, bool persist)
    {
        Operation = operation;
        Persist = persist;
        Path = operation.ResultFilePath;
        Url = operation.Uri ?? "";
        Time = DateTime.Now;
        operation.BytesReceivedChanged += (_, _) => { Sample(); RaiseAll(); };
        operation.StateChanged += (_, _) => { CaptureFinal(); RaiseAll(); if (_final.Length > 0) DownloadsPanel.OnFinished(this); };
    }

    /// <summary>Önceki bir oturumdan kalan kayıt.</summary>
    public DownloadItem(DownloadRecord r)
    {
        Path = r.Path; Url = r.Url; Time = r.Time; _size = r.Size; _final = r.State; Persist = true;
    }

    public CoreWebView2DownloadOperation? Operation { get; }
    public bool Persist { get; }
    public string Path { get; }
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

    public bool IsLive => Operation is not null;
    private CoreWebView2DownloadState? State { get { try { return Operation?.State; } catch { return null; } } }
    public bool IsPaused { get { try { return Operation is { State: CoreWebView2DownloadState.Interrupted, InterruptReason: CoreWebView2DownloadInterruptReason.UserPaused }; } catch { return false; } } }
    public bool InProgress => State == CoreWebView2DownloadState.InProgress;
    /// <summary>İndirme sürüyor ya da duraklatılmış (henüz bitmemiş).</summary>
    public bool IsActive => InProgress || IsPaused;
    public bool IsDone => !IsActive && (_final == "done" || State == CoreWebView2DownloadState.Completed);
    public bool IsFailed => !IsActive && !IsDone;
    public bool FileExists { get { try { return File.Exists(Path); } catch { return false; } } }
    public bool CanResume { get { try { return Operation?.CanResume == true; } catch { return false; } } }

    public double Progress
    {
        get
        {
            try
            {
                if (IsDone) return 1;
                var total = Operation?.TotalBytesToReceive ?? 0;
                return total > 0 && Operation is not null ? (double)Operation.BytesReceived / total : 0;
            }
            catch { return 0; }
        }
    }

    public long SizeBytes
    {
        get { try { return Operation is not null ? (IsDone ? Operation.BytesReceived : (Operation.TotalBytesToReceive is > 0 ? (long)Operation.TotalBytesToReceive.Value : Operation.BytesReceived)) : _size; } catch { return _size; } }
    }

    /// <summary>Satırın ikinci satırı: sürerken "12 MB / 48 MB · 2 MB/sn · 17 sn kaldı", bitince boyut ve durum.</summary>
    public string Status
    {
        get
        {
            try
            {
                if (IsPaused) return Loc.Fmt("Duraklatıldı · {0}", Received());
                if (InProgress)
                {
                    var s = Received();
                    if (_speed > 1024) s += " · " + Loc.Fmt("{0}/sn", FormatSize((long)_speed));
                    var total = Operation!.TotalBytesToReceive ?? 0;
                    if (_speed > 1024 && total > 0)
                    {
                        var left = ((double)total - Operation.BytesReceived) / _speed;
                        s += " · " + Loc.Fmt("{0} kaldı", FormatDuration(left));
                    }
                    return s;
                }
                if (IsDone)
                    return FileExists ? FormatSize(SizeBytes) + " · " + Loc.T("Tamamlandı") : Loc.T("Dosya silinmiş ya da taşınmış");
                return _final == "canceled" || Operation?.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? Loc.T("İptal edildi") : Loc.T("Yarıda kaldı");
            }
            catch { return ""; }
        }
    }

    private string Received()
    {
        var recv = Operation?.BytesReceived ?? 0;
        return Operation?.TotalBytesToReceive is > 0
            ? $"{FormatSize(recv)} / {FormatSize((long)Operation.TotalBytesToReceive.Value)}"
            : FormatSize(recv);
    }

    private void Sample()
    {
        try
        {
            var now = DateTime.UtcNow;
            var dt = (now - _lastSample).TotalSeconds;
            if (dt < 0.5 || Operation is null) return;
            var bytes = Operation.BytesReceived;
            var inst = (bytes - _lastBytes) / dt;
            _speed = _speed <= 0 ? inst : _speed * 0.7 + inst * 0.3;
            _lastSample = now; _lastBytes = bytes;
        }
        catch { }
    }

    private void CaptureFinal()
    {
        try
        {
            switch (Operation?.State)
            {
                case CoreWebView2DownloadState.Completed: _final = "done"; _size = (long)(Operation.TotalBytesToReceive ?? (ulong)Operation.BytesReceived); break;
                case CoreWebView2DownloadState.Interrupted when Operation.InterruptReason != CoreWebView2DownloadInterruptReason.UserPaused:
                    _final = Operation.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "canceled" : "failed"; _size = Operation.BytesReceived; break;
                default: _final = ""; break;
            }
        }
        catch { }
    }

    public DownloadRecord ToRecord() => new() { Name = Name, Path = Path, Url = Url, Size = SizeBytes, Time = Time, State = IsDone ? "done" : (_final == "canceled" ? "canceled" : "failed") };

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

    /// <summary>Bir canlı indirme bitti: kayıt diske yazılır.</summary>
    public static void OnFinished(DownloadItem item) => Persist();

    public static void Persist()
    {
        try
        {
            var records = Items.Where(i => i.Persist && !i.IsActive).OrderByDescending(i => i.Time).Take(MaxRecords).Select(i => i.ToRecord()).ToList();
            AppData.Save(FileName, records);
        }
        catch { }
    }

    public static void Remove(DownloadItem item, bool deleteFile)
    {
        if (item.IsActive) { try { item.Operation?.Cancel(); } catch { } }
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
        var pause = IconBtn("IconPause", "Duraklat", () => { try { item.Operation?.Pause(); } catch { } });
        var resume = IconBtn("IconPlay", "Sürdür", () => { try { item.Operation?.Resume(); } catch { } });
        var cancel = IconBtn("IconClose", "İptal", () => { try { item.Operation?.Cancel(); } catch { } });
        var folder = IconBtn("IconFolder", "Klasörde göster", () => DownloadsPanel.OpenFolder(item.Path));
        var remove = IconBtn("IconTrash", "Listeden kaldır", () => DownloadsPanel.Remove(item, deleteFile: false));
        foreach (var b in new[] { pause, resume, cancel, folder, remove }) actions.Children.Add(b);
        grid.Children.Add(actions);

        void Update()
        {
            status.Text = item.Status;
            bar.Value = item.Progress;
            var active = item.IsActive;
            bar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            bar.IsIndeterminate = item.InProgress && (item.Operation?.TotalBytesToReceive ?? 0) == 0;
            pause.Visibility = item.InProgress ? Visibility.Visible : Visibility.Collapsed;
            resume.Visibility = item.IsPaused && item.CanResume ? Visibility.Visible : Visibility.Collapsed;
            cancel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            folder.Visibility = item.IsDone && item.FileExists ? Visibility.Visible : Visibility.Collapsed;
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
