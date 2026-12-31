using System.IO;
using System.Windows;
using System.Windows.Controls;
using Vetra.Cef;

namespace Vetra;

/// <summary>Konteyner sekmeleri: İş, Kişisel, Banka gibi adlı ve birbirinden yalıtılmış profiller.</summary>
public partial class MainWindow
{
    private string ContainerProfileName(string name) => _prefs.ContainerProfile(name);

    private void OpenContainerMenu(FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var name in _prefs.Containers.ToList())
        {
            var n = name;
            var mi = new MenuItem { Header = "◆ " + n };
            mi.Click += (_, _) => _ = AddTabAsync(null, container: n);
            menu.Items.Add(mi);
        }
        if (_prefs.Containers.Count > 0) menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Yeni ayrı hesap…" };
        add.Click += (_, _) => AddContainer();
        menu.Items.Add(add);
        if (_prefs.Containers.Count > 0)
        {
            var del = new MenuItem { Header = "Ayrı hesabı sil" };
            foreach (var name in _prefs.Containers.ToList())
            {
                var n = name;
                var mi = new MenuItem { Header = n };
                mi.Click += async (_, _) => await DeleteContainerAsync(n);
                del.Items.Add(mi);
            }
            menu.Items.Add(del);
        }
        menu.IsOpen = true;
    }

    private void AddContainer()
    {
        var name = AskFolderName(Loc.T("Hesabın adı (örneğin İş)"), Loc.T("Yeni ayrı hesap"));
        if (name is null) return;
        name = name.Trim();
        if (name.Length > 30) name = name[..30];
        if (_prefs.Containers.Any(c => string.Equals(c, name, StringComparison.CurrentCultureIgnoreCase)) || _prefs.Containers.Count >= 12)
        {
            ShowToast("Bu ad kullanılıyor ya da en çok 12 olan ayrı hesap sayısı doldu.");
            return;
        }
        _prefs.Containers.Add(name);
        _prefs.ContainerIds.Remove(name); // yeni kimlik: aynı adla önce silinmiş bir konteynerin kalıntısı kullanılmaz
        try { _prefs.Save(); } catch { }
        _ = AddTabAsync(null, container: name);
    }

    /// <summary>Konteyneri ve bütün verisini (çerez, depolama, önbellek) siler; açık sekmeleri kapanır.</summary>
    private Task DeleteContainerAsync(string name)
    {
        if (Msg.Show(this, Loc.Fmt("“{0}” ayrı hesabı silinsin mi? Orada giriş yaptığınız bütün sitelerden çıkış yapılır. Bu geri alınamaz.", name), "Ayrı hesabı sil",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return Task.CompletedTask;
        foreach (var t in _tabs.Where(t => t.ContainerName == name).ToList()) CloseTab(t);
        try
        {
            var dir = Path.Combine(CefRuntimeHost.ContainersRoot, ContainerProfileName(name));
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
        _prefs.Containers.RemoveAll(c => c == name);
        _prefs.ContainerIds.Remove(name);
        try { _prefs.Save(); } catch { }
        ShowToast("Ayrı hesap silindi.");
        return Task.CompletedTask;
    }
}
