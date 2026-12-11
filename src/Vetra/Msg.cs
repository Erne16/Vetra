using System.Windows;

namespace Vetra;

/// <summary>MessageBox sarmalayıcısı: metin ve başlık geçerli dile çevrilir (Loc.T).</summary>
public static class Msg
{
    public static MessageBoxResult Show(string text, string caption = "", MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
        => MessageBox.Show(Loc.T(text), Loc.T(caption), button, icon, defaultResult);

    public static MessageBoxResult Show(Window? owner, string text, string caption = "", MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
        => owner is null ? Show(text, caption, button, icon, defaultResult) : MessageBox.Show(owner, Loc.T(text), Loc.T(caption), button, icon, defaultResult);
}
