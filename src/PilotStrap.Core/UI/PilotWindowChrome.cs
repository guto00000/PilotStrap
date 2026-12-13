using System.Windows;
using System.Windows.Controls;

namespace PilotStrap.Core.UI;

/// <summary>Liga os botões da barra de título própria (minimizar / maximizar / fechar).</summary>
public static class PilotWindowChrome
{
    private const string MaximizeGlyph = "";
    private const string RestoreGlyph = "";

    public static void Attach(Window window, FrameworkElement root, Button? minimize, Button? maximize, Button? close)
    {
        if (minimize is not null)
        {
            minimize.Click += (_, _) => window.WindowState = WindowState.Minimized;
        }

        if (maximize is not null)
        {
            maximize.Click += (_, _) =>
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        if (close is not null)
        {
            close.Click += (_, _) => window.Close();
        }

        void Sync()
        {
            // Com WindowChrome, a janela maximizada passa ~7px de cada borda da tela. Janela transparente
            // (GlassBackdrop) já é limitada à área útil do monitor, então não passa.
            root.Margin = window.WindowState == WindowState.Maximized && !window.AllowsTransparency ? new Thickness(7) : new Thickness(0);
            if (maximize is not null)
            {
                maximize.Content = window.WindowState == WindowState.Maximized ? RestoreGlyph : MaximizeGlyph;
                maximize.ToolTip = window.WindowState == WindowState.Maximized ? "Restaurar" : "Maximizar";
            }
        }

        window.StateChanged += (_, _) => Sync();
        Sync();
    }
}
