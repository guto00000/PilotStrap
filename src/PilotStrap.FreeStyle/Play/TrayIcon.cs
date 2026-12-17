using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using PilotStrap.Core.Models;

namespace PilotStrap.FreeStyle.Play;

/// <summary>O que o ícone da bandeja mostra num dado momento (puro, para testar sem Windows).</summary>
public sealed record TrayPlan(bool Visible, string Tooltip, string Header, string? ShareLink);

public static class TrayPlanner
{
    /// <summary>O Windows corta a dica da bandeja em 127 caracteres.</summary>
    public const int MaxTooltip = 127;

    /// <summary>
    /// Ícone só enquanto o Roblox está aberto (é quando o FreeStyle fica em segundo plano cuidando do Discord e da
    /// resolução). Com partida detectada, oferece o link do servidor para mandar a um amigo.
    /// </summary>
    public static TrayPlan Plan(bool robloxRunning, ServerSessionInfo? session)
    {
        if (!robloxRunning)
        {
            return new TrayPlan(false, "PilotStrap FreeStyle", "Roblox fechado", null);
        }

        var game = session is null ? null
            : string.IsNullOrWhiteSpace(session.GameName) ? $"Place {session.PlaceId}" : session.GameName.Trim();
        var header = game is null ? "Roblox aberto (fora de partida)" : $"Jogando: {game}";
        var tooltip = $"PilotStrap FreeStyle — {header}";
        if (tooltip.Length > MaxTooltip)
        {
            tooltip = tooltip[..(MaxTooltip - 1)] + "…";
        }

        return new TrayPlan(true, tooltip, header, BuildShareLink(session?.PlaceId, session?.JobId));
    }

    /// <summary>Link do servidor que abre no navegador de quem recebe (clicável no Discord).</summary>
    public static string? BuildShareLink(string? placeId, string? jobId)
    {
        if (!long.TryParse(placeId, out var place) || place <= 0 || !Guid.TryParse(jobId, out var job))
        {
            return null;
        }

        return $"https://www.roblox.com/games/start?placeId={place}&gameInstanceId={job:D}";
    }
}

/// <summary>
/// Ícone na área de notificação do Windows (FreeStyle). Feito direto com Shell_NotifyIcon para não puxar o
/// WinForms (deixaria o .exe bem maior); o menu é um ContextMenu do WPF, no tema do app.
/// Só usa a janela invisível dele para receber os cliques; não injeta nada em lugar nenhum.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8000 + 41; // WM_APP + 41
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int NimAdd = 0, NimModify = 1, NimDelete = 2;
    private const int NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifInfo = 0x10;
    private const int NiifInfo = 0x1;
    private const int NinBalloonUserClick = 0x0405;

    private readonly HwndSource _sink;
    private readonly IntPtr _icon;
    private readonly bool _ownsIcon;
    private readonly int _taskbarCreated;
    private readonly Action _openSettings;
    private readonly Action _exit;
    private readonly MenuItem _header;
    private readonly MenuItem _copyLink;
    private readonly MenuItem _otherServer;
    private readonly Action? _notificationClick;
    private TrayPlan _plan = TrayPlanner.Plan(false, null);
    private bool _added;

    public TrayIcon(Action openSettings, Action exit, Action? rejoinLastServer = null, Action? tryOtherServer = null, Action? notificationClick = null)
    {
        _notificationClick = notificationClick;
        _openSettings = openSettings;
        _exit = exit;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _sink = new HwndSource(new HwndSourceParameters("PilotStrapFreeStyleTray") { Width = 0, Height = 0, WindowStyle = 0 });
        _sink.AddHook(WndProc);

        var small = new IntPtr[1];
        if (Environment.ProcessPath is { } exe && ExtractIconEx(exe, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero)
        {
            _icon = small[0];
            _ownsIcon = true;
        }
        else
        {
            _icon = LoadIcon(IntPtr.Zero, (IntPtr)32512); // ícone padrão de aplicativo
        }

        _header = new MenuItem { IsEnabled = false };
        _copyLink = new MenuItem { Header = "Copiar link deste servidor", ToolTip = "Link que abre direto neste servidor (para mandar a um amigo)" };
        _copyLink.Click += (_, _) =>
        {
            if (_plan.ShareLink is { } link)
            {
                try
                {
                    Clipboard.SetText(link);
                }
                catch (ExternalException)
                {
                    // área de transferência ocupada por outro programa: o jogador tenta de novo
                }
            }
        };

        var rejoin = new MenuItem { Header = "Reentrar no último servidor", ToolTip = "Volta para o servidor da última partida (útil depois de cair)" };
        rejoin.Click += (_, _) => rejoinLastServer?.Invoke();
        rejoin.Visibility = rejoinLastServer is null ? Visibility.Collapsed : Visibility.Visible;
        _otherServer = new MenuItem { Header = "Tentar outro servidor", ToolTip = "Sai desta partida e deixa o Roblox escolher outro servidor do mesmo jogo" };
        _otherServer.Click += (_, _) => tryOtherServer?.Invoke();
        var settings = new MenuItem { Header = "Abrir o PilotStrap", FontWeight = FontWeights.SemiBold };
        settings.Click += (_, _) => _openSettings();
        var logs = new MenuItem { Header = "Abrir pasta de logs do Roblox" };
        logs.Click += (_, _) => OpenRobloxLogs();
        var latestLog = new MenuItem { Header = "Abrir o log desta partida" };
        latestLog.Click += (_, _) => OpenLatestRobloxLog();
        var killRoblox = new MenuItem { Header = "Fechar o Roblox", ToolTip = "Fecha o Roblox na hora (útil quando ele trava)" };
        killRoblox.Click += (_, _) => CloseRoblox();
        var quit = new MenuItem { Header = "Fechar o PilotStrap (o Roblox continua)" };
        quit.Click += (_, _) => _exit();

        Menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        Menu.Items.Add(_header);
        Menu.Items.Add(new Separator());
        Menu.Items.Add(_copyLink);
        Menu.Items.Add(rejoin);
        Menu.Items.Add(_otherServer);
        Menu.Items.Add(settings);
        Menu.Items.Add(logs);
        Menu.Items.Add(latestLog);
        Menu.Items.Add(new Separator());
        Menu.Items.Add(killRoblox);
        Menu.Items.Add(quit);
        ApplyMenu();
    }

    /// <summary>Menu do clique direito (público para o QA capturar).</summary>
    public ContextMenu Menu { get; }

    /// <summary>True se o Windows aceitou o ícone (para o QA).</summary>
    public bool IsShown => _added;

    public TrayPlan CurrentPlan => _plan;

    public void Update(TrayPlan plan)
    {
        _plan = plan;
        ApplyMenu();
        if (plan.Visible)
        {
            var data = NewData();
            _added = _added ? Shell_NotifyIcon(NimModify, ref data) || Shell_NotifyIcon(NimAdd, ref data) : Shell_NotifyIcon(NimAdd, ref data);
        }
        else
        {
            Remove();
        }
    }

    /// <summary>Notificação do Windows presa ao ícone (só aparece com ele na bandeja).</summary>
    public void Notify(string title, string text)
    {
        if (!_added)
        {
            return;
        }

        var data = NewData();
        data.uFlags |= NifInfo;
        data.szInfoTitle = title; // o Windows corta em 63 e 255 caracteres
        data.szInfo = text;
        data.dwInfoFlags = NiifInfo;
        Shell_NotifyIcon(NimModify, ref data);
    }

    /// <summary>Abre o menu onde o mouse está (também usado pelo QA).</summary>
    public void ShowMenu()
    {
        SetForegroundWindow(_sink.Handle); // sem isto o menu não fecha ao clicar fora
        Menu.IsOpen = true;
        if (PresentationSource.FromVisual(Menu) is HwndSource popup)
        {
            SetForegroundWindow(popup.Handle);
        }
    }

    private void ApplyMenu()
    {
        _header.Header = _plan.Header;
        _copyLink.IsEnabled = _plan.ShareLink is not null;
        _otherServer.IsEnabled = _plan.ShareLink is not null;
    }

    private NOTIFYICONDATAW NewData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _sink.Handle,
        uID = 1,
        uFlags = NifMessage | NifIcon | NifTip,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _plan.Tooltip
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            switch ((int)(lParam.ToInt64() & 0xFFFF)) // evento na palavra baixa
            {
                case WmRButtonUp:
                    ShowMenu();
                    handled = true;
                    break;
                case WmLButtonUp:
                case WmLButtonDblClk:
                    _openSettings();
                    handled = true;
                    break;
                case NinBalloonUserClick:
                    _notificationClick?.Invoke();
                    handled = true;
                    break;
            }
        }
        else if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            // O Explorer reiniciou: o ícone some da bandeja e precisa ser posto de novo.
            _added = false;
            Update(_plan);
        }

        return IntPtr.Zero;
    }

    /// <summary>Abre o .log mais recente do Roblox no editor de texto padrão.</summary>
    private static void OpenLatestRobloxLog()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");
        var latest = Directory.Exists(dir)
            ? new DirectoryInfo(dir).EnumerateFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
            : null;
        if (latest is not null)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = latest.FullName, UseShellExecute = true });
        }
    }

    /// <summary>Fecha o Roblox (com confirmação): para quando o jogo trava e não responde.</summary>
    private static void CloseRoblox()
    {
        if (MessageBox.Show("Fechar o Roblox agora? O que não foi salvo no jogo se perde.", "PilotStrap FreeStyle",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        foreach (var process in System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta"))
        {
            using (process)
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // já fechou ou sem permissão
                }
            }
        }
    }

    private static void OpenRobloxLogs()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");
        if (!Directory.Exists(dir))
        {
            return;
        }

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void Remove()
    {
        if (!_added)
        {
            return;
        }

        var data = NewData();
        Shell_NotifyIcon(NimDelete, ref data);
        _added = false;
    }

    public void Dispose()
    {
        Menu.IsOpen = false;
        Remove();
        _sink.RemoveHook(WndProc);
        _sink.Dispose();
        if (_ownsIcon)
        {
            DestroyIcon(_icon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATAW data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW")]
    private static extern int ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, int count);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    private static extern int RegisterWindowMessage(string name);
}
