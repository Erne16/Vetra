using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>Okuma listesi ve yerel çevrimdışı sayfa arşivi (vetra://okuma-listesi).</summary>
public partial class MainWindow
{
    private async Task AddToReadingListAsync(bool saveOffline = true)
    {
        if (Current is not { } tab || CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var url = core.Source;
        var title = string.IsNullOrWhiteSpace(tab.Title) ? url : tab.Title;
        var item = AppState.ReadingList.Add(url, title);

        if (saveOffline)
        {
            try
            {
                await core.ExecuteScriptAsync(ReadabilitySource());
                var raw = await core.ExecuteScriptAsync(
                    "(function(){try{if(typeof Readability==='undefined')return null;var a=new Readability(document.cloneNode(true)).parse();" +
                    "return a&&a.content?JSON.stringify({t:a.title||'',b:a.byline||'',h:a.content,l:a.lang||''}):null}catch(e){return null}})()");
                if (raw is not null and not "null")
                {
                    var json = JsonSerializer.Deserialize<string>(raw);
                    using var doc = JsonDocument.Parse(json!);
                    var t = doc.RootElement.GetProperty("t").GetString() ?? title;
                    var b = doc.RootElement.GetProperty("b").GetString() ?? "";
                    var h = doc.RootElement.GetProperty("h").GetString() ?? "";
                    var l = doc.RootElement.GetProperty("l").GetString() ?? "";
                    if (h.Length > 1_500_000) h = h[..1_500_000];
                    AppState.ReadingList.SaveOfflineHtml(item, ReaderPage(t, b, h, l, url));
                }
            }
            catch { /* çevrimdışı kopya çıkarılamasa bile bağlantı kaydedildi */ }
        }
        ShowToast(item.HasOfflineCopy ? "Okuma listesine eklendi, internetsiz de okuyabilirsiniz." : "Okuma listesine eklendi.");
    }

    private void ShowReadingList()
    {
        OpenInternalTab("okuma-listesi", Loc.T("Okuma listesi"), BuildReadingListPage);
    }

    private FrameworkElement BuildReadingListPage()
    {
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);

        var root = new Grid { Background = Res("BgFrame") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new DockPanel { Margin = new Thickness(28, 22, 28, 12) };
        var unreadOnly = new CheckBox { Content = Loc.T("Yalnızca okunmamışlar"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Foreground = Res("Fg") };
        DockPanel.SetDock(unreadOnly, Dock.Right);
        var search = new TextBox { Width = 280, Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 0, 10, 0) };
        DockPanel.SetDock(search, Dock.Right);
        var heading = new TextBlock { Text = Loc.T("Okuma listesi"), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(unreadOnly);
        header.Children.Add(search);
        header.Children.Add(heading);
        root.Children.Add(header);

        var listPanel = new StackPanel { Margin = new Thickness(28, 4, 28, 28) };
        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel };
        Grid.SetRow(scroller, 1);
        root.Children.Add(scroller);

        void Rebuild()
        {
            listPanel.Children.Clear();
            var q = search.Text.Trim();
            var items = AppState.ReadingList.Items
                .Where(i => (!unreadOnly.IsChecked.GetValueOrDefault() || !i.IsRead) &&
                            (q.Length == 0 || i.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                             i.Url.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                             i.Note.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
                .ToList();

            if (items.Count == 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = Loc.T("Okuma listesi boş. Bir sayfadayken menüden \"Okuma listesine ekle\"yi seçin."),
                    Foreground = Res("FgMuted"),
                    FontSize = 14,
                    Margin = new Thickness(0, 16, 0, 0),
                });
                return;
            }

            foreach (var it in items)
            {
                var item = it;
                var card = new Border
                {
                    Background = Res("BgRaised"),
                    BorderBrush = Res("Border"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(16, 12, 16, 12),
                    Margin = new Thickness(0, 0, 0, 10),
                    Opacity = item.IsRead ? 0.65 : 1.0,
                };
                var row = new DockPanel();
                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(btns, Dock.Right);

                Button Btn(string label, Action a)
                {
                    var b = new Button { Content = Loc.T(label), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(6, 0, 0, 0), FontSize = 12.5 };
                    b.Click += (_, _) => a();
                    return b;
                }
                if (item.HasOfflineCopy)
                {
                    btns.Children.Add(Btn("Çevrimdışı aç", async () =>
                    {
                        var html = AppState.ReadingList.ReadOfflineHtml(item);
                        if (html is null) { ShowToast("Bu sayfanın saklanan kopyası bulunamadı."); return; }
                        await AddTabAsync(null);
                        if (CurrentCore is { } c && Current is { } t)
                        {
                            t.IsStartPage = false;
                            c.NavigateToString(html);
                            t.Title = item.Title;
                        }
                    }));
                }
                btns.Children.Add(Btn("Aç", () => _ = AddTabAsync(item.Url)));
                btns.Children.Add(Btn(item.IsRead ? "Okunmadı yap" : "Okundu", () => AppState.ReadingList.ToggleRead(item)));
                btns.Children.Add(Btn("Not", () =>
                {
                    var note = AskFolderName("Not", item.Title.Length > 40 ? item.Title[..40] + "…" : item.Title);
                    if (note is not null) AppState.ReadingList.UpdateNote(item, note);
                }));
                btns.Children.Add(Btn("Sil", () => AppState.ReadingList.Remove(item)));
                row.Children.Add(btns);

                var info = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                info.Children.Add(new TextBlock { Text = item.Title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock { Text = item.Url, FontSize = 12, Foreground = Res("Accent"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
                if (!string.IsNullOrWhiteSpace(item.Note))
                    info.Children.Add(new TextBlock { Text = item.Note, FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                row.Children.Add(info);
                card.Child = row;
                listPanel.Children.Add(card);
            }
        }

        Action onChanged = () => Dispatcher.BeginInvoke(Rebuild);
        AppState.ReadingList.Changed += onChanged;
        root.Unloaded += (_, _) => AppState.ReadingList.Changed -= onChanged;
        search.TextChanged += (_, _) => Rebuild();
        unreadOnly.Checked += (_, _) => Rebuild();
        unreadOnly.Unchecked += (_, _) => Rebuild();
        Rebuild();
        return root;
    }
}
