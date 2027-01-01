using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.Urls.Add("http://0.0.0.0:5232");
// Port 80 seulement hors Docker (dans le conteneur, le serveur tourne sans droits admin : port 5232 seul,
// le tunnel Cloudflare pointe dessus)
if (Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") != "true") app.Urls.Add("http://0.0.0.0:80");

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

// Apps Bing : etape 1, l'app demande un jeton d'identite (AIS)
app.MapGet("/dataaccessor/ais", (HttpContext ctx) =>
{
    // Chaque app Bing a son propre numero (ApplicationId) dans l'en-tete : on l'affiche pour savoir qui demande
    string jetonApp = ctx.Request.Headers["X-AIS-AuthToken"].ToString();
    var trouveId = System.Text.RegularExpressions.Regex.Match(jetonApp, "ApplicationId=([0-9a-fA-F-]+)");
    string idApp = trouveId.Success ? trouveId.Groups[1].Value : "?";
    string nomApp = idApp switch
    {
        "88dc96fe-550d-4785-b684-0154523c9daa" => "Meteo",
        "165c309b-0cab-464f-af12-8094cc54dfb3" => "Actualite",
        "64b97121-ec16-4d3d-a584-ddd8fe8dd821" => "Sport",
        _ => "app inconnue"
    };
    Console.WriteLine(">>> Jeton AIS demande par " + nomApp + " (ApplicationId " + idApp + "), on lui en donne un");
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
    if (cartes.TryGetValue(Path.GetFileName(nom), out var image))
        return Results.File(image, nom.EndsWith(".jpg") ? "image/jpeg" : "image/png");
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
            ["Url"] = "http://" + req.Host + "/cartes/" + nom,
            ["LegendDataList"] = Legende(type, req.Query["unit"].ToString().ToUpper() == "F", req.Host.ToString())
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

// ===== Stations de ski =====
// La liste des stations vient d'OpenStreetMap (service Overpass, "(c) les contributeurs d'OpenStreetMap", licence ODbL).
// On garde en memoire les stations deja trouvees, pour les pages de detail.
var stationsSki = new System.Collections.Concurrent.ConcurrentDictionary<string, JsonObject>();
// Recherches de pays en cours : si deux demandes arrivent pour la meme station, la 2e attend la 1re au lieu de redemander
var paysEnCours = new System.Collections.Concurrent.ConcurrentDictionary<string, Task<string>>();

// Une seule demande a la fois a Overpass (OpenStreetMap), et jusqu'a 3 essais si le serveur dit "trop vite" (429)
var fileOverpass = new SemaphoreSlim(1, 1);
async Task<string?> DemanderOverpass(string requete, int secondes = 60)
{
    await fileOverpass.WaitAsync();
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(secondes) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ReTiledServer/1.0 (+https://github.com/microdows/blue-retiled)");
        for (int essai = 1; essai <= 3; essai++)
        {
            var rep = await http.PostAsync("https://overpass-api.de/api/interpreter",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["data"] = requete }));
            if (rep.IsSuccessStatusCode) return await rep.Content.ReadAsStringAsync();
            int code = (int)rep.StatusCode;
            Console.WriteLine(">>> Overpass a repondu " + code + " (essai " + essai + "/3)");
            if (code != 429 && code != 504) return null; // autre erreur : inutile de reessayer
            await Task.Delay(3000 * essai);
        }
        return null;
    }
    catch (Exception ex) { Console.WriteLine(">>> Overpass injoignable : " + ex.Message); return null; }
    finally { fileOverpass.Release(); }
}

// Cherche les stations les plus proches d'un point (on elargit le cercle tant qu'on n'en trouve pas assez)
async Task<List<JsonObject>> StationsProches(double lat, double lon, int combien)
{
    var ci = CultureInfo.InvariantCulture;
    var trouvees = new List<JsonObject>();
    foreach (int rayonKm in new[] { 150, 400, 800 })
    {
        string requete = "[out:json][timeout:25];(way[\"landuse\"=\"winter_sports\"][\"name\"](around:" + (rayonKm * 1000)
            + "," + lat.ToString(ci) + "," + lon.ToString(ci) + ");relation[\"landuse\"=\"winter_sports\"][\"name\"](around:"
            + (rayonKm * 1000) + "," + lat.ToString(ci) + "," + lon.ToString(ci) + "););out center tags;";
        string? texte = await DemanderOverpass(requete);
        if (texte == null) break;
        JsonArray elements = JsonNode.Parse(texte)!["elements"]!.AsArray();

        trouvees.Clear();
        var noms = new HashSet<string>();
        foreach (var e in elements)
        {
            string nom = (string?)e!["tags"]?["name"] ?? "";
            JsonNode? centre = e["center"];
            if (nom == "" || centre == null || !noms.Add(nom)) continue; // une seule fois chaque nom
            double la = (double)centre["lat"]!, lo = (double)centre["lon"]!;
            string id = "osm" + ((string)e["type"]!)[0] + (long)e["id"]!; // ex : "osmw123456"
            // Si on connait deja la station, on garde la meme fiche (elle peut contenir le pays deja trouve)
            if (!stationsSki.TryGetValue(id, out var station))
            {
                station = new JsonObject { ["id"] = id, ["nom"] = nom, ["lat"] = Math.Round(la, 4), ["lon"] = Math.Round(lo, 4) };
                stationsSki[id] = station;
            }
            station["distance"] = DistanceKm(lat, lon, la, lo);
            trouvees.Add(station);
        }
        if (trouvees.Count >= combien) break;
    }
    return trouvees.OrderBy(s => (double)s["distance"]!).Take(combien).ToList();
}

// Neige tombee ces dernieres 24 h (en cm), pour plusieurs stations d'un coup (Open-Meteo)
async Task<List<double>> NeigeFraiche(List<JsonObject> stations)
{
    var ci = CultureInfo.InvariantCulture;
    var resultat = new List<double>();
    if (stations.Count == 0) return resultat;
    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + string.Join(",", stations.Select(s => ((double)s["lat"]!).ToString(ci)))
        + "&longitude=" + string.Join(",", stations.Select(s => ((double)s["lon"]!).ToString(ci)))
        + "&hourly=snowfall&past_hours=24&forecast_hours=0&timezone=GMT";
    using var http = new HttpClient();
    JsonNode rep = JsonNode.Parse(await http.GetStringAsync(url))!;
    var liste = rep is JsonArray tableau ? tableau.ToList() : new List<JsonNode?> { rep }; // 1 seul lieu = pas de tableau
    foreach (var lieu in liste)
    {
        double total = 0;
        foreach (var v in lieu!["hourly"]!["snowfall"]!.AsArray()) total += (double?)v ?? 0;
        resultat.Add(total);
    }
    return resultat;
}

// Bloc "Stations a proximite" de l'accueil
app.MapGet("/SkiBeachService.svc/NearbyResorts", async (HttpRequest req) =>
{
    var ci = CultureInfo.InvariantCulture;
    double lat = double.Parse(req.Query["lat"].ToString(), ci);
    double lon = double.Parse(req.Query["lon"].ToString(), ci);
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    Console.WriteLine(">>> Stations de ski proches de " + lat + ", " + lon);

    var stations = await StationsProches(lat, lon, 8);
    var neige = await NeigeFraiche(stations);
    var resorts = new JsonArray();
    for (int i = 0; i < stations.Count; i++)
    {
        double ns = fahrenheit ? neige[i] / 2.54 : neige[i]; // cm, ou pouces en mode F
        resorts.Add(new JsonObject
        {
            ["id"] = (string)stations[i]["id"]!,
            ["loc"] = new JsonObject
            {
                ["la"] = (double)stations[i]["lat"]!, ["lo"] = (double)stations[i]["lon"]!,
                ["nm"] = (string)stations[i]["nom"]!, ["st"] = "", ["co"] = NomDuPays(await PaysDeLaStation(stations[i])), ["cc"] = (string?)stations[i]["pays"] ?? ""
            },
            ["ns"] = Math.Round(ns)
        });
    }
    Console.WriteLine(">>> " + stations.Count + " stations trouvees");
    return Results.Text(new JsonObject { ["resorts"] = resorts }.ToJsonString(), "application/json");
});

// Meteo + neige pour une liste de stations (Open-Meteo, par paquets de 100), gardee 30 minutes
var meteoStations = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime quand, JsonObject meteo)>();
async Task MeteoDesStations(List<JsonObject> stations, bool fahrenheit, bool francais)
{
    var ci = CultureInfo.InvariantCulture;
    var aFaire = stations.Where(s => !meteoStations.TryGetValue((string)s["id"]! + fahrenheit, out var m)
                                     || DateTime.UtcNow - m.quand > TimeSpan.FromMinutes(30)).ToList();
    using var http = new HttpClient();
    for (int debut = 0; debut < aFaire.Count; debut += 100)
    {
        var paquet = aFaire.Skip(debut).Take(100).ToList();
        string url = "https://api.open-meteo.com/v1/forecast?latitude=" + string.Join(",", paquet.Select(s => ((double)s["lat"]!).ToString(ci)))
            + "&longitude=" + string.Join(",", paquet.Select(s => ((double)s["lon"]!).ToString(ci)))
            + "&current=snow_depth,wind_speed_10m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min"
            + "&hourly=snowfall&past_hours=24&forecast_hours=0&forecast_days=1&timezone=auto"
            + (fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "");
        JsonNode rep = JsonNode.Parse(await http.GetStringAsync(url))!;
        var lieux = rep is JsonArray tableau ? tableau.ToList() : new List<JsonNode?> { rep };
        for (int i = 0; i < lieux.Count && i < paquet.Count; i++)
        {
            JsonNode l = lieux[i]!;
            double neige24h = 0;
            foreach (var v in l["hourly"]!["snowfall"]!.AsArray()) neige24h += (double?)v ?? 0;   // cm
            double hauteur = ((double?)l["current"]!["snow_depth"] ?? 0) * 100;                    // m -> cm
            if (fahrenheit) { neige24h /= 2.54; hauteur /= 2.54; }                                // pouces
            var (icone, cle) = Ciel((int?)l["current"]!["weather_code"] ?? 3, ((int?)l["current"]!["is_day"] ?? 1) == 1);
            meteoStations[(string)paquet[i]["id"]! + fahrenheit] = (DateTime.UtcNow, new JsonObject
            {
                ["ns"] = Math.Round(neige24h).ToString(ci),
                ["sbd"] = Math.Round(hauteur).ToString(ci),
                ["tl"] = Math.Round((double?)l["daily"]!["temperature_2m_min"]![0] ?? 0).ToString(ci),
                ["th"] = Math.Round((double?)l["daily"]!["temperature_2m_max"]![0] ?? 0).ToString(ci),
                ["icn"] = icone,
                ["pc"] = francais ? Francais(cle) : cle,
                ["ws"] = Math.Round((double?)l["current"]!["wind_speed_10m"] ?? 0).ToString(ci)
            });
        }
    }
}

// Toutes les stations d'un pays (OpenStreetMap), gardees 24 h
var stationsParPays = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime quand, List<JsonObject> liste)>();
async Task<List<JsonObject>> StationsDuPays(string pays)
{
    if (stationsParPays.TryGetValue(pays, out var c) && DateTime.UtcNow - c.quand < TimeSpan.FromHours(24)) return c.liste;
    string requete = "[out:json][timeout:80];area[\"ISO3166-1\"=\"" + pays + "\"][admin_level=2]->.p;"
        + "(way[\"landuse\"=\"winter_sports\"][\"name\"](area.p);relation[\"landuse\"=\"winter_sports\"][\"name\"](area.p););out center tags;";
    string? texte = await DemanderOverpass(requete, 90);
    var liste = new List<JsonObject>();
    if (texte == null) return liste;
    var noms = new HashSet<string>();
    foreach (var e in JsonNode.Parse(texte)!["elements"]!.AsArray())
    {
        string nom = (string?)e!["tags"]?["name"] ?? "";
        JsonNode? centre = e["center"];
        if (nom == "" || centre == null || !noms.Add(nom)) continue;
        string id = "osm" + ((string)e["type"]!)[0] + (long)e["id"]!;
        var station = new JsonObject
        {
            ["id"] = id, ["nom"] = nom, ["pays"] = pays,
            ["lat"] = Math.Round((double)centre["lat"]!, 4), ["lon"] = Math.Round((double)centre["lon"]!, 4)
        };
        stationsSki[id] = station;
        liste.Add(station);
    }
    stationsParPays[pays] = (DateTime.UtcNow, liste);
    return liste;
}

// Une station au format de la grande page "Stations de ski"
JsonObject StationPourListe(JsonObject s, bool fahrenheit, string paysParDefaut)
{
    string cc = (string?)s["pays"] ?? paysParDefaut;
    string nomPays = cc;
    try { nomPays = new RegionInfo(cc).DisplayName; } catch { }
    var r = new JsonObject
    {
        ["id"] = (string)s["id"]!,
        ["loc"] = new JsonObject
        {
            ["nm"] = (string)s["nom"]!, ["ct"] = (string)s["nom"]!, ["st"] = "", ["rg"] = nomPays,
            ["co"] = nomPays, ["cc"] = cc, ["la"] = (double)s["lat"]!, ["lo"] = (double)s["lon"]!
        },
        ["ol"] = "--", ["ot"] = "--", ["std"] = "--", ["st"] = ""
    };
    if (meteoStations.TryGetValue((string)s["id"]! + fahrenheit, out var m))
    {
        r["ns"] = (string)m.meteo["ns"]!;
        r["sbd"] = (string)m.meteo["sbd"]!;
        r["std"] = (string)m.meteo["sbd"]!; // une seule hauteur connue : la meme en bas et en haut
    }
    else { r["ns"] = "--"; r["sbd"] = "--"; }
    return r;
}

string PaysDeLaLangue(string lang)
{
    // "fr-FR" -> "FR" ; sinon la France par defaut
    var morceaux = lang.Split('-');
    return morceaux.Length > 1 && morceaux[^1].Length == 2 ? morceaux[^1].ToUpper() : "FR";
}

// Grande page : toutes les stations du pays
app.MapGet("/SkiBeachService.svc/ECVResorts", async (HttpRequest req) =>
{
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    string lang = req.Query["lang"].ToString();
    string pays = PaysDeLaLangue(lang);
    Console.WriteLine(">>> Liste des stations de ski du pays " + pays);
    var stations = await StationsDuPays(pays);
    await MeteoDesStations(stations, fahrenheit, lang.StartsWith("fr"));
    var resorts = new JsonArray();
    foreach (var s in stations) resorts.Add(StationPourListe(s, fahrenheit, pays));
    Console.WriteLine(">>> " + stations.Count + " stations envoyees");
    return Results.Text(new JsonObject { ["resorts"] = resorts }.ToJsonString(), "application/json");
});

// Grande page, filtre "A proximite" : stations dans un rayon de dist km
app.MapGet("/SkiBeachService.svc/NearByECVResorts", async (HttpRequest req) =>
{
    var ci = CultureInfo.InvariantCulture;
    double lat = double.Parse(req.Query["lat"].ToString(), ci);
    double lon = double.Parse(req.Query["lon"].ToString(), ci);
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    string lang = req.Query["lang"].ToString();
    double.TryParse(req.Query["dist"].ToString(), NumberStyles.Any, ci, out double dist);
    if (dist <= 0) dist = 400;
    if (fahrenheit) dist *= 1.609; // miles -> km
    Console.WriteLine(">>> Stations de ski a moins de " + Math.Round(dist) + " km");
    var stations = (await StationsProches(lat, lon, 60)).Where(s => (double)s["distance"]! <= dist).ToList();
    await MeteoDesStations(stations, fahrenheit, lang.StartsWith("fr"));
    var resorts = new JsonArray();
    foreach (var s in stations) resorts.Add(StationPourListe(s, fahrenheit, PaysDeLaLangue(lang)));
    return Results.Text(new JsonObject { ["resorts"] = resorts }.ToJsonString(), "application/json");
});

// Grande page : la meteo de chaque station deja envoyee
app.MapGet("/SkiBeachService.svc/ECVResortsWeather", (HttpRequest req) =>
{
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    var donnees = new JsonArray();
    foreach (var (cle, m) in meteoStations)
    {
        if (!cle.EndsWith(fahrenheit.ToString())) continue;
        string id = cle.Substring(0, cle.Length - fahrenheit.ToString().Length);
        var w = (JsonObject)m.meteo.DeepClone();
        w.Remove("ns"); w.Remove("sbd");
        donnees.Add(new JsonObject { ["id"] = id, ["wdata"] = w });
    }
    Console.WriteLine(">>> Meteo de " + donnees.Count + " stations envoyee");
    return Results.Text(new JsonObject { ["wthrData"] = donnees }.ToJsonString(), "application/json");
});

// Retrouve une station par son identifiant (memoire du serveur, sinon on redemande a OpenStreetMap)
// Pays d'une station (code ISO a 2 lettres), demande une seule fois a OpenStreetMap puis garde en memoire.
// L'app en a besoin pour le titre de la page : sans pays, elle affiche "Nom, , ".
Task<string> PaysDeLaStation(JsonObject s)
{
    if (s["pays"] is JsonNode deja) return Task.FromResult((string)deja!);
    string id = (string)s["id"]!;
    var tache = paysEnCours.GetOrAdd(id, _ => ChercherPaysDeLaStation(s));
    tache.ContinueWith(_ => paysEnCours.TryRemove(id, out Task<string>? _));
    return tache;
}
async Task<string> ChercherPaysDeLaStation(JsonObject s)
{
    if (s["pays"] is JsonNode deja) return (string)deja!;
    string cc = "";
    try
    {
        var ci = CultureInfo.InvariantCulture;
        string requete = "[out:json][timeout:25];is_in(" + ((double)s["lat"]!).ToString(ci) + "," + ((double)s["lon"]!).ToString(ci)
            + ")->.a;area.a[\"ISO3166-1\"][\"admin_level\"=\"2\"];out tags;";
        string? texte = await DemanderOverpass(requete);
        if (texte != null)
        {
            var e = JsonNode.Parse(texte)!["elements"]!.AsArray().FirstOrDefault();
            cc = (string?)e?["tags"]?["ISO3166-1"] ?? "";
        }
    }
    catch { }
    if (cc != "") s["pays"] = cc; // on ne garde que si on a trouve (sinon on reessaiera plus tard)
    Console.WriteLine(">>> Pays de " + (string)s["nom"]! + " : " + (cc == "" ? "inconnu" : cc));
    return cc;
}

// Nom du pays a afficher a partir du code ISO (ex : "FR" -> "France")
string NomDuPays(string cc)
{
    if (cc == "") return "";
    try { return new RegionInfo(cc).DisplayName; } catch { return cc; }
}

async Task<JsonObject?> StationParId(string id)
{
    if (stationsSki.TryGetValue(id, out var connue)) return connue;
    if (id.Length < 5 || !id.StartsWith("osm")) return null;
    string type = id[3] switch { 'w' => "way", 'r' => "relation", 'n' => "node", _ => "" };
    if (type == "" || !long.TryParse(id.Substring(4), out long numero)) return null;
    string? texte = await DemanderOverpass("[out:json][timeout:25];" + type + "(" + numero + ");out center tags;");
    if (texte == null) return null;
    var e = JsonNode.Parse(texte)!["elements"]!.AsArray().FirstOrDefault();
    JsonNode? centre = e?["center"] ?? (e?["lat"] != null ? e : null);
    if (e == null || centre == null) return null;
    var station = new JsonObject
    {
        ["id"] = id, ["nom"] = (string?)e["tags"]?["name"] ?? id,
        ["lat"] = Math.Round((double)centre["lat"]!, 4), ["lon"] = Math.Round((double)centre["lon"]!, 4),
        ["site"] = (string?)e["tags"]?["website"]
    };
    stationsSki[id] = station;
    return station;
}

// Page detail d'une station
app.MapGet("/SkiBeachService.svc/Resort", async (HttpRequest req) =>
{
    var ci = CultureInfo.InvariantCulture;
    string id = req.Query["id"].ToString();
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    Console.WriteLine(">>> Detail de la station " + id);
    var s = await StationParId(id);
    if (s == null) return Results.NotFound();
    double lat = (double)s["lat"]!, lon = (double)s["lon"]!;

    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString(ci) + "&longitude=" + lon.ToString(ci)
        + "&current=temperature_2m,weather_code,is_day,snow_depth"
        + "&hourly=temperature_2m,apparent_temperature,precipitation_probability,weather_code,wind_speed_10m,is_day,snowfall"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,wind_speed_10m_max,wind_direction_10m_dominant,sunrise,sunset,snowfall_sum,relative_humidity_2m_mean"
        + "&past_hours=24&forecast_days=7&timezone=auto" + (fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "");
    using var http = new HttpClient();
    JsonNode om = JsonNode.Parse(await http.GetStringAsync(url))!;
    JsonNode cur = om["current"]!, h = om["hourly"]!, d = om["daily"]!;
    double conv = fahrenheit ? 1 / 2.54 : 1; // cm -> pouces en mode F

    // Neige des dernieres 24 h (les 24 premieres heures du tableau = le passe)
    double neige24 = 0;
    for (int i = 0; i < 24 && i < h["snowfall"]!.AsArray().Count; i++) neige24 += (double?)h["snowfall"]![i] ?? 0;
    double hauteur = ((double?)cur["snow_depth"] ?? 0) * 100;
    var (iconeAct, cleAct) = Ciel((int?)cur["weather_code"] ?? 3, ((int?)cur["is_day"] ?? 1) == 1);

    // Prevision de neige jour par jour (date en millisecondes, "heure locale vue comme UTC")
    var frcsts = new JsonArray();
    var jours = new JsonArray();
    for (int i = 0; i < d["time"]!.AsArray().Count; i++)
    {
        DateTime jour = DateTime.ParseExact((string)d["time"]![i]!, "yyyy-MM-dd", ci);
        long ms = (long)(DateTime.SpecifyKind(jour, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalMilliseconds;
        frcsts.Add(new JsonObject { ["date"] = ms, ["snfl"] = Math.Round(((double?)d["snowfall_sum"]![i] ?? 0) * conv) });
        var (icone, cle) = Ciel((int?)d["weather_code"]![i] ?? 3, true);
        var (iconeNuit, cleNuit) = Ciel((int?)d["weather_code"]![i] ?? 3, false);
        string vent = Boussole((double?)d["wind_direction_10m_dominant"]![i] ?? 0);
        jours.Add(new JsonObject
        {
            ["Date"] = Kif(jour), ["TempHigh"] = Math.Round((double?)d["temperature_2m_max"]![i] ?? 0),
            ["TempLow"] = Math.Round((double?)d["temperature_2m_min"]![i] ?? 0),
            ["PrecipChance"] = (double?)d["precipitation_probability_max"]![i] ?? 0,
            ["Sunrise"] = Kif(DateTime.Parse((string)d["sunrise"]![i]!, ci)), ["Sunset"] = Kif(DateTime.Parse((string)d["sunset"]![i]!, ci)),
            ["WindSpeed"] = Math.Round((double?)d["wind_speed_10m_max"]![i] ?? 0), ["WindDirection"] = vent,
            ["IconCode"] = icone, ["ProviderCaption"] = cle, ["Humidity"] = Math.Round((double?)d["relative_humidity_2m_mean"]![i] ?? 0),
            ["NightIconCode"] = iconeNuit, ["NightProviderCaption"] = cleNuit,
            ["NightPrecipChance"] = (double?)d["precipitation_probability_max"]![i] ?? 0,
            ["NightWindSpeed"] = Math.Round((double?)d["wind_speed_10m_max"]![i] ?? 0), ["NightWindDirection"] = vent,
            ["NightHumidity"] = Math.Round((double?)d["relative_humidity_2m_mean"]![i] ?? 0)
        });
    }

    // Heure par heure : les 24 prochaines heures
    var heures = new JsonArray();
    for (int i = 24; i < 48 && i < h["time"]!.AsArray().Count; i++)
    {
        var (icone, cle) = Ciel((int?)h["weather_code"]![i] ?? 3, ((int?)h["is_day"]![i] ?? 1) == 1);
        heures.Add(new JsonObject
        {
            ["Tm"] = Kif(DateTime.Parse((string)h["time"]![i]!, ci)), ["Temp"] = Math.Round((double?)h["temperature_2m"]![i] ?? 0),
            ["FlsLk"] = Math.Round((double?)h["apparent_temperature"]![i] ?? 0),
            ["PrcpChnc"] = (double?)h["precipitation_probability"]![i] ?? 0, ["Icn"] = icone, ["Cptn"] = cle,
            ["wndSpd"] = Math.Round((double?)h["wind_speed_10m"]![i] ?? 0)
        });
    }

    string fond = "http://" + req.Host + "/backgrounds/snow.jpg";
    double altitude = (double?)om["elevation"] ?? 0;
    string pays = await PaysDeLaStation(s);
    // En texte : si on envoie le nombre 0, l'app le prend pour "pas de donnee" et affiche "Non numerique"
    string neigeFraiche = Math.Round(neige24 * conv).ToString(ci), enneigement = Math.Round(hauteur * conv).ToString(ci);
    var reponse = new JsonObject
    {
        ["id"] = id, ["unit"] = fahrenheit ? "F" : "C", ["AlertsCount"] = 0, ["IsHourlyForecastByDayAvailable"] = false,
        ["loc"] = new JsonObject { ["nm"] = (string)s["nom"]!, ["ct"] = (string)s["nom"]!, ["st"] = "", ["co"] = NomDuPays(pays), ["cc"] = pays, ["la"] = lat, ["lo"] = lon },
        ["attr"] = new JsonObject { ["text"] = "OpenStreetMap / Open-Meteo", ["link"] = "https://www.openstreetmap.org/copyright" },
        ["heroData"] = new JsonObject
        {
            ["hrImg"] = new JsonObject { ["u"] = fond, ["w"] = 1920, ["h"] = 1440, ["ancr"] = "Left", ["attr"] = "", ["cptn"] = "" },
            ["lwResHrImg"] = new JsonObject { ["u"] = fond, ["w"] = 1920, ["h"] = 1440 },
            ["frsSnw"] = neigeFraiche, ["bsDpth"] = enneigement,
            ["cc"] = new JsonObject { ["temp"] = Math.Round((double?)cur["temperature_2m"] ?? 0), ["cptn"] = cleAct },
            ["tImg"] = new JsonObject { ["u"] = "/images/skycodes/89x89/" + iconeAct + ".png" },
            ["frcsts"] = frcsts
        },
        ["ovrwData"] = new JsonObject
        {
            // Altitude du point donnee par Open-Meteo (approximative : on ne connait pas le bas et le haut des pistes)
            ["intrDt"] = new JsonObject { ["elvBs"] = altitude, ["elvTp"] = altitude, ["vDrp"] = 0, ["web"] = (string?)s["site"] },
            ["snwDt"] = new JsonObject { ["frsSnw"] = neigeFraiche, ["bsDpth"] = enneigement }
        },
        ["dly"] = new JsonObject { ["Provider"] = "Open-Meteo", ["DailyConditions"] = jours },
        ["hrly"] = new JsonObject { ["Provid"] = "Open-Meteo", ["Hrly"] = heures }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// Stations proches d'une autre station (page detail)
app.MapGet("/SkiBeachService.svc/NearbyResortsById", async (HttpRequest req) =>
{
    string id = req.Query["id"].ToString();
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    var s = await StationParId(id);
    var resorts = new JsonArray();
    if (s != null)
    {
        var stations = (await StationsProches((double)s["lat"]!, (double)s["lon"]!, 9)).Where(x => (string)x["id"]! != id).Take(8).ToList();
        var neige = await NeigeFraiche(stations);
        for (int i = 0; i < stations.Count; i++)
            resorts.Add(new JsonObject
            {
                ["id"] = (string)stations[i]["id"]!,
                ["loc"] = new JsonObject { ["la"] = (double)stations[i]["lat"]!, ["lo"] = (double)stations[i]["lon"]!,
                    ["nm"] = (string)stations[i]["nom"]!, ["st"] = "", ["co"] = NomDuPays(await PaysDeLaStation(stations[i])), ["cc"] = (string?)stations[i]["pays"] ?? "" },
                ["ns"] = Math.Round(fahrenheit ? neige[i] / 2.54 : neige[i])
            });
    }
    return Results.Text(new JsonObject { ["resorts"] = resorts }.ToJsonString(), "application/json");
});

// ===== Grande page "Cartes meteo" : images animees (une image par heure) =====
// Limites de chaque region (nord, ouest, sud, est), reprises des reglages de l'app (BaseMapRegions, zone "pan")
var regionsCartes = new Dictionary<string, (double nord, double ouest, double sud, double est)>
{
    ["world"] = (65, -160, -25, 160), ["northamerica"] = (84, -172.5, 7, -11), ["southamerica"] = (23, -135, -69, -4),
    ["europe"] = (77, -35.5, 25, 64), ["asia"] = (82, 10, -18, 179), ["australia"] = (16, 80, -50, 179), ["africa"] = (55, -60, -51, 115)
};
// ===== Legendes des cartes =====
// Une barre en degrade (memes couleurs que les cartes), fabriquee une seule fois au demarrage.
// Les valeurs sont reparties a intervalles reguliers entre "debut" et "fin" (en pixels) ; le reste est transparent.
const int largeurLegende = 300, hauteurLegende = 12, debutLegende = 15, finLegende = 45;
foreach (var (nomLeg, couleurLeg, valeurs) in new (string, Func<double, (byte, byte, byte, byte)>, double[])[]
{
    ("temperature", CouleurTemperature, new double[] { -20, -10, 0, 10, 20, 30, 40 }),
    ("precipitation", CouleurPluie, new double[] { 0.2, 1, 4, 10 }),
    ("clouds", CouleurNuages, new double[] { 0, 25, 50, 75, 100 })
})
{
    var px = new byte[largeurLegende * hauteurLegende * 4];
    int zone = largeurLegende - debutLegende - finLegende;
    for (int x = debutLegende; x < largeurLegende - finLegende; x++)
    {
        // position dans la barre -> valeur (interpolation entre deux valeurs voisines de la liste)
        double t = (double)(x - debutLegende) / zone * (valeurs.Length - 1);
        int k = Math.Min((int)t, valeurs.Length - 2);
        double v = valeurs[k] + (valeurs[k + 1] - valeurs[k]) * (t - k);
        var (r, g, bl, a) = couleurLeg(v);
        if (nomLeg == "clouds") a = (byte)Math.Max((int)a, 40); // les nuages tres fins restent visibles sur la legende
        for (int y = 0; y < hauteurLegende; y++)
        {
            int p = (y * largeurLegende + x) * 4;
            px[p] = r; px[p + 1] = g; px[p + 2] = bl; px[p + 3] = a;
        }
    }
    cartes["legende-" + nomLeg + ".png"] = Png(largeurLegende, hauteurLegende, px);
}

// La legende au format de l'app (LegendDataList), ou null s'il n'y en a pas pour ce type de carte
JsonArray? Legende(string type, bool fahrenheit, string hote)
{
    double[] etiquettes; string unite = "", icone = "";
    switch (type)
    {
        case "temperature":
            etiquettes = new double[] { -20, -10, 0, 10, 20, 30, 40 };
            if (fahrenheit) etiquettes = etiquettes.Select(c => Math.Round(c * 9 / 5 + 32)).ToArray();
            unite = fahrenheit ? "F" : "C"; break;
        case "precipitation": etiquettes = new double[] { 0.2, 1, 4, 10 }; unite = "mm/h"; icone = "rain"; break;
        case "clouds": etiquettes = new double[] { 0, 25, 50, 75, 100 }; break;
        default: return null;
    }
    var labels = new JsonArray();
    foreach (var e in etiquettes) labels.Add(e);
    return new JsonArray(new JsonObject
    {
        ["LegendUrl"] = "http://" + hote + "/cartes/legende-" + type + ".png",
        ["LegendHeight"] = hauteurLegende.ToString(), ["LegendWidth"] = largeurLegende.ToString(),
        ["StartOffset"] = debutLegende.ToString(), ["EndOffset"] = finLegende.ToString(),
        ["Padding"] = "20", ["Glyph"] = icone, ["LegendUnit"] = unite, ["Layout"] = "1",
        ["LegendLabels"] = labels
    });
}

// Une fois fabriquees, les images d'une region sont gardees 30 minutes
var animations = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime quand, JsonObject reponse)>();
// Grille de points Open-Meteo de chaque region (les 3 informations d'un coup), gardee 30 minutes
var grillesRegions = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime quand, JsonArray points)>();

app.MapGet("/weatherService.svc/MapsResponse", async (HttpRequest req) =>
{
    var ci = CultureInfo.InvariantCulture;
    string region = req.Query["region"].ToString().ToLower();
    string type = req.Query["maptype"].ToString().ToLower();
    if (type == "cloud") type = "clouds"; // l'onglet Nuages envoie "cloud" (sans s)
    Console.WriteLine(">>> Carte animee demandee : " + region + " / " + type);
    if (!regionsCartes.ContainsKey(region)) region = "europe";
    var b = regionsCartes[region];
    string sousType = req.Query["mapsubtype"].ToString().ToLower();
    // Radar "previsions" : pas de vraie prevision radar gratuite, on montre la pluie prevue (comme Precipitations)
    if (type == "radar" && sousType == "forecast") type = "precipitation";
    if (type != "temperature" && type != "precipitation" && type != "clouds" && type != "satellite" && type != "radar")
        return Results.NotFound();

    string cle = region + "-" + type;
    bool enF = req.Query["unit"].ToString().ToUpper() == "F";
    // Ajoute la legende (selon l'unite C/F) a une reponse avant de l'envoyer
    string AvecLegende(JsonObject r)
    {
        var copie = (JsonObject)r.DeepClone();
        var leg = Legende(type, enF, req.Host.ToString());
        if (leg != null) copie["LegendDataList"] = leg;
        return copie.ToJsonString();
    }
    if (animations.TryGetValue(cle, out var deja) && DateTime.UtcNow - deja.quand < TimeSpan.FromMinutes(30))
        return Results.Text(AvecLegende(deja.reponse), "application/json");

    if (type == "radar")
    {
        // Radar reel des Etats-Unis : mosaique MRMS de la NOAA (BREF QCD), domaine public, en Web Mercator.
        // Une image toutes les 20 minutes sur les 2 dernieres heures ; en dehors des Etats-Unis, l'image est transparente.
        const double Rr = 6378137;
        double rxO = b.ouest * Math.PI / 180 * Rr, rxE = b.est * Math.PI / 180 * Rr;
        double ryN = Mercator(b.nord) * Rr, ryS = Mercator(b.sud) * Rr;
        int hRad = 600, lRad = (int)Math.Round(hRad * (rxE - rxO) / (ryN - ryS));
        string tamponRad = DateTime.UtcNow.ToString("yyMMddHHmm", ci);
        // On part de l'heure actuelle arrondie a 10 minutes, moins 10 minutes (le temps que la NOAA publie)
        DateTime maintenant = DateTime.UtcNow.AddMinutes(-10);
        maintenant = new DateTime(maintenant.Year, maintenant.Month, maintenant.Day, maintenant.Hour, maintenant.Minute / 10 * 10, 0, DateTimeKind.Utc);
        var imagesRad = new JsonArray();
        using var httpRad = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        // Les 6 images sont demandees a la NOAA EN MEME TEMPS (plus rapide : l'app n'a pas le temps d'abandonner)
        async Task<(int n, DateTime instant, int code, string type, byte[] octets)> ImageRadar(int n)
        {
            DateTime instant = maintenant.AddMinutes(-20 * n);
            string urlRad = "https://opengeo.ncep.noaa.gov/geoserver/conus/conus_bref_qcd/ows?service=WMS&request=GetMap&version=1.1.1"
                + "&layers=conus_bref_qcd&styles=&format=image/png&transparent=true&srs=EPSG:3857"
                + "&bbox=" + rxO.ToString("0", ci) + "," + ryS.ToString("0", ci) + "," + rxE.ToString("0", ci) + "," + ryN.ToString("0", ci)
                + "&width=" + lRad + "&height=" + hRad + "&time=" + instant.ToString("yyyy-MM-ddTHH:mm:00Z", ci);
            try
            {
                var repRad = await httpRad.GetAsync(urlRad);
                string typeRad = repRad.Content.Headers.ContentType?.MediaType ?? "?";
                byte[] octetsRad = repRad.IsSuccessStatusCode ? await repRad.Content.ReadAsByteArrayAsync() : Array.Empty<byte>();
                return (n, instant, (int)repRad.StatusCode, typeRad, octetsRad);
            }
            catch { return (n, instant, 0, "?", Array.Empty<byte>()); }
        }
        var resultatsRad = await Task.WhenAll(Enumerable.Range(0, 6).Select(ImageRadar));
        foreach (var (n, instant, codeRad, typeRad, octetsRad) in resultatsRad.OrderByDescending(r => r.n))
        {
            Console.WriteLine(">>> NOAA radar " + instant.ToString("HH:mm", ci) + " UTC : " + codeRad + ", " + typeRad + ", " + octetsRad.Length + " octets");
            if (!typeRad.StartsWith("image/")) continue;
            string nomRad = cle + "-" + tamponRad + "-" + n + ".png";
            // On reecrit l'image avec notre propre generateur de PNG (format simple que l'app accepte, comme pour le satellite)
            var propre = NoirEnTransparent(octetsRad);
            Console.WriteLine(">>>   reecriture du PNG : " + (propre != null ? "ok" : "format non pris en charge, image d'origine gardee"));
            cartes[nomRad] = propre ?? octetsRad;
            imagesRad.Add(new JsonObject { ["ImageUrl"] = "http://" + req.Host + "/cartes/" + nomRad, ["SnapTime"] = instant.ToString("MMddyyHHmmss", ci) });
        }
        foreach (var vieux in cartes.Keys.Where(k => k.StartsWith(cle + "-") && !k.Contains("-" + tamponRad + "-")).ToList()) cartes.TryRemove(vieux, out _);
        if (imagesRad.Count == 0) return Results.StatusCode(502);
        var repRadJson = new JsonObject
        {
            ["HighResMapDetails"] = new JsonObject
            {
                ["Width"] = lRad.ToString(ci), ["Height"] = hRad.ToString(ci), ["Alpha"] = "1",
                ["MapBounds"] = new JsonObject
                {
                    ["North"] = b.nord.ToString(ci), ["West"] = b.ouest.ToString(ci),
                    ["South"] = b.sud.ToString(ci), ["East"] = b.est.ToString(ci)
                },
                ["MapList"] = imagesRad
            }
        };
        // Le radar change vite : on ne le garde que 10 minutes
        animations[cle] = (DateTime.UtcNow.AddMinutes(-20), repRadJson);
        Console.WriteLine(">>> " + imagesRad.Count + " images radar de la NOAA (" + lRad + " x " + hRad + " px)");
        return Results.Text(repRadJson.ToJsonString(), "application/json");
    }

    if (type == "satellite")
    {
        // Photos satellite "vraies couleurs" de la NASA (GIBS, VIIRS, une par jour, licence CC0).
        // La NASA les fournit directement en projection Web Mercator (EPSG:3857), comme la carte Bing.
        const double R = 6378137;
        double xO = b.ouest * Math.PI / 180 * R, xE = b.est * Math.PI / 180 * R;
        double yN = Mercator(b.nord) * R, yS = Mercator(b.sud) * R;
        int hSat = 600, lSat = (int)Math.Round(hSat * (xE - xO) / (yN - yS));
        string tamponSat = DateTime.UtcNow.ToString("yyMMddHHmm", ci);
        var photos = new JsonArray();
        using var httpSat = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        for (int jour = 3; jour >= 1; jour--) // les 3 derniers jours complets
        {
            DateTime date = DateTime.UtcNow.Date.AddDays(-jour);
            // On essaie plusieurs satellites (meme instrument VIIRS) : on garde la premiere photo qui n'est pas noire.
            // Une photo vide est tres legere ; une vraie photo pese beaucoup plus.
            // En PNG "transparent", les zones sans photo (nuit polaire, trous entre deux passages) laissent voir le fond de carte.
            byte[]? photo = null;
            foreach (string couche in new[] { "VIIRS_NOAA20_CorrectedReflectance_TrueColor", "VIIRS_NOAA21_CorrectedReflectance_TrueColor",
                                              "VIIRS_SNPP_CorrectedReflectance_TrueColor", "MODIS_Terra_CorrectedReflectance_TrueColor" })
            {
                string urlSat = "https://gibs.earthdata.nasa.gov/wms/epsg3857/best/wms.cgi?service=WMS&request=GetMap&version=1.1.1"
                    + "&layers=" + couche + "&styles=&format=image/png&transparent=true&srs=EPSG:3857"
                    + "&bbox=" + xO.ToString("0", ci) + "," + yS.ToString("0", ci) + "," + xE.ToString("0", ci) + "," + yN.ToString("0", ci)
                    + "&width=" + lSat + "&height=" + hSat + "&time=" + date.ToString("yyyy-MM-dd", ci);
                var repSat = await httpSat.GetAsync(urlSat);
                byte[] octets = repSat.IsSuccessStatusCode ? await repSat.Content.ReadAsByteArrayAsync() : Array.Empty<byte>();
                string typeRecu = repSat.Content.Headers.ContentType?.MediaType ?? "?";
                Console.WriteLine(">>> NASA " + couche + " " + date.ToString("dd/MM", ci) + " : " + (int)repSat.StatusCode + ", " + typeRecu + ", " + octets.Length + " octets");
                if (typeRecu.StartsWith("image/") && octets.Length > 30000) { photo = octets; break; }
            }
            if (photo == null) continue;
            photo = NoirEnTransparent(photo) ?? photo; // le noir (zones sans photo) devient transparent
            string nomSat = cle + "-" + tamponSat + "-" + jour + ".png";
            cartes[nomSat] = photo;
            photos.Add(new JsonObject { ["ImageUrl"] = "http://" + req.Host + "/cartes/" + nomSat, ["SnapTime"] = date.AddHours(12).ToString("MMddyyHHmmss", ci) });
        }
        foreach (var vieux in cartes.Keys.Where(n => n.StartsWith(cle + "-") && !n.Contains("-" + tamponSat + "-")).ToList()) cartes.TryRemove(vieux, out _);
        if (photos.Count == 0) return Results.StatusCode(502);
        var repSatJson = new JsonObject
        {
            ["HighResMapDetails"] = new JsonObject
            {
                ["Width"] = lSat.ToString(ci), ["Height"] = hSat.ToString(ci), ["Alpha"] = "1",
                ["MapBounds"] = new JsonObject
                {
                    ["North"] = b.nord.ToString(ci), ["West"] = b.ouest.ToString(ci),
                    ["South"] = b.sud.ToString(ci), ["East"] = b.est.ToString(ci)
                },
                ["MapList"] = photos
            }
        };
        animations[cle] = (DateTime.UtcNow, repSatJson);
        Console.WriteLine(">>> " + photos.Count + " photos satellite de la NASA (" + lSat + " x " + hSat + " px)");
        return Results.Text(repSatJson.ToJsonString(), "application/json");
    }

    // Grille d'environ 150 points sur la region. Open-Meteo compte chaque point comme un appel (limite gratuite :
    // ~600 par minute), donc on demande les 3 informations d'un coup et on garde la grille 30 minutes pour les 3 onglets.
    double pas = Math.Max(1, Math.Round(Math.Sqrt((b.nord - b.sud) * (b.est - b.ouest) / 150.0), 1));
    int nx = (int)Math.Floor((b.est - b.ouest) / pas) + 1, ny = (int)Math.Floor((b.nord - b.sud) / pas) + 1;
    double sudGrille = b.nord - (ny - 1) * pas, estGrille = b.ouest + (nx - 1) * pas;
    string variable = type == "temperature" ? "temperature_2m" : type == "precipitation" ? "precipitation" : "cloud_cover";
    JsonArray points;
    if (grillesRegions.TryGetValue(region, out var g) && DateTime.UtcNow - g.quand < TimeSpan.FromMinutes(30)) points = g.points;
    else
    {
        var lats = new List<string>(); var lons = new List<string>();
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                lats.Add((b.nord - j * pas).ToString("0.#", ci));
                lons.Add((b.ouest + i * pas).ToString("0.#", ci));
            }
        string url = "https://api.open-meteo.com/v1/forecast?latitude=" + string.Join(",", lats) + "&longitude=" + string.Join(",", lons)
            + "&hourly=temperature_2m,precipitation,cloud_cover&forecast_hours=12&timezone=GMT";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var rep = await http.GetAsync(url);
        if (!rep.IsSuccessStatusCode) { Console.WriteLine(">>> Open-Meteo a repondu " + (int)rep.StatusCode); return Results.StatusCode(502); }
        points = JsonNode.Parse(await rep.Content.ReadAsStringAsync())!.AsArray();
        grillesRegions[region] = (DateTime.UtcNow, points);
    }

    // Taille de l'image : sa forme doit suivre la projection Mercator de la carte Bing
    int hauteur = 600;
    double largeurMerc = (estGrille - b.ouest) / 360.0, hauteurMerc = (Mercator(b.nord) - Mercator(sudGrille)) / (2 * Math.PI);
    int largeur = (int)Math.Round(hauteur * largeurMerc / hauteurMerc);
    Func<double, (byte, byte, byte, byte)> couleur = type == "temperature" ? CouleurTemperature : type == "precipitation" ? CouleurPluie : CouleurNuages;

    string tampon = DateTime.UtcNow.ToString("yyMMddHHmm", ci);
    var images = new JsonArray();
    JsonArray heuresUtc = points[0]!["hourly"]!["time"]!.AsArray();
    for (int h = 0; h < heuresUtc.Count; h += 2) // une image toutes les 2 heures
    {
        var grille = new double[ny, nx];
        for (int k = 0; k < points.Count && k < nx * ny; k++)
            grille[k / nx, k % nx] = (double?)points[k]!["hourly"]![variable]![h] ?? 0;
        string nom = cle + "-" + tampon + "-" + h + ".png";
        cartes[nom] = ImageCarte(grille, b.nord, sudGrille, b.ouest, estGrille, largeur, hauteur, couleur);
        DateTime heure = DateTime.Parse((string)heuresUtc[h]!, ci);
        images.Add(new JsonObject { ["ImageUrl"] = "http://" + req.Host + "/cartes/" + nom, ["SnapTime"] = heure.ToString("MMddyyHHmmss", ci) });
    }
    // On oublie les anciennes images de cette region
    foreach (var vieux in cartes.Keys.Where(n => n.StartsWith(cle + "-") && !n.Contains("-" + tampon + "-")).ToList()) cartes.TryRemove(vieux, out _);

    var reponse = new JsonObject
    {
        ["HighResMapDetails"] = new JsonObject
        {
            ["Width"] = largeur.ToString(ci), ["Height"] = hauteur.ToString(ci), ["Alpha"] = "1",
            ["MapBounds"] = new JsonObject
            {
                ["North"] = b.nord.ToString(ci), ["West"] = b.ouest.ToString(ci),
                ["South"] = sudGrille.ToString(ci), ["East"] = estGrille.ToString(ci)
            },
            ["MapList"] = images
        }
    };
    animations[cle] = (DateTime.UtcNow, reponse);
    Console.WriteLine(">>> " + images.Count + " images fabriquees (" + nx + " x " + ny + " points, " + largeur + " x " + hauteur + " px)");
    return Results.Text(AvecLegende(reponse), "application/json");
});

// ===== Vignettes des stations de ski (ecran d'accueil et page Lieux) =====
async Task<IResult> VignetteSki(HttpRequest req)
{
    var ci = CultureInfo.InvariantCulture;
    var s = await StationParId(req.Query["id"].ToString());
    if (s == null) return Results.NotFound();
    string unit = req.Query["unit"].ToString().ToUpper() == "F" ? "F" : "C";
    bool francais = req.Query["lang"].ToString().StartsWith("fr", StringComparison.OrdinalIgnoreCase);
    string court = NomCourt((string)s["nom"]!);
    Console.WriteLine(">>> Vignette de la station " + (string)s["nom"]! + " (affiche : " + court + ")");
    return await VignettePour(((double)s["lat"]!).ToString(ci), ((double)s["lon"]!).ToString(ci), unit, court, francais);
}

// Nom court pour les vignettes : "Station de ski de Super-Besse" -> "Super-Besse"
// (on retire le debut generique et ce qui est entre parentheses a la fin)
string NomCourt(string nom)
{
    string court = nom.Trim();
    int parenthese = court.IndexOf('(');
    if (parenthese > 0) court = court.Substring(0, parenthese).Trim();
    string[] debuts =
    {
        "station de ski de ", "station de ski d'", "station de ski du ", "station de ski des ", "station de ski ",
        "station de sports d'hiver de ", "station de sports d'hiver ",
        "domaine skiable de ", "domaine skiable du ", "domaine skiable ",
        "domaine nordique de ", "domaine nordique du ", "domaine nordique ",
        "station de ", "station du ", "station des ", "station "
    };
    foreach (string debut in debuts)
    {
        if (court.Length > debut.Length && court.StartsWith(debut, StringComparison.OrdinalIgnoreCase))
        {
            court = court.Substring(debut.Length).Trim();
            break; // un seul debut retire
        }
    }
    return court.Length > 0 ? char.ToUpper(court[0]) + court.Substring(1) : nom;
}
app.MapGet("/SkiBeachService.svc/SkiLiveTileV2", async (HttpRequest req) => await VignetteSki(req));
app.MapGet("/SkiBeachService.svc/SkiPinnedTileV2", async (HttpRequest req) => await VignetteSki(req));
app.MapGet("/SkiBeachService.svc/SkiBadge", () => Results.Text("<badge value=\"none\"/>", "application/xml"));

// Petite tuile d'une station dans la page "Lieux" (format JSON)
app.MapGet("/SkiBeachService.svc/SkiPlacesTile", async (HttpRequest req) =>
{
    var ci = CultureInfo.InvariantCulture;
    var s = await StationParId(req.Query["id"].ToString());
    if (s == null) return Results.NotFound();
    bool fahrenheit = req.Query["unit"].ToString().ToUpper() == "F";
    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + ((double)s["lat"]!).ToString(ci) + "&longitude=" + ((double)s["lon"]!).ToString(ci)
        + "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&hourly=snowfall&past_hours=24&forecast_hours=0"
        + "&forecast_days=1&timezone=auto" + (fahrenheit ? "&temperature_unit=fahrenheit" : "");
    using var http = new HttpClient();
    JsonNode om = JsonNode.Parse(await http.GetStringAsync(url))!;
    double neige = 0;
    foreach (var v in om["hourly"]!["snowfall"]!.AsArray()) neige += (double?)v ?? 0;
    if (fahrenheit) neige /= 2.54;
    var (icone, cle) = Ciel((int?)om["current"]!["weather_code"] ?? 3, ((int?)om["current"]!["is_day"] ?? 1) == 1);
    var tuile = new JsonObject
    {
        ["unit"] = fahrenheit ? "F" : "C", ["ns"] = Math.Round(neige),
        ["tmp"] = Math.Round((double?)om["current"]!["temperature_2m"] ?? 0),
        ["th"] = Math.Round((double?)om["daily"]!["temperature_2m_max"]![0] ?? 0),
        ["tl"] = Math.Round((double?)om["daily"]!["temperature_2m_min"]![0] ?? 0),
        ["img"] = new JsonObject { ["u"] = "/images/skycodes/89x89/" + icone + ".png" },
        ["pc"] = cle
    };
    return Results.Text(tuile.ToJsonString(), "application/json");
});

// ===================== ACTUALITE (app Bing News) =====================
// Les articles viennent de flux RSS publics, choisis par marche (pays) dans news-sources.json.
// On n'envoie que le titre, un court resume, la source, la date et la photo du flux (chargee depuis le site du journal).
// L'article complet n'est jamais copie : un clic ouvre une page avec le resume et le lien vers le journal.

var fluxEnMemoire = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime quand, List<JsonObject> articles)>();
var unesEnMemoire = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime quand, JsonObject une)>();
var articlesActu = new System.Collections.Concurrent.ConcurrentDictionary<string, JsonObject>(); // id -> article (pour la page article)

// Les rubriques d'un marche : celles du fichier, sinon celles de "default"
JsonArray RubriquesDuMarche(string marche)
{
    var tout = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "news-sources.json")))!;
    return (tout[marche.ToUpper()] ?? tout["default"])!.AsArray();
}

// La une s'appelle "topStories" pour l'app, sauf aux Etats-Unis ou elle s'appelle "rt_US"
string CleDeLaUne(string marche) => marche.ToUpper() == "EN-US" ? "rt_US" : "topStories";

// Date au format de l'app (BDI = nombre de 100 nanosecondes depuis 1601, en UTC)
JsonObject DateBdi(DateTime utc) => new JsonObject { ["utctime"] = utc.ToFileTimeUtc() };

// Enleve les balises HTML et raccourcit un texte
string TexteSimple(string? html, int max)
{
    if (string.IsNullOrWhiteSpace(html)) return "";
    string t = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
    t = System.Net.WebUtility.HtmlDecode(t);
    t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
    if (t.Length > max) t = t.Substring(0, max).TrimEnd() + "…";
    return t;
}

// Client HTTP des flux : il essaie d'abord l'IPv4. Sur certaines connexions, l'IPv6 est annonce mais ne marche pas :
// le programme attend alors une reponse qui ne vient jamais (delai depasse), alors que l'IPv4 repondrait tout de suite.
var clientFlux = new HttpClient(new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(5),
    ConnectCallback = async (contexte, annulation) =>
    {
        var adresses = await System.Net.Dns.GetHostAddressesAsync(contexte.DnsEndPoint.Host, annulation);
        Exception? derniere = null;
        foreach (var ip in adresses.OrderBy(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 0 : 1))
        {
            var prise = new System.Net.Sockets.Socket(ip.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var delai = CancellationTokenSource.CreateLinkedTokenSource(annulation);
                delai.CancelAfter(TimeSpan.FromSeconds(4));
                await prise.ConnectAsync(ip, contexte.DnsEndPoint.Port, delai.Token);
                return new System.Net.Sockets.NetworkStream(prise, ownsSocket: true);
            }
            catch (Exception ex) { prise.Dispose(); derniere = ex; }
        }
        throw derniere ?? new Exception("aucune adresse pour " + contexte.DnsEndPoint.Host);
    }
}) { Timeout = TimeSpan.FromSeconds(15) };
clientFlux.DefaultRequestHeaders.UserAgent.ParseAdd("ReTiledServer/1.0 (+https://github.com/microdows/blue-retiled)");

// Lit un flux RSS 2.0 ou Atom (garde 15 min en memoire)
async Task<List<JsonObject>> LireFlux(string url)
{
    if (fluxEnMemoire.TryGetValue(url, out var c) && DateTime.UtcNow - c.quand < TimeSpan.FromMinutes(15)) return c.articles;
    var articles = new List<JsonObject>();
    try
    {
        string texte = await clientFlux.GetStringAsync(url);
        var doc = System.Xml.Linq.XDocument.Parse(texte);
        System.Xml.Linq.XNamespace media = "http://search.yahoo.com/mrss/", atom = "http://www.w3.org/2005/Atom";
        var racine = doc.Root!;
        bool estAtom = racine.Name.LocalName == "feed";
        string nomSource = (estAtom ? (string?)racine.Element(atom + "title") : (string?)racine.Element("channel")?.Element("title")) ?? new Uri(url).Host;
        nomSource = TexteSimple(nomSource, 60);
        // Le titre du flux est souvent long ("Societe : Toute l'actualite sur Le Monde.fr.") :
        // on prefere le nom court du journal donne dans news-sources.json ("_names"), d'apres l'adresse du site
        string hote = new Uri(url).Host.ToLower();
        var noms = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "news-sources.json")))!["_names"]?.AsObject();
        if (noms != null)
            foreach (var (domaine, nom) in noms)
                if (hote == domaine || hote.EndsWith("." + domaine)) { nomSource = (string)nom!; break; }
        var elements = estAtom ? racine.Elements(atom + "entry") : racine.Element("channel")!.Elements("item");
        foreach (var e in elements.Take(30))
        {
            string titre = TexteSimple(estAtom ? (string?)e.Element(atom + "title") : (string?)e.Element("title"), 200);
            string lien = estAtom
                ? (string?)(e.Elements(atom + "link").FirstOrDefault(l => (string?)l.Attribute("rel") is null or "alternate")?.Attribute("href")) ?? ""
                : ((string?)e.Element("link") ?? "").Trim();
            if (titre == "" || !lien.StartsWith("http")) continue;
            string resumeHtml = (estAtom ? (string?)e.Element(atom + "summary") ?? (string?)e.Element(atom + "content") : (string?)e.Element("description")) ?? "";
            string resume = TexteSimple(resumeHtml, 300);
            string dateTexte = (estAtom ? (string?)e.Element(atom + "updated") ?? (string?)e.Element(atom + "published") : (string?)e.Element("pubDate")) ?? "";
            DateTime date = DateTimeOffset.TryParse(dateTexte, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.UtcDateTime : DateTime.UtcNow;
            if (date > DateTime.UtcNow) date = DateTime.UtcNow;
            // La photo : <enclosure type="image/...">, <media:content>, <media:thumbnail>, ou la 1re <img> du resume
            string? image = e.Elements("enclosure").FirstOrDefault(x => ((string?)x.Attribute("type") ?? "").StartsWith("image"))?.Attribute("url")?.Value
                ?? e.Descendants(media + "content").FirstOrDefault(x => ((string?)x.Attribute("medium") ?? "image") == "image" && !((string?)x.Attribute("type") ?? "image/").StartsWith("video"))?.Attribute("url")?.Value
                ?? e.Descendants(media + "thumbnail").FirstOrDefault()?.Attribute("url")?.Value;
            if (image == null)
            {
                // Sinon, la 1re <img> du resume ou du contenu complet (<content:encoded>, utilise par les sites WordPress)
                System.Xml.Linq.XNamespace contenu = "http://purl.org/rss/1.0/modules/content/";
                string html = resumeHtml + " " + ((string?)e.Element(contenu + "encoded") ?? "");
                var img = System.Text.RegularExpressions.Regex.Match(html, "<img[^>]+src=[\"']([^\"']+)[\"']");
                if (img.Success) image = System.Net.WebUtility.HtmlDecode(img.Groups[1].Value);
            }
            if (image != null && image.StartsWith("//")) image = "https:" + image;
            if (image != null && !image.StartsWith("http")) image = null;
            string id = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(lien))).Substring(0, 16).ToLower();
            var article = new JsonObject
            {
                ["id"] = id, ["titre"] = titre, ["resume"] = resume, ["lien"] = lien, ["source"] = nomSource,
                ["favicon"] = "https://" + new Uri(lien).Host + "/favicon.ico", ["image"] = image, ["date"] = date.ToString("o")
            };
            articlesActu[id] = article;
            articles.Add(article);
        }
        Console.WriteLine(">>> Flux " + url + " : " + articles.Count + " articles, " + articles.Count(a => a["image"] != null) + " avec photo");
    }
    catch (Exception ex) { Console.WriteLine(">>> Flux " + url + " illisible : " + ex.Message); }
    if (articles.Count > 0) fluxEnMemoire[url] = (DateTime.UtcNow, articles);
    return articles;
}

// Un article au format "entity" du CMS de l'app
JsonObject EntiteActu(JsonObject a, string marche, bool commeUne)
{
    DateTime date = DateTime.Parse((string)a["date"]!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
    var entite = new JsonObject
    {
        ["content"] = new JsonObject
        {
            ["headline"] = (string)a["titre"]!, ["abstract"] = (string)a["resume"]!,
            ["source"] = new JsonObject { ["name"] = (string)a["source"]!, ["favicon"] = (string)a["favicon"]! },
            ["publicationDate"] = new JsonObject { ["published"] = DateBdi(date), ["updated"] = DateBdi(date) }
        },
        ["destination"] = "application/view?entitytype=article&pageid=" + (string)a["id"]! + "&contentid=" + (string)a["id"]! + "&market=" + marche.ToLower(),
        ["lastModified"] = DateBdi(date)
    };
    string? image = (string?)a["image"];
    if (image != null)
    {
        // On ne connait pas la vraie taille de la photo : on annonce du 16/9, l'app recadre
        var images = new JsonArray
        {
            new JsonObject { ["name"] = "original", ["url"] = image, ["width"] = 1280, ["height"] = 720 },
            new JsonObject { ["name"] = "lowRes", ["url"] = image, ["width"] = 640, ["height"] = 360 }
        };
        var bloc = new JsonObject { ["attribution"] = (string)a["source"]!, ["altText"] = (string)a["titre"]!, ["images"] = images };
        if (commeUne)
        {
            entite["entityType"] = "Hero";
            entite["heroImage"] = new JsonObject { ["anchorPoint"] = "Center", ["image"] = bloc };
        }
        else entite["image"] = bloc;
    }
    return entite;
}

// Toute la une d'un marche (today.js) : le grand article, puis une liste par rubrique (garde 15 min)
async Task<JsonObject> UneDuMarche(string marche)
{
    marche = marche.ToUpper();
    if (unesEnMemoire.TryGetValue(marche, out var c) && DateTime.UtcNow - c.quand < TimeSpan.FromMinutes(15)) return c.une;
    var rubriques = RubriquesDuMarche(marche);
    var clusters = new JsonArray();
    var dejaVus = new HashSet<string>();
    JsonObject? grandArticle = null;
    // Tous les flux de toutes les rubriques sont lus EN MEME TEMPS (sinon l'app attend trop longtemps)
    var tousLesFlux = rubriques.SelectMany(rb => rb!["feeds"]!.AsArray().Select(f => (string)f!)).Distinct().ToList();
    var lus = (await Task.WhenAll(tousLesFlux.Select(LireFlux))).Select((liste, i) => (url: tousLesFlux[i], liste)).ToDictionary(x => x.url, x => x.liste);
    for (int r = 0; r < rubriques.Count; r++)
    {
        var rubrique = rubriques[r]!;
        // Les flux de la rubrique, melanges du plus recent au plus ancien
        var listes = rubrique["feeds"]!.AsArray().Select(f => lus[(string)f!]);
        var articles = listes.SelectMany(l => l).Where(a => dejaVus.Add((string)a["id"]!))
                             .OrderByDescending(a => (string)a["date"]!).Take(12).ToList();
        if (articles.Count == 0) continue;
        if (r == 0)
        {
            // Le grand article (hero) = le plus recent de la une qui a une photo
            grandArticle = articles.FirstOrDefault(a => a["image"] != null) ?? articles[0];
            articles.Remove(grandArticle);
            clusters.Add(new JsonObject
            {
                ["type"] = "EntityList", ["lastModified"] = DateBdi(DateTime.UtcNow),
                ["entityList"] = new JsonObject { ["type"] = "EntityList", ["collectionId"] = "hero", ["entities"] = new JsonArray { EntiteActu(grandArticle, marche, true) } }
            });
        }
        var entites = new JsonArray();
        foreach (var a in articles) entites.Add(EntiteActu(a, marche, false));
        clusters.Add(new JsonObject
        {
            ["type"] = "EntityList", ["lastModified"] = DateBdi(DateTime.UtcNow),
            ["entityList"] = new JsonObject
            {
                ["type"] = "EntityList", ["collectionId"] = r == 0 ? CleDeLaUne(marche) : (string)rubrique["id"]!,
                ["categoryName"] = (string)rubrique["title"]!, ["entities"] = entites
            }
        });
    }
    var une = new JsonObject { ["clusters"] = clusters };
    if (clusters.Count > 0) unesEnMemoire[marche] = (DateTime.UtcNow, une);
    Console.WriteLine(">>> Une " + marche + " : " + clusters.Count + " groupes d'articles");
    return une;
}

// TEMPORAIRE (debogage) : on attend 20 s avant d'envoyer la une, le temps d'attacher VS 2015 a l'app. Remettre a false apres.
bool attendrePourDeboguer = false;

// La une (today.js et sa version courte todaymin.js)
app.MapGet("/cg/v7/{marche}/news/today.js", async (string marche) =>
{
    if (attendrePourDeboguer)
    {
        Console.WriteLine(">>> DEBOGAGE : la une part dans 20 secondes, attache VS 2015 maintenant !");
        await Task.Delay(20000);
    }
    return Results.Text((await UneDuMarche(marche)).ToJsonString(), "application/json");
});
app.MapGet("/cg/v7/{marche}/news/todaymin.js", async (string marche) =>
    Results.Text((await UneDuMarche(marche)).ToJsonString(), "application/json"));

// L'ordre des groupes sur la page d'accueil de l'app
app.MapGet("/appexnews/bingdaily/v1/{marche}/clusterDefinitions.json", (string marche) =>
{
    marche = marche.ToUpper();
    var rubriques = RubriquesDuMarche(marche);
    var definitions = new JsonArray
    {
        new JsonObject
        {
            ["server"] = true, ["pinned"] = true, ["title"] = "_TopStory_", ["guid"] = "hero", ["clusterType"] = "NewsApp.Controls.HeroControl",
            ["providerConfiguration"] = new JsonObject { ["providerType"] = "NewsApp.DataProviders.CMS.DataProvider", ["categoryKey"] = "hero", ["strategy"] = "hero", ["market"] = marche }
        }
    };
    for (int r = 1; r < rubriques.Count; r++) // la 1re rubrique est deja affichee avec le grand article
    {
        definitions.Add(new JsonObject
        {
            ["server"] = true, ["title"] = (string)rubriques[r]!["title"]!, ["guid"] = (string)rubriques[r]!["id"]!,
            ["clusterType"] = "NewsApp.Controls.CategoryControl",
            ["providerConfiguration"] = new JsonObject { ["providerType"] = "NewsApp.DataProviders.CMS.DataProvider", ["categoryKey"] = (string)rubriques[r]!["id"]!, ["market"] = marche }
        });
    }
    Console.WriteLine(">>> Groupes de la page d'accueil Actualite (" + marche + ") : " + definitions.Count);
    return Results.Text(new JsonObject { ["version"] = "1", ["editorialMarket"] = marche, ["clustersDefinition"] = definitions }.ToJsonString(), "application/json");
});

// Les journaux partenaires (pages speciales de l'epoque) : aucun.
// L'app lit "navbaritems" (barre de navigation du haut) ET "sources" : les deux doivent exister, meme vides.
const string partenairesVides = "{\"sources\":[],\"navbaritems\":[]}";
app.MapGet("/pd/v5/{marche}/news/partner.js", async () =>
{
    if (attendrePourDeboguer)
    {
        Console.WriteLine(">>> DEBOGAGE : partner.js part dans 20 secondes, attache VS 2015 maintenant !");
        await Task.Delay(20000);
    }
    return Results.Text(partenairesVides, "application/json");
});
app.MapGet("/pd/v2/{marche}/news/{fichier}", () => Results.Text(partenairesVides, "application/json"));

// Vignette dynamique de l'app : Today.xml, puis today/2.xml, 3.xml, 4.xml (un article a la une par vignette)
async Task<IResult> VignetteActu(string marche, int numero)
{
    var une = await UneDuMarche(marche);
    var articles = new List<JsonObject>();
    foreach (var cl in une["clusters"]!.AsArray())
        foreach (var en in cl!["entityList"]!["entities"]!.AsArray()) articles.Add((JsonObject)en!);
    if (articles.Count == 0) return Results.Text("<tile><visual version=\"2\"></visual></tile>", "application/xml");
    var e = articles[Math.Min(numero - 1, articles.Count - 1)];
    string titre = System.Security.SecurityElement.Escape((string)e["content"]!["headline"]!) ?? "";
    string source = System.Security.SecurityElement.Escape((string)e["content"]!["source"]!["name"]!) ?? "";
    string? image = (string?)(e["heroImage"]?["image"]?["images"]?[0]?["url"] ?? e["image"]?["images"]?[0]?["url"]);
    string img = image != null ? System.Security.SecurityElement.Escape(image)! : "";
    string xml = image != null
        ? "<tile><visual version=\"2\" branding=\"name\">"
          + "<binding template=\"TileSquare150x150PeekImageAndText04\" fallback=\"TileSquarePeekImageAndText04\"><image id=\"1\" src=\"" + img + "\"/><text id=\"1\">" + titre + "</text></binding>"
          + "<binding template=\"TileWide310x150ImageAndText01\" fallback=\"TileWideImageAndText01\"><image id=\"1\" src=\"" + img + "\"/><text id=\"1\">" + titre + "</text></binding>"
          + "<binding template=\"TileSquare310x310ImageAndText01\"><image id=\"1\" src=\"" + img + "\"/><text id=\"1\">" + titre + "</text></binding>"
          + "</visual></tile>"
        : "<tile><visual version=\"2\" branding=\"name\">"
          + "<binding template=\"TileSquare150x150Text04\" fallback=\"TileSquareText04\"><text id=\"1\">" + titre + "</text></binding>"
          + "<binding template=\"TileWide310x150Text09\" fallback=\"TileWideText09\"><text id=\"1\">" + source + "</text><text id=\"2\">" + titre + "</text></binding>"
          + "<binding template=\"TileSquare310x310TextList02\"><text id=\"1\">" + titre + "</text></binding>"
          + "</visual></tile>";
    Console.WriteLine(">>> Vignette Actualite " + numero + " : " + (string)e["content"]!["headline"]!);
    return Results.Text(xml, "application/xml");
}
app.MapGet("/cgtile/v1/{marche}/News/Today.xml", async (string marche) => await VignetteActu(marche, 1));
app.MapGet("/cgtile/v1/{marche}/News/today/{numero:int}.xml", async (string marche, int numero) => await VignetteActu(marche, numero));
// Page d'un article (clic sur une actualite) : titre, photo, resume du flux et lien vers le journal.
// Format "Bedrock" devine a partir du modele de l'app (AppEx.Common.ArticleReader.Model : Article, Title, blocs) :
// on ne recopie JAMAIS l'article entier, seulement ce que le flux RSS donne deja.
IResult PageArticle(string marche, string id)
{
    id = id.EndsWith(".js") ? id[..^3] : id;
    Console.WriteLine(">>> Page article demandee : " + id + " (" + marche + ")");
    if (!articlesActu.TryGetValue(id, out var a)) return Results.NotFound();
    bool fr = marche.ToLower().StartsWith("fr");
    DateTime date = DateTime.Parse((string)a["date"]!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime();
    string source = (string)a["source"]!, lien = (string)a["lien"]!;
    string Html(string s) => System.Net.WebUtility.HtmlEncode(s);
    string corps = "<p>" + Html((string)a["resume"]!) + "</p>"
        + "<p><a href=\"" + Html(lien) + "\">" + Html(fr ? "Lire l'article complet sur " + source : "Read the full story on " + source) + "</a></p>";
    var titre = new JsonObject
    {
        ["headline"] = (string)a["titre"]!, ["kicker"] = "", ["byline"] = source, ["author"] = source,
        ["date"] = date.ToString(fr ? "d MMMM yyyy, HH:mm" : "MMMM d, yyyy h:mm tt", new CultureInfo(fr ? "fr-FR" : "en-US")),
        ["style"] = 1, ["pgCode"] = "", ["allowAds"] = false,
        ["publisher"] = new JsonObject
        {
            ["name"] = source,
            ["favicon"] = new JsonObject { ["name"] = source, ["url"] = (string)a["favicon"]!, ["width"] = 16, ["height"] = 16 }
        }
    };
    string? image = (string?)a["image"];
    if (image != null)
    {
        titre["style"] = 2;
        titre["titleImage"] = new JsonObject
        {
            ["type"] = "TitleImage", ["locationHint"] = "", ["sizeHint"] = 2,
            ["image"] = new JsonObject
            {
                ["attribution"] = source, ["caption"] = "", ["altText"] = (string)a["titre"]!,
                ["images"] = new JsonArray { new JsonObject { ["name"] = "original", ["url"] = image, ["width"] = 1280, ["height"] = 720 } }
            }
        };
    }
    var article = new JsonObject
    {
        ["title"] = titre,
        ["blocks"] = new JsonArray { new JsonObject { ["type"] = "Content", ["attributes"] = new JsonObject { ["content"] = corps } } },
        ["metadata"] = new JsonObject { ["articleId"] = id, ["webUrl"] = lien, ["sharingUrl"] = lien, ["headline"] = (string)a["titre"]! }
    };
    return Results.Text(article.ToJsonString(), "application/json");
}
// L'app demande /article/v4/<marche>/news/<pageid>/<contentid>.js (les deux numeros sont les memes chez nous)
app.MapGet("/article/v4/{marche}/news/{page}/{id}", (string marche, string page, string id) => PageArticle(marche, id));
app.MapGet("/article/v4/{marche}/news/{id}", (string marche, string id) => PageArticle(marche, id));
app.MapGet("/article/v4/v2/{marche}/news/{page}/{id}", (string marche, string page, string id) => PageArticle(marche, id));

// Recherche dans Actualite : appex.bing.com/news?a=NewsArticlesByTopic_2.1&q=<mots>&q2=<debut>&q3=<nombre>&setmkt=FR-FR
// On cherche dans les articles des flux RSS du marche (titre + resume), et on repond au format "BDI" de Bing
// (modele trouve dans AppEx.Common.NewsBdiTransformer.winmd : BdiGeneric_BingResponse_1_0 > Responses > ResultSet).
app.MapGet("/news", async (HttpRequest req) =>
{
    string a = req.Query["a"].ToString();
    string q = req.Query["q"].ToString().Trim();
    string marche = req.Query["setmkt"].ToString();
    if (marche == "") marche = "FR-FR";
    int.TryParse(req.Query["q2"].ToString(), out int debut);
    if (!int.TryParse(req.Query["q3"].ToString(), out int nombre) || nombre <= 0) nombre = 20;
    Console.WriteLine(">>> Recherche Actualite (" + a + ") : \"" + q + "\" a partir de " + debut);

    // On s'assure que les flux du marche sont lus (la une les charge tous)
    await UneDuMarche(marche);
    var fluxDuMarche = RubriquesDuMarche(marche).SelectMany(r => r!["feeds"]!.AsArray().Select(f => (string)f!)).ToHashSet();

    // Comparaison sans accents ni majuscules ("cinema" trouve "Cinéma")
    string Simple(string s) => new string(s.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
    var mots = Simple(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var trouvesTous = fluxEnMemoire.Where(f => fluxDuMarche.Contains(f.Key)).SelectMany(f => f.Value.articles)
        .GroupBy(x => (string)x["id"]!).Select(g => g.First())
        .Select(x => { string t = Simple((string)x["titre"]! + " " + (string)x["resume"]!); return (x, n: mots.Count(m => t.Contains(m))); })
        .Where(r => r.n > 0).ToList();
    // D'abord les articles qui contiennent TOUS les mots ; s'il n'y en a pas, ceux qui en contiennent le plus
    // (un sujet comme "ukraine russie 700 prisonniers" trouve alors quand meme les articles sur l'Ukraine)
    int meilleur = trouvesTous.Count > 0 ? trouvesTous.Max(r => r.n) : 0;
    var trouves = trouvesTous.Where(r => r.n == mots.Length || (meilleur < mots.Length && r.n >= Math.Max(1, meilleur - 1)))
        .OrderByDescending(r => r.n).ThenByDescending(r => (string)r.x["date"]!).Select(r => r.x).ToList();

    var resultats = new JsonArray();
    foreach (var x in trouves.Skip(debut).Take(nombre))
    {
        DateTime date = DateTime.Parse((string)x["date"]!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
        var article = new JsonObject
        {
            ["Title"] = (string)x["titre"]!, ["Url"] = new JsonObject { ["K"] = 1, ["Url"] = (string)x["lien"]! },
            ["Source"] = (string)x["source"]!, ["Snippet"] = (string)x["resume"]!,
            ["PublishTime"] = new JsonObject { ["UTCTime"] = date.ToFileTimeUtc(), ["UTCOffset"] = 0 }
        };
        string? image = (string?)x["image"];
        // L'app ajoute "&sz=400x225" au bout de l'adresse de la photo (format "{0}&sz={1}x{2}" vu dans le .winmd) :
        // si l'adresse n'a pas deja de "?", ca la casse ("photo.jpg&sz=..."). On ajoute donc un "?" inoffensif.
        if (image != null && !image.Contains('?')) image += "?retiled=1";
        if (image != null)
            article["Image"] = new JsonObject
            {
                ["ImageLink"] = new JsonObject { ["K"] = 1, ["Url"] = image },
                ["Thumbnail"] = new JsonObject { ["Url"] = new JsonObject { ["K"] = 1, ["Url"] = image }, ["Width"] = 400, ["Height"] = 225 }
            };
        resultats.Add(new JsonObject { ["Type"] = "Article", ["Article"] = article });
    }
    Console.WriteLine(">>> " + trouves.Count + " articles trouves, " + resultats.Count + " envoyes");
    var reponse = new JsonObject
    {
        ["BdiGeneric_BingResponse_1_0"] = new JsonObject
        {
            ["AppNS"] = "News",
            ["Responses"] = new JsonArray
            {
                new JsonObject { ["ResultSet"] = new JsonArray { new JsonObject { ["moduleName"] = "Main", ["Results"] = resultats } } }
            }
        }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// Page "Sources" (parcourir nos sources) : la liste des journaux de news-sources.json, pour pouvoir les suivre.
// L'app lit ensuite elle-meme leurs flux RSS (rss_urls / rss_names, separes par des virgules).
// Etape 1 : Sources.js donne l'adresse de la liste ; etape 2 : la liste (colonnes + lignes, format "Columns/Topics").
app.MapGet("/ecc/v1/{marche}/News/Sources.js", (string marche, HttpRequest req) =>
    Results.Text(new JsonObject { ["urls"] = new JsonArray { new JsonObject { ["Path"] = "http://" + req.Host + "/retiled/news/sources/" + marche.ToUpper() + ".js" } } }.ToJsonString(), "application/json"));

app.MapGet("/retiled/news/sources/{fichier}", (string fichier) =>
{
    string marche = fichier.EndsWith(".js") ? fichier[..^3] : fichier;
    var tout = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "news-sources.json")))!;
    var noms = tout["_names"]?.AsObject();
    // On regroupe les flux par journal (d'apres l'adresse du site)
    var journaux = new Dictionary<string, (string nom, List<string> flux, List<string> rubriques)>();
    foreach (var rubrique in RubriquesDuMarche(marche))
        foreach (var f in rubrique!["feeds"]!.AsArray())
        {
            string url = (string)f!, hote = new Uri(url).Host.ToLower();
            string domaine = hote.StartsWith("www.") ? hote[4..] : hote, nom = domaine;
            if (noms != null) foreach (var (d, n) in noms) if (hote == d || hote.EndsWith("." + d)) { nom = (string)n!; domaine = d; break; }
            if (!journaux.ContainsKey(domaine)) journaux[domaine] = (nom, new List<string>(), new List<string>());
            journaux[domaine].flux.Add(url);
            journaux[domaine].rubriques.Add(((string)rubrique["title"]!).Replace(",", " "));
        }
    string[] colonnes = { "topicname", "rb_hash", "alphaorder", "displayname", "sourcedescription", "newscategory", "rss_names", "rss_urls", "win8_image" };
    var lignes = new JsonArray();
    foreach (var (domaine, j) in journaux.OrderBy(x => x.Value.nom))
        lignes.Add(new JsonArray(
            domaine, "retiled_" + domaine.Replace('.', '_'), j.nom.ToLower(), j.nom, string.Join(", ", j.rubriques.Distinct()), "",
            string.Join(",", j.rubriques), string.Join(",", j.flux), "https://" + (domaine.Contains('.') ? "www." + domaine : domaine) + "/favicon.ico"));
    var reponse = new JsonObject
    {
        ["Columns"] = new JsonArray(colonnes.Select((c, i) => (JsonNode)new JsonObject { ["ID"] = c, ["Position"] = i }).ToArray()),
        ["Filters"] = new JsonArray { new JsonObject { ["Items"] = new JsonArray() } },
        ["Topics"] = lignes,
        ["Image"] = new JsonObject { ["Path"] = "{0}" }
    };
    Console.WriteLine(">>> Sources Actualite (" + marche + ") : " + lignes.Count + " journaux");
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// ===================== FIN ACTUALITE =====================

// ===================== SPORT (app Bing Sports) =====================
// 1er essai : la configuration de l'app (AllSportsInfo) avec un seul groupe, le grand article du jour (TodayHero),
// lu dans les flux RSS de la rubrique "sport" de news-sources.json. Ligues, scores et classements : plus tard.
List<string> FluxSport(string marche) => RubriquesDuMarche(marche)
    .Where(r => ((string)r!["id"]!).StartsWith("sport")).SelectMany(r => r!["feeds"]!.AsArray().Select(f => (string)f!)).ToList();

// Les ligues que l'app affiche dans son menu. Les noms viennent de l'enumeration League ; les grandes ligues
// ont un nom court (fran = Ligue 1, seri = Serie A...) comme dans LeagueCmsIDs de configuration.sqlite
// de l'app (Microsoft.AppEx.Sports.BaseEnums.winmd) : il faut ces noms exacts. Le sport (SportsType) aussi.
// (nom, nom affiche FR, nom affiche EN, sport)
(string Nom, string Fr, string En, string Sport)[] liguesSport =
{
    ("fran", "Ligue 1", "Ligue 1", "soccer"),
    ("soccer_chlg", "Ligue des champions", "Champions League", "soccer"),
    ("epl", "Premier League", "Premier League", "soccer"),
    ("liga", "Liga", "La Liga", "soccer"),
    ("seri", "Serie A", "Serie A", "soccer"),
    ("bund", "Bundesliga", "Bundesliga", "soccer"),
    ("formulaone", "Formule 1", "Formula 1", "racing"),
    ("nba", "NBA", "NBA", "basketball"),
    ("nfl", "NFL", "NFL", "football"),
    ("rugby_top_fourteen", "Top 14", "Top 14", "rugby"),
    ("tennis_intl", "Tennis", "Tennis", "tennis"),
    ("cycling_tdf", "Tour de France", "Tour de France", "cycling"),
};
// nom de ligue de l'app -> code de competition football-data.org
var codesFootballData = new Dictionary<string, string>
{
    ["fran"] = "FL1", ["epl"] = "PL", ["liga"] = "PD", ["seri"] = "SA", ["soccer_chlg"] = "CL"
};
// nom de ligue de l'app -> code OpenLigaDB (Bundesliga)
var codesOpenLiga = new Dictionary<string, string> { ["bund"] = "bl1" };
(string Sport, string Fr, string En)[] sportsNoms =
{
    ("soccer", "Football", "Soccer"), ("racing", "Sport automobile", "Motorsport"), ("basketball", "Basket", "Basketball"),
    ("football", "Football américain", "Football"), ("rugby", "Rugby", "Rugby"), ("tennis", "Tennis", "Tennis"), ("cycling", "Cyclisme", "Cycling"),
};

// Un bloc (cluster) pour le C# de l'app (ClusterConfigSchema) : TOUS les champs texte doivent etre remplis,
// meme vides, sinon le JS plante en copiant le bloc ("Value cannot be null" sur maxcolumns...).
JsonObject BlocSport(string type, string id, string titre, string maxColonnes = "") => new JsonObject
{
    ["Title"] = new JsonObject { ["Uri"] = "", ["InstId"] = "", ["Text"] = titre },
    ["Type"] = type, ["Id"] = id, ["Name"] = id, ["RequestParams"] = "", ["RequestEndpoint"] = "",
    ["ConfigOptions"] = new JsonArray(), ["RefreshFrequency"] = "", ["MoreText"] = "", ["Maxcolumns"] = maxColonnes
};

app.MapGet("/AppConfigV1.svc/AllSportsInfo/", (HttpRequest req) =>
{
    string marche = req.Query["mkt"].ToString();
    bool fr = marche.ToLower().StartsWith("fr");
    Console.WriteLine(">>> Sport : configuration de l'app (" + marche + ")");
    // forme "SDI" lue par le C# de l'app (SdiResponse / SdiScenarioResponse dans Microsoft.AppEx.Sports.Schemas.winmd) :
    // ServiceName + ScenarioName disent comment lire "Response"
    string maintenant = DateTime.UtcNow.ToString("o");
    var reponse = new JsonObject
    {
        ["TimeStamp"] = maintenant,
        ["Results"] = new JsonArray
        {
            new JsonObject
            {
                // Results est une liste d'"object" cote C# : chaque element doit dire son type, en 1er
                ["__type"] = "SdiScenarioResponse:#Microsoft.AppEx.Sports.Schemas.Sdi",
                ["ServiceName"] = "AppConfigV1", ["ScenarioName"] = "AllSportsInfo",
                ["HashCode"] = "1", ["TimeStamp"] = maintenant, ["League"] = "",
                ["Response"] = new JsonObject
                {
                    // "Response" est une interface (IBaseSchema) cote C# : le lecteur JSON WCF veut le vrai type en 1er
                    ["__type"] = "AppAllSportsInfoSchema:#Microsoft.AppEx.Sports.Schemas.App",
                    ["DefaultLeagues"] = new JsonArray(liguesSport.Take(2).Select(l => (JsonNode)l.Nom).ToArray()),
                    ["LeaguesInfo"] = new JsonArray(liguesSport.Select(l => (JsonNode)new JsonObject
                    {
                        ["LeagueName"] = l.Nom, ["LeagueDisplayName"] = fr ? l.Fr : l.En,
                        ["LeagueGroupName"] = sportsNoms.First(x => x.Sport == l.Sport) is var g ? (fr ? g.Fr : g.En) : "",
                        ["SportsType"] = l.Sport, ["PotentialPrimary"] = true
                    }).ToArray()),
                    // les groupes du menu "Autres sports" : un par sport, meme nom que LeagueGroupName des ligues
                    ["GroupsOfLeagues"] = new JsonArray(sportsNoms.Select(x => (JsonNode)new JsonObject
                    { ["GroupName"] = fr ? x.Fr : x.En, ["GroupDisplayName"] = fr ? x.Fr : x.En }).ToArray()),
                    ["SportsInfo"] = new JsonArray(sportsNoms.Select(x => (JsonNode)new JsonObject { ["SportName"] = x.Sport, ["SportDisplayName"] = fr ? x.Fr : x.En }).ToArray()),
                    ["CustomKeyValueConfig"] = new JsonArray(), // une liste de {Key, Value} (voir SportsServices.js), pas un objet
                    ["Clusters"] = new JsonArray
                    {
                        BlocSport("TodayHero", "hero", fr ? "À la une" : "Top stories"),
                        BlocSport("TodayNews", "news", fr ? "Actualités" : "News")
                    }
                }
            }
        }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// La une du sport (format CMS, comme Actualite) : grand article + liste
app.MapGet("/cg/v7/{marche}/sports/{page}", async (string marche, string page) =>
{
    Console.WriteLine(">>> Sport : page CMS " + page + " (" + marche + ")");
    var listes = await Task.WhenAll(FluxSport(marche).Select(LireFlux));
    var articles = listes.SelectMany(l => l).GroupBy(a => (string)a["id"]!).Select(g => g.First())
                         .OrderByDescending(a => (string)a["date"]!).Take(13).ToList();
    var clusters = new JsonArray();
    if (articles.Count > 0)
    {
        var grand = articles.FirstOrDefault(a => a["image"] != null) ?? articles[0];
        articles.Remove(grand);
        clusters.Add(new JsonObject
        {
            ["type"] = "EntityList", ["lastModified"] = DateBdi(DateTime.UtcNow),
            ["entityList"] = new JsonObject { ["type"] = "EntityList", ["collectionId"] = "hero", ["entities"] = new JsonArray { EntiteActu(grand, marche, true) } }
        });
        var entites = new JsonArray();
        foreach (var a in articles) entites.Add(EntiteActu(a, marche, false));
        clusters.Add(new JsonObject
        {
            ["type"] = "EntityList", ["lastModified"] = DateBdi(DateTime.UtcNow),
            ["entityList"] = new JsonObject { ["type"] = "EntityList", ["collectionId"] = "topStories", ["categoryName"] = "Sport", ["entities"] = entites }
        });
    }
    return Results.Text(new JsonObject { ["clusters"] = clusters }.ToJsonString(), "application/json");
});

// Actus sportives pour les groupes "TodayNews" / "CategoryNews" : format lu par le JavaScript de l'app
// (EditorialCollectionCluster.js, _parseResponse) : NewsItems[{ItemSource:"rss", Title, Snippet, PublishTime, Source, ArticleUrl, Thumbnail}]
async Task<IResult> ActusSport(HttpRequest req, string? recherche, int nombre)
{
    string marche = req.Query["mkt"].ToString();
    if (marche == "") marche = "FR-FR";
    var listes = await Task.WhenAll(FluxSport(marche).Select(LireFlux));
    var articles = listes.SelectMany(l => l).GroupBy(a => (string)a["id"]!).Select(g => g.First());
    if (!string.IsNullOrWhiteSpace(recherche))
    {
        // plusieurs mots possibles, separes par "|" : on garde l'actu si elle contient AU MOINS un des mots
        var mots = recherche.ToLowerInvariant().Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        articles = articles.Where(a => mots.Any(m => ((string)a["titre"]! + " " + (string)a["resume"]!).ToLowerInvariant().Contains(m)));
    }
    var items = new JsonArray();
    foreach (var a in articles.OrderByDescending(a => (string)a["date"]!).Take(nombre > 0 ? nombre : 30))
    {
        DateTime date = DateTime.Parse((string)a["date"]!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
        var item = new JsonObject
        {
            ["ItemSource"] = "rss", ["Title"] = (string)a["titre"]!, ["Snippet"] = (string)a["resume"]!,
            ["PublishTime"] = date.ToString("r", CultureInfo.InvariantCulture), ["Source"] = (string)a["source"]!,
            ["ArticleUrl"] = (string)a["lien"]!, ["SourceImageUrl"] = (string)a["favicon"]!
        };
        if (a["image"] != null) item["Thumbnail"] = new JsonObject { ["Url"] = (string)a["image"]!, ["Width"] = 400, ["Height"] = 225, ["Attribution"] = (string)a["source"]! };
        items.Add(item);
    }
    Console.WriteLine(">>> Sport : " + items.Count + " actus envoyees" + (recherche != null ? " (recherche \"" + recherche + "\")" : ""));
    // Les deux formes a la fois : version 2.0 (Results > Response) et l'ancienne (NewsItems directement)
    var reponse = new JsonObject
    {
        ["NewsItems"] = items.DeepClone(),
        ["Results"] = new JsonArray { new JsonObject { ["Response"] = new JsonObject { ["NewsItems"] = items } } }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
}
app.MapGet("/{service}.svc/RSSNews/{marche}/{nombre:int}", (HttpRequest req, int nombre) => ActusSport(req, null, nombre));
app.MapGet("/{service}.svc/NewsByCategory/{nombre:int}", (HttpRequest req, int nombre) => ActusSport(req, null, nombre));
app.MapGet("/{service}.svc/GroupedNewsByCategory/{nombre:int}/", (HttpRequest req, int nombre) => ActusSport(req, null, nombre));
app.MapGet("/{service}.svc/NewsByQuery/{recherche}/{nombre:int}", (HttpRequest req, string recherche, int nombre) => ActusSport(req, recherche, nombre));

// Largeur et hauteur d'une image JPEG ou PNG, lues dans son en-tete (sans la decoder)
(int, int) TailleImage(byte[] o)
{
    try
    {
        if (o.Length > 24 && o[0] == 0x89 && o[1] == 0x50) // PNG : bloc IHDR
            return ((o[16] << 24) | (o[17] << 16) | (o[18] << 8) | o[19], (o[20] << 24) | (o[21] << 16) | (o[22] << 8) | o[23]);
        if (o.Length > 4 && o[0] == 0xFF && o[1] == 0xD8) // JPEG : on cherche le bloc SOF (C0 a CF, sauf C4, C8, CC)
        {
            int i = 2;
            while (i + 9 < o.Length)
            {
                if (o[i] != 0xFF) { i++; continue; }
                byte m = o[i + 1];
                int longueur = (o[i + 2] << 8) | o[i + 3];
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                    return ((o[i + 7] << 8) | o[i + 8], (o[i + 5] << 8) | o[i + 6]);
                i += 2 + longueur;
            }
        }
    }
    catch { }
    return (0, 0);
}

// Windows 8.1 refuse TOUTE la vignette si sa photo pese plus de 200 Ko (ou depasse 1024 x 1024 pixels).
// On verifie donc le poids de la photo avant de la mettre sur une vignette (resultat garde en memoire).
var poidsImages = new System.Collections.Concurrent.ConcurrentDictionary<string, long>();
async Task<bool> ImageOkPourVignette(string url)
{
    if (!poidsImages.TryGetValue(url, out long poids))
    {
        poids = -1;
        try
        {
            // On telecharge la photo (les vignettes n'acceptent que du JPEG ou du PNG, pas le WebP des sites modernes)
            var rep = await clientFlux.GetAsync(url);
            string type = rep.Content.Headers.ContentType?.MediaType ?? "?";
            byte[] octets = await rep.Content.ReadAsByteArrayAsync();
            bool jpegOuPng = (octets.Length > 3 && octets[0] == 0xFF && octets[1] == 0xD8) || (octets.Length > 3 && octets[0] == 0x89 && octets[1] == 0x50);
            var (largeur, hauteur) = TailleImage(octets);
            bool tailleOk = largeur > 0 && largeur <= 1024 && hauteur <= 1024;
            poids = rep.IsSuccessStatusCode && jpegOuPng && tailleOk ? octets.Length : -1;
            Console.WriteLine(">>>   photo de vignette " + (octets.Length / 1024) + " Ko, " + largeur + " x " + hauteur + " (" + type + ")"
                + (poids > 0 ? " : ok" : " : REFUSEE") + " : " + url);
        }
        catch { }
        poidsImages[url] = poids;
    }
    return poids > 0 && poids <= 200 * 1024;
}

// Vignette dynamique de Sport : un article sportif (meme modele XML que la vignette Actualite)
app.MapGet("/cgtile/v1/{marche}/Sports/{page}", async (string marche, string page) =>
{
    var listes = await Task.WhenAll(FluxSport(marche).Select(LireFlux));
    var articles = listes.SelectMany(l => l).GroupBy(a => (string)a["id"]!).Select(g => g.First())
                         .Where(a => a["image"] != null).OrderByDescending(a => (string)a["date"]!).Take(20).ToList();
    var bonnes = new List<JsonObject>();
    foreach (var x in articles) { if (bonnes.Count >= 4) break; if (await ImageOkPourVignette((string)x["image"]!)) bonnes.Add(x); }
    articles = bonnes;
    if (articles.Count == 0) return Results.Text("<tile><visual version=\"2\"></visual></tile>", "application/xml");
    // Today.xml = 1er article, today/2.xml = 2e, etc.
    int numero = 1;
    var m = System.Text.RegularExpressions.Regex.Match(page, @"(\d+)\.xml$");
    if (m.Success) numero = int.Parse(m.Groups[1].Value);
    var a = articles[Math.Min(numero - 1, articles.Count - 1)];
    string titre = System.Security.SecurityElement.Escape((string)a["titre"]!)!, img = System.Security.SecurityElement.Escape((string)a["image"]!)!;
    Console.WriteLine(">>> Vignette Sport " + numero + " : " + (string)a["titre"]!);
    string xml = "<tile><visual version=\"2\" branding=\"name\">"
        + "<binding template=\"TileSquare150x150PeekImageAndText04\" fallback=\"TileSquarePeekImageAndText04\"><image id=\"1\" src=\"" + img + "\"/><text id=\"1\">" + titre + "</text></binding>"
        + "<binding template=\"TileWide310x150ImageAndText01\" fallback=\"TileWideImageAndText01\"><image id=\"1\" src=\"" + img + "\"/><text id=\"1\">" + titre + "</text></binding>"
        + "<binding template=\"TileSquare310x310ImageAndText01\"><image id=\"1\" src=\"" + img + "\"/><text id=\"1\">" + titre + "</text></binding>"
        + "</visual></tile>";
    return Results.Text(xml, "application/xml");
});
app.MapGet("/cgtile/v1/{marche}/Sports/today/{page}", async (string marche, string page, HttpContext ctx) =>
    Results.Redirect("/cgtile/v1/" + marche + "/Sports/" + page));

// "Le meilleur du web" de Sport (Common/js/webpicks.js) : l'app demande d'abord l'adresse de la liste
// ({urls:[{Path}]}), puis la liste : {Title, Collections:[{Title, Items:[{Title, Desc, Url, Attribution, Image{Url,Width,Height,AltText}}]}]}
// Clic sur une carte = le site s'ouvre dans le navigateur. Ici : les sites officiels des ligues de l'app.
var sitesSport = new (string Groupe, string Nom, string Adresse, string Fr, string En)[]
{
    ("foot", "Ligue 1", "https://www.ligue1.fr", "Le site officiel de la Ligue 1", "Official Ligue 1 website"),
    ("foot", "Premier League", "https://www.premierleague.com", "Le site officiel de la Premier League", "Official Premier League website"),
    ("foot", "LaLiga", "https://www.laliga.com", "Le site officiel de la Liga espagnole", "Official LaLiga website"),
    ("foot", "Serie A", "https://www.legaseriea.it", "Le site officiel de la Serie A italienne", "Official Serie A website"),
    ("foot", "Bundesliga", "https://www.bundesliga.com", "Le site officiel de la Bundesliga", "Official Bundesliga website"),
    ("foot", "UEFA", "https://www.uefa.com", "Ligue des champions et coupes d'Europe", "Champions League and European cups"),
    ("autres", "Formula 1", "https://www.formula1.com", "Le site officiel de la Formule 1", "Official Formula 1 website"),
    ("autres", "NBA", "https://www.nba.com", "Le site officiel de la NBA", "Official NBA website"),
    ("autres", "NFL", "https://www.nfl.com", "Le site officiel de la NFL", "Official NFL website"),
    ("autres", "LNR", "https://www.lnr.fr", "Top 14 et Pro D2 (rugby)", "Top 14 and Pro D2 (rugby)"),
    ("autres", "Roland-Garros", "https://www.rolandgarros.com", "Le tournoi de tennis de Paris", "The Paris tennis tournament"),
    ("autres", "Tour de France", "https://www.letour.fr", "Le site officiel du Tour de France", "Official Tour de France website"),
};
app.MapGet("/wcc/v1/{marche}/Sports/sports.js", (string marche, HttpRequest req) =>
    Results.Text(new JsonObject { ["urls"] = new JsonArray { new JsonObject { ["Path"] = "http://" + req.Host + "/retiled/sports/web/" + marche } } }.ToJsonString(), "application/json"));
// Icone d'un site de la liste : on lit la page d'accueil du site pour trouver son icone declaree
// (<link rel="apple-touch-icon"> en priorite, plus grande, puis <link rel="icon">, puis /favicon.ico).
// Seulement pour les sites de sitesSport (pas un proxy ouvert). Gardee en memoire une fois trouvee.
var cacheIcones = new System.Collections.Concurrent.ConcurrentDictionary<int, (byte[] Octets, string Type)>();
app.MapGet("/retiled/sports/web/icone/{numero:int}", async (int numero) =>
{
    if (numero < 0 || numero >= sitesSport.Length) return Results.NotFound();
    if (cacheIcones.TryGetValue(numero, out var deja)) return Results.Bytes(deja.Octets, deja.Type);
    var accueil = new Uri(sitesSport[numero].Adresse + "/");
    // clientFlux = IPv4 d'abord (l'IPv6 du PC bloque certains sites, ex. legaseriea.it) ; en-tete de navigateur
    // car certains sites refusent les robots
    Task<HttpResponseMessage> Demander(Uri u)
    {
        var demande = new HttpRequestMessage(HttpMethod.Get, u);
        demande.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        return clientFlux.SendAsync(demande);
    }
    var essais = new List<Uri>();
    try
    {
        using var page = await Demander(accueil);
        string html = await page.Content.ReadAsStringAsync();
        var liens = System.Text.RegularExpressions.Regex.Matches(html, "<link[^>]+>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(m => m.Value).ToList();
        string? Href(string balise) => System.Text.RegularExpressions.Regex.Match(balise, "href\\s*=\\s*[\"']([^\"']+)[\"']", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is var m && m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : null;
        foreach (string sorte in new[] { "apple-touch-icon", "icon" })
            foreach (var balise in liens.Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, "rel\\s*=\\s*[\"'][^\"']*\\b" + sorte + "\\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                if (Href(balise) is string h && Uri.TryCreate(accueil, h, out var u) && !h.EndsWith(".svg")) essais.Add(u);
    }
    catch (Exception e) { Console.WriteLine(">>> Sport : page d'accueil de " + accueil.Host + " illisible (" + e.Message + ")"); }
    essais.Add(new Uri(accueil, "/favicon.ico"));
    foreach (var u in essais.Distinct())
    {
        try
        {
            using var rep = await Demander(u);
            string type = rep.Content.Headers.ContentType?.MediaType ?? "image/x-icon";
            if (!rep.IsSuccessStatusCode || !type.StartsWith("image")) continue;
            var octets = await rep.Content.ReadAsByteArrayAsync();
            cacheIcones[numero] = (octets, type);
            Console.WriteLine(">>> Sport : icone de " + accueil.Host + " = " + u);
            return Results.Bytes(octets, type);
        }
        catch { }
    }
    Console.WriteLine(">>> Sport : aucune icone trouvee pour " + accueil.Host);
    return Results.NotFound();
});
app.MapGet("/retiled/sports/web/{marche}", (string marche, HttpRequest req) =>
{
    bool fr = marche.ToLower().StartsWith("fr");
    JsonObject Groupe(string groupe, string titre)
    {
        var items = new JsonArray();
        foreach (var (site, numero) in sitesSport.Select((x, i) => (x, i)).Where(x => x.x.Groupe == groupe))
            items.Add(new JsonObject
            {
                ["Title"] = site.Nom, ["Desc"] = fr ? site.Fr : site.En, ["Url"] = site.Adresse, ["Attribution"] = "",
                ["Image"] = new JsonObject { ["Url"] = "http://" + req.Host + "/retiled/sports/web/icone/" + numero, ["Width"] = 64, ["Height"] = 64, ["AltText"] = site.Nom }
            });
        return new JsonObject { ["Title"] = titre, ["Items"] = items };
    }
    Console.WriteLine(">>> Sport : le meilleur du web (" + marche + ")");
    var reponse = new JsonObject
    {
        ["Title"] = fr ? "Le meilleur du web" : "Best of the web",
        ["Collections"] = new JsonArray { Groupe("foot", fr ? "Football" : "Soccer"), Groupe("autres", fr ? "Autres sports" : "Other sports") }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
});

// Partenaires de Sport : aucun (meme reponse vide qu'Actualite)
app.MapGet("/pd/v4/{marche}/sports/partner.js", () => Results.Text(partenairesVides, "application/json"));
// Page d'une ligue (ex. Ligue 1 = "fran") : le "plan" de la page, lu par le C# de l'app (PageSchema).
// Chaque bloc (cluster) demande ensuite ses propres donnees. 1er essai : actus, calendrier, classement.
app.MapGet("/LeagueV1.svc/PageData/{ligue}/", (string ligue, HttpRequest req) =>
{
    string marche = req.Query["mkt"].ToString();
    bool fr = marche.ToLower().StartsWith("fr");
    var info = liguesSport.FirstOrDefault(l => l.Nom == ligue);
    string nom = info.Nom == null ? ligue : (fr ? info.Fr : info.En);
    Console.WriteLine(">>> Sport : page de la ligue " + ligue + " (" + marche + ")");
    JsonObject Bloc(string type, string id, string titre) => BlocSport(type, id, titre);
    // mots cherches dans les actus (separes par "|") ; sinon le nom de la ligue
    var motsActus = new Dictionary<string, string>
    {
        ["formulaone"] = "F1|Formule 1|Grand Prix",
        ["rugby_top_fourteen"] = "rugby|Top 14|XV de France",
        ["tennis_intl"] = "tennis|ATP|WTA|Roland-Garros|Open d'Australie",
        ["cycling_tdf"] = "cyclisme|Tour de France|vélo|peloton",
    };
    // calendrier et classement seulement pour les ligues qui ont une source (sinon le bloc serait en erreur)
    JsonArray BlocsDeLaLigue()
    {
        // Actus de la ligue : le JS (leagueNewsCluster) ne cree le bloc que si ConfigOptions dit
        // NewsQueryType = "bingquery" ; il demande alors NewsByQuery/{NewsQuery}/{nombre} (route ActusSport)
        var actus = Bloc("LeagueNews", "news", fr ? "Actualités" : "News");
        actus["ConfigOptions"] = new JsonArray
        {
            new JsonObject { ["Key"] = "NewsQueryType", ["Value"] = "bingquery" },
            new JsonObject { ["Key"] = "NewsQuery", ["Value"] = motsActus.TryGetValue(ligue, out var mots) ? mots : nom }
        };
        var blocs = new JsonArray { actus };
        if (codesFootballData.ContainsKey(ligue) || codesOpenLiga.ContainsKey(ligue) || ligue == "formulaone" || ligue == "nba" || ligue == "nfl")
        {
            blocs.Add(BlocListe("schedule", fr ? "Calendrier" : "Schedule", "retiled/sports/calendrier/" + ligue));
            blocs.Add(BlocListe("standings", fr ? "Classement" : "Standings", "retiled/sports/classement/" + ligue));
        }
        return blocs;
    }
    // bloc generique (ListCluster) : l'app appelle http://{serveur}/{adresse}?mkt=... et le JS dessine le tableau
    JsonObject BlocListe(string id, string titre, string adresse)
    {
        var b = BlocSport("ListCluster", id, titre);
        b["RequestEndpoint"] = adresse;
        return b;
    }
    string maintenant = DateTime.UtcNow.ToString("o");
    var reponse = new JsonObject
    {
        ["TimeStamp"] = maintenant,
        ["Results"] = new JsonArray
        {
            new JsonObject
            {
                ["__type"] = "SdiScenarioResponse:#Microsoft.AppEx.Sports.Schemas.Sdi",
                // la requete demande "PageData" mais le C# attend "GetLeaguePageData" dans la reponse (responseScenarioName)
                ["ServiceName"] = "LeagueV1", ["ScenarioName"] = "GetLeaguePageData",
                ["HashCode"] = "1", ["TimeStamp"] = maintenant, ["League"] = ligue,
                ["Response"] = new JsonObject
                {
                    ["__type"] = "PageSchema:#Microsoft.AppEx.Sports.Schemas.Common",
                    ["Title"] = nom, ["Status"] = "success", ["SportsType"] = info.Sport ?? "", ["InstId"] = "",
                    ["EntityData"] = new JsonObject { ["EntityType"] = "League", ["EntityId"] = ligue, ["EntityDisplayName"] = nom },
                    ["Clusters"] = BlocsDeLaLigue()
                }
            }
        }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
});
// ---------- Scores et classements (football-data.org) ----------
// La cle est dans api-keys.json (jamais sur GitHub, voir .gitignore). On n'affiche jamais la cle dans la console.
// Offre gratuite : 10 demandes par minute -> cache de 10 minutes + une demande a la fois, espacees de 7 secondes.
string? cleFootballData = null;
string? cleBalldontlie = null;
try
{
    var cles = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "api-keys.json")));
    cleFootballData = (string?)cles?["footballData"];
    cleBalldontlie = (string?)cles?["balldontlie"];
}
catch { }
Console.WriteLine(">>> Sport : cle football-data.org " + (string.IsNullOrWhiteSpace(cleFootballData) ? "ABSENTE" : "presente"));
Console.WriteLine(">>> Sport : cle BALLDONTLIE " + (string.IsNullOrWhiteSpace(cleBalldontlie) ? "ABSENTE" : "presente"));

var cacheFootballData = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Quand, JsonNode? Donnees)>();
var verrouFootballData = new SemaphoreSlim(1, 1);
DateTime derniereDemandeFootballData = DateTime.MinValue;

async Task<JsonNode?> DemanderFootballData(string chemin)
{
    if (string.IsNullOrWhiteSpace(cleFootballData)) return null;
    if (cacheFootballData.TryGetValue(chemin, out var deja) && DateTime.UtcNow - deja.Quand < TimeSpan.FromMinutes(10))
        return deja.Donnees;
    await verrouFootballData.WaitAsync();
    try
    {
        if (cacheFootballData.TryGetValue(chemin, out deja) && DateTime.UtcNow - deja.Quand < TimeSpan.FromMinutes(10))
            return deja.Donnees;
        var attente = TimeSpan.FromSeconds(7) - (DateTime.UtcNow - derniereDemandeFootballData);
        if (attente > TimeSpan.Zero) await Task.Delay(attente);
        derniereDemandeFootballData = DateTime.UtcNow;
        using var demande = new HttpRequestMessage(HttpMethod.Get, "https://api.football-data.org/v4/" + chemin);
        demande.Headers.Add("X-Auth-Token", cleFootballData);
        using var rep = await clientFlux.SendAsync(demande);
        Console.WriteLine(">>>   football-data.org " + chemin + " : " + (int)rep.StatusCode);
        if (!rep.IsSuccessStatusCode) return deja.Donnees; // on garde l'ancien cache s'il y en a un
        var donnees = JsonNode.Parse(await rep.Content.ReadAsStringAsync());
        cacheFootballData[chemin] = (DateTime.UtcNow, donnees);
        return donnees;
    }
    catch (Exception ex)
    {
        Console.WriteLine(">>>   football-data.org " + chemin + " : erreur " + ex.Message);
        return deja.Donnees;
    }
    finally { verrouFootballData.Release(); }
}

// Reponse SDI commune pour les pages de ligue (le C# de l'app veut les __type en premier)
string ReponseLigue(string scenario, string ligue, JsonObject contenu)
{
    string maintenant = DateTime.UtcNow.ToString("o");
    return new JsonObject
    {
        ["TimeStamp"] = maintenant,
        ["Results"] = new JsonArray
        {
            new JsonObject
            {
                ["__type"] = "SdiScenarioResponse:#Microsoft.AppEx.Sports.Schemas.Sdi",
                ["ServiceName"] = "LeagueV1", ["ScenarioName"] = scenario,
                ["HashCode"] = "1", ["TimeStamp"] = maintenant, ["League"] = ligue,
                ["Response"] = contenu
            }
        }
    }.ToJsonString();
}

// Heure locale du client (ex. "Romance Standard Time" = heure de Paris), sinon UTC
DateTime HeureLocale(DateTime utc, string fuseau)
{
    try { return TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(fuseau)); }
    catch { return utc; }
}

// Calendrier : un tableau Date | Domicile | Score | Exterieur (LeagueScheduleTableDataSchema)
app.MapGet("/LeagueV1.svc/LeagueScheduleTable/{ligue}/", async (string ligue, HttpRequest req) =>
{
    string marche = req.Query["mkt"].ToString();
    bool fr = marche.ToLower().StartsWith("fr");
    var culture = new CultureInfo(fr ? "fr-FR" : "en-US");
    string fuseau = req.Query["timezone"].ToString();
    Console.WriteLine(">>> Sport : calendrier de " + ligue);
    var termines = new JsonArray(); var aVenir = new JsonArray(); var tous = new JsonArray();
    if (codesFootballData.TryGetValue(ligue, out var code))
    {
        string du = DateTime.UtcNow.AddDays(-10).ToString("yyyy-MM-dd"), au = DateTime.UtcNow.AddDays(20).ToString("yyyy-MM-dd");
        var donnees = await DemanderFootballData("competitions/" + code + "/matches?dateFrom=" + du + "&dateTo=" + au);
        foreach (var m in donnees?["matches"]?.AsArray() ?? new JsonArray())
        {
            if (m == null) continue;
            DateTime quand = DateTime.Parse((string)m["utcDate"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            string statut = (string?)m["status"] ?? "";
            bool fini = statut == "FINISHED";
            bool enCours = statut == "IN_PLAY" || statut == "PAUSED";
            string score = (fini || enCours)
                ? (m["score"]?["fullTime"]?["home"]?.ToString() ?? "-") + " - " + (m["score"]?["fullTime"]?["away"]?.ToString() ?? "-")
                : (fr ? "à venir" : "vs");
            JsonObject Case(string texte) => new JsonObject { ["Type"] = 1, ["Text"] = texte, ["ImgSrc"] = "" };
            string Equipe(JsonNode? e) => (string?)e?["shortName"] ?? (string?)e?["name"] ?? "";
            var ligne = new JsonObject
            {
                ["Id"] = m["id"]?.ToString() ?? "",
                ["EntryList"] = new JsonArray
                {
                    Case(HeureLocale(quand, fuseau).ToString(fr ? "ddd d MMM HH:mm" : "ddd MMM d h:mm tt", culture)),
                    Case(Equipe(m["homeTeam"])), Case(score), Case(Equipe(m["awayTeam"]))
                }
            };
            (fini ? termines : aVenir).Add(ligne);
            tous.Add(ligne.DeepClone());
        }
    }
    JsonObject Colonne(string type) => new JsonObject { ["ItemClass"] = "", ["ItemWidth"] = "", ["ItemType"] = type };
    JsonObject Entete(string titre, string type) => new JsonObject { ["IsValid"] = true, ["Title"] = titre, ["TitleClass"] = "", ["TitleWidth"] = "", ["TitleType"] = type };
    var contenu = new JsonObject
    {
        ["__type"] = "LeagueScheduleTableDataSchema:#Microsoft.AppEx.Sports.Schemas.League",
        ["CompletedGames"] = termines, ["UpcomingGames"] = aVenir, ["ResultList"] = tous,
        ["ColumnDef"] = new JsonArray { Colonne("date"), Colonne("teamname"), Colonne("number"), Colonne("teamname") },
        ["HeaderInfo"] = new JsonArray
        {
            Entete(fr ? "Date" : "Date", "date"), Entete(fr ? "Domicile" : "Home", "teamname"),
            Entete("Score", "number"), Entete(fr ? "Extérieur" : "Away", "teamname")
        },
        ["NextRefreshInterval"] = -1, ["NumColumns"] = 4
    };
    Console.WriteLine(">>>   " + tous.Count + " matchs envoyes");
    return Results.Text(ReponseLigue("LeagueScheduleTable", ligue, contenu), "application/json");
});

// Classement (LeagueStandingsSchema) : tous les champs texte remplis, meme vides (sinon le JS plante)
// meme reponse pour "LeagueStandings" (bloc NBA) et "TeamStandings" (tableau foot, bloc TeamStandingsTable) :
// le nom du scenario renvoye est celui de l'adresse demandee
async Task<IResult> ClassementLigue(string ligue, HttpRequest req)
{
    string scenario = req.Path.Value!.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];
    Console.WriteLine(">>> Sport : classement de " + ligue + " (" + scenario + ")");
    bool frL = req.Query["mkt"].ToString().ToLower().StartsWith("fr");
    var infoL = liguesSport.FirstOrDefault(l => l.Nom == ligue);
    string nomLigue = infoL.Nom == null ? ligue : (frL ? infoL.Fr : infoL.En);
    var equipes = new JsonArray();
    if (codesFootballData.TryGetValue(ligue, out var code))
    {
        var donnees = await DemanderFootballData("competitions/" + code + "/standings");
        // on prend le classement general (TOTAL) ; en Ligue des champions il y a une seule phase de ligue
        var classement = donnees?["standings"]?.AsArray().FirstOrDefault(c => (string?)c?["type"] == "TOTAL");
        foreach (var l in classement?["table"]?.AsArray() ?? new JsonArray())
        {
            if (l == null) continue;
            var e = l["team"];
            JsonObject Bilan() => new JsonObject { ["Wins"] = "", ["Losses"] = "", ["Ties"] = "", ["OvertimeLosses"] = "" };
            JsonObject Paire() => new JsonObject { ["Name"] = "", ["Value"] = "" };
            var info = new JsonObject();
            foreach (var champ in new[] { "GameType", "PreviousOverallRank", "MovementWithImage", "Winningpercentage", "GamesBack",
                "Divisionname", "TeamCity", "ClinchedInfo", "OverTimeLosses", "TeamRecord", "DivisionRanking", "DivisionWins",
                "DivisionLosses", "ConferenceRanking", "ConferenceName", "HomeWinLossOvertimeloss", "HomeWinLoss", "AwayWinLoss",
                "AwayWinLossOvertimeloss", "LastTenwinOvertimeloss", "LastTenGamesWinLoss", "Streakwinningkind", "ConferenceGamesBack",
                "WcGamesBack", "ConfDivision", "DivisionTitle" })
                info[champ] = "";
            info["Localid"] = e?["id"]?.ToString() ?? "";
            info["Globalid"] = e?["id"]?.ToString() ?? "";
            info["Fullteamname"] = (string?)e?["name"] ?? "";
            info["Teamname"] = (string?)e?["shortName"] ?? (string?)e?["name"] ?? "";
            info["TeamAlias"] = (string?)e?["tla"] ?? "";
            info["TeamImg"] = new JsonObject { ["SrcUrl"] = (string?)e?["crest"] ?? "", ["FallBackUrl"] = "", ["Alt"] = (string?)e?["shortName"] ?? "", ["Title"] = "", ["Height"] = "", ["Width"] = "" };
            info["Index"] = (int?)l["position"] ?? 0;
            info["OverallRank"] = l["position"]?.ToString() ?? "";
            info["GamesPlayed"] = l["playedGames"]?.ToString() ?? "";
            info["Wins"] = l["won"]?.ToString() ?? "";
            info["Ties"] = l["draw"]?.ToString() ?? "";
            info["Losses"] = l["lost"]?.ToString() ?? "";
            info["GoalsFor"] = l["goalsFor"]?.ToString() ?? "";
            info["GoalsAgainst"] = l["goalsAgainst"]?.ToString() ?? "";
            info["GoalsDifference"] = l["goalDifference"]?.ToString() ?? "";
            info["TotalPoints"] = l["points"]?.ToString() ?? "";
            info["LastFive"] = ((string?)l["form"] ?? "").Replace(",", "");
            info["LeagueName"] = ligue;
            // le bloc Classement range les equipes par division : en foot, une seule division = la ligue
            info["Divisionname"] = nomLigue; info["DivisionTitle"] = nomLigue; info["ConfDivision"] = "conference1";
            info["Home"] = Bilan(); info["Away"] = Bilan(); info["Division"] = Bilan(); info["Last10"] = Bilan();
            info["RecordStats"] = new JsonArray(); info["Streak"] = Paire(); info["Last5"] = Paire();
            equipes.Add(info);
        }
    }
    var contenu = new JsonObject
    {
        ["__type"] = "LeagueStandingsSchema:#Microsoft.AppEx.Sports.Schemas.League",
        ["StandingsInfo"] = equipes, ["StandingsLegendInfo"] = new JsonArray()
    };
    Console.WriteLine(">>>   " + equipes.Count + " equipes envoyees");
    return Results.Text(ReponseLigue(scenario, ligue, contenu), "application/json");
}
app.MapGet("/LeagueV1.svc/LeagueStandings/{ligue}/", (string ligue, HttpRequest req) => ClassementLigue(ligue, req));
app.MapGet("/LeagueV1.svc/TeamStandings/{ligue}/", (string ligue, HttpRequest req) => ClassementLigue(ligue, req));
// ---------- OpenLigaDB (Bundesliga) : sans cle, donnees ODbL (c) contributeurs OpenLigaDB ----------
var cacheOpenLiga = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Quand, JsonNode? Donnees)>();
async Task<JsonNode?> DemanderOpenLiga(string chemin)
{
    if (cacheOpenLiga.TryGetValue(chemin, out var deja) && DateTime.UtcNow - deja.Quand < TimeSpan.FromMinutes(10))
        return deja.Donnees;
    try
    {
        var donnees = JsonNode.Parse(await clientFlux.GetStringAsync("https://api.openligadb.de/" + chemin));
        Console.WriteLine(">>>   OpenLigaDB " + chemin + " : ok");
        cacheOpenLiga[chemin] = (DateTime.UtcNow, donnees);
        return donnees;
    }
    catch (Exception ex)
    {
        Console.WriteLine(">>>   OpenLigaDB " + chemin + " : erreur " + ex.Message);
        return deja.Donnees;
    }
}
// Les logos OpenLigaDB viennent de Wikimedia, qui refuse une partie des demandes faites directement par l'app.
// Le serveur va donc les chercher lui-meme (User-Agent correct, gardes en memoire) via /retiled/sports/logo.
// SVG -> miniature PNG 60 px de Wikimedia (60 = une des tailles standard acceptees, sinon erreur 400).
string LogoAffichable(string? url, HttpRequest req)
{
    if (string.IsNullOrEmpty(url)) return "";
    var m = System.Text.RegularExpressions.Regex.Match(url, @"^(https?://upload\.wikimedia\.org/wikipedia/[^/]+)/([0-9a-f])/([0-9a-f]{2})/([^/]+\.svg)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    if (m.Success)
        url = m.Groups[1].Value + "/thumb/" + m.Groups[2].Value + "/" + m.Groups[3].Value + "/" + m.Groups[4].Value + "/60px-" + m.Groups[4].Value + ".png";
    if (!url.StartsWith("https://upload.wikimedia.org/", StringComparison.OrdinalIgnoreCase)) return url;
    return "http://" + req.Host.Value + "/retiled/sports/logo?u=" + Uri.EscapeDataString(url);
}
var cacheLogos = new System.Collections.Concurrent.ConcurrentDictionary<string, (byte[] Octets, string Type)>();
app.MapGet("/retiled/sports/logo", async (string u) =>
{
    // seulement des images de Wikimedia (pas un relais ouvert vers n'importe quel site)
    if (!Uri.TryCreate(u, UriKind.Absolute, out var adresse) || adresse.Scheme != "https" || adresse.Host != "upload.wikimedia.org")
        return Results.BadRequest();
    if (!cacheLogos.TryGetValue(u, out var logo))
    {
        try
        {
            using var rep = await clientFlux.GetAsync(adresse);
            if (!rep.IsSuccessStatusCode) { Console.WriteLine(">>>   logo " + (int)rep.StatusCode + " : " + u); return Results.NotFound(); }
            logo = (await rep.Content.ReadAsByteArrayAsync(), rep.Content.Headers.ContentType?.MediaType ?? "image/png");
            cacheLogos[u] = logo;
        }
        catch (Exception ex) { Console.WriteLine(">>>   logo erreur " + ex.Message); return Results.NotFound(); }
    }
    return Results.Bytes(logo.Octets, logo.Type);
});
// saison OpenLigaDB = annee de debut (2026 pour 2026/27, qui commence en aout)
string SaisonOpenLiga() => (DateTime.UtcNow.Month >= 7 ? DateTime.UtcNow.Year : DateTime.UtcNow.Year - 1).ToString();

// ---------- Jolpica (F1, successeur d'Ergast) : sans cle, 500 demandes / heure -> cache 30 min ----------
var cacheJolpica = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Quand, JsonNode? Donnees)>();
async Task<JsonNode?> DemanderJolpica(string chemin)
{
    if (cacheJolpica.TryGetValue(chemin, out var deja) && DateTime.UtcNow - deja.Quand < TimeSpan.FromMinutes(30))
        return deja.Donnees;
    try
    {
        var donnees = JsonNode.Parse(await clientFlux.GetStringAsync("https://api.jolpi.ca/ergast/f1/" + chemin));
        Console.WriteLine(">>>   Jolpica " + chemin + " : ok");
        cacheJolpica[chemin] = (DateTime.UtcNow, donnees);
        return donnees;
    }
    catch (Exception ex)
    {
        Console.WriteLine(">>>   Jolpica " + chemin + " : erreur " + ex.Message);
        return deja.Donnees;
    }
}

// ---------- BALLDONTLIE (NBA, NFL) : cle gratuite = equipes, joueurs, matchs (PAS le classement officiel) ----------
// 5 demandes / minute -> on charge toute la saison EN TACHE DE FOND (au demarrage puis toutes les heures),
// une demande toutes les 13 s, et on CALCULE le classement a partir des matchs termines.
var matchsBdl = new System.Collections.Concurrent.ConcurrentDictionary<string, List<JsonNode>>(); // "nba" / "nfl"
string SaisonUs() => (DateTime.UtcNow.Month >= 8 ? DateTime.UtcNow.Year : DateTime.UtcNow.Year - 1).ToString();
// filtres = un chargement par filtre, puis on additionne (NBA : saison reguliere + Coupe NBA, sans la presaison)
async Task ChargerSaisonBdl(string ligue, string chemin, params string[] filtres)
{
    var tous = new List<JsonNode>();
    foreach (var filtre in filtres.Length > 0 ? filtres : new[] { "" })
    {
    string? curseur = null;
    do
    {
        string adresse = "https://api.balldontlie.io/" + chemin + "?seasons[]=" + SaisonUs() + "&per_page=100" + filtre + (curseur != null ? "&cursor=" + curseur : "");
        using var demande = new HttpRequestMessage(HttpMethod.Get, adresse);
        demande.Headers.TryAddWithoutValidation("Authorization", cleBalldontlie);
        using var rep = await clientFlux.SendAsync(demande);
        if (!rep.IsSuccessStatusCode) { Console.WriteLine(">>>   BALLDONTLIE " + ligue + " : " + (int)rep.StatusCode); return; }
        var page = JsonNode.Parse(await rep.Content.ReadAsStringAsync());
        foreach (var g in page?["data"]?.AsArray() ?? new JsonArray()) if (g != null) tous.Add(g.DeepClone());
        curseur = page?["meta"]?["next_cursor"]?.ToString();
        await Task.Delay(TimeSpan.FromSeconds(13));
    } while (!string.IsNullOrEmpty(curseur));
    }
    matchsBdl[ligue] = tous;
    Console.WriteLine(">>>   BALLDONTLIE " + ligue + " : " + tous.Count + " matchs de la saison " + SaisonUs() + " charges");
}
// Equipes NBA / NFL (une demande chacune), chargees AVANT les matchs : la recherche de l'app
// demande la liste des equipes des son demarrage, il ne faut pas attendre les minutes de chargement des matchs.
var equipesBdl = new System.Collections.Concurrent.ConcurrentDictionary<string, List<JsonNode>>();
async Task ChargerEquipesBdl(string ligue, string chemin)
{
    using var demande = new HttpRequestMessage(HttpMethod.Get, "https://api.balldontlie.io/" + chemin);
    demande.Headers.TryAddWithoutValidation("Authorization", cleBalldontlie);
    using var rep = await clientFlux.SendAsync(demande);
    if (!rep.IsSuccessStatusCode) { Console.WriteLine(">>>   BALLDONTLIE equipes " + ligue + " : " + (int)rep.StatusCode); return; }
    var page = JsonNode.Parse(await rep.Content.ReadAsStringAsync());
    // NBA : la liste contient aussi d'anciennes equipes disparues, sans conference
    var liste = (page?["data"]?.AsArray() ?? new JsonArray()).Where(e => e != null && !string.IsNullOrWhiteSpace((string?)e["conference"])).Select(e => e!.DeepClone()).ToList();
    equipesBdl[ligue] = liste;
    Console.WriteLine(">>>   BALLDONTLIE " + ligue + " : " + liste.Count + " equipes chargees");
    await Task.Delay(TimeSpan.FromSeconds(13));
}
if (!string.IsNullOrWhiteSpace(cleBalldontlie))
{
    _ = Task.Run(async () =>
    {
        try { await ChargerEquipesBdl("nba", "v1/teams"); } catch (Exception ex) { Console.WriteLine(">>>   BALLDONTLIE equipes nba : erreur " + ex.Message); }
        try { await ChargerEquipesBdl("nfl", "nfl/v1/teams"); } catch (Exception ex) { Console.WriteLine(">>>   BALLDONTLIE equipes nfl : erreur " + ex.Message); }
        while (true)
        {
            try { await ChargerSaisonBdl("nfl", "nfl/v1/games"); } catch (Exception ex) { Console.WriteLine(">>>   BALLDONTLIE nfl : erreur " + ex.Message); }
            try { await ChargerSaisonBdl("nba", "v1/games", "&season_type=regular", "&season_type=ist"); } catch (Exception ex) { Console.WriteLine(">>>   BALLDONTLIE nba : erreur " + ex.Message); }
            await Task.Delay(TimeSpan.FromHours(1));
        }
    });
}
bool MatchFini(JsonNode m) => (string?)m["status_state"] == "final" || (string?)m["status"] == "Final";
bool MatchCommence(JsonNode m) => MatchFini(m) || (string?)m["status_state"] == "in_progress";
DateTime QuandBdl(JsonNode m)
{
    // NBA : "datetime" (UTC) ou "date" (jour) ; NFL : "date" (UTC ISO)
    string? t = (string?)m["datetime"] ?? (string?)m["date"];
    return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;
}

// ---------- Tableaux dessines par le JS de l'app (ListControl) ----------
// Une ligne = ViewItemSchema de type "InlinedItemsTile" dont Data = InlinedItemsSchema (liste de cases).
// Types de case connus du JS : Position, TeamNameWithImage, TeamName, Num2X, Num3X, TeamPoints, Text2X, Text3X...
JsonObject Cases(IEnumerable<(string Type, string Texte, string Image)> cases) => new JsonObject
{
    ["__type"] = "InlinedItemsSchema:#Microsoft.AppEx.Sports.Schemas.Controls",
    ["Entries"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject
        { ["Type"] = c.Type, ["Text"] = c.Texte, ["Image"] = c.Image, ["Width"] = "" }).ToArray())
};
string ReponseTableau(string ligue, string[] typesColonnes, string[] titres, List<(string Id, string[] Textes, string[] Images)> lignes)
{
    var enTete = new JsonObject
    {
        ["Type"] = "InlinedItemsHeaderTile", ["Id"] = "header", ["IsGroupHeader"] = false, ["IsStickyHeader"] = false,
        ["Data"] = Cases(titres.Select((t, i) => (typesColonnes[i], t, ""))), ["ClickTarget"] = ""
    };
    var elements = new JsonArray(lignes.Select(l => (JsonNode)new JsonObject
    {
        ["__type"] = "ViewItemSchema:#Microsoft.AppEx.Sports.Schemas.Controls",
        ["Type"] = "InlinedItemsTile", ["ClickTarget"] = "", ["Id"] = l.Id,
        ["Data"] = Cases(l.Textes.Select((t, i) => (typesColonnes[i], t, l.Images[i])))
    }).ToArray());
    var contenu = new JsonObject
    {
        ["__type"] = "ListControlSchema:#Microsoft.AppEx.Sports.Schemas.Controls",
        ["Type"] = "ListControl", ["UiOptions"] = new JsonArray(), ["TitleText"] = "", ["FooterText"] = "",
        ["ItemsList"] = elements, ["TabsList"] = new JsonArray(), ["Header"] = enTete, ["ViewMeta"] = new JsonArray()
    };
    return ReponseLigue("ListCluster", ligue, contenu);
}

// Classement : Pos | Equipe (avec logo) | J | G | N | P | Diff | Pts
app.MapGet("/retiled/sports/classement/{ligue}", async (string ligue, HttpRequest req) =>
{
    bool fr = req.Query["mkt"].ToString().ToLower().StartsWith("fr");
    Console.WriteLine(">>> Sport : tableau classement de " + ligue);
    var lignes = new List<(string, string[], string[])>();
    if (ligue == "nba" || ligue == "nfl")
    {
        // classement CALCULE a partir des matchs termines : Pos | Equipe | Conf. | V | D | %
        var bilans = new Dictionary<string, (string Nom, string Conf, int V, int D, int N)>();
        foreach (var m in matchsBdl.TryGetValue(ligue, out var liste) ? liste : new List<JsonNode>())
        {
            if (!MatchFini(m) || ((bool?)m["postseason"] ?? false)) continue;
            int sd = (int?)m["home_team_score"] ?? 0, se = (int?)m["visitor_team_score"] ?? 0;
            foreach (var (equipe, pour, contre) in new[] { (m["home_team"], sd, se), (m["visitor_team"], se, sd) })
            {
                string id = equipe?["id"]?.ToString() ?? "";
                if (id == "") continue;
                (string Nom, string Conf, int V, int D, int N) b = bilans.TryGetValue(id, out var x) ? x : ((string?)equipe?["full_name"] ?? "", (string?)equipe?["conference"] ?? "", 0, 0, 0);
                if (pour > contre) b.V++; else if (pour < contre) b.D++; else b.N++;
                bilans[id] = b;
            }
        }
        int rang = 0;
        foreach (var (id, b) in bilans.OrderByDescending(e => (e.Value.V + 0.5 * e.Value.N) / Math.Max(1, e.Value.V + e.Value.D + e.Value.N)).ThenByDescending(e => e.Value.V))
        {
            rang++;
            double pct = (b.V + 0.5 * b.N) / Math.Max(1, b.V + b.D + b.N);
            lignes.Add((id, new[] { rang.ToString(), b.Nom, b.Conf, b.V.ToString(), b.D.ToString(), pct.ToString(".000", CultureInfo.InvariantCulture) },
                new[] { "", "", "", "", "", "" }));
        }
        Console.WriteLine(">>>   " + lignes.Count + " lignes (classement calcule)");
        return Results.Text(ReponseTableau(ligue,
            new[] { "Position", "TeamFullName", "Text1X", "Num2X", "Num2X", "Num3X" },
            fr ? new[] { "", "Équipe", "Conf.", "V", "D", "%" } : new[] { "", "Team", "Conf.", "W", "L", "Pct" },
            lignes), "application/json");
    }
    if (ligue == "formulaone")
    {
        // Pos | Pilote | Ecurie | Victoires | Pts
        var donnees = await DemanderJolpica("current/driverStandings.json");
        var liste = donnees?["MRData"]?["StandingsTable"]?["StandingsLists"]?.AsArray().FirstOrDefault()?["DriverStandings"]?.AsArray();
        foreach (var d in liste ?? new JsonArray())
        {
            if (d == null) continue;
            var pilote = d["Driver"];
            lignes.Add((pilote?["driverId"]?.ToString() ?? "",
                new[] { d["position"]?.ToString() ?? "", ((string?)pilote?["givenName"] + " " + (string?)pilote?["familyName"]).Trim(),
                        (string?)d["Constructors"]?.AsArray().FirstOrDefault()?["name"] ?? "", d["wins"]?.ToString() ?? "", d["points"]?.ToString() ?? "" },
                new[] { "", "", "", "", "" }));
        }
        Console.WriteLine(">>>   " + lignes.Count + " lignes");
        return Results.Text(ReponseTableau(ligue,
            new[] { "Position", "PlayerName", "TeamName", "Num2X", "TeamPoints" },
            fr ? new[] { "", "Pilote", "Écurie", "Vict.", "Pts" } : new[] { "", "Driver", "Team", "Wins", "Pts" },
            lignes), "application/json");
    }
    if (codesFootballData.TryGetValue(ligue, out var code))
    {
        var donnees = await DemanderFootballData("competitions/" + code + "/standings");
        var classement = donnees?["standings"]?.AsArray().FirstOrDefault(c => (string?)c?["type"] == "TOTAL");
        foreach (var l in classement?["table"]?.AsArray() ?? new JsonArray())
        {
            if (l == null) continue;
            var e = l["team"];
            string S(string champ) => l[champ]?.ToString() ?? "";
            lignes.Add((e?["id"]?.ToString() ?? "",
                new[] { S("position"), (string?)e?["shortName"] ?? (string?)e?["name"] ?? "", S("playedGames"), S("won"), S("draw"), S("lost"), S("goalDifference"), S("points") },
                new[] { "", (string?)e?["crest"] ?? "", "", "", "", "", "", "" }));
        }
    }
    else if (codesOpenLiga.TryGetValue(ligue, out var codeOL))
    {
        var table = await DemanderOpenLiga("getbltable/" + codeOL + "/" + SaisonOpenLiga());
        int rang = 0;
        foreach (var e in table?.AsArray() ?? new JsonArray())
        {
            if (e == null) continue;
            rang++;
            string S(string champ) => e[champ]?.ToString() ?? "";
            lignes.Add((S("teamInfoId"),
                new[] { rang.ToString(), (string?)e["shortName"] ?? (string?)e["teamName"] ?? "", S("matches"), S("won"), S("draw"), S("lost"), S("goalDiff"), S("points") },
                new[] { "", LogoAffichable((string?)e["teamIconUrl"], req), "", "", "", "", "", "" }));
        }
    }
    Console.WriteLine(">>>   " + lignes.Count + " lignes");
    return Results.Text(ReponseTableau(ligue,
        new[] { "Position", "TeamNameWithImage", "Num2X", "Num2X", "Num2X", "Num2X", "Num3X", "TeamPoints" },
        fr ? new[] { "", "Équipe", "J", "G", "N", "P", "Diff", "Pts" } : new[] { "", "Team", "P", "W", "D", "L", "GD", "Pts" },
        lignes), "application/json");
});

// Calendrier : Date | Domicile | Score | Exterieur
// {equipe} (facultatif) = page d'une equipe : seulement ses matchs, sur une periode plus longue
app.MapGet("/retiled/sports/calendrier/{ligue}/{equipe?}", async (string ligue, string? equipe, HttpRequest req) =>
{
    bool pourEquipe = !string.IsNullOrEmpty(equipe);
    bool Garder(params JsonNode?[] ids) => !pourEquipe || ids.Any(i => i?.ToString() == equipe);
    bool fr = req.Query["mkt"].ToString().ToLower().StartsWith("fr");
    var culture = new CultureInfo(fr ? "fr-FR" : "en-US");
    string fuseau = req.Query["timezone"].ToString();
    Console.WriteLine(">>> Sport : tableau calendrier de " + ligue);
    var lignes = new List<(string, string[], string[])>();
    if (ligue == "nba" || ligue == "nfl")
    {
        // Date | Domicile | Score | Exterieur, depuis la saison chargee en fond
        var debut = DateTime.UtcNow.AddDays(pourEquipe ? -21 : ligue == "nba" ? -2 : -7);
        var fin = DateTime.UtcNow.AddDays(pourEquipe ? 30 : ligue == "nba" ? 3 : 14);
        var choisis = (matchsBdl.TryGetValue(ligue, out var liste) ? liste : new List<JsonNode>())
            .Where(m => Garder(m["home_team"]?["id"], m["visitor_team"]?["id"]))
            .Select(m => (M: m, Quand: QuandBdl(m))).Where(x => x.Quand >= debut && x.Quand <= fin).OrderBy(x => x.Quand);
        foreach (var (m, quand) in choisis)
        {
            bool aHeure = m["datetime"] != null || ligue == "nfl";
            string score = MatchCommence(m)
                ? m["home_team_score"]?.ToString() + " - " + m["visitor_team_score"]?.ToString()
                : (aHeure ? HeureLocale(quand, fuseau).ToString(fr ? "HH:mm" : "h:mm tt", culture) : "");
            lignes.Add((m["id"]?.ToString() ?? "",
                new[] { (aHeure ? HeureLocale(quand, fuseau) : quand).ToString(fr ? "ddd d MMM" : "ddd MMM d", culture),
                        (string?)m["home_team"]?["full_name"] ?? "", score, (string?)m["visitor_team"]?["full_name"] ?? "" },
                new[] { "", "", "", "" }));
        }
        Console.WriteLine(">>>   " + lignes.Count + " lignes");
        return Results.Text(ReponseTableau(ligue,
            new[] { "Text3X", "TeamFullName", "Text2X", "TeamFullName" },
            fr ? new[] { "Date", "Domicile", "", "Extérieur" } : new[] { "Date", "Home", "", "Away" },
            lignes), "application/json");
    }
    if (ligue == "formulaone")
    {
        // Date | Grand Prix | Lieu | Vainqueur (toute la saison)
        var courses = await DemanderJolpica("current.json");
        var vainqueurs = await DemanderJolpica("current/results/1.json");
        var parManche = new Dictionary<string, string>();
        foreach (var r in vainqueurs?["MRData"]?["RaceTable"]?["Races"]?.AsArray() ?? new JsonArray())
        {
            var p = r?["Results"]?.AsArray().FirstOrDefault()?["Driver"];
            if (r != null && p != null) parManche[r["round"]?.ToString() ?? ""] = ((string?)p["givenName"] + " " + (string?)p["familyName"]).Trim();
        }
        foreach (var r in courses?["MRData"]?["RaceTable"]?["Races"]?.AsArray() ?? new JsonArray())
        {
            if (r == null) continue;
            string date = (string?)r["date"] ?? "";
            string heure = (string?)r["time"] ?? "00:00:00Z";
            string quandTexte = date;
            if (DateTime.TryParse(date + "T" + heure, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var quand))
                quandTexte = HeureLocale(quand, fuseau).ToString(fr ? "ddd d MMM" : "ddd MMM d", culture);
            var lieu = r["Circuit"]?["Location"];
            string manche = r["round"]?.ToString() ?? "";
            lignes.Add((manche,
                new[] { quandTexte, (string?)r["raceName"] ?? "", ((string?)lieu?["locality"] + ", " + (string?)lieu?["country"]).Trim(' ', ','),
                        parManche.TryGetValue(manche, out var v) ? v : "" },
                new[] { "", "", "", "" }));
        }
        Console.WriteLine(">>>   " + lignes.Count + " lignes");
        return Results.Text(ReponseTableau(ligue,
            new[] { "Text3X", "TournamentName", "Text4X", "PlayerName" },
            fr ? new[] { "Date", "Grand Prix", "Lieu", "Vainqueur" } : new[] { "Date", "Grand Prix", "Location", "Winner" },
            lignes), "application/json");
    }
    if (codesFootballData.TryGetValue(ligue, out var code))
    {
        string du = DateTime.UtcNow.AddDays(pourEquipe ? -45 : -10).ToString("yyyy-MM-dd"), au = DateTime.UtcNow.AddDays(pourEquipe ? 60 : 20).ToString("yyyy-MM-dd");
        var donnees = await DemanderFootballData("competitions/" + code + "/matches?dateFrom=" + du + "&dateTo=" + au);
        foreach (var m in donnees?["matches"]?.AsArray() ?? new JsonArray())
        {
            if (m == null || !Garder(m["homeTeam"]?["id"], m["awayTeam"]?["id"])) continue;
            DateTime quand = DateTime.Parse((string)m["utcDate"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            string statut = (string?)m["status"] ?? "";
            bool joue = statut == "FINISHED" || statut == "IN_PLAY" || statut == "PAUSED";
            // statut "SCHEDULED" = date connue mais heure pas encore fixee (football-data met alors minuit UTC)
            string score = joue
                ? (m["score"]?["fullTime"]?["home"]?.ToString() ?? "-") + " - " + (m["score"]?["fullTime"]?["away"]?.ToString() ?? "-")
                : statut == "SCHEDULED" ? (fr ? "à fixer" : "TBD")
                : HeureLocale(quand, fuseau).ToString(fr ? "HH:mm" : "h:mm tt", culture);
            string Nom(JsonNode? e) => (string?)e?["shortName"] ?? (string?)e?["name"] ?? "";
            lignes.Add((m["id"]?.ToString() ?? "",
                new[] { HeureLocale(quand, fuseau).ToString(fr ? "ddd d MMM" : "ddd MMM d", culture), Nom(m["homeTeam"]), score, Nom(m["awayTeam"]) },
                new[] { "", (string?)m["homeTeam"]?["crest"] ?? "", "", (string?)m["awayTeam"]?["crest"] ?? "" }));
        }
    }
    else if (codesOpenLiga.TryGetValue(ligue, out var codeOL))
    {
        var matchs = await DemanderOpenLiga("getmatchdata/" + codeOL + "/" + SaisonOpenLiga());
        foreach (var m in matchs?.AsArray() ?? new JsonArray())
        {
            if (m == null || m["matchDateTimeUTC"] == null || !Garder(m["team1"]?["teamId"], m["team2"]?["teamId"])) continue;
            DateTime quand = DateTime.Parse((string)m["matchDateTimeUTC"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            if (quand < DateTime.UtcNow.AddDays(pourEquipe ? -45 : -10) || quand > DateTime.UtcNow.AddDays(pourEquipe ? 60 : 20)) continue;
            // resultat final = resultTypeID 2 (sinon le dernier connu)
            var resultats = m["matchResults"]?.AsArray() ?? new JsonArray();
            var final = resultats.FirstOrDefault(r => (int?)r?["resultTypeID"] == 2) ?? resultats.LastOrDefault();
            string score = final != null
                ? final["pointsTeam1"]?.ToString() + " - " + final["pointsTeam2"]?.ToString()
                : HeureLocale(quand, fuseau).ToString(fr ? "HH:mm" : "h:mm tt", culture);
            string Nom(JsonNode? e) => (string?)e?["shortName"] ?? (string?)e?["teamName"] ?? "";
            lignes.Add((m["matchID"]?.ToString() ?? "",
                new[] { HeureLocale(quand, fuseau).ToString(fr ? "ddd d MMM" : "ddd MMM d", culture), Nom(m["team1"]), score, Nom(m["team2"]) },
                new[] { "", LogoAffichable((string?)m["team1"]?["teamIconUrl"], req), "", LogoAffichable((string?)m["team2"]?["teamIconUrl"], req) }));
        }
    }
    Console.WriteLine(">>>   " + lignes.Count + " lignes");
    return Results.Text(ReponseTableau(ligue,
        new[] { "Text3X", "TeamNameWithImage", "Text2X", "TeamNameWithImage" },
        fr ? new[] { "Date", "Domicile", "", "Extérieur" } : new[] { "Date", "Home", "", "Away" },
        lignes), "application/json");
});
// ===================== FIN SPORT =====================

// ===================== VOYAGE (app Bing Travel) =====================
// La une de l'accueil (js/DataProvider/CMSHomeDataProvider.js) : home2.js au format CMS (comme Actualite / Sport).
// L'app y cherche les listes "travelNewsArticles" (actus) et "TripIdeas" (idees de voyage, plus tard) et en fait
// son grand bandeau (PlatformHeroControl). Actus = rubrique "voyage" de news-sources.json.
List<string> FluxVoyage(string marche) => RubriquesDuMarche(marche)
    .Where(r => (string)r!["id"]! == "voyage").SelectMany(r => r!["feeds"]!.AsArray().Select(f => (string)f!)).ToList();
app.MapGet("/cg/v7/{marche}/Travel/home2.js", async (string marche) =>
{
    var listes = await Task.WhenAll(FluxVoyage(marche).Select(LireFlux));
    var articles = listes.SelectMany(l => l).GroupBy(a => (string)a["id"]!).Select(g => g.First())
                         .OrderByDescending(a => (string)a["date"]!).Take(15).ToList();
    var entites = new JsonArray();
    // Les 3 premiers (entityType "Hero") vont dans le grand bandeau ; l'app les RETIRE du bloc « Actualité »
    // (CmsClusterBase._checkAndExtractHeroEntity), donc les suivants sont envoyes en articles normaux.
    // Seulement les articles avec photo (le bloc les refuse sans image).
    int rang = 0;
    foreach (var a in articles.Where(a => a["image"] != null)) entites.Add(EntiteActu(a, marche, rang++ < 3));
    Console.WriteLine(">>> Voyage : accueil, " + entites.Count + " actus envoyees (" + marche + ")");
    var clusters = new JsonArray
    {
        new JsonObject
        {
            ["type"] = "EntityList", ["lastModified"] = DateBdi(DateTime.UtcNow),
            ["entityList"] = new JsonObject { ["type"] = "EntityList", ["collectionId"] = "travelNewsArticles", ["entities"] = entites }
        }
    };
    return Results.Text(new JsonObject { ["clusters"] = clusters }.ToJsonString(), "application/json");
});
// Page d'un article de Voyage : meme page que dans Actualite (resume + lien vers le journal)
app.MapGet("/article/v4/{marche}/travel/{id}", (string marche, string id) => PageArticle(marche, id));
app.MapGet("/article/v4/v2/{marche}/travel/{id}", (string marche, string id) => PageArticle(marche, id));
// Recherche de destinations (travel.services.appex.bing.com/api/autosuggest/lookup?entityType=DE&request=Paris&market=fr-fr)
// Format lu dans AppEx.Travel.Services.winmd (AzureAutoSuggestResponse) :
// {autoSuggestResults:[{display, code, entityType, rank}]}. entityType : "DE" destination, "AP" aeroport, "HC" ville hotel, "AL" compagnie.
// Destinations = pages de Wikivoyage (recherche par debut de titre) ; code = numero Wikidata (ex. Q90 = Paris).
// Aeroports / compagnies / hotels : pas encore (liste vide).
app.MapGet("/api/autosuggest/lookup", async (HttpRequest req) =>
{
    string type = req.Query["entityType"].ToString().ToUpperInvariant();
    string texte = req.Query["request"].ToString().Trim();
    string langue = req.Query["market"].ToString().Split('-')[0].ToLowerInvariant();
    if (langue != "fr" && langue != "de" && langue != "es" && langue != "it") langue = "en";
    var resultats = new JsonArray();
    if (type == "DE" && texte.Length > 0)
    {
        try
        {
            string adresse = "https://" + langue + ".wikivoyage.org/w/api.php?action=query&format=json&generator=prefixsearch&gpslimit=10&prop=pageprops&ppprop=wikibase_item&gpssearch=" + Uri.EscapeDataString(texte);
            var donnees = JsonNode.Parse(await clientFlux.GetStringAsync(adresse));
            var pages = donnees?["query"]?["pages"]?.AsObject().Select(x => x.Value).Where(x => x != null)
                .OrderBy(x => (int?)x!["index"] ?? 99).ToList() ?? new List<JsonNode?>();
            int rang = 1;
            foreach (var page in pages)
            {
                string? qid = (string?)page?["pageprops"]?["wikibase_item"];
                if (qid == null) continue;
                resultats.Add(new JsonObject { ["display"] = (string?)page!["title"] ?? "", ["code"] = qid, ["entityType"] = "DE", ["rank"] = rang++ });
            }
        }
        catch (Exception e) { Console.WriteLine(">>> Voyage : recherche Wikivoyage en erreur (" + e.Message + ")"); }
    }
    Console.WriteLine(">>> Voyage : recherche \"" + texte + "\" (" + type + ") : " + resultats.Count + " resultats");
    return Results.Text(new JsonObject { ["autoSuggestResults"] = resultats }.ToJsonString(), "application/json");
});
// Articles avec page + contenu (articleId = "pageId/contentId", CmsUtilities.generateArticleInfo)
app.MapGet("/article/v4/{marche}/travel/{page}/{id}", (string marche, string page, string id) => PageArticle(marche, id));
app.MapGet("/article/v4/v2/{marche}/travel/{page}/{id}", (string marche, string page, string id) => PageArticle(marche, id));

// Fiche d'une destination (travel.services.appex.bing.com/api/entity/lookup?keys=Destination.Q90,...&language=fr-fr&r0=300x300)
// Format lu dans AppEx.Travel.Services.winmd (EntityLookupResponse / EntityLookupResult) :
// {entities:[{type, code, language, name, displayName, city, state, stateCode, countryRegionCode, countryRegion,
//   latitude, longitude, imageUrl, entityPath, parentEntityPath, globalRegion, globalRegionName, notFound, ...}], count, error}
// type = enumeration EntityType (Destination = 1). Donnees : Wikidata (CC0) ; photo : Wikimedia Commons (P18).
var cacheWikidata = new System.Collections.Concurrent.ConcurrentDictionary<string, JsonNode?>();
async Task<Dictionary<string, JsonNode?>> EntitesWikidata(IEnumerable<string> ids, string langue)
{
    var resultat = new Dictionary<string, JsonNode?>();
    var manquants = new List<string>();
    foreach (var id in ids.Distinct())
        if (cacheWikidata.TryGetValue(langue + ":" + id, out var e)) resultat[id] = e; else manquants.Add(id);
    foreach (var paquet in manquants.Chunk(40))
    {
        string adresse = "https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=labels|claims|sitelinks&languages=" + langue + "|en&ids=" + string.Join("|", paquet);
        var donnees = JsonNode.Parse(await clientFlux.GetStringAsync(adresse));
        foreach (var id in paquet)
        {
            var e = donnees?["entities"]?[id];
            cacheWikidata[langue + ":" + id] = e?.DeepClone();
            resultat[id] = e;
        }
    }
    return resultat;
}
string NomWikidata(JsonNode? e, string langue) => (string?)e?["labels"]?[langue]?["value"] ?? (string?)e?["labels"]?["en"]?["value"] ?? "";
JsonNode? Valeur(JsonNode? e, string propriete) => e?["claims"]?[propriete]?.AsArray().FirstOrDefault()?["mainsnak"]?["datavalue"]?["value"];
// Miniature Wikimedia Commons : /thumb/{h0}/{h0h1}/{Fichier}/{largeur}px-{Fichier} (h = md5 du nom avec des _)
string MiniatureCommons(string fichier, int largeur)
{
    string nom = fichier.Replace(' ', '_');
    string h = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(nom))).ToLowerInvariant();
    string chemin = h[0] + "/" + h.Substring(0, 2) + "/" + Uri.EscapeDataString(nom);
    string vignette = largeur + "px-" + Uri.EscapeDataString(nom) + (nom.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? ".png" : "");
    return "https://upload.wikimedia.org/wikipedia/commons/thumb/" + chemin + "/" + vignette;
}
app.MapGet("/api/entity/lookup", async (HttpRequest req) =>
{
    string langue = req.Query["language"].ToString().Split('-')[0].ToLowerInvariant();
    if (langue == "") langue = "fr";
    var cles = req.Query["keys"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var entites = new JsonArray();
    var qids = cles.Select(c => c.Split('.').Last()).Where(c => System.Text.RegularExpressions.Regex.IsMatch(c, "^Q[0-9]+$")).ToList();
    Dictionary<string, JsonNode?> fiches = new(), pays = new();
    try
    {
        fiches = await EntitesWikidata(qids, langue);
        var idsPays = fiches.Values.Select(f => (string?)Valeur(f, "P17")?["id"]).Where(x => x != null).Select(x => x!).ToList();
        pays = await EntitesWikidata(idsPays, langue);
    }
    catch (Exception e) { Console.WriteLine(">>> Voyage : Wikidata en erreur (" + e.Message + ")"); }
    foreach (var cle in cles)
    {
        string code = cle.Split('.').Last();
        fiches.TryGetValue(code, out var f);
        string nom = NomWikidata(f, langue);
        var coord = Valeur(f, "P625");
        string? idPays = (string?)Valeur(f, "P17")?["id"];
        JsonNode? p = idPays != null && pays.TryGetValue(idPays, out var pp) ? pp : null;
        string? photo = (string?)Valeur(f, "P18");
        // type = enumeration EntityType : Destination 1, City 2, Airport 3, Airline 4 (d'apres le debut de la cle)
        string sorte = cle.Split('.')[0];
        int numeroType = sorte == "City" ? 2 : sorte == "Airport" ? 3 : sorte == "Airline" ? 4 : 1;
        entites.Add(new JsonObject
        {
            ["type"] = numeroType, ["code"] = code, ["language"] = req.Query["language"].ToString(),
            ["name"] = nom, ["displayName"] = nom, ["city"] = nom, ["state"] = "", ["stateCode"] = "",
            ["countryRegionCode"] = (string?)Valeur(p, "P297") ?? "", ["countryRegion"] = NomWikidata(p, langue),
            ["latitude"] = (double?)coord?["latitude"] ?? 0, ["longitude"] = (double?)coord?["longitude"] ?? 0,
            ["isMajorAirport"] = false, ["isMetroAirportCode"] = false, ["locationId"] = "", ["kayakCityId"] = "",
            ["imageUrl"] = photo != null ? MiniatureCommons(photo, 330) : "",
            ["notFound"] = f == null || nom == "", ["entityPath"] = "", ["parentEntityPath"] = "", ["globalRegion"] = 0, ["globalRegionName"] = ""
        });
    }
    Console.WriteLine(">>> Voyage : fiche " + string.Join(",", cles) + " : " + string.Join(", ", entites.Select(e => (string?)e?["name"])));
    return Results.Text(new JsonObject { ["entities"] = entites, ["count"] = entites.Count, ["error"] = false }.ToJsonString(), "application/json");
});
// Photos d'une destination (travel.images.appex.bing.com/destinations/{code}/img/{hero|thumb}.jpg) :
// la photo principale Wikidata (P18), envoyee vers la miniature Wikimedia Commons (960 px grand bandeau, 330 px vignette)
app.MapGet("/destinations/{code}/img/{nom}.jpg", async (string code, string nom) =>
{
    if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^Q[0-9]+$")) return Results.NotFound();
    try
    {
        var fiches = await EntitesWikidata(new[] { code }, "fr");
        string? photo = fiches.TryGetValue(code, out var f) ? (string?)Valeur(f, "P18") : null;
        if (photo == null) return Results.NotFound();
        return Results.Redirect(MiniatureCommons(photo, nom == "thumb" ? 330 : 960));
    }
    catch { return Results.NotFound(); }
});
// Page d'une destination (appex.bing.com/travel?a=AppExDestinationsV2.1&q=Paris&id=Q90&language=fr-fr)
// Lu dans js/DestinationDetailData.js : {BdiGeneric_BingResponse_1_0:{Responses:[{Response:"<JSON en TEXTE>"}]}}
// et dans ce JSON : Name, Latitude, Longitude, BoundingBox (4 nombres), LayoutType (1 ENUS, 2 VeryDeep, 3 ROW),
// Overview (texte d'intro), Images [{Attribution, Caption, Images:[{Url,Width,Height}]}], Attractions, Currencies...
// Texte : introduction de la page Wikivoyage (CC BY-SA, citee) ; photo : Wikimedia Commons ; position : Wikidata.
app.MapGet("/travel", async (HttpRequest req) =>
{
    if (req.Query["a"].ToString() != "AppExDestinationsV2.1") { Console.WriteLine(">>> Voyage : demande /travel inconnue (" + req.Query["a"] + ")"); return Results.Ok(); }
    string code = req.Query["id"].ToString();
    string langue = req.Query["language"].ToString().Split('-')[0].ToLowerInvariant();
    if (langue == "") langue = "fr";
    if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^Q[0-9]+$")) return Results.NotFound();
    JsonNode? f = null;
    try { f = (await EntitesWikidata(new[] { code }, langue)).GetValueOrDefault(code); } catch (Exception e) { Console.WriteLine(">>> Voyage : Wikidata en erreur (" + e.Message + ")"); }
    string nom = NomWikidata(f, langue);
    if (nom == "") nom = req.Query["q"].ToString();
    var coord = Valeur(f, "P625");
    double la = (double?)coord?["latitude"] ?? 0, lo = (double?)coord?["longitude"] ?? 0;
    // introduction Wikivoyage (dans la langue de l'app, sinon en anglais)
    string intro = "";
    foreach (var l in new[] { langue, "en" }.Distinct())
    {
        string? titre = (string?)f?["sitelinks"]?[l + "wikivoyage"]?["title"];
        if (titre == null) continue;
        try
        {
            var page = JsonNode.Parse(await clientFlux.GetStringAsync("https://" + l + ".wikivoyage.org/w/api.php?action=query&format=json&prop=extracts&exintro=1&explaintext=1&redirects=1&titles=" + Uri.EscapeDataString(titre)));
            intro = page?["query"]?["pages"]?.AsObject().Select(x => (string?)x.Value?["extract"]).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? "";
            if (intro != "") { intro += "\n\n" + (l == "fr" ? "Source : Wikivoyage (CC BY-SA)" : "Source: Wikivoyage (CC BY-SA)"); break; }
        }
        catch (Exception e) { Console.WriteLine(">>> Voyage : Wikivoyage en erreur (" + e.Message + ")"); }
    }
    var images = new JsonArray();
    string? photo = (string?)Valeur(f, "P18");
    if (photo != null)
        images.Add(new JsonObject
        {
            ["Attribution"] = "Wikimedia Commons", ["Caption"] = nom,
            ["Images"] = new JsonArray
            {
                new JsonObject { ["Url"] = MiniatureCommons(photo, 330), ["Width"] = 330, ["Height"] = 220 },
                new JsonObject { ["Url"] = MiniatureCommons(photo, 960), ["Width"] = 960, ["Height"] = 640 }
            }
        });
    var fiche = new JsonObject
    {
        ["Name"] = nom, ["Latitude"] = la, ["Longitude"] = lo,
        ["BoundingBox"] = new JsonArray(la - 0.15, lo - 0.25, la + 0.15, lo + 0.25),
        ["LayoutType"] = 2, ["Overview"] = intro, ["Images"] = images
    };
    Console.WriteLine(">>> Voyage : page de " + nom + " (" + code + "), intro " + intro.Length + " caracteres, " + images.Count + " photo(s)");
    // Le C# (AppExResponseValidator.IsValidAppExResponse) compare le TEXTE exact du debut et de la fin :
    // {"BdiGeneric_BingResponse_1_0":{"AppNS":"AppEx","Responses":[{"Response":"...."}]}} (AppNS obligatoire, sans espaces)
    string texte = "{\"BdiGeneric_BingResponse_1_0\":{\"AppNS\":\"AppEx\",\"Responses\":[{\"Response\":"
                 + JsonSerializer.Serialize(fiche.ToJsonString()) + "}]}}";
    return Results.Text(texte, "application/json");
});
// Legende de la grande photo (DestinationsHeroInfo) : {HeroAttribution, HeroCaption}
app.MapGet("/destinations/{code}/img/info.json", async (string code) =>
{
    string nom = "";
    if (System.Text.RegularExpressions.Regex.IsMatch(code, "^Q[0-9]+$"))
        try { nom = NomWikidata((await EntitesWikidata(new[] { code }, "fr")).GetValueOrDefault(code), "fr"); } catch { }
    return Results.Text(new JsonObject { ["HeroAttribution"] = "Wikimedia Commons", ["HeroCaption"] = nom }.ToJsonString(), "application/json");
});
// ===================== FIN VOYAGE =====================

// Tuile transparente de 256 x 256 pixels (calque des noms en attendant mieux)
byte[] tuileVide = Png(256, 256, new byte[256 * 256 * 4]);
app.MapGet("/retiled/tuile-vide.png", () => Results.File(tuileVide, "image/png"));

app.MapFallback(() =>
{
    Console.WriteLine(">>> Demande inconnue, on repond 200 vide");
    return Results.Ok();
});

// Recherche de Sport : au demarrage, l'app telecharge la liste des equipes (et joueurs) de chaque ligue
// (AllLeaguesV1.svc/Roster/?leagues=fran,epl,...&type=Team|Player) puis cherche elle-meme dedans.
// Reponse : un resultat SDI par ligue, Response = LeagueRosterSchema {Teams:[{Id, GlobalId, FullName, Name, ImageUrl, Players:[...]}], HashCode}
// Les equipes viennent des memes sources que les classements (deja en cache).
async Task<JsonArray> EquipesDeLaLigue(string ligue, bool avecJoueurs, HttpRequest req)
{
    var equipes = new JsonArray();
    JsonObject Equipe(string id, string complet, string court, string image) => new JsonObject
    {
        ["Id"] = id, ["GlobalId"] = ligue + "_" + id, ["FullName"] = complet, ["Name"] = court, ["ImageUrl"] = image, ["Players"] = new JsonArray()
    };
    if (codesFootballData.TryGetValue(ligue, out var code))
    {
        var donnees = await DemanderFootballData("competitions/" + code + "/standings");
        var vus = new HashSet<string>();
        foreach (var groupe in donnees?["standings"]?.AsArray() ?? new JsonArray())
            foreach (var ligne in groupe?["table"]?.AsArray() ?? new JsonArray())
            {
                var e = ligne?["team"];
                string id = e?["id"]?.ToString() ?? "";
                if (id == "" || !vus.Add(id)) continue;
                // le sigle (PSG, OM...) sert aussi de nom court quand le nom est long
                equipes.Add(Equipe(id, (string?)e?["name"] ?? "", (string?)e?["shortName"] ?? (string?)e?["tla"] ?? "", (string?)e?["crest"] ?? ""));
            }
    }
    else if (codesOpenLiga.TryGetValue(ligue, out var codeOL))
    {
        var table = await DemanderOpenLiga("getbltable/" + codeOL + "/" + SaisonOpenLiga());
        foreach (var e in table?.AsArray() ?? new JsonArray())
            if (e != null) equipes.Add(Equipe(e["teamInfoId"]?.ToString() ?? "", (string?)e["teamName"] ?? "", (string?)e["shortName"] ?? "", LogoAffichable((string?)e["teamIconUrl"], req)));
    }
    else if (ligue == "nba" || ligue == "nfl")
    {
        var vus = new HashSet<string>();
        // d'abord la liste des equipes, sinon celles vues dans les matchs
        var sources = (equipesBdl.TryGetValue(ligue, out var eqs) ? eqs : new List<JsonNode>()).Select(e => (JsonNode?)e)
            .Concat((matchsBdl.TryGetValue(ligue, out var liste) ? liste : new List<JsonNode>()).SelectMany(m => new[] { m["home_team"], m["visitor_team"] }));
        foreach (var e in sources)
            {
                string id = e?["id"]?.ToString() ?? "";
                if (id == "" || !vus.Add(id)) continue;
                equipes.Add(Equipe(id, (string?)e?["full_name"] ?? "", (string?)e?["name"] ?? "", ""));
            }
    }
    else if (ligue == "formulaone")
    {
        // ecuries = equipes, pilotes = joueurs
        var donnees = await DemanderJolpica("current/driverStandings.json");
        var parEcurie = new Dictionary<string, JsonObject>();
        foreach (var d in donnees?["MRData"]?["StandingsTable"]?["StandingsLists"]?.AsArray().FirstOrDefault()?["DriverStandings"]?.AsArray() ?? new JsonArray())
        {
            var c = d?["Constructors"]?.AsArray().FirstOrDefault();
            string idC = (string?)c?["constructorId"] ?? "";
            if (idC == "") continue;
            if (!parEcurie.TryGetValue(idC, out var ecurie)) { ecurie = Equipe(idC, (string?)c?["name"] ?? "", (string?)c?["name"] ?? "", ""); parEcurie[idC] = ecurie; equipes.Add(ecurie); }
            if (!avecJoueurs) continue;
            var p = d?["Driver"];
            ((JsonArray)ecurie["Players"]!).Add(new JsonObject
            {
                ["Id"] = (string?)p?["driverId"] ?? "", ["GlobalId"] = "formulaone_" + (string?)p?["driverId"],
                ["Name"] = ((string?)p?["givenName"] + " " + (string?)p?["familyName"]).Trim(), ["LastName"] = (string?)p?["familyName"] ?? "", ["ImageUrl"] = ""
            });
        }
    }
    return equipes;
}
app.MapGet("/AllLeaguesV1.svc/Roster/", async (HttpRequest req) =>
{
    var ligues = req.Query["leagues"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries);
    bool avecJoueurs = req.Query["type"].ToString().Equals("Player", StringComparison.OrdinalIgnoreCase);
    string maintenant = DateTime.UtcNow.ToString("o");
    var resultats = new JsonArray();
    int total = 0;
    foreach (var ligue in ligues)
    {
        JsonArray equipes;
        try { equipes = await EquipesDeLaLigue(ligue, avecJoueurs, req); }
        catch (Exception e) { Console.WriteLine(">>>   Roster " + ligue + " : erreur " + e.Message); equipes = new JsonArray(); }
        total += equipes.Count;
        resultats.Add(new JsonObject
        {
            ["__type"] = "SdiScenarioResponse:#Microsoft.AppEx.Sports.Schemas.Sdi",
            ["ServiceName"] = "AllLeaguesV1", ["ScenarioName"] = "Roster", ["HashCode"] = "1", ["TimeStamp"] = maintenant, ["League"] = ligue,
            ["Response"] = new JsonObject
            {
                ["__type"] = "LeagueRosterSchema:#Microsoft.AppEx.Sports.Schemas.League",
                ["Teams"] = equipes, ["HashCode"] = 1
            }
        });
    }
    Console.WriteLine(">>> Sport : recherche, " + total + " equipes envoyees (" + ligues.Length + " ligues, type " + req.Query["type"] + ")");
    return Results.Text(new JsonObject { ["TimeStamp"] = maintenant, ["Results"] = resultats }.ToJsonString(), "application/json");
});

// Page d'une equipe (ex. PSG = TeamV1.svc/PageData/fran/524/) : meme principe que la page de ligue (PageSchema),
// mais le C# attend ScenarioName "GetTeamPageData" et EntityType "Team". Blocs : actus de l'equipe, ses matchs,
// le classement de sa ligue. Pour la F1, "equipe" = ecurie : calendrier de la saison + classement des pilotes.
app.MapGet("/TeamV1.svc/PageData/{ligue}/{equipe}/", async (string ligue, string equipe, HttpRequest req) =>
{
    bool fr = req.Query["mkt"].ToString().ToLower().StartsWith("fr");
    var info = liguesSport.FirstOrDefault(l => l.Nom == ligue);
    JsonNode? fiche = null;
    try { fiche = (await EquipesDeLaLigue(ligue, false, req)).FirstOrDefault(e => (string?)e?["Id"] == equipe); } catch { }
    string complet = (string?)fiche?["FullName"] ?? equipe, court = (string?)fiche?["Name"] ?? complet;
    Console.WriteLine(">>> Sport : page de l'equipe " + complet + " (" + ligue + "/" + equipe + ")");
    // actus : nom court ou nom complet sans "FC", "AC"... (separes par "|", voir ActusSport)
    string sansSigle = System.Text.RegularExpressions.Regex.Replace(complet, @"\b(FC|AC|AS|SC|CF|SSC|OGC|RC|SL|VfB|VfL|TSG)\b", "").Trim();
    var actus = BlocSport("TeamNews", "news", fr ? "Actualités" : "News");
    actus["ConfigOptions"] = new JsonArray
    {
        new JsonObject { ["Key"] = "NewsQueryType", ["Value"] = "bingquery" },
        new JsonObject { ["Key"] = "NewsQuery", ["Value"] = string.Join("|", new[] { court, sansSigle }.Where(x => x.Length > 1).Distinct()) }
    };
    JsonObject BlocListe(string id, string titre, string adresse)
    {
        var b = BlocSport("ListCluster", id, titre);
        b["RequestEndpoint"] = adresse;
        return b;
    }
    var blocs = new JsonArray { actus };
    if (codesFootballData.ContainsKey(ligue) || codesOpenLiga.ContainsKey(ligue) || ligue == "formulaone" || ligue == "nba" || ligue == "nfl")
    {
        blocs.Add(BlocListe("schedule", fr ? "Calendrier" : "Schedule", "retiled/sports/calendrier/" + ligue + (ligue == "formulaone" ? "" : "/" + equipe)));
        blocs.Add(BlocListe("standings", fr ? "Classement" : "Standings", "retiled/sports/classement/" + ligue));
    }
    string maintenant = DateTime.UtcNow.ToString("o");
    var reponse = new JsonObject
    {
        ["TimeStamp"] = maintenant,
        ["Results"] = new JsonArray
        {
            new JsonObject
            {
                ["__type"] = "SdiScenarioResponse:#Microsoft.AppEx.Sports.Schemas.Sdi",
                ["ServiceName"] = "TeamV1", ["ScenarioName"] = "GetTeamPageData",
                ["HashCode"] = "1", ["TimeStamp"] = maintenant, ["League"] = ligue,
                ["Response"] = new JsonObject
                {
                    ["__type"] = "PageSchema:#Microsoft.AppEx.Sports.Schemas.Common",
                    ["Title"] = complet, ["Status"] = "success", ["SportsType"] = info.Sport ?? "", ["InstId"] = "",
                    ["EntityData"] = new JsonObject { ["EntityType"] = "Team", ["EntityId"] = equipe, ["EntityDisplayName"] = complet },
                    ["Clusters"] = blocs
                }
            }
        }
    };
    return Results.Text(reponse.ToJsonString(), "application/json");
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
    return await VignettePour(lat, lon, unit, ville, francais);
}

// Fabrique la vignette dynamique (XML) d'un lieu : sert aux villes et aux stations de ski
static async Task<IResult> VignettePour(string lat, string lon, string unit, string ville, bool francais)
{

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
    // Titre en gros caracteres : "9° Chécy" tient, mais "-1° Super-Besse" serait coupe.
    // Si c'est trop long, on garde seulement la temperature en gros et le nom passe sur la ligne suivante.
    bool nomLong = (temp + " " + ville).Length > 11;
    string titre = nomLong ? temp : temp + " " + ville;
    // Vignette large (310x150) : un titre + 4 lignes possibles
    string lignesLarge = nomLong
        ? "<text id=\"2\">" + E(ville) + "</text><text id=\"3\">" + E(texte) + "</text><text id=\"4\">" + E(mini + " / " + maxi) + "</text>"
        : "<text id=\"2\">" + E(texte) + "</text><text id=\"3\">" + E(mini + " / " + maxi) + "</text>";
    string xml =
        "<tile><visual version=\"2\">"
      + "<binding template=\"TileSquare150x150PeekImageAndText01\" fallback=\"TileSquarePeekImageAndText01\">"
      + "<image id=\"1\" src=\"" + img + "\"/>"
      + "<text id=\"1\">" + E(temp) + "</text><text id=\"2\">" + E(ville) + "</text>"
      + "<text id=\"3\">" + E(texte) + "</text><text id=\"4\">" + E(mini + " / " + maxi) + "</text></binding>"
      + "<binding template=\"TileWide310x150SmallImageAndText02\" fallback=\"TileWideSmallImageAndText02\">"
      + "<image id=\"1\" src=\"" + img + "\"/>"
      + "<text id=\"1\">" + E(titre) + "</text>" + lignesLarge + "</binding>"
      + "<binding template=\"TileSquare310x310SmallImageAndText01\">"
      + "<image id=\"1\" src=\"" + img + "\"/>"
      // La grande vignette n'a qu'un texte sous le titre (sur 4 lignes max) : on y met le nom + le temps
      + "<text id=\"1\">" + E(titre) + "</text><text id=\"2\">" + E(nomLong ? ville + " · " + texte + " · " + mini + " / " + maxi : texte) + "</text>"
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

// Distance entre deux points du globe, en kilometres (formule de haversine)
static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
{
    double r = Math.PI / 180;
    double a = Math.Pow(Math.Sin((lat2 - lat1) * r / 2), 2)
             + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Pow(Math.Sin((lon2 - lon1) * r / 2), 2);
    return Math.Round(6371 * 2 * Math.Asin(Math.Sqrt(a)));
}

// Lit un PNG (8 bits par couleur), rend transparents les pixels presque noirs, puis le reecrit avec Png().
// Renvoie null si le format n'est pas pris en charge (on garde alors l'image d'origine).
static byte[]? NoirEnTransparent(byte[] fichier)
{
    try
    {
        int pos = 8, largeur = 0, hauteur = 0, profondeur = 0, typeCouleur = 0;
        byte[] palette = Array.Empty<byte>(), transparencePalette = Array.Empty<byte>();
        using var donnees = new MemoryStream();
        while (pos + 8 <= fichier.Length)
        {
            int taille = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(fichier.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(fichier, pos + 4, 4);
            var corps = fichier.AsSpan(pos + 8, taille);
            if (type == "IHDR")
            {
                largeur = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(corps);
                hauteur = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(corps.Slice(4));
                profondeur = corps[8]; typeCouleur = corps[9];
                if (corps[12] != 0) return null; // image entrelacee : pas prise en charge
            }
            else if (type == "PLTE") palette = corps.ToArray();
            else if (type == "tRNS") transparencePalette = corps.ToArray();
            else if (type == "IDAT") donnees.Write(corps);
            else if (type == "IEND") break;
            pos += 12 + taille;
        }
        int canaux = typeCouleur switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (canaux == 0) return null;
        // 8 bits par couleur ; ou palette de 1, 2 ou 4 bits par pixel (plusieurs pixels par octet)
        if (!(profondeur == 8 || (typeCouleur == 3 && (profondeur == 1 || profondeur == 2 || profondeur == 4)))) return null;

        // Decompression (zlib) puis annulation des "filtres" PNG ligne par ligne
        donnees.Position = 0;
        using var z = new System.IO.Compression.ZLibStream(donnees, System.IO.Compression.CompressionMode.Decompress);
        using var brut = new MemoryStream();
        z.CopyTo(brut);
        byte[] b = brut.ToArray();
        int ligne = (largeur * canaux * profondeur + 7) / 8;     // octets par ligne
        int bpp = Math.Max(1, canaux * profondeur / 8);          // octets par pixel (pour les filtres)
        var pixels = new byte[hauteur * ligne];
        for (int y = 0; y < hauteur; y++)
        {
            byte filtre = b[y * (ligne + 1)];
            for (int x = 0; x < ligne; x++)
            {
                int v = b[y * (ligne + 1) + 1 + x];
                int a = x >= bpp ? pixels[y * ligne + x - bpp] : 0;                    // pixel de gauche
                int h = y > 0 ? pixels[(y - 1) * ligne + x] : 0;                       // pixel du dessus
                int c = (x >= bpp && y > 0) ? pixels[(y - 1) * ligne + x - bpp] : 0;   // en haut a gauche
                int ajout = filtre switch
                {
                    1 => a, 2 => h, 3 => (a + h) / 2,
                    4 => Paeth(a, h, c),
                    _ => 0
                };
                pixels[y * ligne + x] = (byte)(v + ajout);
            }
        }

        // Palette de moins de 8 bits : on "deplie" les pixels (un octet par pixel)
        if (profondeur < 8)
        {
            var deplie = new byte[largeur * hauteur];
            int parOctet = 8 / profondeur, masque = (1 << profondeur) - 1;
            for (int y = 0; y < hauteur; y++)
                for (int x = 0; x < largeur; x++)
                {
                    int octet = pixels[y * ligne + x / parOctet];
                    int decalage = 8 - profondeur * (x % parOctet + 1);
                    deplie[y * largeur + x] = (byte)((octet >> decalage) & masque);
                }
            pixels = deplie;
        }

        // Conversion en RGBA, noir -> transparent
        var rgba = new byte[largeur * hauteur * 4];
        for (int i = 0; i < largeur * hauteur; i++)
        {
            byte r, g, bl, al = 255;
            switch (typeCouleur)
            {
                case 0: r = g = bl = pixels[i]; break;
                case 4: r = g = bl = pixels[i * 2]; al = pixels[i * 2 + 1]; break;
                case 2: r = pixels[i * 3]; g = pixels[i * 3 + 1]; bl = pixels[i * 3 + 2]; break;
                case 3:
                    int k = pixels[i];
                    r = palette[k * 3]; g = palette[k * 3 + 1]; bl = palette[k * 3 + 2];
                    if (k < transparencePalette.Length) al = transparencePalette[k];
                    break;
                default: r = pixels[i * 4]; g = pixels[i * 4 + 1]; bl = pixels[i * 4 + 2]; al = pixels[i * 4 + 3]; break;
            }
            if (r < 6 && g < 6 && bl < 6) al = 0;
            rgba[i * 4] = r; rgba[i * 4 + 1] = g; rgba[i * 4 + 2] = bl; rgba[i * 4 + 3] = al;
        }
        return Png(largeur, hauteur, rgba);
    }
    catch { return null; }
}

// Filtre "Paeth" du format PNG : choisit le voisin le plus proche de (gauche + dessus - haut-gauche)
static int Paeth(int a, int b, int c)
{
    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
    if (pa <= pb && pa <= pc) return a;
    return pb <= pc ? b : c;
}
