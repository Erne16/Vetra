using System.Globalization;
using System.Text.Json;

namespace Vetra;

/// <summary>Ana sayfadaki hava durumunun son bilgisi (weather.json). Yalnızca kullanıcı basınca yenilenir.</summary>
public sealed class WeatherReport
{
    public string Place { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public DateTime FetchedUtc { get; set; }
    public double Temperature { get; set; }
    public int Code { get; set; }
    public List<WeatherDay> Days { get; set; } = new();
}

public sealed class WeatherDay
{
    public DateTime Date { get; set; }
    public int Code { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
}

/// <summary>
/// Open-Meteo'nun (açık veri, anahtarsız) adresleri ve yanıtları. Ağ isteği burada yapılmaz. Gönderilenler: yazılan şehir adı ve
/// o şehrin yaklaşık 1 km'ye yuvarlanmış konumu; kişinin kendi konumu hiç sorulmaz.
/// </summary>
public static class Weather
{
    public const string SourceUrl = "https://open-meteo.com/";

    public static string PlaceUrl(string city)
        => "https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&language=" + (Loc.IsEnglish ? "en" : "tr") + "&name=" + Uri.EscapeDataString(city.Trim());

    public static string ForecastUrl(double latitude, double longitude)
        => string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.##}&longitude={longitude:0.##}&current=temperature_2m,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=4");

    /// <summary>İlk eşleşen yer; bulunamadıysa null.</summary>
    public static (string Name, double Latitude, double Longitude)? ParsePlace(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0) return null;
        var r = results[0];
        string Text(string key) => r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var name = Text("name");
        // Aynı adlı yerler karışmasın: Türkiye'deki ilçede ili, başka ülkede ülkesi yazılır.
        var area = Text("country_code") == "TR" ? Text("admin1") : Text("country");
        if (name.Length == 0) return null;
        return (area.Length == 0 || area == name ? name : name + ", " + area, r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
    }

    public static WeatherReport ParseForecast(string json, string place, double latitude, double longitude, DateTime nowUtc)
    {
        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        var report = new WeatherReport
        {
            Place = place, Latitude = latitude, Longitude = longitude, FetchedUtc = nowUtc,
            Temperature = current.GetProperty("temperature_2m").GetDouble(), Code = current.GetProperty("weather_code").GetInt32(),
        };
        var dates = daily.GetProperty("time");
        for (var i = 0; i < dates.GetArrayLength(); i++)
            report.Days.Add(new WeatherDay
            {
                Date = DateTime.ParseExact(dates[i].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Code = daily.GetProperty("weather_code")[i].GetInt32(),
                Min = daily.GetProperty("temperature_2m_min")[i].GetDouble(), Max = daily.GetProperty("temperature_2m_max")[i].GetDouble(),
            });
        return report;
    }

    /// <summary>Kutuda çizilecek simge: aynı kodların altı türü.</summary>
    public static string Kind(int code) => code switch
    {
        0 => "sun", 1 or 2 => "part", 45 or 48 => "fog",
        >= 51 and <= 67 or >= 80 and <= 82 => "rain",
        >= 71 and <= 77 or 85 or 86 => "snow",
        >= 95 and <= 99 => "storm",
        _ => "cloud",
    };

    /// <summary>Dünya Meteoroloji Örgütü'nün hava kodu, düz yazıyla.</summary>
    public static string Describe(int code) => Loc.T(code switch
    {
        0 => "Açık hava",
        1 or 2 => "Parçalı bulutlu",
        3 => "Bulutlu",
        45 or 48 => "Sisli",
        >= 51 and <= 57 => "Çiseleyen yağmur",
        >= 61 and <= 67 => "Yağmurlu",
        >= 71 and <= 77 => "Karlı",
        >= 80 and <= 82 => "Sağanak yağmur",
        85 or 86 => "Kar sağanağı",
        >= 95 and <= 99 => "Gök gürültülü",
        _ => "Bilinmiyor",
    });
}
