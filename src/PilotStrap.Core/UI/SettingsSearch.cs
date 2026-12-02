using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PilotStrap.Core.UI;

/// <summary>Uma opção encontrável pela busca.</summary>
public sealed record SearchEntry(string Title, string? Description, string PageKey, string PageName, object? Target);

/// <summary>
/// Busca nas configurações (Ctrl+F), como no Fishstrap/Voidstrap, mas sem instanciar páginas: todas as nossas páginas já
/// estão na janela, então o índice é lido uma vez dos títulos/descrições que existem nela. Escolher um resultado abre a
/// página, rola até a opção e pisca o card. Ignora acentos e maiúsculas. Só interface.
/// </summary>
public sealed class SettingsSearch
{
    private readonly IReadOnlyList<(string Key, RadioButton Button, FrameworkElement Section)> _pages;
    private readonly Action<RadioButton> _apply;
    private readonly TextBox _box;
    private readonly Popup _popup;
    private readonly ListBox _list;
    private readonly TextBlock _empty;
    private List<SearchEntry>? _index;

    public SettingsSearch(Window window, ContentControl host, IReadOnlyList<(string Key, RadioButton Button, FrameworkElement Section)> pages, Action<RadioButton> apply)
    {
        _pages = pages;
        _apply = apply;

        _box = new TextBox { Height = 32, Margin = new Thickness(0, 4, 0, 8), ToolTip = "Buscar uma opção (Ctrl+F)" };
        if (window.TryFindResource("PilotInputBoxStyle") is Style boxStyle)
        {
            _box.Style = boxStyle;
        }

        var placeholder = new TextBlock
        {
            Text = "Buscar opção…  Ctrl+F",
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 4, 0, 8),
            FontSize = 12.5,
            Foreground = window.TryFindResource("TextSubtleBrush") as Brush ?? Brushes.Gray
        };
        _box.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };
        _box.PreviewKeyDown += OnBoxKeyDown;

        _list = new ListBox
        {
            MaxHeight = 320,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = window.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.ItemTemplate = BuildItemTemplate(window);
        _list.ItemContainerStyle = BuildItemContainerStyle(window);
        _list.MouseLeftButtonUp += (_, _) => OpenSelected();

        _empty = new TextBlock
        {
            Text = "Nada encontrado.",
            Margin = new Thickness(12, 8, 12, 10),
            FontSize = 12.5,
            Foreground = window.TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray
        };

        var panel = new StackPanel();
        panel.Children.Add(_list);
        panel.Children.Add(_empty);
        _popup = new Popup
        {
            PlacementTarget = _box,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            // O popup é outra janela: o fundo precisa ser opaco (as cores de card do tema são translúcidas).
            Child = new Border
            {
                Width = 360,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = window.TryFindResource("ObsidianBgBrush") as Brush ?? Brushes.Black,
                BorderBrush = window.TryFindResource("BorderSubtleBrush") as Brush ?? Brushes.Gray,
                Child = new Border
                {
                    Child = panel,
                    Padding = new Thickness(4),
                    CornerRadius = new CornerRadius(7),
                    Background = window.TryFindResource("SlateElevatedBrush") as Brush ?? Brushes.Transparent
                }
            }
        };

        var grid = new Grid();
        grid.Children.Add(_box);
        grid.Children.Add(placeholder);
        grid.Children.Add(_popup);
        host.Content = grid;

        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                _box.Focus();
                _box.SelectAll();
                e.Handled = true;
            }
        };
    }

    /// <summary>O índice (montado na primeira busca, quando a janela já existe).</summary>
    public IReadOnlyList<SearchEntry> Index => _index ??= BuildIndex();

    /// <summary>Digita na busca (usado pelo QA e pelos testes de interface).</summary>
    public void SetQuery(string text) => _box.Text = text;

    public IReadOnlyList<SearchEntry> CurrentResults => _list.Items.Cast<SearchEntry>().ToList();

    private void Refresh()
    {
        var results = Search(Index, _box.Text).Take(12).ToList();
        _list.ItemsSource = results;
        _list.SelectedIndex = results.Count > 0 ? 0 : -1;
        _list.Visibility = results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _popup.IsOpen = _box.Text.Trim().Length > 0;
    }

    private void OnBoxKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when _list.Items.Count > 0:
                _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when _list.Items.Count > 0:
                _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                OpenSelected();
                e.Handled = true;
                break;
            case Key.Escape:
                _box.Text = string.Empty;
                _popup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    /// <summary>Abre o resultado selecionado: página, rolagem até a opção e um piscar no card.</summary>
    public void OpenSelected()
    {
        if (_list.SelectedItem is not SearchEntry entry)
        {
            return;
        }

        _popup.IsOpen = false;
        var page = _pages.FirstOrDefault(p => p.Key == entry.PageKey);
        if (page.Button is null)
        {
            return;
        }

        page.Button.IsChecked = true;
        _apply(page.Button);
        if (entry.Target is FrameworkElement target)
        {
            target.Dispatcher.InvokeAsync(() =>
            {
                var card = FindCard(target) ?? target;
                card.BringIntoView();
                var pulse = new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(450)) { RepeatBehavior = new RepeatBehavior(2) };
                card.BeginAnimation(UIElement.OpacityProperty, pulse);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private List<SearchEntry> BuildIndex()
    {
        var entries = new List<SearchEntry>();
        foreach (var (key, button, section) in _pages)
        {
            var pageName = button.Content as string ?? key;
            foreach (var tb in Descendants(section).OfType<TextBlock>())
            {
                var styleKey = StyleKeyOf(tb);
                if (styleKey is not ("PilotSettingTitleText" or "PilotSectionHeaderText") || string.IsNullOrWhiteSpace(tb.Text))
                {
                    continue;
                }

                var desc = styleKey == "PilotSettingTitleText" && tb.Parent is Panel parent
                    ? parent.Children.OfType<TextBlock>().FirstOrDefault(t => StyleKeyOf(t) == "PilotSettingDescText")?.Text
                    : null;
                entries.Add(new SearchEntry(tb.Text.Trim(), desc, key, pageName, tb));
            }
        }

        return entries;

        string? StyleKeyOf(TextBlock tb)
        {
            foreach (var k in new[] { "PilotSettingTitleText", "PilotSectionHeaderText", "PilotSettingDescText" })
            {
                if (tb.Style is not null && ReferenceEquals(tb.Style, tb.TryFindResource(k)))
                {
                    return k;
                }
            }

            return null;
        }
    }

    /// <summary>Busca pura (para teste): todas as palavras precisam aparecer; título antes de descrição.</summary>
    public static IEnumerable<SearchEntry> Search(IEnumerable<SearchEntry> index, string query)
    {
        var words = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return Enumerable.Empty<SearchEntry>();
        }

        return index
            .Select(e => (e, title: Normalize(e.Title), all: Normalize(e.Title + " " + e.Description + " " + e.PageName)))
            .Where(x => words.All(w => x.all.Contains(w, StringComparison.Ordinal)))
            .OrderBy(x => x.title.StartsWith(words[0], StringComparison.Ordinal) ? 0 : words.All(w => x.title.Contains(w, StringComparison.Ordinal)) ? 1 : 2)
            .ThenBy(x => x.e.Title.Length)
            .Select(x => x.e)
            .DistinctBy(e => (e.Title, e.PageKey));
    }

    /// <summary>Minúsculas, sem acento, espaços simples.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static FrameworkElement? FindCard(DependencyObject start)
    {
        for (var d = start; d is not null; d = LogicalTreeHelper.GetParent(d) ?? VisualTreeHelper.GetParent(d))
        {
            if (d is Border b && b.Style is not null && (ReferenceEquals(b.Style, b.TryFindResource("PilotSettingRowStyle"))
                                                          || ReferenceEquals(b.Style, b.TryFindResource("PilotSettingRowLastStyle"))
                                                          || ReferenceEquals(b.Style, b.TryFindResource("PilotCardStyle"))))
            {
                return b;
            }
        }

        return null;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child))
            {
                yield return d;
            }
        }
    }

    /// <summary>Item com o destaque do tema (o padrão do Windows deixava o texto ilegível no fundo claro).</summary>
    private static Style BuildItemContainerStyle(Window window)
    {
        var bd = new FrameworkElementFactory(typeof(Border), "Bd");
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.PaddingProperty, new Thickness(2));
        bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));

        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = bd };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, window.TryFindResource("CardHoverBrush") as Brush ?? Brushes.DimGray, "Bd"));
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, window.TryFindResource("AccentSoftBrush") as Brush ?? Brushes.DimGray, "Bd"));
        template.Triggers.Add(hover);
        template.Triggers.Add(selected);

        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.ForegroundProperty, window.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        return style;
    }

    private static DataTemplate BuildItemTemplate(Window window)
    {
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SearchEntry.Title)));
        title.SetValue(TextBlock.FontSizeProperty, 13.0);
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        var page = new FrameworkElementFactory(typeof(TextBlock));
        page.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SearchEntry.PageName)));
        page.SetValue(TextBlock.FontSizeProperty, 11.5);
        page.SetValue(TextBlock.ForegroundProperty, window.TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray);
        page.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 4, 6, 4));
        stack.AppendChild(title);
        stack.AppendChild(page);
        return new DataTemplate { VisualTree = stack };
    }
}
