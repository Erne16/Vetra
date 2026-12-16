using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Vetra;

public partial class SettingsPage
{
    private static readonly int[] DrawerWidths = { 320, 380, 460 };
    private static readonly string[] DrawerWidthLabels = { "Dar (320 px)", "Normal (380 px)", "Geniş (460 px)" };

    private int _newWorkspaceColorIndex;
    private readonly List<(string Id, Border Border)> _wallpaperCards = new();

    private void InitFeatureSettings()
    {
        // ---- Genel > Performans ve medya
        BindToggle(GlanceBox, () => _prefs.GlanceEnabled, v => _prefs.GlanceEnabled = v);

        // ---- Görünüm > Hazır fotoğraflar & Ana sayfa gizli siteler
        BuildWallpaperGallery();
        _refreshers.Add(RefreshWallpaperSelection);
        _refreshers.Add(RefreshStartHiddenStatus);

        // ---- Çalışma alanları ve dikey sekmeler (Page 12)
        BindToggle(ShowWorkspacesBox, () => _prefs.ShowWorkspaces, v => _prefs.ShowWorkspaces = v);
        BindToggle(VerticalTabsCompactBox, () => _prefs.VerticalTabsCompact, v => _prefs.VerticalTabsCompact = v);

        ActiveWorkspaceCombo.SelectionChanged += (_, _) =>
        {
            if (_refreshing || ActiveWorkspaceCombo.SelectedIndex < 0) return;
            _prefs.EnsureWorkspaces();
            if (ActiveWorkspaceCombo.SelectedIndex < _prefs.Workspaces.Count)
            {
                _prefs.ActiveWorkspace = _prefs.Workspaces[ActiveWorkspaceCombo.SelectedIndex].Id;
                _prefs.Save();
                Changed?.Invoke();
            }
        };
        _refreshers.Add(RefreshWorkspacesSettings);
        _refreshers.Add(RefreshContainersList);
        UpdateNewWorkspaceColorDot();

        // ---- Kenar çubuğu ve notlar (Page 13)
        BindCombo(SideDrawerWidthCombo, DrawerWidthLabels,
            () => Math.Max(0, Array.IndexOf(DrawerWidths, _prefs.EffectiveSideDrawerWidth())),
            i => _prefs.SideDrawerWidth = DrawerWidths[i]);
        _refreshers.Add(RefreshSidePanelsSettings);
        _refreshers.Add(RefreshNotesCount);

        // ---- Gizlilik & Site izinleri istisna listeleri
        _refreshers.Add(RefreshAllExceptionLists);
    }

    private void SaveAndNotify()
    {
        _prefs.Save();
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ Ana sayfa gizli siteler

    private void RefreshStartHiddenStatus()
    {
        var count = _prefs.StartHiddenSites.Count;
        StartHiddenStatus.Text = count == 0
            ? Loc.T("Gizlenen site yok")
            : Loc.Fmt("{0} site gizli", count);
        RestoreHiddenSitesBtn.IsEnabled = count > 0;
    }

    private void RestoreHiddenSites_Click(object sender, RoutedEventArgs e)
    {
        if (_prefs.StartHiddenSites.Count == 0) return;
        _prefs.StartHiddenSites.Clear();
        SaveAndNotify();
        RefreshStartHiddenStatus();
    }

    // ------------------------------------------------------------------ Çalışma alanları ve konteynerler

    private static string WorkspaceLabel(WorkspaceDef ws) => ws.Id switch
    {
        "default" => Loc.T("Genel"),
        "work" => Loc.T("İş"),
        "play" => Loc.T("Oyun"),
        _ => ws.Name,
    };

    private static Brush BrushOrAccent(string? hex, Brush fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        catch { return fallback; }
    }

    private void UpdateNewWorkspaceColorDot()
    {
        var accent = (Brush)FindResource("Accent");
        NewWsColorBtn.Content = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = BrushOrAccent(BrowserTab.GroupColors[_newWorkspaceColorIndex].Hex, accent),
        };
    }

    private void CycleNewWorkspaceColor_Click(object sender, RoutedEventArgs e)
    {
        _newWorkspaceColorIndex = (_newWorkspaceColorIndex + 1) % BrowserTab.GroupColors.Length;
        UpdateNewWorkspaceColorDot();
    }

    private void NewWsNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddWorkspaceFromBox(); e.Handled = true; }
    }

    private void AddWorkspace_Click(object sender, RoutedEventArgs e) => AddWorkspaceFromBox();

    private void AddWorkspaceFromBox()
    {
        var raw = NewWsNameBox.Text.Trim();
        if (raw.Length == 0) return;
        _prefs.EnsureWorkspaces();
        var name = raw.Length > 24 ? raw[..24] : raw;
        var ws = new WorkspaceDef
        {
            Id = "ws-" + Guid.NewGuid().ToString("N")[..6],
            Name = name,
            Color = BrowserTab.GroupColors[_newWorkspaceColorIndex].Hex,
        };
        _prefs.Workspaces.Add(ws);
        NewWsNameBox.Clear();
        SaveAndNotify();
        RefreshWorkspacesSettings();
    }

    private void ResetWorkspaces_Click(object sender, RoutedEventArgs e)
    {
        _prefs.ResetWorkspacesToDefaults();
        SaveAndNotify();
        RefreshWorkspacesSettings();
    }

    private void RefreshWorkspacesSettings()
    {
        _prefs.EnsureWorkspaces();

        var wasRefreshing = _refreshing;
        _refreshing = true;
        try
        {
            ActiveWorkspaceCombo.Items.Clear();
            foreach (var ws in _prefs.Workspaces)
                ActiveWorkspaceCombo.Items.Add(WorkspaceLabel(ws));
            var activeIdx = _prefs.Workspaces.FindIndex(w => w.Id == _prefs.ActiveWorkspace);
            ActiveWorkspaceCombo.SelectedIndex = activeIdx >= 0 ? activeIdx : 0;
        }
        finally
        {
            _refreshing = wasRefreshing;
        }

        WorkspacesList.Children.Clear();
        var bg = (Brush)FindResource("BgField");
        var border = (Brush)FindResource("Border");
        var fg = (Brush)FindResource("Fg");
        var accent = (Brush)FindResource("Accent");

        foreach (var ws in _prefs.Workspaces.ToList())
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var colorBtn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = Loc.T("Renk değiştir"),
                Content = new Ellipse
                {
                    Width = 11,
                    Height = 11,
                    Fill = BrushOrAccent(ws.Color, accent),
                },
            };
            var targetWs = ws;
            colorBtn.Click += (_, _) =>
            {
                var idx = Array.FindIndex(BrowserTab.GroupColors, c => c.Hex.Equals(targetWs.Color, StringComparison.OrdinalIgnoreCase));
                targetWs.Color = BrowserTab.GroupColors[(idx + 1) % BrowserTab.GroupColors.Length].Hex;
                SaveAndNotify();
                RefreshWorkspacesSettings();
            };
            Grid.SetColumn(colorBtn, 0);
            row.Children.Add(colorBtn);

            var title = new TextBlock
            {
                Text = WorkspaceLabel(ws),
                FontSize = 13,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);

            if (ws.Id != "default" && _prefs.Workspaces.Count > 1)
            {
                var delBtn = new Button
                {
                    Style = (Style)FindResource("IconButton"),
                    Width = 28,
                    Height = 28,
                    ToolTip = Loc.T("Çalışma alanını sil"),
                    Content = new Path
                    {
                        Style = (Style)FindResource("Icon"),
                        Data = (Geometry)FindResource("IconTrash"),
                        Width = 12,
                        Height = 12,
                    },
                };
                delBtn.Click += (_, _) =>
                {
                    _prefs.Workspaces.RemoveAll(w => w.Id == targetWs.Id);
                    if (_prefs.ActiveWorkspace == targetWs.Id)
                        _prefs.ActiveWorkspace = "default";
                    SaveAndNotify();
                    RefreshWorkspacesSettings();
                };
                Grid.SetColumn(delBtn, 2);
                row.Children.Add(delBtn);
            }

            WorkspacesList.Children.Add(new Border
            {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 6),
                Child = row,
            });
        }
    }

    private void NewContainerBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddContainerFromBox(); e.Handled = true; }
    }

    private void AddContainer_Click(object sender, RoutedEventArgs e) => AddContainerFromBox();

    private void AddContainerFromBox()
    {
        var name = NewContainerBox.Text.Trim();
        if (name.Length == 0) return;
        if (name.Length > 24) name = name[..24];
        if (!_prefs.Containers.Any(c => c.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
        {
            _prefs.Containers.Add(name);
            _ = _prefs.ContainerProfile(name);
            SaveAndNotify();
        }
        NewContainerBox.Clear();
        RefreshContainersList();
    }

    private void RefreshContainersList()
    {
        ContainersList.Children.Clear();
        if (_prefs.Containers.Count == 0)
        {
            ContainersList.Visibility = Visibility.Collapsed;
            return;
        }
        ContainersList.Visibility = Visibility.Visible;
        var bg = (Brush)FindResource("BgRaised");
        var border = (Brush)FindResource("Border");
        var fg = (Brush)FindResource("Fg");
        foreach (var container in _prefs.Containers.ToList())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new TextBlock
            {
                Text = container,
                Foreground = fg,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });
            var del = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 20,
                Height = 20,
                ToolTip = Loc.T("Kaldır"),
                Content = new Path
                {
                    Style = (Style)FindResource("Icon"),
                    Data = (Geometry)FindResource("IconClose"),
                    Width = 9,
                    Height = 9,
                },
            };
            var target = container;
            del.Click += (_, _) =>
            {
                _prefs.Containers.RemoveAll(c => c.Equals(target, StringComparison.OrdinalIgnoreCase));
                _prefs.ContainerIds.Remove(target);
                SaveAndNotify();
                RefreshContainersList();
            };
            row.Children.Add(del);
            ContainersList.Children.Add(new Border
            {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 3, 5, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Child = row,
            });
        }
    }

    private void ResetVTabWidth_Click(object sender, RoutedEventArgs e)
    {
        _prefs.VerticalTabsWidth = 230;
        SaveAndNotify();
    }

    // ------------------------------------------------------------------ Kenar çubuğu, web panelleri ve notlar

    private void RefreshSidePanelsSettings()
    {
        _prefs.EnsureSidePanels();
        SidePanelsList.Children.Clear();
        var bg = (Brush)FindResource("BgField");
        var border = (Brush)FindResource("Border");
        var fg = (Brush)FindResource("Fg");
        var muted = (Brush)FindResource("FgMuted");

        for (var i = 0; i < _prefs.SidePanels.Count; i++)
        {
            var panel = _prefs.SidePanels[i];
            var idx = i;

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = panel.Title, FontSize = 13, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = panel.Url, FontSize = 11.5, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(info, 0);
            row.Children.Add(info);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Button NavBtn(string iconKey, string tip, bool enabled, Action act)
            {
                var b = new Button
                {
                    Style = (Style)FindResource("IconButton"),
                    Width = 26,
                    Height = 26,
                    IsEnabled = enabled,
                    ToolTip = Loc.T(tip),
                    Content = new Path
                    {
                        Style = (Style)FindResource("Icon"),
                        Data = (Geometry)FindResource(iconKey),
                        Width = 11,
                        Height = 11,
                    },
                };
                b.Click += (_, _) => act();
                return b;
            }

            btns.Children.Add(NavBtn("IconUp", "Yukarı taşı", idx > 0, () => MoveSidePanel(idx, idx - 1)));
            btns.Children.Add(NavBtn("IconDown", "Aşağı taşı", idx < _prefs.SidePanels.Count - 1, () => MoveSidePanel(idx, idx + 1)));
            var targetId = panel.Id;
            btns.Children.Add(NavBtn("IconTrash", "Kaldır", true, () =>
            {
                _prefs.SidePanels.RemoveAll(p => p.Id == targetId);
                SaveAndNotify();
                RefreshSidePanelsSettings();
            }));

            Grid.SetColumn(btns, 1);
            row.Children.Add(btns);

            SidePanelsList.Children.Add(new Border
            {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Child = row,
            });
        }
    }

    private void MoveSidePanel(int from, int to)
    {
        if (from < 0 || to < 0 || from >= _prefs.SidePanels.Count || to >= _prefs.SidePanels.Count) return;
        (_prefs.SidePanels[from], _prefs.SidePanels[to]) = (_prefs.SidePanels[to], _prefs.SidePanels[from]);
        SaveAndNotify();
        RefreshSidePanelsSettings();
    }

    private void AddSidePanelFromSettings_Click(object sender, RoutedEventArgs e)
    {
        var site = SiteDialog.Ask(Window.GetWindow(this));
        if (site is null) return;
        _prefs.SidePanels.Add(new SidePanelItem { Title = site.Title, Url = site.Url });
        SaveAndNotify();
        RefreshSidePanelsSettings();
    }

    private void ResetSidePanels_Click(object sender, RoutedEventArgs e)
    {
        _prefs.ResetSidePanelsToDefaults();
        SaveAndNotify();
        RefreshSidePanelsSettings();
    }

    private void RefreshNotesCount()
    {
        var count = AppState.Notes.Items.Count;
        NotesCountText.Text = count == 0 ? Loc.T("Kayıtlı not yok") : Loc.Fmt("{0} not", count);
        ClearNotesBtn.IsEnabled = count > 0;
    }

    private void ClearAllNotes_Click(object sender, RoutedEventArgs e)
    {
        if (AppState.Notes.Items.Count == 0) return;
        var answer = Msg.Show(Window.GetWindow(this),
            Loc.T("Tüm hızlı notlar kalıcı olarak silinsin mi? Bu işlem geri alınamaz."),
            Loc.T("Hızlı notları temizle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        AppState.Notes.Clear();
        RefreshNotesCount();
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ Site bazlı istisna listeleri

    private void RefreshAllExceptionLists()
    {
        RefreshHostList(_prefs.JsDisabledHosts, JsDisabledList, JsDisabledEmpty, RemoveJsDisabledBtn);
        RefreshHostList(_prefs.PopupAllowedHosts, PopupAllowedList, PopupAllowedEmpty, RemovePopupAllowedBtn);
        RefreshHostList(_prefs.ClearOnCloseSites, ClearOnCloseList, ClearOnCloseEmpty, RemoveClearOnCloseBtn);
        RefreshHostList(_prefs.ForceDarkHosts, ForceDarkList, ForceDarkEmpty, RemoveForceDarkBtn);
        RefreshSiteZoomList();
        RefreshHostList(_prefs.ExternalAllowed, ExternalAllowedList, ExternalAllowedEmpty, RemoveExternalAllowedBtn);
    }

    private static void RefreshHostList(IEnumerable<string> items, ListBox list, TextBlock empty, Button removeBtn)
    {
        list.Items.Clear();
        foreach (var item in items) list.Items.Add(item);
        var any = list.Items.Count > 0;
        empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        list.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        removeBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddNormalizedHost(TextBox box, Action<string> apply)
    {
        var host = Prefs.NormalizeSleepHost(box.Text);
        if (host is null) return;
        box.Clear();
        apply(host);
        SaveAndNotify();
        RefreshAllExceptionLists();
    }

    private void JsHostBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddNormalizedHost(JsHostBox, h => _prefs.SetJsDisabledFor(h, true)); e.Handled = true; }
    }

    private void AddJsDisabled_Click(object sender, RoutedEventArgs e)
        => AddNormalizedHost(JsHostBox, h => _prefs.SetJsDisabledFor(h, true));

    private void RemoveJsDisabled_Click(object sender, RoutedEventArgs e)
    {
        if (JsDisabledList.SelectedItem is not string h) return;
        _prefs.SetJsDisabledFor(h, false);
        SaveAndNotify();
        RefreshAllExceptionLists();
    }

    private void PopupHostBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddNormalizedHost(PopupHostBox, h => _prefs.SetPopupAllowedFor(h, true)); e.Handled = true; }
    }

    private void AddPopupAllowed_Click(object sender, RoutedEventArgs e)
        => AddNormalizedHost(PopupHostBox, h => _prefs.SetPopupAllowedFor(h, true));

    private void RemovePopupAllowed_Click(object sender, RoutedEventArgs e)
    {
        if (PopupAllowedList.SelectedItem is not string h) return;
        _prefs.SetPopupAllowedFor(h, false);
        SaveAndNotify();
        RefreshAllExceptionLists();
    }

    private void ClearCloseHostBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddNormalizedHost(ClearCloseHostBox, h =>
            {
                if (!_prefs.ClearOnCloseSites.Contains(h, StringComparer.OrdinalIgnoreCase) && _prefs.ClearOnCloseSites.Count < 500)
                    _prefs.ClearOnCloseSites.Add(h);
            });
            e.Handled = true;
        }
    }

    private void AddClearOnClose_Click(object sender, RoutedEventArgs e)
        => AddNormalizedHost(ClearCloseHostBox, h =>
        {
            if (!_prefs.ClearOnCloseSites.Contains(h, StringComparer.OrdinalIgnoreCase) && _prefs.ClearOnCloseSites.Count < 500)
                _prefs.ClearOnCloseSites.Add(h);
        });

    private void RemoveClearOnClose_Click(object sender, RoutedEventArgs e)
    {
        if (ClearOnCloseList.SelectedItem is not string h) return;
        _prefs.ClearOnCloseSites.RemoveAll(s => s.Equals(h, StringComparison.OrdinalIgnoreCase));
        SaveAndNotify();
        RefreshAllExceptionLists();
    }

    private void ForceDarkHostBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddNormalizedHost(ForceDarkHostBox, h => _prefs.SetForceDarkFor(h, true)); e.Handled = true; }
    }

    private void AddForceDark_Click(object sender, RoutedEventArgs e)
        => AddNormalizedHost(ForceDarkHostBox, h => _prefs.SetForceDarkFor(h, true));

    private void RemoveForceDark_Click(object sender, RoutedEventArgs e)
    {
        if (ForceDarkList.SelectedItem is not string h) return;
        _prefs.SetForceDarkFor(h, false);
        SaveAndNotify();
        RefreshAllExceptionLists();
    }

    private void RefreshSiteZoomList()
    {
        SiteZoomList.Items.Clear();
        foreach (var (host, zoom) in _prefs.SiteZoom.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            SiteZoomList.Items.Add($"{host} — %{Math.Round(zoom * 100)}");
        var any = SiteZoomList.Items.Count > 0;
        SiteZoomEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        SiteZoomList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RemoveSiteZoomBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ResetAllSiteZoomBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RemoveSiteZoom_Click(object sender, RoutedEventArgs e)
    {
        if (SiteZoomList.SelectedItem is not string line) return;
        var sep = line.IndexOf(" — ", StringComparison.Ordinal);
        var host = sep > 0 ? line[..sep] : line;
        _prefs.SiteZoom.Remove(host);
        SaveAndNotify();
        RefreshSiteZoomList();
    }

    private void ResetAllSiteZoom_Click(object sender, RoutedEventArgs e)
    {
        if (_prefs.SiteZoom.Count == 0) return;
        _prefs.SiteZoom.Clear();
        SaveAndNotify();
        RefreshSiteZoomList();
    }

    private void RemoveExternalAllowed_Click(object sender, RoutedEventArgs e)
    {
        if (ExternalAllowedList.SelectedItem is not string item) return;
        _prefs.ExternalAllowed.Remove(item);
        SaveAndNotify();
        RefreshAllExceptionLists();
    }

    // ------------------------------------------------------------------ Hazır duvar kağıtları galerisi

    private void BuildWallpaperGallery()
    {
        WallpaperGallery.Children.Clear();
        _wallpaperCards.Clear();

        var scrim = new LinearGradientBrush(
            Color.FromArgb(0, 10, 12, 18),
            Color.FromArgb(215, 10, 12, 18),
            90);
        scrim.Freeze();

        foreach (var (id, label) in StartPage.BuiltinWallpapers)
        {
            var grid = new Grid { Height = 82 };

            if (StartPage.BuiltinWallpaperBytes(id) is { } bytes)
            {
                using var ms = new System.IO.MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 260;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();

                var img = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                grid.Children.Add(img);
            }

            grid.Children.Add(new Border
            {
                Height = 36,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = scrim,
            });
            grid.Children.Add(new TextBlock
            {
                Text = Loc.T(label),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8, 0, 8, 6),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            var inner = new Border
            {
                CornerRadius = new CornerRadius(8),
                ClipToBounds = true,
                Child = grid,
            };

            var outer = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Padding = new Thickness(2),
                Margin = new Thickness(4),
                Cursor = Cursors.Hand,
                Child = inner,
                ToolTip = Loc.T(label),
            };
            System.Windows.Automation.AutomationProperties.SetName(outer, Loc.T(label));

            var targetId = id;
            outer.MouseLeftButtonUp += (_, _) =>
            {
                _prefs.StartBackground = "wallpaper";
                _prefs.StartWallpaper = targetId;
                SaveAndNotify();
                RefreshFromPrefs();
            };

            _wallpaperCards.Add((id, outer));
            WallpaperGallery.Children.Add(outer);
        }
    }

    private void RefreshWallpaperSelection()
    {
        var accent = (Brush)FindResource("Accent");
        var isWp = _prefs.StartBackground == "wallpaper";
        foreach (var (id, border) in _wallpaperCards)
        {
            var selected = isWp && string.Equals(_prefs.StartWallpaper, id, StringComparison.Ordinal);
            border.BorderBrush = selected ? accent : Brushes.Transparent;
        }
    }
}
