# ReTiledServer in Docker (Prodesk). Build: docker build -t retiledserver .
# 1) Build with the .NET 10 SDK
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ReTiledServer.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app

# 2) Run with the small ASP.NET runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Data files read from the working directory
COPY news-sources.json WorldCities.json ./
COPY Backgrounds ./Backgrounds
# api-keys.json is NOT in the image: mount it at run time (-v .../api-keys.json:/app/api-keys.json:ro)
EXPOSE 5232
ENTRYPOINT ["dotnet", "ReTiledServer.dll"]
