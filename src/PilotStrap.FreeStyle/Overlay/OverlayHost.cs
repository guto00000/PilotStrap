using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using static PilotStrap.FreeStyle.Overlay.OverlayNative;

namespace PilotStrap.FreeStyle.Overlay;

/// <summary>Opções do processo do overlay (--reshade-overlay).</summary>
public sealed class OverlayOptions
{
    /// <summary>ReShade64.dll baixado pelo FreeStyle; null = sem ReShade (só repassa a imagem; usado em testes).</summary>
    public string? ReShadeDllPath { get; init; }

    /// <summary>Pasta com o ReShade.ini do overlay (vira RESHADE_BASE_PATH_OVERRIDE).</summary>
    public string? ReShadeBasePath { get; init; }

    /// <summary>Janela alvo fixa (testes). Sem isso, procura a janela do Roblox Player.</summary>
    public nint TargetWindow { get; init; }

    public TimeSpan WaitForTarget { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>Tempo máximo rodando (testes). Zero = até o Roblox fechar.</summary>
    public TimeSpan MaxRunTime { get; init; }

    public string? LogPath { get; init; }
}

/// <summary>
/// Processo do overlay do FreeStyle — o mesmo jeito do RiShade/Unishade: captura a janela do Roblox com a captura
/// do próprio Windows, copia o frame (só na GPU) para uma janela por cima, transparente para cliques, e o ReShade —
/// carregado NESTE processo, nunca no Roblox — aplica os efeitos ao apresentar. Nada é injetado no jogo.
///
/// Otimizações para manter o FPS do jogo: nenhuma cópia passa pela CPU; só desenha quando chega frame novo; no
/// máximo um frame na fila (latência baixa); para de trabalhar quando o Roblox não está em primeiro plano ou está
/// minimizado; e o ReShade roda em modo de desempenho.
/// </summary>
public static class OverlayHost
{
    public const string MutexName = @"Local\PilotStrapFreeStyleReShadeOverlay";
    public const string StopEventName = @"Local\PilotStrapFreeStyleReShadeOverlayStop";

    public const int ExitOk = 0;
    public const int ExitAlreadyRunning = 1;
    public const int ExitNoTarget = 2;
    public const int ExitReShadeLoadFailed = 3;
    public const int ExitLeaguesClient = 4;
    public const int ExitCaptureUnsupported = 5;

    private const int HotkeyMenu = 1;

    public static int Run(OverlayOptions options)
    {
        using var log = OpenLog(options.LogPath);
        void Log(string text)
        {
            try
            {
                log?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
                log?.Flush();
            }
            catch (IOException)
            {
            }
        }

        using var mutex = new Mutex(true, MutexName, out bool owner);
        if (!owner)
        {
            Log("Outro overlay já está rodando.");
            return ExitAlreadyRunning;
        }

        using var stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
        stopEvent.Reset();

        if (!GraphicsCaptureSession.IsSupported())
        {
            Log("Captura de janela não suportada neste Windows.");
            return ExitCaptureUnsupported;
        }

        // Coordenadas em pixels reais (sem a escala de DPI do Windows) para cobrir o jogo certinho.
        SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        if (options.ReShadeDllPath is not null)
        {
            if (options.ReShadeBasePath is not null)
            {
                Environment.SetEnvironmentVariable("RESHADE_BASE_PATH_OVERRIDE", options.ReShadeBasePath);
            }

            // O ReShade entra só AQUI, no processo do overlay, antes de qualquer dispositivo Direct3D ser criado.
            if (LoadLibrary(options.ReShadeDllPath) == 0)
            {
                Log($"Falha ao carregar o ReShade: erro {Marshal.GetLastWin32Error()}.");
                return ExitReShadeLoadFailed;
            }

            Log("ReShade carregado no processo do overlay.");
        }

        var target = options.TargetWindow != 0 ? options.TargetWindow : WaitForRobloxWindow(options.WaitForTarget, stopEvent, Log);
        if (target == 0)
        {
            Log("Janela do Roblox não encontrada.");
            return ExitNoTarget;
        }

        if (OverlayTargeting.IsLeaguesClientPath(ProcessImagePath(target)))
        {
            Log("Roblox aberto pela edição Leagues: o overlay não roda em partidas de liga.");
            return ExitLeaguesClient;
        }

        try
        {
            using var session = new OverlaySession(target, Log);
            return session.Loop(stopEvent, options.MaxRunTime);
        }
        catch (Exception ex) when (ex is COMException or SharpGen.Runtime.SharpGenException or InvalidOperationException or ArgumentException)
        {
            Log($"Overlay encerrado por erro: {ex.GetType().Name}: {ex.Message}");
            return ExitCaptureUnsupported;
        }
    }

    /// <summary>Pede para o overlay em execução fechar (o processo da interface usa isso).</summary>
    public static void RequestStop()
    {
        if (EventWaitHandle.TryOpenExisting(StopEventName, out var handle))
        {
            using (handle)
            {
                handle.Set();
            }
        }
    }

    public static bool IsRunning()
    {
        if (Mutex.TryOpenExisting(MutexName, out var mutex))
        {
            mutex.Dispose();
            return true;
        }

        return false;
    }

    private static nint WaitForRobloxWindow(TimeSpan timeout, WaitHandle stop, Action<string> log)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            var hwnd = OverlayTargeting.PickRobloxWindow(RobloxWindowCandidates());
            if (hwnd != 0)
            {
                log($"Janela do Roblox encontrada após {watch.Elapsed.TotalSeconds:0.0}s.");
                return hwnd;
            }

            if (stop.WaitOne(500))
            {
                return 0;
            }
        }

        return 0;
    }

    private static StreamWriter? OpenLog(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new StreamWriter(path, append: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Janela, dispositivo, swapchain e captura de uma sessão do overlay.</summary>
    private sealed class OverlaySession : IDisposable
    {
        private readonly nint _target;
        private readonly Action<string> _log;
        private readonly WndProc _wndProc;
        private readonly nint _window;
        private readonly ID3D11Device _device;
        private readonly ID3D11DeviceContext _context;
        private readonly IDXGISwapChain1 _swapChain;
        private readonly IDCompositionDevice? _composition;
        private readonly IDCompositionTarget? _compositionTarget;
        private readonly IDCompositionVisual? _compositionVisual;
        private readonly Direct3D11CaptureFramePool _framePool;
        private readonly GraphicsCaptureSession _captureSession;
        private readonly AutoResetEvent _frameArrived = new(false);
        private Windows.Graphics.SizeInt32 _poolSize;
        private int _bufferWidth;
        private int _bufferHeight;
        private ScreenRect _placement;
        private bool _visible;
        private bool _hotkeyRegistered;
        private bool _menuOpen;
        private long _presented;

        public OverlaySession(nint target, Action<string> log)
        {
            _target = target;
            _log = log;
            var client = ClientRectOnScreen(target);
            _bufferWidth = Math.Max(1, client.Width);
            _bufferHeight = Math.Max(1, client.Height);

            // Dispositivo D3D11 no mesmo adaptador padrão do jogo; BGRA para casar com o formato da captura.
            D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                    new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 }, out _device!, out _context!)
                .CheckError();
            using var dxgiDevice = _device.QueryInterface<IDXGIDevice1>();
            dxgiDevice.MaximumFrameLatency = 1; // no máximo 1 frame na fila: menos atraso sobre o jogo
            using var adapter = dxgiDevice.GetAdapter();
            using var factory = adapter.GetParent<IDXGIFactory2>();

            // Janela por cima do jogo, sem foco, fora da barra de tarefas e transparente para cliques.
            _wndProc = WindowProcedure;
            var className = "PilotStrapReShadeOverlay";
            var wc = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = GetModuleHandle(null),
                lpszClassName = className
            };
            RegisterClassEx(ref wc);

            var desc = new SwapChainDescription1
            {
                Width = (uint)_bufferWidth,
                Height = (uint)_bufferHeight,
                Format = Format.B8G8R8A8_UNorm,
                BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipDiscard,
                AlphaMode = AlphaMode.Ignore
            };

            // 1ª opção: swapchain da própria janela (o menu do ReShade recebe teclado/mouse).
            // Se o Windows não aceitar flip em janela "layered", cai para DirectComposition (sem menu no jogo).
            _window = CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT,
                className, "PilotStrap ReShade", WS_POPUP, client.Left, client.Top, _bufferWidth, _bufferHeight, 0, 0, wc.hInstance, 0);
            SetLayeredWindowAttributes(_window, 0, 255, LWA_ALPHA);
            try
            {
                _swapChain = factory.CreateSwapChainForHwnd(_device, _window, desc, null, null);
                factory.MakeWindowAssociation(_window, WindowAssociationFlags.IgnoreAll);
                _log("Swapchain na janela do overlay (menu do ReShade disponível com Home).");
            }
            catch (SharpGen.Runtime.SharpGenException ex)
            {
                _log($"Swapchain na janela recusada ({ex.ResultCode}); usando DirectComposition.");
                DestroyWindow(_window);
                _window = CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP,
                    className, "PilotStrap ReShade", WS_POPUP, client.Left, client.Top, _bufferWidth, _bufferHeight, 0, 0, wc.hInstance, 0);
                desc.SwapEffect = SwapEffect.FlipSequential;
                desc.AlphaMode = AlphaMode.Premultiplied;
                _swapChain = factory.CreateSwapChainForComposition(_device, desc, null);
                _composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
                _composition.CreateTargetForHwnd(_window, true, out _compositionTarget).CheckError();
                _compositionVisual = _composition.CreateVisual();
                _compositionVisual.SetContent(_swapChain).CheckError();
                _compositionTarget!.SetRoot(_compositionVisual).CheckError();
                _composition.Commit().CheckError();
            }

            // Captura só da janela do Roblox: sem cursor e sem borda amarela. A taxa de frames já fica no limite do
            // monitor porque o FPS do FreeStyle (modo Automático) trava o Roblox nela.
            var winrtDevice = CreateWinRtDevice(dxgiDevice);
            var item = CreateCaptureItemForWindow(target);
            _poolSize = item.Size;
            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
            _captureSession = _framePool.CreateCaptureSession(item);
            TrySet(() => _captureSession.IsCursorCaptureEnabled = false, "IsCursorCaptureEnabled");
            if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
            {
                TrySet(() => _captureSession.IsBorderRequired = false, "IsBorderRequired");
            }

            _framePool.FrameArrived += (_, _) => _frameArrived.Set();
            _captureSession.StartCapture();
            _log($"Capturando a janela do Roblox ({_poolSize.Width}x{_poolSize.Height}).");
        }

        private void TrySet(Action set, string name)
        {
            try
            {
                set();
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException)
            {
                _log($"{name} indisponível: {ex.Message}");
            }
        }

        public int Loop(WaitHandle stop, TimeSpan maxRunTime)
        {
            var handles = new[] { _frameArrived.SafeWaitHandle.DangerousGetHandle(), stop.SafeWaitHandle.DangerousGetHandle() };
            var watch = Stopwatch.StartNew();
            while (true)
            {
                while (PeekMessage(out var msg, 0, 0, 0, PM_REMOVE))
                {
                    if (msg.Message == WM_QUIT)
                    {
                        return ExitOk;
                    }

                    if (msg.Message == WM_HOTKEY && msg.WParam == HotkeyMenu)
                    {
                        ToggleMenu();
                        continue;
                    }

                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }

                if (stop.WaitOne(0) || !IsWindow(_target) || (maxRunTime > TimeSpan.Zero && watch.Elapsed > maxRunTime))
                {
                    _log($"Encerrando ({_presented} frames apresentados).");
                    return ExitOk;
                }

                UpdatePlacement();

                // Dorme até chegar frame novo, mensagem ou o pedido de parar (sem girar a CPU).
                var wait = MsgWaitForMultipleObjectsEx((uint)handles.Length, handles, 50, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
                if (wait == 0)
                {
                    DrainFrames();
                }
            }
        }

        private void DrainFrames()
        {
            Direct3D11CaptureFrame? latest = null;
            // Se chegaram vários frames, usa só o mais recente (os outros só aumentariam o atraso).
            while (_framePool.TryGetNextFrame() is { } frame)
            {
                latest?.Dispose();
                latest = frame;
            }

            if (latest is null)
            {
                return;
            }

            using (latest)
            {
                if (latest.ContentSize.Width != _poolSize.Width || latest.ContentSize.Height != _poolSize.Height)
                {
                    _poolSize = latest.ContentSize;
                    _framePool.Recreate(CreateWinRtDeviceForPool(), DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
                    return;
                }

                if (!_visible)
                {
                    return; // Roblox fora de foco ou minimizado: não gasta GPU com efeitos.
                }

                var client = ClientRectOnScreen(_target);
                if (client.IsEmpty)
                {
                    return;
                }

                EnsureBufferSize(client.Width, client.Height);
                using var source = TextureOf(latest.Surface);
                var crop = OverlayTargeting.ComputeCrop(FrameBounds(_target), client, latest.ContentSize.Width, latest.ContentSize.Height);
                if (crop.IsEmpty)
                {
                    return;
                }

                using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
                _context.CopySubresourceRegion(backBuffer, 0, 0, 0, 0, source, 0,
                    new Box(crop.Left, crop.Top, 0, crop.Right, crop.Bottom, 1));
                _swapChain.Present(0, PresentFlags.None); // o ReShade aplica os efeitos aqui
                _presented++;
            }
        }

        private Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice CreateWinRtDeviceForPool()
        {
            using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
            return CreateWinRtDevice(dxgiDevice);
        }

        private void EnsureBufferSize(int width, int height)
        {
            if (width == _bufferWidth && height == _bufferHeight)
            {
                return;
            }

            _bufferWidth = width;
            _bufferHeight = height;
            _context.ClearState();
            _context.Flush();
            _swapChain.ResizeBuffers(2, (uint)width, (uint)height, Format.B8G8R8A8_UNorm).CheckError();
        }

        private void UpdatePlacement()
        {
            var foreground = GetForegroundWindow();
            var show = OverlayTargeting.ShouldShow(IsWindowVisible(_target), IsIconic(_target),
                foreground == _target || foreground == _window, _menuOpen);

            if (!show)
            {
                if (_visible)
                {
                    ShowWindow(_window, SW_HIDE);
                    SetHotkey(false);
                    _visible = false;
                }

                return;
            }

            var client = ClientRectOnScreen(_target);
            if (!_visible || client != _placement)
            {
                SetWindowPos(_window, HWND_TOPMOST, client.Left, client.Top, client.Width, client.Height,
                    SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
                _placement = client;
            }

            if (!_visible)
            {
                SetHotkey(true);
                _visible = true;
            }
        }

        private void SetHotkey(bool enabled)
        {
            if (enabled && !_hotkeyRegistered)
            {
                _hotkeyRegistered = RegisterHotKey(_window, HotkeyMenu, MOD_NOREPEAT, VK_HOME);
            }
            else if (!enabled && _hotkeyRegistered)
            {
                UnregisterHotKey(_window, HotkeyMenu);
                _hotkeyRegistered = false;
            }
        }

        /// <summary>
        /// Home abre/fecha o menu do ReShade: o overlay passa a receber clique e teclado só enquanto o menu está
        /// aberto e devolve o foco ao Roblox ao fechar.
        /// </summary>
        private void ToggleMenu()
        {
            var style = (long)GetWindowLongPtr(_window, GWL_EXSTYLE);
            _menuOpen = !_menuOpen;
            if (_menuOpen)
            {
                SetWindowLongPtr(_window, GWL_EXSTYLE, (nint)(style & ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)));
                SetForegroundWindow(_window);
            }

            PostMessage(_window, WM_KEYDOWN, (nint)VK_HOME, 0x00470001);
            PostMessage(_window, WM_KEYUP, (nint)VK_HOME, unchecked((nint)0xC0470001));

            if (!_menuOpen)
            {
                SetWindowLongPtr(_window, GWL_EXSTYLE, (nint)(style | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE));
                SetForegroundWindow(_target);
            }

            _log(_menuOpen ? "Menu do ReShade aberto." : "Menu do ReShade fechado.");
        }

        private nint WindowProcedure(nint hwnd, uint msg, nint wParam, nint lParam)
        {
            if (msg == WM_CLOSE)
            {
                PostQuitMessage(0);
                return 0;
            }

            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        public void Dispose()
        {
            SetHotkey(false);
            _captureSession.Dispose();
            _framePool.Dispose();
            _compositionVisual?.Dispose();
            _compositionTarget?.Dispose();
            _composition?.Dispose();
            _swapChain.Dispose();
            _context.Dispose();
            _device.Dispose();
            _frameArrived.Dispose();
            DestroyWindow(_window);
        }
    }
}
