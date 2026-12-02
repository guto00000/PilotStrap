using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PilotStrap.Core.UI;

/// <summary>
/// Navegação da janela de configurações (as duas edições): atalhos de teclado e a última página aberta.
/// Ctrl+1…9 abre a página N do menu; Ctrl+Tab / Ctrl+Shift+Tab vai para a próxima/anterior.
/// A última página fica em <c>Config\ui-state.json</c> e é reaberta quando a janela abre sem página pedida.
/// Só interface: não mexe em nenhuma configuração do Roblox.
/// </summary>
public sealed class SettingsNavigation
{
    private readonly IReadOnlyList<(string Key, RadioButton Button)> _pages;
    private readonly string _statePath;
    private readonly Action<RadioButton> _apply;

    public SettingsNavigation(Window window, IReadOnlyList<(string Key, RadioButton Button)> pages, string statePath, Action<RadioButton> apply)
    {
        _pages = pages;
        _statePath = statePath;
        _apply = apply;

        for (int i = 0; i < pages.Count && i < 9; i++)
        {
            var b = pages[i].Button;
            b.ToolTip = $"{b.Content}  (Ctrl+{i + 1})";
        }

        window.PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>Última página salva (chave tipo "graphics"), ou null.</summary>
    public string? LastPageKey => LoadLastPage(_statePath, _pages.Select(p => p.Key));

    /// <summary>Chamar depois de cada troca de página.</summary>
    public void Remember(RadioButton selected)
    {
        var key = _pages.FirstOrDefault(p => ReferenceEquals(p.Button, selected)).Key;
        if (key is not null)
        {
            SaveLastPage(_statePath, key);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var current = _pages.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.Button.IsChecked == true).i;
        var target = ResolveShortcut(key, Keyboard.Modifiers, current, _pages.Count);
        if (target is not { } index)
        {
            return;
        }

        var button = _pages[index].Button;
        if (!button.IsVisible || !button.IsEnabled)
        {
            return;
        }

        button.IsChecked = true;
        _apply(button); // a janela chama Remember no fim da troca de página
        e.Handled = true;
    }

    /// <summary>Índice da página para a tecla (ou null se não é atalho). Puro, para teste.</summary>
    public static int? ResolveShortcut(Key key, ModifierKeys modifiers, int current, int count)
    {
        if (count <= 0 || (modifiers & ModifierKeys.Control) == 0 || (modifiers & ModifierKeys.Alt) != 0)
        {
            return null;
        }

        if (key == Key.Tab)
        {
            var backwards = (modifiers & ModifierKeys.Shift) != 0;
            return ((current + (backwards ? -1 : 1)) % count + count) % count;
        }

        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            return null;
        }

        int n = key switch
        {
            >= Key.D1 and <= Key.D9 => key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad1,
            _ => -1
        };

        return n >= 0 && n < count ? n : null;
    }

    public static string? LoadLastPage(string statePath, IEnumerable<string> validKeys)
    {
        try
        {
            if (!File.Exists(statePath))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(statePath));
            var key = doc.RootElement.TryGetProperty("lastPage", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return key is not null && validKeys.Contains(key) ? key : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void SaveLastPage(string statePath, string key)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
            File.WriteAllText(statePath, JsonSerializer.Serialize(new { lastPage = key }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lembrar a página é conveniência: falha de disco não pode atrapalhar a janela.
        }
    }
}
