using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    private readonly Dictionary<string, VetraWebView> _sideWebViews = new();
    private string? _activeSidePanelId;

    private void InitSideRail()
    {
        _prefs.EnsureSidePanels();
        RebuildSidePanelList();
        ApplySideRailVisibility();
    }

    private void ApplySideRailVisibility()
    {
        SideDrawer.Width = _prefs.EffectiveSideDrawerWidth();
        var visible = _prefs.ShowSideRail && !_fullscreen && !_appMode;
        SideRail.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
            CloseSideDrawer();
    }

    private void SyncSidePanelsFromSettings()
    {
        _prefs.EnsureSidePanels();
        var validIds = _prefs.SidePanels.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _sideWebViews.Keys.Where(id => !validIds.Contains(id)).ToList())
        {
            if (_sideWebViews.Remove(id, out var web))
            {
                try { web.Dispose(); } catch { }
                SideWebHost.Children.Remove(web); // motor kapandıktan sonra: bkz. VetraWebView.CloseBrowser
            }
        }
        if (_activeSidePanelId is not null && _activeSidePanelId != "__notes__" && !validIds.Contains(_activeSidePanelId))
            CloseSideDrawer();
        RebuildSidePanelList();
        ApplySideRailVisibility();
        if (_activeSidePanelId == "__notes__" && SideDrawer.Visibility == Visibility.Visible)
            RebuildNotesList();
    }

    private void RebuildSidePanelList()
    {
        _prefs.EnsureSidePanels();
        SidePanelList.Children.Clear();
        Brush Res(string key) => (Brush)FindResource(key);

        foreach (var panel in _prefs.SidePanels.ToList())
        {
            var letter = string.IsNullOrWhiteSpace(panel.Title) ? "?" : panel.Title.Trim()[..1].ToUpperInvariant();
            var label = new TextBlock
            {
                Text = letter,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Res("Fg"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var btn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 34,
                Height = 34,
                Margin = new Thickness(0, 0, 0, 6),
                ToolTip = panel.Title,
                Content = label,
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, panel.Title);

            if (SiteIcons.ImageFor(panel.Url) is { } icon)
            {
                var img = new Image { Source = icon, Width = 18, Height = 18 };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                btn.Content = img;
            }

            var target = panel;
            btn.Click += async (_, _) => await OpenWebSidePanelAsync(target, btn);

            var menu = new ContextMenu();
            var openTab = new MenuItem { Header = Loc.T("Yeni sekmede aç") };
            openTab.Click += async (_, _) => await AddTabAsync(target.Url);
            var remove = new MenuItem { Header = Loc.T("Kenar çubuğundan kaldır") };
            remove.Click += (_, _) => RemoveSidePanel(target.Id);
            menu.Items.Add(openTab);
            menu.Items.Add(remove);
            btn.ContextMenu = menu;

            SidePanelList.Children.Add(btn);
        }
    }

    private void SideNotes_Click(object sender, RoutedEventArgs e)
    {
        if (SideDrawer.Visibility == Visibility.Visible && _activeSidePanelId == "__notes__")
        {
            CloseSideDrawer();
            return;
        }
        OpenNotesDrawer();
    }

    private void OpenNotesDrawer()
    {
        _activeSidePanelId = "__notes__";
        SideDrawerTitle.Text = Loc.T("Hızlı notlar");
        SideDrawerReloadBtn.Visibility = Visibility.Collapsed;
        SideDrawerOpenTabBtn.Visibility = Visibility.Collapsed;
        SideWebHost.Visibility = Visibility.Collapsed;
        SideNotesHost.Visibility = Visibility.Visible;
        SideDrawer.Visibility = Visibility.Visible;
        RebuildNotesList();
    }

    private void RebuildNotesList(NoteItem? editing = null, string? draftUrl = null, string? draftTitle = null)
    {
        SideNotesList.Children.Clear();
        Brush Res(string key) => (Brush)FindResource(key);

        var actions = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var newBtn = new Button
        {
            Content = "+ " + Loc.T("Yeni not"),
            Padding = new Thickness(8, 7, 8, 7),
            FontSize = 12,
        };
        newBtn.Click += (_, _) => ShowNoteEditor(null, null, null);
        Grid.SetColumn(newBtn, 0);
        actions.Children.Add(newBtn);

        var addPageBtn = new Button
        {
            Content = Loc.T("Bu sayfayı ekle"),
            Padding = new Thickness(8, 7, 8, 7),
            FontSize = 12,
        };
        addPageBtn.Click += (_, _) =>
        {
            var cur = Current;
            var raw = CurrentCore?.Source ?? cur?.LazyUrl;
            var url = IsWebAddress(raw) ? raw : null;
            ShowNoteEditor(null, url, cur?.Title);
        };
        Grid.SetColumn(addPageBtn, 2);
        actions.Children.Add(addPageBtn);

        SideNotesList.Children.Add(actions);

        if (editing is not null || draftUrl is not null || draftTitle is not null)
        {
            BuildInlineNoteEditor(editing, draftTitle, draftUrl);
        }

        if (AppState.Notes.Items.Count == 0 && editing is null && draftUrl is null && draftTitle is null)
        {
            SideNotesList.Children.Add(new TextBlock
            {
                Text = Loc.T("Henüz not yok. Sayfalardan hızlı alıntılar veya kendi notlarınızı burada saklayın."),
                Foreground = Res("FgMuted"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 16, 4, 8),
            });
            return;
        }

        foreach (var note in AppState.Notes.Items)
        {
            var card = new Border
            {
                Background = Res("BgRaised"),
                BorderBrush = Res("Border"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11, 9, 11, 9),
                Margin = new Thickness(0, 0, 0, 8),
            };

            var stack = new StackPanel();
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleBlock = new TextBlock
            {
                Text = note.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Res("Fg"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(titleBlock, 0);
            top.Children.Add(titleBlock);

            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            var editBtn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 24,
                Height = 24,
                ToolTip = Loc.T("Düzenle"),
                Content = new System.Windows.Shapes.Path
                {
                    Style = (Style)FindResource("Icon"),
                    Data = (Geometry)FindResource("IconEdit"),
                    Width = 11,
                    Height = 11,
                },
            };
            var targetNote = note;
            editBtn.Click += (_, _) => RebuildNotesList(targetNote);
            btns.Children.Add(editBtn);

            var delBtn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 24,
                Height = 24,
                Margin = new Thickness(2, 0, 0, 0),
                ToolTip = Loc.T("Sil"),
                Content = new System.Windows.Shapes.Path
                {
                    Style = (Style)FindResource("Icon"),
                    Data = (Geometry)FindResource("IconTrash"),
                    Width = 11,
                    Height = 11,
                },
            };
            delBtn.Click += (_, _) =>
            {
                AppState.Notes.Remove(targetNote.Id);
                RebuildNotesList();
            };
            btns.Children.Add(delBtn);

            Grid.SetColumn(btns, 1);
            top.Children.Add(btns);
            stack.Children.Add(top);

            if (!string.IsNullOrWhiteSpace(note.Body))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = note.Body,
                    FontSize = 12,
                    Foreground = Res("FgMuted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 5, 0, 0),
                });
            }

            if (!string.IsNullOrWhiteSpace(note.Url))
            {
                var urlLink = new TextBlock
                {
                    Text = note.Url,
                    FontSize = 11,
                    Foreground = Res("Accent"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 6, 0, 0),
                    Cursor = Cursors.Hand,
                };
                var u = note.Url;
                urlLink.MouseLeftButtonUp += async (_, _) => await AddTabAsync(u);
                stack.Children.Add(urlLink);
            }

            card.Child = stack;
            SideNotesList.Children.Add(card);
        }
    }

    private void ShowNoteEditor(NoteItem? item, string? draftUrl, string? draftTitle)
    {
        RebuildNotesList(item, draftUrl, draftTitle ?? "");
    }

    private void BuildInlineNoteEditor(NoteItem? item, string? initialTitle, string? initialUrl)
    {
        Brush Res(string key) => (Brush)FindResource(key);

        var box = new Border
        {
            Background = Res("BgField"),
            BorderBrush = Res("Accent"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 12),
        };
        var panel = new StackPanel();
        var titleBox = new TextBox
        {
            Text = item?.Title ?? initialTitle ?? "",
            Margin = new Thickness(0, 0, 0, 6),
            Padding = new Thickness(8, 5, 8, 5),
            ToolTip = Loc.T("Not başlığı"),
        };
        System.Windows.Automation.AutomationProperties.SetName(titleBox, Loc.T("Not başlığı"));
        var bodyBox = new TextBox
        {
            Text = item?.Body ?? "",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 76,
            MaxHeight = 160,
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(8, 6, 8, 6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = Loc.T("Not içeriği"),
        };
        System.Windows.Automation.AutomationProperties.SetName(bodyBox, Loc.T("Not içeriği"));
        panel.Children.Add(titleBox);
        panel.Children.Add(bodyBox);

        var urlValue = item?.Url ?? initialUrl;
        if (!string.IsNullOrWhiteSpace(urlValue))
        {
            panel.Children.Add(new TextBlock
            {
                Text = urlValue,
                FontSize = 11,
                Foreground = Res("FgMuted"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 8),
            });
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = Loc.T("Vazgeç"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
        cancelBtn.Click += (_, _) => RebuildNotesList();

        var saveBtn = new Button { Content = Loc.T("Kaydet"), Padding = new Thickness(12, 5, 12, 5), FontSize = 12 };
        saveBtn.Click += (_, _) =>
        {
            if (item is not null) AppState.Notes.Update(item, titleBox.Text, bodyBox.Text, urlValue);
            else AppState.Notes.Add(titleBox.Text, bodyBox.Text, urlValue);
            RebuildNotesList();
        };
        row.Children.Add(cancelBtn);
        row.Children.Add(saveBtn);
        panel.Children.Add(row);

        box.Child = panel;
        SideNotesList.Children.Add(box);
        titleBox.Loaded += (_, _) => titleBox.Focus();
    }

    private async Task OpenWebSidePanelAsync(SidePanelItem panel, Button? iconButton = null)
    {
        if (SideDrawer.Visibility == Visibility.Visible && _activeSidePanelId == panel.Id)
        {
            CloseSideDrawer();
            return;
        }

        _activeSidePanelId = panel.Id;
        SideDrawerTitle.Text = panel.Title;
        SideDrawerReloadBtn.Visibility = Visibility.Visible;
        SideDrawerOpenTabBtn.Visibility = Visibility.Visible;
        SideNotesHost.Visibility = Visibility.Collapsed;
        SideWebHost.Visibility = Visibility.Visible;
        SideDrawer.Visibility = Visibility.Visible;

        foreach (UIElement child in SideWebHost.Children)
            child.Visibility = Visibility.Collapsed;

        if (!_sideWebViews.TryGetValue(panel.Id, out var web))
        {
            web = new VetraWebView { DefaultBackgroundColor = ThemeBackground() };
            _sideWebViews[panel.Id] = web;
            SideWebHost.Children.Add(web);

            await web.EnsureCoreAsync(_env, ProfileOptions(null));

            var core = web.Core;
            if (core is not null)
            {
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                await GuardViewAsync(web, core, null);
                core.DownloadStarting += (_, ev) => OnDownloadStarting(core, ev);
                core.NewWindowRequested += async (_, ev) =>
                {
                    if (IsWebAddress(ev.Uri))
                    {
                        ev.Handled = true;
                        await AddTabAsync(ev.Uri);
                    }
                };
                if (iconButton is not null)
                {
                    core.FaviconChanged += async (_, _) =>
                    {
                        try
                        {
                            if (string.IsNullOrEmpty(core.FaviconUri)) return;
                            using var stream = await core.GetFaviconAsync(VetraFaviconImageFormat.Png);
                            if (stream is null) return;
                            var bmp = new System.Windows.Media.Imaging.BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 32;
                            bmp.StreamSource = stream;
                            bmp.EndInit();
                            bmp.Freeze();
                            var img = new Image { Source = bmp, Width = 18, Height = 18 };
                            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                            iconButton.Content = img;
                        }
                        catch { }
                    };
                }
                core.Navigate(panel.Url);
            }
        }

        web.Visibility = Visibility.Visible;
    }

    private async void SideAddPanel_Click(object sender, RoutedEventArgs e)
    {
        var site = SiteDialog.Ask(this);
        if (site is null) return;
        var item = new SidePanelItem
        {
            Title = site.Title,
            Url = site.Url,
        };
        _prefs.SidePanels.Add(item);
        _prefs.Save();
        RebuildSidePanelList();
        await OpenWebSidePanelAsync(item);
    }

    private void RemoveSidePanel(string id)
    {
        _prefs.SidePanels.RemoveAll(p => p.Id == id);
        _prefs.Save();
        if (_sideWebViews.TryGetValue(id, out var web))
        {
            _sideWebViews.Remove(id);
            try { web.Dispose(); } catch { }
            SideWebHost.Children.Remove(web);
        }
        if (_activeSidePanelId == id)
            CloseSideDrawer();
        RebuildSidePanelList();
    }

    private void SideDrawerReload_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSidePanelId is not null && _sideWebViews.TryGetValue(_activeSidePanelId, out var web))
            web.Reload();
    }

    private async void SideDrawerOpenTab_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSidePanelId is null) return;
        string? url = null;
        if (_sideWebViews.TryGetValue(_activeSidePanelId, out var web) && web.CoreWebView2 is not null)
            url = web.CoreWebView2.Source;
        url ??= _prefs.SidePanels.FirstOrDefault(p => p.Id == _activeSidePanelId)?.Url;
        if (IsWebAddress(url))
            await AddTabAsync(url);
    }

    private void SideDrawerClose_Click(object sender, RoutedEventArgs e) => CloseSideDrawer();

    private void CloseSideDrawer()
    {
        _activeSidePanelId = null;
        SideDrawer.Visibility = Visibility.Collapsed;
    }

    private void DisposeSidePanels()
    {
        foreach (var web in _sideWebViews.Values)
        {
            try { web.Dispose(); } catch { }
        }
        _sideWebViews.Clear();
    }
}
