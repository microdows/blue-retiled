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
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset,wind_speed_10m_max,wind_direction_10m_dominant,relative_humidity_2m_mean"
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
        var (icNuit, txNuit) = Ciel((int)daily["weather_code"]![i]!, false);
        double pluie = (double?)daily["precipitation_probability_max"]![i] ?? 0;
        double vent = Math.Round((double)daily["wind_speed_10m_max"]![i]!);
        string sens = Boussole((double)daily["wind_direction_10m_dominant"]![i]!);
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
            ["Caption"] = tx,
            ["Humidity"] = Math.Round((double?)daily["relative_humidity_2m_mean"]![i] ?? 0),
            ["NightIconCode"] = icNuit,
            ["NightProviderCaption"] = txNuit,
            ["NightPrecipChance"] = pluie,
            ["NightWindSpeed"] = vent,
            ["NightWindDirection"] = sens,
            ["NightHumidity"] = Math.Round((double?)daily["relative_humidity_2m_mean"]![i] ?? 0)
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
        ["IsHourlyForecastByDayAvailable"] = true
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

// Meteo : la vignette dynamique de l'ecran d'accueil (c'est Windows qui la demande toutes les 30 min)
app.MapGet("/{chemin}/LiveTileV2", async (HttpRequest req) => await Vignette(req));
app.MapGet("/appex/DesktopTile/LiveTileV2", async (HttpRequest req) => await Vignette(req));
app.MapGet("/{chemin}/PinnedTileV2", async (HttpRequest req) => await Vignette(req));
app.MapGet("/appex/DesktopTile/PinnedTileV2", async (HttpRequest req) => await Vignette(req));
app.MapGet("/{chemin}/LiveTileSecondPage", async (HttpRequest req) => await Vignette(req));
app.MapGet("/appex/DesktopTile/LiveTileSecondPage", async (HttpRequest req) => await Vignette(req));
app.MapGet("/{chemin}/Badge", () => Results.Text("<badge value=\"none\"/>", "text/xml"));
app.MapGet("/appex/DesktopTile/Badge", () => Results.Text("<badge value=\"none\"/>", "text/xml"));

// Meteo mondiale : la liste des villes (WorldCities.json) et leur meteo, un continent a la fois
JsonNode villesDuMonde = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "WorldCities.json")))!;
app.MapGet("/appex/DesktopInApp/WorldWeather", async (HttpRequest req) =>
{
    string continent = req.Query["scn"].ToString();
    string unit = req.Query["unit"].ToString().ToUpper() == "F" ? "F" : "C";
    Console.WriteLine(">>> Meteo mondiale demandee pour " + continent);
    JsonArray? villes = villesDuMonde[continent]?.AsArray();
    if (villes == null || villes.Count == 0) return Results.Text("[]", "application/json");

    var lats = new List<string>();
    var lons = new List<string>();
    foreach (JsonNode? v in villes)
    {
        lats.Add(((double)v!["lat"]!).ToString(CultureInfo.InvariantCulture));
        lons.Add(((double)v!["lon"]!).ToString(CultureInfo.InvariantCulture));
    }
    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + string.Join(",", lats) + "&longitude=" + string.Join(",", lons)
        + "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";
    if (unit == "F") url += "&temperature_unit=fahrenheit";

    using var http = new HttpClient();
    JsonArray resultats = JsonNode.Parse(await http.GetStringAsync(url))!.AsArray();

    var liste = new JsonArray();
    for (int i = 0; i < villes.Count && i < resultats.Count; i++)
    {
        JsonNode om = resultats[i]!;
        bool jour = (int)om["current"]!["is_day"]! == 1;
        var (icone, texte) = Ciel((int)om["current"]!["weather_code"]!, jour);
        var meteo = new JsonObject
        {
            ["TempUnit"] = unit,
            ["CurrentConditionProvider"] = "Open-Meteo",
            ["CurrentWeather"] = new JsonObject
            {
                ["Temperature"] = Math.Round((double)om["current"]!["temperature_2m"]!),
                ["IconCode"] = icone,
                ["Caption"] = texte,
                ["DayNightIndicator"] = jour ? "d" : "n"
            },
            ["TempHigh"] = Math.Round((double)om["daily"]!["temperature_2m_max"]![0]!),
            ["TempLow"] = Math.Round((double)om["daily"]!["temperature_2m_min"]![0]!),
            ["AlertsCount"] = 0
        };
        var enveloppe = new JsonObject
        {
            ["BdiGeneric_BingResponse_1_0"] = new JsonObject { ["Responses"] = new JsonArray(meteo) }
        };
        liste.Add(new JsonObject
        {
            ["Location"] = new JsonObject { ["Name"] = (string)villes[i]!["id"]! },
            ["WeatherResponse"] = enveloppe.ToJsonString(),
            ["FetchTime"] = DateTime.UtcNow.ToString("o")
        });
    }
    return Results.Text(liste.ToJsonString(), "application/json");
});

// Meteo : les previsions heure par heure (quand on clique sur un jour)
app.MapGet("/appex/DesktopInApp/DayDrillDownData", async (HttpRequest req) =>
{
    string lat = req.Query["latitude"].ToString();
    string lon = req.Query["longitude"].ToString();
    string unit = req.Query["tempUnit"].ToString() == "F" ? "F" : "C";
    Console.WriteLine(">>> Heure par heure demandee pour " + lat + ", " + lon);

    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat + "&longitude=" + lon
        + "&hourly=temperature_2m,apparent_temperature,precipitation_probability,weather_code,is_day"
        + "&timezone=auto&forecast_days=10";
    if (unit == "F") url += "&temperature_unit=fahrenheit";

    using var http = new HttpClient();
    JsonNode h = JsonNode.Parse(await http.GetStringAsync(url))!["hourly"]!;
    JsonArray heures = h["time"]!.AsArray();

    var jours = new JsonArray();
    JsonObject? jourEnCours = null;
    string dateEnCours = "";
    for (int i = 0; i < heures.Count; i++)
    {
        DateTime moment = DateTime.Parse((string)heures[i]!, CultureInfo.InvariantCulture);
        string date = moment.ToString("yyyy-MM-dd");
        if (date != dateEnCours)
        {
            dateEnCours = date;
            jourEnCours = new JsonObject { ["Tm"] = Kif(moment.Date), ["Hrly"] = new JsonArray() };
            jours.Add(jourEnCours);
        }
        var (icone, texte) = Ciel((int)h["weather_code"]![i]!, (int)h["is_day"]![i]! == 1);
        jourEnCours!["Hrly"]!.AsArray().Add(new JsonObject
        {
            ["Tm"] = Kif(moment),
            ["Temp"] = Math.Round((double)h["temperature_2m"]![i]!),
            ["FlsLke"] = Math.Round((double)h["apparent_temperature"]![i]!),
            ["PrcpChnc"] = (double?)h["precipitation_probability"]![i] ?? 0,
            ["Icn"] = icone,
            ["Cptn"] = texte
        });
    }
    var reponse = new JsonObject { ["hourly"] = new JsonObject { ["Days"] = jours } };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// ===== Cartes meteo (petite carte de l'accueil) =====
// On fabrique nous-memes les images (PNG) a partir d'une grille de points Open-Meteo.
var cartes = new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>();

app.MapGet("/cartes/{nom}", (string nom) =>
{
    if (cartes.TryGetValue(Path.GetFileName(nom), out var png))
        return Results.File(png, "image/png");
    return Results.NotFound();
});

app.MapGet("/weatherservice.svc/mapcluster", async (HttpRequest req) =>
{
    var ci = CultureInfo.InvariantCulture;
    double lat = double.Parse(req.Query["lat"].ToString(), ci);
    double lon = double.Parse(req.Query["long"].ToString(), ci);
    Console.WriteLine(">>> Carte demandee pour " + lat + ", " + lon);

    // Zone de la carte : comme l'exemple de Londres (32 degres de large, 16 de haut)
    double ouest = lon - 16, est = lon + 16;
    double nord = Math.Min(lat + 8, 80), sud = Math.Max(lat - 8, -80);

    // Grille de 17 x 11 points, demandee en une seule fois a Open-Meteo
    int nx = 17, ny = 11;
    var lats = new List<string>(); var lons = new List<string>();
    for (int j = 0; j < ny; j++)
        for (int i = 0; i < nx; i++)
        {
            lats.Add((nord - (nord - sud) * j / (ny - 1)).ToString("0.##", ci));
            lons.Add((ouest + (est - ouest) * i / (nx - 1)).ToString("0.##", ci));
        }
    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + string.Join(",", lats)
        + "&longitude=" + string.Join(",", lons)
        + "&current=temperature_2m,precipitation,cloud_cover&timezone=GMT";
    using var http = new HttpClient();
    JsonArray points = JsonNode.Parse(await http.GetStringAsync(url))!.AsArray();

    var temp = new double[ny, nx]; var pluie = new double[ny, nx]; var nuages = new double[ny, nx];
    for (int k = 0; k < points.Count; k++)
    {
        JsonNode c = points[k]!["current"]!;
        temp[k / nx, k % nx] = (double?)c["temperature_2m"] ?? 0;
        pluie[k / nx, k % nx] = (double?)c["precipitation"] ?? 0;
        nuages[k / nx, k % nx] = (double?)c["cloud_cover"] ?? 0;
    }

    string snap = DateTime.UtcNow.ToString("MMddyyHH", ci) + "0000";
    string id = Guid.NewGuid().ToString("N");
    var bornes = new JsonObject
    {
        ["East"] = est.ToString("0.##", ci), ["North"] = nord.ToString("0.##", ci),
        ["South"] = sud.ToString("0.##", ci), ["West"] = ouest.ToString("0.##", ci)
    };

    var types = new JsonArray();
    void Ajouter(string type, string sousType, double[,] grille, Func<double, (byte, byte, byte, byte)> couleur)
    {
        string nom = id + "-" + type + ".png";
        cartes[nom] = ImageCarte(grille, nord, sud, ouest, est, 364, 272, couleur);
        types.Add(new JsonObject
        {
            ["Alpha"] = "1", ["Height"] = "272", ["Width"] = "364",
            ["MapBounds"] = bornes.DeepClone(),
            ["MapSubType"] = sousType, ["MapType"] = type,
            ["PredictionTime"] = snap, ["SnapTime"] = snap,
            ["Url"] = "http://" + req.Host + "/cartes/" + nom
        });
    }
    Ajouter("temperature", "today", temp, CouleurTemperature);
    Ajouter("precipitation", "forecast", pluie, CouleurPluie);
    Ajouter("clouds", "forecast", nuages, CouleurNuages);

    var reponse = new JsonObject { ["MapTypes"] = types, ["RegionName"] = "europe" };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// ===== Reglages de la carte interactive Bing Maps v7 =====
// Le vrai service de Microsoft (ecn.dev.virtualearth.net) ne repond plus (504) : on donne nos propres reglages.
app.MapGet("/mapcontrol/mapconfiguration.ashx", (HttpRequest req) =>
{
    string culture = req.Query["culture"].ToString();
    if (culture == "") culture = "en-US";
    Console.WriteLine(">>> Reglages de carte Bing demandes (" + culture + ")");

    // Les petits carres d'image (tuiles) viennent toujours des serveurs Bing
    string tuiles = "{urischeme}ecn.t{subdomain}.tiles.virtualearth.net/tiles/";
    // Les services qu'on ne remplace pas pointent vers une adresse vide de notre serveur
    string vide = "{urischeme}" + req.Host + "/retiled/vide";

    var reglages = new JsonObject
    {
        ["ishttpsenabled"] = false,
        ["killSwitchEngaged"] = false,
        ["versionNotSupported"] = false,
        ["version"] = "7.0",
        ["locale"] = culture,
        ["tilegeneration"] = "1",
        // Taille d'une tuile en pixels : sans elle, la carte fait des calculs avec "rien" et plante (Matrix3D.invert)
        ["defaultTileSize"] = 256,
        // Nombre de tuiles telechargees en meme temps
        ["maxConcurrentTileDownloads"] = 8,
        ["odmtilegeneration"] = "1",
        ["roadUriFormat"] = tuiles + "r{quadkey}.jpeg?g={generation}&mkt={culture}&shading=hill",
        ["roadUnlabeledUriFormat"] = tuiles + "r{quadkey}.jpeg?g={generation}&mkt={culture}&shading=hill&lbl=l0",
        ["aerialUriFormat"] = tuiles + "a{quadkey}.jpeg?g={generation}",
        ["aerialWithLabelsUriFormat"] = tuiles + "h{quadkey}.jpeg?g={generation}&mkt={culture}",
        ["weatherLightUriFormat"] = tuiles + "r{quadkey}.jpeg?g={generation}&mkt={culture}&shading=hill",
        ["weatherDarkUriFormat"] = tuiles + "a{quadkey}.jpeg?g={generation}",
        // Calque des noms de villes par-dessus la meteo : pour l'instant une tuile transparente
        ["weatherLightLabelUriFormat"] = "{urischeme}" + req.Host + "/retiled/tuile-vide.png?q={quadkey}",
        ["weatherDarkLabelUriFormat"] = "{urischeme}" + req.Host + "/retiled/tuile-vide.png?q={quadkey}",
        ["enhancedBirdseyeUriFormat"] = vide,
        ["enhancedBirdseyeWithLabelsUriFormat"] = vide,
        ["nativeBirdseyeUriFormat"] = vide,
        ["nativeBirdseyeWithLabelsUriFormat"] = vide,
        ["nativeBirdseyeMetadataUrl"] = vide,
        ["elevationServiceUrl"] = vide,
        ["bingMapsRESTServicesUrl"] = vide,
        // La carte lit les mentions de copyright a chaque deplacement : sans cette adresse, elle plante
        ["imageryCopyrightUrl"] = "{urischeme}" + req.Host + "/retiled/copyright",
        ["logoBingMapsLink"] = "https://www.bing.com/maps",
        ["logoBingSearchUrl"] = "https://www.bing.com/search?q={0}",
        ["streetsideChunkMetadataUriFormat"] = vide,
        ["streetsideGlobalMetadataUriFormat"] = vide,
        ["streetsideSingleBlockLookupWithDataUriFormat"] = vide,
        ["streetsideSingleBlockTokenLookupWithDataUriFormat"] = vide,
        ["disableBirdseye"] = true,
        ["disableStreetside"] = true,
        ["disableVenueMaps"] = true,
        ["disableAnalytics"] = true,
        ["disableTasks"] = true,
        ["disableMyPlaces"] = true,
        ["disableMicroPOI"] = true,
        ["allowCollinsBart"] = false,
        ["allowOrdnanceSurvey"] = false
    };
    return Results.Text(reglages.ToJsonString(), "application/json");
});

// Mentions de copyright demandees par la carte Bing (fond de carte : Microsoft)
app.MapGet("/retiled/copyright", () =>
{
    var copyright = new JsonObject
    {
        ["resourceSets"] = new JsonArray(new JsonObject
        {
            ["resources"] = new JsonArray(new JsonObject
            {
                ["displayCombinedLogo"] = false,
                ["imageryProviders"] = new JsonArray("© Microsoft Corporation")
            })
        })
    };
    return Results.Text(copyright.ToJsonString(), "application/json");
});

// Tuile transparente de 256 x 256 pixels (calque des noms en attendant mieux)
byte[] tuileVide = Png(256, 256, new byte[256 * 256 * 4]);
app.MapGet("/retiled/tuile-vide.png", () => Results.File(tuileVide, "image/png"));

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

// Construit la vignette (XML au format des vignettes Windows 8.1)
static async Task<IResult> Vignette(HttpRequest req)
{
    string Lire(string a, string b) => req.Query[a].Count > 0 ? req.Query[a].ToString() : req.Query[b].ToString();
    string lat = Lire("latitude", "lat");
    string lon = Lire("longitude", "long");
    string unit = Lire("tempUnit", "unit").ToUpper() == "F" ? "F" : "C";
    string ville = req.Query["city"].ToString().Split(',')[0].Trim();
    bool francais = req.Query["lang"].ToString().StartsWith("fr", StringComparison.OrdinalIgnoreCase);
    Console.WriteLine(">>> Vignette demandee pour " + ville + " (" + lat + ", " + lon + ")");

    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat + "&longitude=" + lon
        + "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";
    if (unit == "F") url += "&temperature_unit=fahrenheit";
    using var http = new HttpClient();
    JsonNode om = JsonNode.Parse(await http.GetStringAsync(url))!;

    bool jour = (int)om["current"]!["is_day"]! == 1;
    var (icone, cle) = Ciel((int)om["current"]!["weather_code"]!, jour);
    string texte = francais ? Francais(cle) : cle;
    string temp = Math.Round((double)om["current"]!["temperature_2m"]!) + "°";
    string mini = Math.Round((double)om["daily"]!["temperature_2m_min"]![0]!) + "°";
    string maxi = Math.Round((double)om["daily"]!["temperature_2m_max"]![0]!) + "°";
    string img = "ms-appx:///images/skycodes/89x89/" + icone + ".png";

    string E(string t) => System.Security.SecurityElement.Escape(t);
    string xml =
        "<tile><visual version=\"2\">"
      + "<binding template=\"TileSquare150x150PeekImageAndText01\" fallback=\"TileSquarePeekImageAndText01\">"
      + "<image id=\"1\" src=\"" + img + "\"/>"
      + "<text id=\"1\">" + E(temp) + "</text><text id=\"2\">" + E(ville) + "</text>"
      + "<text id=\"3\">" + E(texte) + "</text><text id=\"4\">" + E(mini + " / " + maxi) + "</text></binding>"
      + "<binding template=\"TileWide310x150SmallImageAndText02\" fallback=\"TileWideSmallImageAndText02\">"
      + "<image id=\"1\" src=\"" + img + "\"/>"
      + "<text id=\"1\">" + E(temp + " " + ville) + "</text><text id=\"2\">" + E(texte) + "</text>"
      + "<text id=\"3\">" + E(mini + " / " + maxi) + "</text></binding>"
      + "<binding template=\"TileSquare310x310SmallImageAndText01\">"
      + "<image id=\"1\" src=\"" + img + "\"/>"
      + "<text id=\"1\">" + E(temp + " " + ville) + "</text><text id=\"2\">" + E(texte) + "</text>"
      + "<text id=\"3\">" + E(mini + " / " + maxi) + "</text></binding>"
      + "</visual></tile>";
    return Results.Text(xml, "text/xml; charset=utf-8");
}

// Les textes de la vignette ne passent pas par l'app : on les traduit nous-memes
static string Francais(string cle)
{
    switch (cle)
    {
        case "Clear": return "Clair";
        case "Mostly Sunny": return "Généralement ensoleillé";
        case "Mostly Clear": return "Généralement clair";
        case "Partly Cloudy": return "Partiellement nuageux";
        case "Cloudy": return "Nuageux";
        case "Haze": return "Brume";
        case "Drizzle": return "Bruine";
        case "Freezing Drizzle": return "Bruine verglaçante";
        case "Light Rain": return "Petite pluie";
        case "Rain": return "Pluie";
        case "Heavy Rain": return "Forte pluie";
        case "Freezing Rain": return "Pluie verglaçante";
        case "Light Snow": return "Neige légère";
        case "Snow": return "Neige";
        case "Heavy Snow": return "Fortes chutes de neige";
        case "Flurries": return "Averses de neige";
        case "Rain Showers": return "Averses";
        case "Snow Showers": return "Averses de neige";
        case "Thunderstorms": return "Orages";
        default: return cle;
    }
}

// ===== Fabrication des images de carte =====

// Dessine une image : chaque pixel prend la valeur de la grille (melangee entre les 4 points voisins)
static byte[] ImageCarte(double[,] grille, double nord, double sud, double ouest, double est,
    int largeur, int hauteur, Func<double, (byte, byte, byte, byte)> couleur)
{
    int ny = grille.GetLength(0), nx = grille.GetLength(1);
    // La carte Bing est en projection "Mercator" : les lignes ne sont pas espacees regulierement en latitude
    double mNord = Mercator(nord), mSud = Mercator(sud);
    var pixels = new byte[largeur * hauteur * 4];
    for (int y = 0; y < hauteur; y++)
    {
        double m = mNord + (mSud - mNord) * (y + 0.5) / hauteur;
        double lat = Math.Atan(Math.Sinh(m)) * 180 / Math.PI;
        double gy = Math.Clamp((nord - lat) / (nord - sud) * (ny - 1), 0, ny - 1);
        for (int x = 0; x < largeur; x++)
        {
            double gx = (x + 0.5) / largeur * (nx - 1);
            int i0 = (int)gx, j0 = (int)gy;
            int i1 = Math.Min(i0 + 1, nx - 1), j1 = Math.Min(j0 + 1, ny - 1);
            double fx = gx - i0, fy = gy - j0;
            double v = grille[j0, i0] * (1 - fx) * (1 - fy) + grille[j0, i1] * fx * (1 - fy)
                     + grille[j1, i0] * (1 - fx) * fy + grille[j1, i1] * fx * fy;
            var (r, g, b, a) = couleur(v);
            int p = (y * largeur + x) * 4;
            pixels[p] = r; pixels[p + 1] = g; pixels[p + 2] = b; pixels[p + 3] = a;
        }
    }
    return Png(largeur, hauteur, pixels);
}

static double Mercator(double lat)
{
    double r = lat * Math.PI / 180;
    return Math.Log(Math.Tan(Math.PI / 4 + r / 2));
}

// Melange de couleurs entre des "paliers" (valeur -> couleur)
static (byte, byte, byte, byte) Degrade(double v, (double v, byte r, byte g, byte b, byte a)[] paliers)
{
    if (v <= paliers[0].v) return (paliers[0].r, paliers[0].g, paliers[0].b, paliers[0].a);
    for (int k = 1; k < paliers.Length; k++)
    {
        if (v <= paliers[k].v)
        {
            var p0 = paliers[k - 1]; var p1 = paliers[k];
            double t = (v - p0.v) / (p1.v - p0.v);
            return ((byte)(p0.r + (p1.r - p0.r) * t), (byte)(p0.g + (p1.g - p0.g) * t),
                    (byte)(p0.b + (p1.b - p0.b) * t), (byte)(p0.a + (p1.a - p0.a) * t));
        }
    }
    var d = paliers[^1];
    return (d.r, d.g, d.b, d.a);
}

static (byte, byte, byte, byte) CouleurTemperature(double c) => Degrade(c, new (double, byte, byte, byte, byte)[]
{
    (-20, 120, 0, 160, 170), (-10, 40, 60, 220, 170), (0, 80, 190, 230, 170), (10, 90, 200, 90, 170),
    (20, 240, 220, 60, 170), (30, 240, 130, 40, 170), (40, 200, 30, 30, 170)
});

static (byte, byte, byte, byte) CouleurPluie(double mm) => Degrade(mm, new (double, byte, byte, byte, byte)[]
{
    (0.05, 120, 180, 255, 0), (0.2, 120, 180, 255, 140), (1, 40, 100, 230, 190), (4, 240, 220, 60, 210), (10, 220, 40, 40, 230)
});

static (byte, byte, byte, byte) CouleurNuages(double pourcent) => Degrade(pourcent, new (double, byte, byte, byte, byte)[]
{
    (0, 255, 255, 255, 0), (100, 255, 255, 255, 220)
});

// Ecrit un fichier PNG a la main (sans bibliotheque) : signature + IHDR + IDAT + IEND
static byte[] Png(int largeur, int hauteur, byte[] rgba)
{
    using var sortie = new MemoryStream();
    sortie.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

    var ihdr = new byte[13];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), largeur);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), hauteur);
    ihdr[8] = 8; ihdr[9] = 6; // 8 bits, couleurs RGBA
    Morceau(sortie, "IHDR", ihdr);

    using var compresse = new MemoryStream();
    using (var z = new System.IO.Compression.ZLibStream(compresse, System.IO.Compression.CompressionLevel.Optimal, true))
    {
        for (int y = 0; y < hauteur; y++)
        {
            z.WriteByte(0); // pas de filtre sur la ligne
            z.Write(rgba, y * largeur * 4, largeur * 4);
        }
    }
    Morceau(sortie, "IDAT", compresse.ToArray());
    Morceau(sortie, "IEND", Array.Empty<byte>());
    return sortie.ToArray();
}

static void Morceau(Stream s, string type, byte[] donnees)
{
    var taille = new byte[4];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(taille, donnees.Length);
    s.Write(taille);
    var corps = new byte[4 + donnees.Length];
    System.Text.Encoding.ASCII.GetBytes(type).CopyTo(corps, 0);
    donnees.CopyTo(corps, 4);
    s.Write(corps);
    var crc = new byte[4];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(corps));
    s.Write(crc);
}

static uint Crc32(byte[] donnees)
{
    uint crc = 0xFFFFFFFF;
    foreach (byte b in donnees)
    {
        crc ^= b;
        for (int k = 0; k < 8; k++)
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
    }
    return ~crc;
}
