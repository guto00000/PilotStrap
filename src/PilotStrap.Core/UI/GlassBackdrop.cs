using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace PilotStrap.Core.UI;

/// <summary>
/// Visual "vidro líquido": fundo acrílico do Windows 11 (desfoca o que está atrás da janela) e
/// barras/janela translúcidas por cima. No Windows 10 ou se o DWM recusar, fica tudo sólido como antes.
/// </summary>
public static class GlassBackdrop
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmSystemBackdropType = 38;
    private const int BackdropAcrylic = 3;
    private const int CornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    // Fundo acrílico do sistema existe a partir do Windows 11 22H2 (build 22621).
    public static bool IsSupported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>Chamar no construtor da janela, depois de InitializeComponent.</summary>
    public static void Enable(Window window)
    {
        if (!IsSupported)
            return;
        window.SourceInitialized += (_, _) => Apply(window);
    }

    private static void Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        int on = 1, round = CornerRound, acrylic = BackdropAcrylic;
        DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref on, sizeof(int));
        DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref round, sizeof(int));
        if (DwmSetWindowAttribute(hwnd, DwmSystemBackdropType, ref acrylic, sizeof(int)) != 0)
            return; // DWM recusou: mantém o visual sólido.

        var chrome = WindowChrome.GetWindowChrome(window);
        if (chrome is not null)
            chrome.GlassFrameThickness = new Thickness(-1);
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = Colors.Transparent;

        // Translúcido o bastante para o acrílico aparecer, escuro o bastante para o texto ler bem.
        window.Background = Tint(window, "WindowBackgroundBrush", 0xA6);
        window.Resources["TitleBarBrush"] = Tint(window, "TitleBarBrush", 0x8C);
        window.Resources["SidebarBrush"] = Tint(window, "SidebarBrush", 0x8C);
        window.Resources["FooterBarBrush"] = Tint(window, "FooterBarBrush", 0x8C);
    }

    private static Brush Tint(Window window, string key, byte alpha)
    {
        var color = (window.TryFindResource(key) as SolidColorBrush)?.Color ?? Color.FromRgb(0x0E, 0x10, 0x13);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
}
