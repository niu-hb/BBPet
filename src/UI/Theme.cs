using System.Windows;
using System.Windows.Media;

namespace BBPet;

internal enum UiTheme { Midnight, Mecha }

// Colors and shapes shared by every panel. Panels refer to them with DynamicResource, so replacing the dictionary
// of the application restyles open windows as well.
internal static class Theme
{
    public static readonly (UiTheme Value, string Label)[] Choices =
        [(UiTheme.Midnight, "深空蓝"), (UiTheme.Mecha, "白色机甲")];
    private static ResourceDictionary? applied;

    public static UiTheme Current { get; private set; }

    public static void Apply(UiTheme theme)
    {
        if (applied is not null && theme == Current)
            return;
        var next = new ResourceDictionary { Source = new Uri($"/BBPet;component/src/UI/Themes/{theme}.xaml", UriKind.Relative) };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        // Add before removing, so that no resource is missing in between.
        dictionaries.Add(next);
        if (applied is not null)
            dictionaries.Remove(applied);
        applied = next;
        Current = theme;
    }

    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    public static double PanelCut => (double)Application.Current.FindResource(nameof(PanelCut));

    // The Fluent controls that BBPet does not restyle, such as check boxes, follow the window's theme mode.
#pragma warning disable WPF0001 // ThemeMode is still marked as experimental.
    public static void ApplyMode(Window window) =>
        window.ThemeMode = Current == UiTheme.Mecha ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
}
