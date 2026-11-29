using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using Avalonia.Media;

namespace Tracker.Desktop;

internal static class Program
{
    internal static string SettingsRoot { get; private set; } = "";

    [STAThread]
    public static int Main(string[] args)
    {
        bool smoke = args.Length > 0 && args[0] == "--smoke-test";
        string? source = smoke && args.Length > 1 ? args[1] : null;
        string? capture = smoke && args.Length == 4 && args[2] == "--capture" ? Path.GetFullPath(args[3]) : null;
        if (smoke && (source is null || !Directory.Exists(source)))
        {
            Console.Error.WriteLine("Pass the example library directory after --smoke-test.");
            return 2;
        }

        string? fixture = null;
        try
        {
            if (source is not null)
            {
                fixture = Path.Combine(Path.GetTempPath(), "Tracker-desktop-test-" + Guid.NewGuid().ToString("N"));
                SettingsRoot = Path.Combine(fixture, "settings");
                string library = Path.Combine(fixture, "V3 library");
                CopyLibrary(source, library);
                DesktopApp.SmokeLibrary = library;
                DesktopApp.CaptureDirectory = capture;
            }
            else
            {
                string config = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string? overrideRoot = Environment.GetEnvironmentVariable("TRACKER_SETTINGS_DIR");
                SettingsRoot = string.IsNullOrWhiteSpace(overrideRoot)
                    ? Path.Combine(config, "TrackerV3")
                    : Path.GetFullPath(overrideRoot);
                DesktopApp.RequestedLibrary = args.Length switch
                {
                    0 => null,
                    2 when args[0] == "--library" => args[1],
                    1 when !args[0].StartsWith("--", StringComparison.Ordinal) => args[0],
                    _ => throw new ArgumentException("Usage: Tracker.Desktop [--library path]")
                };
            }

            Directory.CreateDirectory(SettingsRoot);
            return AppBuilder.Configure<DesktopApp>()
                .UsePlatformDetect()
                .LogToTrace()
                .StartWithClassicDesktopLifetime([], ShutdownMode.OnMainWindowClose);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            TrackerTemp.Cleanup(includeCommitted: false);
            if (fixture is not null && Directory.Exists(fixture))
                Directory.Delete(fixture, recursive: true);
        }
    }

    static void CopyLibrary(string source, string destination)
    {
        string root = Path.GetFullPath(source);
        Directory.CreateDirectory(destination);
        foreach (var path in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(root, path)));
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            if (!Library.IsIndexFile(path))
                File.Copy(path, Path.Combine(destination, Path.GetRelativePath(root, path)));
    }
}

internal sealed class DesktopApp : Application
{
    internal static string? RequestedLibrary { get; set; }
    internal static string? SmokeLibrary { get; set; }
    internal static string? CaptureDirectory { get; set; }

    public override void Initialize()
    {
        Name = "Tracker";
        RequestedThemeVariant = ThemeVariant.Light;
        var theme = new FluentTheme();
        theme.Palettes.Add(ThemeVariant.Light, new ColorPaletteResources { Accent = Color.Parse("#73000A") });
        Styles.Add(theme);
        foreach (string key in new[]
        {
            "DataGridRowSelectedBackgroundBrush", "DataGridRowSelectedHoveredBackgroundBrush",
            "DataGridRowSelectedUnfocusedBackgroundBrush", "DataGridRowSelectedHoveredUnfocusedBackgroundBrush",
            "ListItemBackgroundSelected", "ListItemBackgroundSelectedPointerOver", "ListItemBackgroundSelectedPressed",
            "TreeViewItemBackgroundSelected", "TreeViewItemBackgroundSelectedPointerOver", "TreeViewItemBackgroundSelectedPressed"
        })
            Resources[key] = DesktopPalette.AccentTint;
        foreach (string key in new[]
        {
            "DataGridRowSelectedBackgroundOpacity", "DataGridRowSelectedHoveredBackgroundOpacity",
            "DataGridRowSelectedUnfocusedBackgroundOpacity", "DataGridRowSelectedHoveredUnfocusedBackgroundOpacity"
        })
            Resources[key] = 1d;
        Resources["TextControlPlaceholderForeground"] = DesktopPalette.Muted;
        var gridTheme = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml");
        Styles.Add(new StyleInclude(gridTheme) { Source = gridTheme });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            window.Opened += async (_, _) =>
            {
                if (SmokeLibrary is not null)
                {
                    int result = await window.RunSmokeTestAsync(SmokeLibrary, CaptureDirectory);
                    await window.CloseWorkspaceAsync();
                    desktop.Shutdown(result);
                }
                else
                {
                    await window.StartAsync(RequestedLibrary);
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
