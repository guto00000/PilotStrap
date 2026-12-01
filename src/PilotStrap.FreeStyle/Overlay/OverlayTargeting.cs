namespace PilotStrap.FreeStyle.Overlay;

/// <summary>Retângulo em pixels de tela (left/top inclusivos, right/bottom exclusivos).</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>Uma janela de nível superior candidata a ser "a janela do Roblox".</summary>
public sealed record WindowCandidate(nint Handle, string ProcessName, bool Visible, bool ToolWindow, string Title, ScreenRect Bounds);

/// <summary>Regras puras do overlay (sem Win32), para poder testar.</summary>
public static class OverlayTargeting
{
    public const string RobloxProcessName = "RobloxPlayerBeta";

    /// <summary>A janela principal do cliente: visível, não é ferramenta e é a maior do processo do Roblox.</summary>
    public static nint PickRobloxWindow(IEnumerable<WindowCandidate> candidates) =>
        candidates
            .Where(c => c.Visible && !c.ToolWindow && !c.Bounds.IsEmpty)
            .Where(c => string.Equals(c.ProcessName, RobloxProcessName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => (long)c.Bounds.Width * c.Bounds.Height)
            .Select(c => c.Handle)
            .FirstOrDefault();

    /// <summary>
    /// A captura do Windows entrega a janela inteira (com barra de título no modo janela). Recorta só a área de
    /// jogo: o retângulo do cliente relativo aos limites visíveis da janela, preso ao tamanho do frame.
    /// </summary>
    public static ScreenRect ComputeCrop(ScreenRect windowFrame, ScreenRect client, int textureWidth, int textureHeight)
    {
        int left = Math.Clamp(client.Left - windowFrame.Left, 0, textureWidth);
        int top = Math.Clamp(client.Top - windowFrame.Top, 0, textureHeight);
        int right = Math.Clamp(left + client.Width, left, textureWidth);
        int bottom = Math.Clamp(top + client.Height, top, textureHeight);
        return new ScreenRect(left, top, right, bottom);
    }

    /// <summary>
    /// O overlay é só do FreeStyle: se o Roblox aberto for o da pasta da Leagues (PC Check), ele se recusa a rodar.
    /// </summary>
    public static bool IsLeaguesClientPath(string? executablePath) =>
        executablePath?.Contains(@"\PilotStrapLeagues\", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Quando o overlay deve aparecer: Roblox visível, não minimizado e em primeiro plano (ou o menu aberto).</summary>
    public static bool ShouldShow(bool targetVisible, bool targetMinimized, bool targetIsForeground, bool menuOpen) =>
        targetVisible && !targetMinimized && (targetIsForeground || menuOpen);
}
