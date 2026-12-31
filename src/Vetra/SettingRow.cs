using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>
/// Ayarlar ekranındaki bir satır: solda başlık ve açıklama, sağda (içerik olarak verilen) kontrol.
/// Görünümü Theme.xaml'de tanımlıdır.
/// </summary>
public sealed class SettingRow : ContentControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata(""));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata(""));

    /// <summary>Başlığın yanındaki küçük etiket ("Yeni"); boşsa görünmez.</summary>
    public static readonly DependencyProperty BadgeProperty =
        DependencyProperty.Register(nameof(Badge), typeof(string), typeof(SettingRow), new PropertyMetadata(""));

    public string Badge
    {
        get => (string)GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }
}
