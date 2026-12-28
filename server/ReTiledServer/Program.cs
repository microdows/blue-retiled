using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.Urls.Add("http://0.0.0.0:5232");
app.Urls.Add("http://0.0.0.0:80");

app.Use(async (context, next) =>

{
    Console.WriteLine("---Request received ---");
    Console.WriteLine("Method: " + context.Request.Method);
    Console.WriteLine("Path: " + context.Request.Path);
    Console.WriteLine("Host: " + context.Request.Host);
    Console.WriteLine("Query: " + context.Request.QueryString);
    foreach (var h in context.Request.Headers)
        Console.WriteLine("  " + h.Key + ": " + h.Value);

    context.Request.EnableBuffering();
    using (var reader = new System.IO.StreamReader(context.Request.Body, System.Text.Encoding.UTF8, true, 1024, true))
    {
        String body = await reader.ReadToEndAsync();
        if (!string.IsNullOrEmpty(body))
        {
            Console.WriteLine("Body: ");
            Console.WriteLine(body);
        }
        context.Request.Body.Position = 0;
    }
    await next();
});

app.MapGet("/", () => "Hello World!");
app.MapGet("/retiled", () => "Microdows Blue: ReTiled update server are Still Alive & he Want You Gone");
app.MapMethods("/selfupdate/wuident.cab", new[] { "GET", "HEAD" }, () =>
{
    Console.WriteLine(">>> Dude Windows Update asked for wuident.cab");
    return Results.File(Path.Combine(Directory.GetCurrentDirectory(), "wuident.cab"), "application/vnd.ms-cab-compressed");
});

// Meteo : etape 1, l'app demande un jeton d'identite (AIS)
app.MapGet("/dataaccessor/ais", (HttpContext ctx) =>
{
    Console.WriteLine(">>> Meteo demande son jeton AIS, on lui en donne un");
    ctx.Response.Headers["X-AIS-AuthToken"] = "aistoken ReTiled";
    ctx.Response.Headers["X-AIS-AuthToken-Expires"] = DateTime.UtcNow.AddDays(30).ToString("o");
    return Results.Ok();
});

// Meteo : etape 2, le "ping" de l'app (n'importe quelle reponse OK lui suffit)
app.MapPost("/weather", () => Results.Text("{}", "application/json"));

// Meteo : etape 3, la vraie meteo (donnees Open-Meteo, au format de l'app Bing)
app.MapMethods("/appex/DesktopInApp/OverviewData", new[] { "GET", "POST" }, async (HttpRequest req) =>
{
    string lat = req.Query["latitude"].ToString();
    string lon = req.Query["longitude"].ToString();
    string unit = req.Query["tempUnit"].ToString() == "F" ? "F" : "C";
    Console.WriteLine(">>> Meteo demandee pour " + lat + ", " + lon + " (" + unit + ")");

    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat + "&longitude=" + lon
        + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m,wind_direction_10m,pressure_msl,visibility"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset,wind_speed_10m_max,wind_direction_10m_dominant"
        + "&timezone=auto&forecast_days=10";
    if (unit == "F") url += "&temperature_unit=fahrenheit&wind_speed_unit=mph";

    using var http = new HttpClient();
    JsonNode om = JsonNode.Parse(await http.GetStringAsync(url))!;
    JsonNode cur = om["current"]!;
    JsonNode daily = om["daily"]!;

    bool jour = (int)cur["is_day"]! == 1;
    var (icone, texte) = Ciel((int)cur["weather_code"]!, jour);
    var actuel = new JsonObject
    {
        ["Temperature"] = Math.Round((double)cur["temperature_2m"]!),
        ["FeelsLike"] = Math.Round((double)cur["apparent_temperature"]!),
        ["Humidity"] = (double)cur["relative_humidity_2m"]!,
        ["WindSpeed"] = Math.Round((double)cur["wind_speed_10m"]!),
        ["WindDirection"] = Boussole((double)cur["wind_direction_10m"]!),
        ["Barometer"] = Math.Round((double)cur["pressure_msl"]!),
        ["Visibility"] = Math.Round((double)cur["visibility"]! / 1000.0),
        ["IconCode"] = icone,
        ["Caption"] = texte,
        ["DayNightIndicator"] = jour ? "d" : "n"
    };

    var jours = new JsonArray();
    JsonArray dates = daily["time"]!.AsArray();
    for (int i = 0; i < dates.Count; i++)
    {
        var (ic, tx) = Ciel((int)daily["weather_code"]![i]!, true);
        jours.Add(new JsonObject
        {
            ["Date"] = Kif(DateTime.Parse((string)dates[i]!, CultureInfo.InvariantCulture)),
            ["TempHigh"] = Math.Round((double)daily["temperature_2m_max"]![i]!),
            ["TempLow"] = Math.Round((double)daily["temperature_2m_min"]![i]!),
            ["PrecipChance"] = (double?)daily["precipitation_probability_max"]![i] ?? 0,
            ["Sunrise"] = Kif(DateTime.Parse((string)daily["sunrise"]![i]!, CultureInfo.InvariantCulture)),
            ["Sunset"] = Kif(DateTime.Parse((string)daily["sunset"]![i]!, CultureInfo.InvariantCulture)),
            ["WindSpeed"] = Math.Round((double)daily["wind_speed_10m_max"]![i]!),
            ["WindDirection"] = Boussole((double)daily["wind_direction_10m_dominant"]![i]!),
            ["IconCode"] = ic,
            ["Caption"] = tx
        });
    }

    var reponse = new JsonObject
    {
        ["TempUnit"] = unit,
        ["CurrentConditionProvider"] = "Open-Meteo",
        ["CurrentWeather"] = actuel,
        ["DailyForecast"] = new JsonArray(new JsonObject
        {
            ["Provider"] = "Open-Meteo",
            ["CurrentLink"] = new JsonObject { ["Url"] = "https://open-meteo.com/" },
            ["DailyConditions"] = jours
        }),
        ["AlertsCount"] = 0,
        ["IsTripPlanAvailable"] = false,
        ["IsMapsAvailable"] = false,
        ["IsHourlyForecastByDayAvailable"] = false
    };
    var racine = new JsonObject
    {
        ["BdiGeneric_BingResponse_1_0"] = new JsonObject { ["Responses"] = new JsonArray(reponse) }
    };
    return Results.Text(racine.ToJsonString(), "application/json");
});

// Meteo : les photos de fond (dossier Backgrounds)
app.MapGet("/backgrounds/{nom}", (string nom) =>
{
    string fichier = Path.Combine(Directory.GetCurrentDirectory(), "Backgrounds", Path.GetFileName(nom));
    if (!File.Exists(fichier)) return Results.NotFound();
    return Results.File(fichier, "image/jpeg");
});

// Meteo : la feuille de style du theme (vide : on garde le style de base de l'app)
app.MapGet("/theme/{nom}", () => Results.Text("/* ReTiled */", "text/css"));

// Meteo : la liste des photos de fond, une par icone de ciel (jour "+d" et nuit "+n")
app.MapGet("/configservice.svc/imageconfig", (HttpRequest req) =>
{
    string hote = "http://" + req.Host.Value;
    var imgs = new JsonObject();
    string[] icones = { "1", "1b", "5", "7", "9", "9b", "9c", "11", "12", "13_41_46", "20", "20b", "20c",
                        "26", "29", "29b", "31", "31b", "34_33", "40", "43", "44" };
    foreach (string icone in icones)
    {
        imgs[icone + "+d"] = Photo(Fond(icone, true));
        imgs[icone + "+n"] = Photo(Fond(icone, false));
        imgs[icone] = Photo(Fond(icone, true));
    }
    var reponse = new JsonObject
    {
        ["imgBase"] = hote + "/backgrounds/",
        ["cssBase"] = hote + "/theme/",
        ["imgs"] = imgs
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

app.MapFallback(() =>
{
    Console.WriteLine(">>> Demande inconnue, on repond 200 vide");
    return Results.Ok();
});

app.Run();

// Date au format de l'app Bing ("KIF" = centaines de nanosecondes depuis 1601, heure locale)
static long Kif(DateTime heureLocale)
{
    long ms = new DateTimeOffset(DateTime.SpecifyKind(heureLocale, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
    return (ms + 11644473600000L) * 10000L;
}

// Degres -> point cardinal (N, NNE, NE...) comme l'attend l'app
static string Boussole(double degres)
{
    string[] points = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
    return points[(int)Math.Round(degres / 22.5) % 16];
}

// Code meteo Open-Meteo (WMO) -> icone de l'app + texte (cle traduite par l'app)
static (string, string) Ciel(int code, bool jour)
{
    switch (code)
    {
        case 0: return (jour ? "31" : "31b", "Clear");
        case 1: return (jour ? "34_33" : "29b", jour ? "Mostly Sunny" : "Mostly Clear");
        case 2: return (jour ? "29" : "29b", "Partly Cloudy");
        case 3: return ("26", "Cloudy");
        case 45: case 48: return (jour ? "20" : "20b", "Haze");
        case 51: case 53: case 55: return ("9c", "Drizzle");
        case 56: case 57: return ("7", "Freezing Drizzle");
        case 61: return ("11", "Light Rain");
        case 63: return ("11", "Rain");
        case 65: return ("40", "Heavy Rain");
        case 66: case 67: return ("7", "Freezing Rain");
        case 71: return ("12", "Light Snow");
        case 73: return ("13_41_46", "Snow");
        case 75: return ("43", "Heavy Snow");
        case 77: return ("12", "Flurries");
        case 80: case 81: return (jour ? "9" : "9b", "Rain Showers");
        case 82: return ("40", "Heavy Rain");
        case 85: case 86: return ("5", "Snow Showers");
        case 95: case 96: case 99: return (jour ? "1" : "1b", "Thunderstorms");
        default: return ("26", "Cloudy");
    }
}

// Icone de ciel -> nom de la photo de fond
static string Fond(string icone, bool jour)
{
    switch (icone)
    {
        case "31": case "34_33": return jour ? "clear-day.jpg" : "clear-night.jpg";
        case "31b": return "clear-night.jpg";
        case "29": return jour ? "partly-cloudy-day.jpg" : "cloudy-night.jpg";
        case "29b": return "cloudy-night.jpg";
        case "26": case "44": return jour ? "cloudy-day.jpg" : "cloudy-night.jpg";
        case "20": case "20b": case "20c": return "fog.jpg";
        case "7": case "9": case "9b": case "9c": case "11": case "40": return "rain.jpg";
        case "5": case "12": case "13_41_46": case "43": return "snow.jpg";
        case "1": case "1b": return "thunderstorm.jpg";
        default: return jour ? "cloudy-day.jpg" : "cloudy-night.jpg";
    }
}

// Les 3 versions qu'attend l'app (grande, basse resolution, vignette) : ici la meme photo
static JsonObject Photo(string fichier)
{
    return new JsonObject
    {
        ["BW_HERO"] = new JsonObject
        {
            ["path"] = fichier, ["w"] = 1920, ["h"] = 1080, ["attr"] = "",
            ["thm"] = "retiled.css", ["thmCls"] = "DefaultTheme", ["thmTyp"] = "darkTheme",
            ["ap"] = "anchorLeft", ["pap"] = "anchorLeft"
        },
        ["BW_HERO_LOWRES"] = new JsonObject { ["path"] = fichier, ["w"] = 1920, ["h"] = 1080 },
        ["BW_TILE_PLACE"] = new JsonObject { ["path"] = fichier }
    };
}
