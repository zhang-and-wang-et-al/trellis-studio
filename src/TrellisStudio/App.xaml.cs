using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace TrellisStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = de;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("de-DE")));
        FrameworkContentElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.Documents.TextElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("de-DE")));
        DispatcherUnhandledException += (_, a) => { MessageBox.Show(a.Exception.Message, "Unerwarteter Fehler", MessageBoxButton.OK, MessageBoxImage.Error); a.Handled = true; };
        // One accent colour everywhere, not the one of the Windows theme.
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(System.Windows.Media.Color.FromRgb(0x1B, 0x6E, 0x8C), Wpf.Ui.Appearance.ApplicationTheme.Light);
        base.OnStartup(e);
    }
}

public sealed class NotConverter : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => t == typeof(Visibility) ? (v is true ? Visibility.Collapsed : Visibility.Visible) : v is not true;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => v is not true;
}

/// <summary>For radio buttons: checked while the value equals the parameter.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c)
    {
        bool same = string.Equals(v?.ToString(), p?.ToString(), StringComparison.Ordinal);
        return t == typeof(Visibility) ? (same ? Visibility.Visible : Visibility.Collapsed) : same;
    }
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => v is not true ? Binding.DoNothing : t == typeof(int) ? int.Parse((string)p) : t.IsEnum ? Enum.Parse(t, (string)p) : p;
}

public sealed class HasValueConverter : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c)
    {
        bool has = v != null && v is not "";
        return t == typeof(Visibility) ? (has ? Visibility.Visible : Visibility.Collapsed) : has;
    }
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
