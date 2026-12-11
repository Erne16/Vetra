using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace Vetra;

/// <summary>Bu oturumdaki bir indirme (yalnızca bellekte; diske indirme geçmişi yazılmaz).</summary>
public sealed class DownloadItem : INotifyPropertyChanged
{
    public DownloadItem(CoreWebView2DownloadOperation operation)
    {
        Operation = operation;
        Path = operation.ResultFilePath;
        operation.BytesReceivedChanged += (_, _) => Raise(nameof(Progress));
        operation.StateChanged += (_, _) => { Raise(nameof(Progress)); Raise(nameof(Status)); };
    }

    public CoreWebView2DownloadOperation Operation { get; }
    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);

    public double Progress
    {
        get
        {
            try
            {
                if (Operation.State == CoreWebView2DownloadState.Completed) return 1;
                var total = Operation.TotalBytesToReceive ?? 0;
                return total > 0 ? (double)Operation.BytesReceived / total : 0;
            }
            catch { return 0; }
        }
    }

    public string Status
    {
        get
        {
            try
            {
                return Operation.State switch
                {
                    CoreWebView2DownloadState.Completed => "Tamamlandı",
                    CoreWebView2DownloadState.Interrupted => Operation.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "İptal edildi" : "Yarıda kaldı",
                    _ => Operation.TotalBytesToReceive is > 0
                        ? $"{Size(Operation.BytesReceived)} / {Size((long)Operation.TotalBytesToReceive.Value)}"
                        : Size(Operation.BytesReceived),
                };
            }
            catch { return ""; }
        }
    }

    public bool InProgress { get { try { return Operation.State == CoreWebView2DownloadState.InProgress; } catch { return false; } } }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B",
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => Application.Current?.Dispatcher.BeginInvoke(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)));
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

/// <summary>İndirmeler paneli (araç çubuğundaki indirme düğmesinin altında açılır).</summary>
public static class DownloadsPanel
{
    public static readonly ObservableCollection<DownloadItem> Items = new();

    public static Task ShowAsync(Window owner, FrameworkElement anchor)
    {
        Brush Res(string key) => (Brush)Application.Current.FindResource(key);
        var root = new StackPanel { Margin = new Thickness(16) };
        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = Loc.T("İndirmeler"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        var folder = new Button { Content = Loc.T("Klasörü aç"), Padding = new Thickness(12, 5, 12, 5) };
        DockPanel.SetDock(folder, Dock.Right);
        folder.Click += (_, _) => OpenFolder(Items.LastOrDefault()?.Path);
        header.Children.Add(folder);
        root.Children.Add(header);

        if (Items.Count == 0)
            root.Children.Add(new TextBlock { Text = Loc.T("Bu oturumda indirme yok."), Foreground = Res("FgMuted") });

        foreach (var item in Items.Reverse().Take(8))
        {
            var row = new Border { Background = Res("BgField"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 6), DataContext = item };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = item.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Res("Fg") });
            var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 7, 0, 5), Maximum = 1, Foreground = Res("Accent"), Background = Res("BgPressed"), BorderThickness = new Thickness(0) };
            bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new System.Windows.Data.Binding(nameof(DownloadItem.Progress)) { Mode = System.Windows.Data.BindingMode.OneWay });
            stack.Children.Add(bar);
            var line = new DockPanel { LastChildFill = false };
            var status = new TextBlock { FontSize = 12, Foreground = Res("FgMuted"), VerticalAlignment = VerticalAlignment.Center };
            status.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(DownloadItem.Status)) { Mode = System.Windows.Data.BindingMode.OneWay });
            line.Children.Add(status);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Right);
            var open = new Button { Content = "Aç", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            open.Click += (_, _) => DownloadOpener.Open(Window.GetWindow(open), item.Path);
            var show = new Button { Content = Loc.T("Klasörde göster"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            show.Click += (_, _) => OpenFolder(item.Path);
            var cancel = new Button { Content = Loc.T("İptal"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0), Visibility = item.InProgress ? Visibility.Visible : Visibility.Collapsed };
            cancel.Click += (_, _) => { try { item.Operation.Cancel(); } catch { } cancel.Visibility = Visibility.Collapsed; };
            var pause = new Button { Content = item.Operation.State == CoreWebView2DownloadState.InProgress && item.Operation.CanResume ? "Duraklat" : "Sürdür", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0), Visibility = item.InProgress || item.Operation.CanResume ? Visibility.Visible : Visibility.Collapsed };
            pause.Click += (_, _) =>
            {
                try
                {
                    if (item.InProgress) { item.Operation.Pause(); pause.Content = Loc.T("Sürdür"); }
                    else if (item.Operation.CanResume) { item.Operation.Resume(); pause.Content = "Duraklat"; }
                }
                catch { }
            };
            buttons.Children.Add(pause); buttons.Children.Add(cancel); buttons.Children.Add(open); buttons.Children.Add(show);
            line.Children.Add(buttons);
            stack.Children.Add(line);
            row.Child = stack;
            root.Children.Add(row);
        }
        return new PopupWindow(owner, anchor, root, 440).ShowAsync();
    }

    private static void OpenFolder(string? file)
    {
        try
        {
            if (file is not null && File.Exists(file)) Process.Start("explorer.exe", $"/select,\"{file}\"");
            else
            {
                var dir = file is not null ? System.IO.Path.GetDirectoryName(file) : null;
                dir ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + System.IO.Path.DirectorySeparatorChar + "Downloads";
                Process.Start("explorer.exe", $"\"{dir}\"");
            }
        }
        catch { }
    }
}
