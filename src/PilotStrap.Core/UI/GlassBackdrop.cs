using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace PilotStrap.Core.UI;

/// <summary>
/// Visual "vidro líquido". Janelas normais: acrílico do Windows 11 com véu escuro. Janelas com
/// AllowsTransparency (launcher): desfoque transparente de verdade, que continua sem foco.
/// No Windows 10 ou se o Windows recusar, fica tudo sólido como antes.
/// </summary>
public static class GlassBackdrop
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmSystemBackdropType = 38;
    private const int BackdropAcrylic = 3;
    private const int WcaAccentPolicy = 19;
    private const int AccentBlurBehind = 3;
    private const int CornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int State, Flags, GradientColor, AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionAttributeData { public int Attribute; public IntPtr Data; public int Size; }

    [DllImport("user32.dll")]
    private static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref CompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    // Cantos redondos e tema escuro da moldura existem a partir do Windows 11 22H2 (build 22621).
    public static bool IsSupported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>
    /// Chamar no construtor da janela, depois de InitializeComponent. windowAlpha: quanto o fundo cobre o
    /// desfoque (0xC8 = quase preto, para páginas cheias de texto; quanto menor, mais transparente).
    /// </summary>
    public static void Enable(Window window, byte windowAlpha = 0xC8)
    {
        if (!IsSupported)
            return;
        window.SourceInitialized += (_, _) => Apply(window, windowAlpha);
    }

    private static void Apply(Window window, byte windowAlpha)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        int on = 1, round = CornerRound, acrylic = BackdropAcrylic;
        DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref on, sizeof(int));

        // Janela com transparência por pixel (launcher): desfoque transparente, que segue o alfa do WPF
        // e não vira cinza sem foco. Só funciona nesse tipo de janela; nas outras daria preto.
        if (window.AllowsTransparency)
        {
            if (BlurBehind(hwnd))
                window.Background = Tint(window, "WindowBackgroundBrush", windowAlpha);
            // Sem moldura do Windows, maximizar cobriria a barra de tarefas: limita à área útil do monitor.
            HwndSource.FromHwnd(hwnd)?.AddHook(KeepOffTaskbar);
            return;
        }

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

        // Véu preto neutro do modo night do site por cima do acrílico. As barras já são vidro no tema.
        window.Background = Tint(window, "WindowBackgroundBrush", windowAlpha);
    }

    private const int WmGetMinMaxInfo = 0x0024;
    private const int MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public int ResX, ResY, MaxSizeX, MaxSizeY, MaxPosX, MaxPosY, MinTrackX, MinTrackY, MaxTrackX, MaxTrackY; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private static IntPtr KeepOffTaskbar(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo)
            return IntPtr.Zero;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info))
            return IntPtr.Zero;
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        mmi.MaxPosX = info.Work.Left - info.Monitor.Left;
        mmi.MaxPosY = info.Work.Top - info.Monitor.Top;
        mmi.MaxSizeX = info.Work.Right - info.Work.Left;
        mmi.MaxSizeY = info.Work.Bottom - info.Work.Top;
        Marshal.StructureToPtr(mmi, lParam, false);
        return IntPtr.Zero; // deixa o WPF aplicar MinWidth/MinHeight por cima
    }

    private static bool BlurBehind(IntPtr hwnd)
    {
        var accent = new AccentPolicy { State = AccentBlurBehind };
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new CompositionAttributeData { Attribute = WcaAccentPolicy, Data = ptr, Size = size };
            return SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static Brush Tint(Window window, string key, byte alpha)
    {
        var color = (window.TryFindResource(key) as SolidColorBrush)?.Color ?? Color.FromRgb(0x05, 0x05, 0x05);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
}
