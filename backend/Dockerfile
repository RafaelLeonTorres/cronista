# Imágenes del backend: la API y el trabajador salen de este mismo Dockerfile (docker-compose.yml elige con `target`).
# Se compila con el SDK de .NET 11 y corre sobre la imagen de ASP.NET Core 11.
# El contexto de construcción es la raíz del repositorio (docker-compose.yml lo fija así) por global.json.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Primero solo lo que decide el restore: mientras no cambien los paquetes, Docker reutiliza esta capa.
COPY global.json ./
COPY backend/Directory.Build.props backend/
COPY backend/src/Cronista.Core/Cronista.Core.csproj backend/src/Cronista.Core/
COPY backend/src/Cronista.Datos/Cronista.Datos.csproj backend/src/Cronista.Datos/
COPY backend/src/Cronista.Api/Cronista.Api.csproj backend/src/Cronista.Api/
COPY backend/src/Cronista.Trabajador/Cronista.Trabajador.csproj backend/src/Cronista.Trabajador/
RUN dotnet restore backend/src/Cronista.Api/Cronista.Api.csproj \
    && dotnet restore backend/src/Cronista.Trabajador/Cronista.Trabajador.csproj

COPY backend/src/ backend/src/
RUN dotnet publish backend/src/Cronista.Api/Cronista.Api.csproj -c Release -o /app/api --no-restore -p:UseAppHost=false \
    && dotnet publish backend/src/Cronista.Trabajador/Cronista.Trabajador.csproj -c Release -o /app/trabajador --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base

# curl lo usan los healthchecks de docker-compose.yml; tzdata, las zonas horarias de las expresiones cron (America/Mexico_City, Europe/Madrid...): sin ella .NET no las encuentra en Linux.
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends curl tzdata \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

# Usuario sin privilegios que traen las imágenes de .NET.
USER $APP_UID
EXPOSE 8080

# La API del panel: no ejecuta nada, solo lee y escribe en la base y avisa de los cambios.
FROM base AS api
COPY --from=build /app/api .
ENTRYPOINT ["dotnet", "Cronista.Api.dll"]

# El trabajador: planifica, corre las ejecuciones y recupera las que perdieron a su dueño. Se pueden correr varios.
FROM base AS trabajador
COPY --from=build /app/trabajador .
ENTRYPOINT ["dotnet", "Cronista.Trabajador.dll"]
