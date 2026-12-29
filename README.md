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
| **Live tiles** | News, Weather and the other built-in apps working again | 🔨 Next |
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

The ReTiled server (`server/ReTiledServer`) brings the built-in Weather app back to life with free and open data. Thanks to:

| Source | Used for | License / terms |
|---|---|---|
| [Open-Meteo](https://open-meteo.com) | Forecasts, current weather, hourly data, temperature, precipitation and cloud maps, snow | [CC BY 4.0](https://open-meteo.com/en/license) |
| [NASA GIBS](https://www.earthdata.nasa.gov/engage/open-data-services-software/earthdata-developer-portal/gibs-api) | Satellite map (VIIRS / MODIS true color) | No restrictions (open data) |
| [NOAA / National Weather Service](https://www.weather.gov) | Radar map (MRMS reflectivity, United States only) | Public domain |
| [OpenStreetMap](https://www.openstreetmap.org/copyright) | Ski resorts (names, locations, websites) and their country | [ODbL](https://opendatacommons.org/licenses/odbl/) — © OpenStreetMap contributors |

We acknowledge the use of imagery provided by services from NASA's Global Imagery Browse Services (GIBS), part of NASA's Earth Science Data and Information System (ESDIS).

Radar images come from NOAA but are processed by ReTiled (resized and re-encoded). They are not an official NOAA or NWS product and must not be used for safety decisions.

The weather background photos have their own credits in [`server/ReTiledServer/Backgrounds/CREDITS.md`](server/ReTiledServer/Backgrounds/CREDITS.md).

---

Made by [Microdows](https://github.com/microdows) 💙
