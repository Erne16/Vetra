using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Vetra;

public partial class MainWindow
{
    private PopupWindow? _workspacePopup;

    private static string WorkspaceDisplayName(WorkspaceDef ws) => ws.Id switch
    {
        "default" => Loc.T("Genel"),
        "work" => Loc.T("İş"),
        "play" => Loc.T("Oyun"),
        _ => ws.Name,
    };

    private string ActiveWorkspaceId
    {
        get
        {
            _prefs.EnsureWorkspaces();
            return _prefs.ActiveWorkspace;
        }
    }

    private void InitWorkspaces()
    {
        _prefs.EnsureWorkspaces();
        UpdateWorkspaceButton();
        if (_appMode)
            WorkspaceBtn.Visibility = Visibility.Collapsed;
    }

    private void UpdateWorkspaceButton()
    {
        _prefs.EnsureWorkspaces();
        var active = _prefs.Workspaces.FirstOrDefault(w => w.Id == _prefs.ActiveWorkspace) ?? _prefs.Workspaces[0];
        WorkspaceBtnLabel.Text = WorkspaceDisplayName(active);
        WorkspaceDot.Fill = BrushFromHex(active.Color, (Brush)FindResource("Accent"));
        WorkspaceBtn.Visibility = _prefs.ShowWorkspaces && !_appMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncWorkspacesFromSettings()
    {
        _prefs.EnsureWorkspaces();
        foreach (var tab in _tabs)
            if (!_prefs.Workspaces.Any(w => w.Id == tab.Workspace))
                tab.Workspace = "default";
        if (Current is { Page: not null } internalTab)
            internalTab.Workspace = ActiveWorkspaceId;
        UpdateWorkspaceButton();
        ApplyWorkspaceVisibility();
        RefreshGroupVisibility();
    }

    private static Brush BrushFromHex(string? hex, Brush fallback)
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

    private void ApplyWorkspaceVisibility()
    {
        var active = ActiveWorkspaceId;
        foreach (var tab in _tabs)
            tab.IsHiddenByWorkspace = !string.Equals(tab.Workspace, active, StringComparison.Ordinal);
        TabList.Items.Refresh();
        VTabList.Items.Refresh();
    }

    private async void SwitchWorkspace(string workspaceId, bool openIfEmpty = true)
    {
        _prefs.EnsureWorkspaces();
        if (!_prefs.Workspaces.Any(w => w.Id == workspaceId)) return;

        _prefs.ActiveWorkspace = workspaceId;
        _prefs.Save();
        UpdateWorkspaceButton();
        ApplyWorkspaceVisibility();
        RefreshGroupVisibility();

        if (Current is not null && !Current.IsHiddenInStrip)
            return;

        var candidate = _tabs.FirstOrDefault(t => !t.IsHiddenByWorkspace && !t.IsHiddenByGroup)
                     ?? _tabs.FirstOrDefault(t => !t.IsHiddenByWorkspace);
        if (candidate is not null)
        {
            if (candidate.GroupName is not null) _collapsedGroups.Remove(candidate.GroupName);
            RefreshGroupVisibility();
            TabList.SelectedItem = candidate;
            VTabList.SelectedItem = candidate;
        }
        else if (openIfEmpty)
        {
            await AddTabAsync(null);
        }
        SaveSession();
    }

    private void SwitchWorkspaceByIndex(int oneBasedIndex)
    {
        _prefs.EnsureWorkspaces();
        if (oneBasedIndex < 1 || oneBasedIndex > _prefs.Workspaces.Count) return;
        SwitchWorkspace(_prefs.Workspaces[oneBasedIndex - 1].Id);
    }

    private async void MoveTabToWorkspace(BrowserTab tab, string workspaceId)
    {
        _prefs.EnsureWorkspaces();
        if (!_prefs.Workspaces.Any(w => w.Id == workspaceId) || tab.Workspace == workspaceId) return;

        var wasSelected = ReferenceEquals(Current, tab);
        tab.Workspace = workspaceId;
        ApplyWorkspaceVisibility();
        RefreshGroupVisibility();

        if (wasSelected && tab.IsHiddenByWorkspace)
        {
            var fallback = _tabs.FirstOrDefault(t => !t.IsHiddenByWorkspace && !t.IsHiddenByGroup)
                        ?? _tabs.FirstOrDefault(t => !t.IsHiddenByWorkspace);
            if (fallback is not null)
            {
                TabList.SelectedItem = fallback;
                VTabList.SelectedItem = fallback;
            }
            else
            {
                await AddTabAsync(null);
            }
        }
        SaveSession();
        var target = _prefs.Workspaces.First(w => w.Id == workspaceId);
        ShowToast(Loc.Fmt("Sekme '{0}' alanına taşındı.", WorkspaceDisplayName(target)));
    }

    private void WorkspaceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_workspacePopup is { IsLoaded: true })
        {
            _workspacePopup.CloseOnce();
            _workspacePopup = null;
            return;
        }
        OpenWorkspacePopup();
    }

    private void OpenWorkspacePopup()
    {
        _prefs.EnsureWorkspaces();

        Brush Res(string key) => (Brush)FindResource(key);

        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Çalışma alanları"),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("Fg"),
            Margin = new Thickness(4, 2, 4, 8),
        });

        var list = new StackPanel();
        root.Children.Add(list);

        void RebuildList()
        {
            list.Children.Clear();
            for (var i = 0; i < _prefs.Workspaces.Count; i++)
            {
                var ws = _prefs.Workspaces[i];
                var isActive = ws.Id == _prefs.ActiveWorkspace;
                var count = _tabs.Count(t => string.Equals(t.Workspace, ws.Id, StringComparison.Ordinal));

                var row = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 6, 7),
                    Margin = new Thickness(0, 0, 0, 4),
                    Background = isActive ? Res("BgSelected") : Brushes.Transparent,
                    Cursor = Cursors.Hand,
                };
                row.MouseEnter += (_, _) => { if (!isActive) row.Background = Res("BgHover"); };
                row.MouseLeave += (_, _) => { if (!isActive) row.Background = Brushes.Transparent; };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Ellipse
                {
                    Width = 9,
                    Height = 9,
                    Fill = BrushFromHex(ws.Color, Res("Accent")),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 9, 0),
                };
                Grid.SetColumn(dot, 0);
                grid.Children.Add(dot);

                var nameText = new TextBlock
                {
                    Text = WorkspaceDisplayName(ws),
                    FontSize = 12.5,
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = Res("Fg"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(nameText, 1);
                grid.Children.Add(nameText);

                var countBadge = new TextBlock
                {
                    Text = count.ToString(),
                    FontSize = 11,
                    Foreground = Res("FgMuted"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 4, 0),
                };
                Grid.SetColumn(countBadge, 2);
                grid.Children.Add(countBadge);

                if (ws.Id != "default" && _prefs.Workspaces.Count > 1)
                {
                    var delBtn = new Button
                    {
                        Style = (Style)FindResource("IconButton"),
                        Width = 24,
                        Height = 24,
                        ToolTip = Loc.T("Çalışma alanını sil"),
                        Content = new System.Windows.Shapes.Path
                        {
                            Style = (Style)FindResource("Icon"),
                            Data = (Geometry)FindResource("IconTrash"),
                            Width = 11,
                            Height = 11,
                        },
                    };
                    delBtn.Click += (_, ev) =>
                    {
                        ev.Handled = true;
                        DeleteWorkspace(ws.Id);
                        RebuildList();
                    };
                    Grid.SetColumn(delBtn, 3);
                    grid.Children.Add(delBtn);
                }

                row.Child = grid;
                var targetId = ws.Id;
                row.MouseLeftButtonUp += (_, _) =>
                {
                    _workspacePopup?.CloseOnce();
                    _workspacePopup = null;
                    SwitchWorkspace(targetId);
                };
                list.Children.Add(row);
            }
        }
        RebuildList();

        root.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(4, 6, 4, 8) });

        var colorIndex = 0;
        var addGrid = new Grid();
        addGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        addGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var colorDot = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = BrushFromHex(BrowserTab.GroupColors[0].Hex, Res("Accent")),
        };
        var colorPick = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 30,
            Height = 30,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = Loc.T("Renk değiştir"),
            Content = colorDot,
        };
        colorPick.Click += (_, _) =>
        {
            colorIndex = (colorIndex + 1) % BrowserTab.GroupColors.Length;
            colorDot.Fill = BrushFromHex(BrowserTab.GroupColors[colorIndex].Hex, Res("Accent"));
        };
        Grid.SetColumn(colorPick, 0);
        addGrid.Children.Add(colorPick);

        var nameBox = new TextBox
        {
            Height = 30,
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 12,
            ToolTip = Loc.T("Yeni çalışma alanı adı"),
        };
        System.Windows.Automation.AutomationProperties.SetName(nameBox, Loc.T("Yeni çalışma alanı adı"));
        Grid.SetColumn(nameBox, 1);
        addGrid.Children.Add(nameBox);

        void CreateWorkspace()
        {
            var raw = nameBox.Text.Trim();
            if (raw.Length == 0) return;
            var name = raw.Length > 24 ? raw[..24] : raw;
            var ws = new WorkspaceDef
            {
                Id = "ws-" + Guid.NewGuid().ToString("N")[..6],
                Name = name,
                Color = BrowserTab.GroupColors[colorIndex].Hex,
            };
            _prefs.Workspaces.Add(ws);
            _prefs.Save();
            _workspacePopup?.CloseOnce();
            _workspacePopup = null;
            SwitchWorkspace(ws.Id);
        }

        nameBox.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { CreateWorkspace(); ke.Handled = true; }
        };

        var addBtn = new Button
        {
            Content = Loc.T("Ekle"),
            Padding = new Thickness(12, 4, 12, 4),
            Height = 30,
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 12,
        };
        addBtn.Click += (_, _) => CreateWorkspace();
        Grid.SetColumn(addBtn, 2);
        addGrid.Children.Add(addBtn);

        root.Children.Add(addGrid);

        _workspacePopup = new PopupWindow(this, WorkspaceBtn, root, 290);
        _workspacePopup.Closed += (_, _) => _workspacePopup = null;
        _workspacePopup.Show();
        nameBox.Focus();
    }

    private void DeleteWorkspace(string workspaceId)
    {
        if (workspaceId == "default" || _prefs.Workspaces.Count <= 1) return;
        foreach (var tab in _tabs.Where(t => t.Workspace == workspaceId))
            tab.Workspace = "default";
        _prefs.Workspaces.RemoveAll(w => w.Id == workspaceId);
        if (_prefs.ActiveWorkspace == workspaceId)
            _prefs.ActiveWorkspace = "default";
        _prefs.Save();
        UpdateWorkspaceButton();
        ApplyWorkspaceVisibility();
        RefreshGroupVisibility();
        SaveSession();
    }
}
