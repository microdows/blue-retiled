# Microdows Blue: ReTiled

**Same Soul. ReTiled.**

Bringing Windows 8.1 back to life: updates, apps and more.

> 🚧 **Work in progress:** there is nothing to install yet.

## What is it?

Microsoft ended support for Windows 8.1 on January 10, 2023. Its live tiles, Store and built-in apps have been left behind.

Microdows Blue: ReTiled aims to make it enjoyable again, one module at a time. The first versions will install existing community tools, then my own code will gradually take over.

## Roadmap

| Module | Goal | Status |
|---|---|---|
| **Update** | Brings updates back to the built-in Windows Update panel, including my own signed updates | ✅ Done |
| **Security** | Modern TLS, system hardening and a monthly watch on new vulnerabilities | ✅ Done |
| **Live tiles** | The built-in Bing apps and their live tiles working again: Weather ✅, News ✅, Sports, Finance, Food & Drink, Health & Fitness, Travel | 🔨 In progress |
| **Store** | A new home for Windows 8.1 apps | 📋 Planned |
| **Browser** | Supermium as the default browser, replacing Internet Explorer and the old Edge | 📋 Planned |
| **Compatibility** | Help apps that refuse to run on 8.1 | 💡 Idea |

## Principles

- **Your choice:** every module is optional.
- **Reversible:** everything that gets installed can be removed.
- **Verified:** downloads are checked with SHA-256 before they run.
- **Clean:** no Microsoft files are hosted in this repository.

## Project structure

```
src/     Source code
tests/   Small test scripts
docs/    Notes and documentation
```

## Safety

Windows 8.1 no longer gets regular security updates, and this project cannot replace them. Please try it in a virtual machine first, and avoid using it for sensitive accounts.

## Credits

Projects that inspire this one, or that early versions plan to rely on:

- [Legacy Update](https://legacyupdate.net)
- [Supermium](https://github.com/win32ss/supermium)

## License

The code in this repository is released under the [MIT License](LICENSE). Third-party tools keep their own licenses.

## Disclaimer

This is an independent fan project. It is not affiliated with, endorsed by or sponsored by Microsoft. Windows is a trademark of Microsoft Corporation.

## Data sources

The ReTiled server (`server/ReTiledServer`) brings the built-in Weather, News and Sports apps back to life with free and open data. Thanks to:

| Source | Used for | License / terms |
|---|---|---|
| [Open-Meteo](https://open-meteo.com) | Forecasts, current weather, hourly data, temperature, precipitation and cloud maps, snow | [CC BY 4.0](https://open-meteo.com/en/license) |
| [NASA GIBS](https://www.earthdata.nasa.gov/engage/open-data-services-software/earthdata-developer-portal/gibs-api) | Satellite map (VIIRS / MODIS true color) | No restrictions (open data) |
| [NOAA / National Weather Service](https://www.weather.gov) | Radar map (MRMS reflectivity, United States only) | Public domain |
| [OpenStreetMap](https://www.openstreetmap.org/copyright) | Ski resorts (names, locations, websites) and their country | [ODbL](https://opendatacommons.org/licenses/odbl/) — © OpenStreetMap contributors |
| [football-data.org](https://www.football-data.org) | Football schedules, scores and standings (Ligue 1, Premier League, LaLiga, Serie A, Champions League) | Free tier (non-commercial use) |
| [OpenLigaDB](https://www.openligadb.de) | Bundesliga schedules, scores and standings | [ODbL](https://opendatacommons.org/licenses/odbl/) — © OpenLigaDB contributors |
| [Jolpica F1](https://github.com/jolpica/jolpica-f1) | Formula 1 calendar, race winners and driver standings | [Terms of use](https://github.com/jolpica/jolpica-f1/blob/main/TERMS.md) |
| [BALLDONTLIE](https://www.balldontlie.io) | NBA and NFL games and scores (standings are computed by ReTiled from the results) | Free tier |

We acknowledge the use of imagery provided by services from NASA's Global Imagery Browse Services (GIBS), part of NASA's Earth Science Data and Information System (ESDIS).

Radar images come from NOAA but are processed by ReTiled (resized and re-encoded). They are not an official NOAA or NWS product and must not be used for safety decisions.

**News:** headlines come from the public RSS feeds of each publisher, listed per country in [`server/ReTiledServer/news-sources.json`](server/ReTiledServer/news-sources.json) (for example Le Monde, 20 Minutes, France 24, Blog du Modérateur, Numerama, Frandroid, NPR, The Verge and BBC News). ReTiled only shows what the feed already provides — the title, a short summary, the date and the feed's own picture, loaded directly from the publisher's website — and always links to the original article. Full articles are never copied. All content and trademarks belong to their respective publishers.

**Sports:** news come from the sport section of the same RSS feeds. Club logos are loaded from football-data.org and Wikimedia (through the ReTiled server). All team names, logos and trademarks belong to their respective owners.

**Known limitations (News)**, to be fixed in a later update:

- The **Video** section is empty for now: the original MSN videos are gone, and there is no free video source that can be played inside the app yet.
- **20 Minutes** works on the home page, but its page in **Sources** cannot load, because the app reads this feed directly and the publisher refuses Windows 8.1's older connection.
- Search only looks through the articles already loaded from the RSS feeds, not the whole web. Search suggestions still come from Bing.

The weather background photos have their own credits in [`server/ReTiledServer/Backgrounds/CREDITS.md`](server/ReTiledServer/Backgrounds/CREDITS.md).

---

Made by [Microdows](https://github.com/microdows) 💙
