using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;

namespace PilotStrap.FreeStyle.Play;

/// <summary>Lista os servidores públicos de um jogo, por país, e devolve em <see cref="ChosenUri"/> o link do escolhido.</summary>
public partial class ServerPickerWindow : Window
{
    private sealed record Row(GameServer Server)
    {
        public string Details => $"{Server.Playing} de {Server.MaxPlayers} jogadores" + (Server.Ping is { } ping ? $" · ping médio de quem está lá: {ping} ms" : "");
        public string JoinLabel => $"Entrar em {Server.Place}, {Server.Playing} de {Server.MaxPlayers} jogadores";
    }

    /// <param name="Name">País, ou null para todos.</param>
    private sealed record CountryOption(string? Name, string Label);

    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(12);

    private readonly CancellationTokenSource _closed = new();
    private readonly List<GameServer> _servers = new();
    private long _placeId;
    private string? _nextCursor;
    private bool _updatingCountries;

    public ServerPickerWindow(string? placeId = null)
    {
        InitializeComponent();
        HintText.Text = "Cole o link da página do jogo ou o número dele.";
        Closed += (_, _) => _closed.Cancel();
        if (placeId is not null)
        {
            GameBox.Text = placeId;
            Loaded += async (_, _) => await SearchAsync(placeId);
        }
        else
        {
            Loaded += (_, _) => GameBox.Focus();
        }
    }

    public string? ChosenUri { get; private set; }

    private async void OnSearch(object sender, RoutedEventArgs e) => await SearchAsync(GameBox.Text);

    private async Task SearchAsync(string text)
    {
        if (NearbyServerPicker.PlaceIdFromText(text) is not { } placeId)
        {
            HintText.Text = "Não achei o número do jogo. Cole o link da página dele no site do Roblox.";
            return;
        }

        _placeId = placeId;
        _nextCursor = null;
        _servers.Clear();
        TitleText.Text = "Escolher servidor";
        Render();
        _ = ShowGameNameAsync(placeId);
        await LoadPageAsync();
    }

    private async Task ShowGameNameAsync(long placeId)
    {
        var name = (await RobloxActivityWatcher.ResolveGameMetadataAsync(placeId.ToString(CultureInfo.InvariantCulture)))?.Name;
        if (name is not null && placeId == _placeId)
        {
            TitleText.Text = $"Escolher servidor: {name}";
        }
    }

    private async void OnMore(object sender, RoutedEventArgs e) => await LoadPageAsync();

    private async Task LoadPageAsync()
    {
        SearchButton.IsEnabled = MoreButton.IsEnabled = false;
        HintText.Text = "Buscando servidores...";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        timeout.CancelAfter(SearchTimeout);
        try
        {
            var (page, next) = await NearbyServerPicker.ListAsync(_placeId, _nextCursor, ct: timeout.Token);
            var known = _servers.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase); // a lista do Roblox muda entre páginas
            _servers.AddRange(page.Where(s => known.Add(s.Id)));
            _nextCursor = next;
            Render();
            HintText.Text = _servers.Count == 0
                ? "Nenhum servidor público com vaga agora."
                : _servers.TrueForAll(s => s.Country.Length == 0)
                    ? "Não deu para saber o lugar destes servidores (comum em jogo pequeno)."
                    : "No mesmo lugar, o seu ping é parecido em todos.";
        }
        catch (Exception ex) when (NearbyServerPicker.IsApiFailure(ex))
        {
            HintText.Text = ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests }
                ? "O Roblox limitou as buscas. Espere um minuto e tente de novo."
                : "Não deu para buscar os servidores agora. Tente de novo.";
        }
        finally
        {
            SearchButton.IsEnabled = MoreButton.IsEnabled = true;
        }
    }

    private void Render()
    {
        var home = RegionInfo.CurrentRegion.TwoLetterISORegionName;
        // Primeira página: começa no país do jogador, se tiver servidor lá. Depois mantém a escolha dele.
        var selected = CountryCombo.SelectedItem is CountryOption current
            ? current.Name
            : _servers.Find(s => s.CountryCode == home)?.CountryName;
        var options = _servers.Where(s => s.CountryName.Length > 0).GroupBy(s => s.CountryName)
            .OrderByDescending(g => g.First().CountryCode == home).ThenBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g => new CountryOption(g.Key, $"{g.Key} ({g.Count()})"))
            .Prepend(new CountryOption(null, $"Todos os países ({_servers.Count})")).ToList();

        _updatingCountries = true;
        CountryCombo.ItemsSource = options;
        CountryCombo.SelectedItem = _servers.Count == 0 ? null : options.Find(o => o.Name == selected) ?? options[0];
        _updatingCountries = false;
        MoreButton.Visibility = _nextCursor is null ? Visibility.Collapsed : Visibility.Visible;
        RenderList();
    }

    private void RenderList()
    {
        var country = (CountryCombo.SelectedItem as CountryOption)?.Name;
        ServerList.ItemsSource = _servers.Where(s => country is null || s.CountryName == country)
            .OrderBy(s => s.Ping ?? int.MaxValue).Select(s => new Row(s)).ToList();
    }

    private void OnCountryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingCountries)
        {
            RenderList();
        }
    }

    private void OnJoin(object sender, RoutedEventArgs e)
    {
        ChosenUri = RecentGameCard.BuildRejoinUri(_placeId.ToString(CultureInfo.InvariantCulture), ((GameServer)((Button)sender).Tag).Id);
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
