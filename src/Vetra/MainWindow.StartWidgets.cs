using System.Net.Http;
using System.Windows;

namespace Vetra;

/// <summary>Ana sayfadaki kutuların (yapılacaklar, notlar, hava durumu) düğmeleri ve yenilenmesi. Kutular bütün pencerelerde aynıdır.</summary>
public partial class MainWindow
{
    private static WeatherReport? _weather;
    private static StartWidgets.WeatherState _weatherState = new();
    private static bool _widgetsHooked;

    private const string WeatherFile = "weather.json";

    /// <summary>Ana sayfaya konacak kutular. Dosyalar ancak kutu açıksa okunur.</summary>
    private string StartWidgetSection()
    {
        if (!_widgetsHooked)
        {
            _widgetsHooked = true;
            AppState.Todos.Changed += () => RefreshWidget(StartWidgets.Todo, _ => StartWidgets.TodoBody(AppState.Todos.Items));
            AppState.Notes.Changed += () => RefreshWidget(StartWidgets.Notes, _ => StartWidgets.NotesBody(AppState.Notes.Items));
            AppState.ReadingList.Changed += () => RefreshWidget(StartWidgets.Reading, _ => StartWidgets.LinksBody(ReadingLinks(), "open", "Okuma listeniz boş.", "reading-all"));
        }
        if (_prefs.StartShowWeather && _weather is null && AppData.Load<WeatherReport>(WeatherFile) is { Place.Length: > 0 } saved) _weather = saved;
        return StartWidgets.Section(_prefs, _isPrivate, new StartWidgets.Content(AppState.Todos.Items, AppState.Notes.Items, _weather, _weatherState,
            _prefs.StartShowClosed ? ClosedLinks() : Array.Empty<StartWidgets.Link>(), _prefs.StartShowReading ? ReadingLinks() : Array.Empty<StartWidgets.Link>(), _focus), DateTime.UtcNow);
    }

    /// <summary>Bu pencerede kapatılan sekmeler, en son kapatılan üstte; adı geçmişten bulunur.</summary>
    private IReadOnlyList<StartWidgets.Link> ClosedLinks()
        => Enumerable.Reverse(_closedTabs).Distinct(StringComparer.OrdinalIgnoreCase).Take(5)
            .Select(url => new StartWidgets.Link(_history.Items.FirstOrDefault(h => h.Url == url)?.Title ?? "", url)).ToList();

    private static IReadOnlyList<StartWidgets.Link> ReadingLinks()
        => AppState.ReadingList.Items.Where(i => !i.IsRead).OrderByDescending(i => i.Added).Take(5).Select(i => new StartWidgets.Link(i.Title, i.Url)).ToList();

    private void RefreshClosedBox()
    {
        if (_prefs.StartShowClosed && !_isPrivate) RefreshWidget(StartWidgets.Closed, w => w == this ? StartWidgets.LinksBody(ClosedLinks(), "closed-open", "Bu pencerede kapattığınız sekmeler burada durur.") : null);
    }

    /// <summary>Kutunun içini açık ana sayfalarda, sayfayı yeniden yüklemeden değiştirir (arama kutusuna yazılan kaybolmaz).</summary>
    /// <param name="focus">Yazı alanına odaklan.</param>
    /// <param name="keep">Yazı alanına yazılmış olan kalsın.</param>
    /// <param name="end">Listenin sonunu göster (yeni eklenen satır).</param>
    /// <param name="body">Pencereye göre içerik; null dönen pencere atlanır.</param>
    private static void RefreshWidget(string id, Func<MainWindow, string?> body, bool focus = false, bool keep = false, bool end = false, bool includePrivate = false)
    {
        if (Application.Current is not { } app) return;
        if (!app.Dispatcher.CheckAccess()) { app.Dispatcher.BeginInvoke(() => RefreshWidget(id, body, focus, keep, end, includePrivate)); return; }
        foreach (var window in app.Windows.OfType<MainWindow>().Where(w => includePrivate || !w._isPrivate).ToList())
        {
            if (body(window) is not { } html) continue;
            var message = System.Text.Json.JsonSerializer.Serialize(new { type = "widget", id, html, focus, keep, end });
            foreach (var tab in window._tabs.Where(t => t.IsStartPage).ToList())
                if (tab.View.CoreWebView2 is { } core && !IsWebAddress(core.Source))
                    try { core.PostWebMessageAsJson(message); } catch { /* sekme kapandı */ }
        }
    }

    private static void RefreshWeather(bool focus = false) => RefreshWidget(StartWidgets.WeatherBox, _ => StartWidgets.WeatherBody(_weather, _weatherState, DateTime.UtcNow), focus, keep: _weatherState.Busy || _weatherState.Error is not null);

    /// <summary>Ana sayfadan gelen "işlem|değer". Gizli pencerede yalnızca odak süresi çalışır; öbür kutular orada yoktur.</summary>
    private void OnStartWidget(string body)
    {
        var sep = body.IndexOf('|');
        var action = sep < 0 ? body : body[..sep];
        var value = sep < 0 ? "" : body[(sep + 1)..];
        if (value.Length > 500) value = value[..500];
        if (action == "focus-start") { StartFocus(value); return; }
        if (action == "focus-stop") { StopFocus(done: false); return; }
        if (_isPrivate) return;
        switch (action)
        {
            case "countdown": OnStartCustomize("countdown|" + value); break;
            case "countdown-clear": OnStartCustomize("countdown||"); break;
            case "reading-all": ShowReadingList(); break;
            case "closed-open":
                var at = _closedTabs.LastIndexOf(value);
                if (at < 0) break; // yalnızca gerçekten kapatılmış bir sekme açılır
                _closedTabs.RemoveAt(at);
                RefreshClosedBox();
                _ = AddTabAsync(value);
                break;
            case "todo-add":
                if (AppState.Todos.Add(value)) RefreshWidget(StartWidgets.Todo, _ => StartWidgets.TodoBody(AppState.Todos.Items), focus: true, end: true);
                else if (AppState.Todos.Items.Count >= TodoStore.MaxItems) ShowToast("Liste dolu. Önce bitenleri silin.");
                break;
            case "todo-toggle": AppState.Todos.Toggle(value); break;
            case "todo-clear": AppState.Todos.ClearDone(); break;
            case "note-open":
                OpenNotesDrawer();
                if (AppState.Notes.Items.FirstOrDefault(n => n.Id == value) is { } note) ShowNoteEditor(note, null, null);
                break;
            case "note-new": OpenNotesDrawer(); ShowNoteEditor(null, null, null); break;
            case "note-all": OpenNotesDrawer(); break;
            case "weather-edit": _weatherState = new(Editing: true); RefreshWeather(focus: true); break;
            case "weather-cancel": _weatherState = new(); RefreshWeather(); break;
            case "weather-city": _ = LoadWeatherAsync(value); break;
            case "weather-refresh": _ = LoadWeatherAsync(null); break;
        }
    }

    /// <summary>Yalnızca kullanıcı basınca çalışır. <paramref name="city"/> verilirse önce yeri bulunur; null ise kayıtlı yer yenilenir.</summary>
    private static async Task LoadWeatherAsync(string? city)
    {
        if (_weatherState.Busy || city is null && _weather is null) return;
        var editing = city is not null;
        _weatherState = new(Busy: true, Editing: editing);
        RefreshWeather();
        string? error = null;
        try
        {
            using var http = AppNet.CreateClient("Hava durumu (Open-Meteo)", userInitiated: true, TimeSpan.FromSeconds(20));
            http.MaxResponseContentBufferSize = 256 * 1024;
            var place = city is null ? (_weather!.Place, _weather.Latitude, _weather.Longitude) : Weather.ParsePlace(await http.GetStringAsync(Weather.PlaceUrl(city)));
            if (place is not { } p) error = Loc.T("Bu adda bir yer bulunamadı.");
            else
            {
                var json = await http.GetStringAsync(Weather.ForecastUrl(p.Item2, p.Item3));
                _weather = Weather.ParseForecast(json, p.Item1, p.Item2, p.Item3, DateTime.UtcNow);
                AppData.Save(WeatherFile, _weather);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { error = Loc.T("Bağlanılamadı. İnternetinizi kontrol edip yeniden deneyin."); }
        catch (Exception ex) { DebugTrace.Write("hava durumu: " + ex.Message); error = Loc.T("Hava durumu okunamadı. Biraz sonra yeniden deneyin."); }
        _weatherState = new(Editing: editing && error is not null, Error: error);
        RefreshWeather();
    }
}
