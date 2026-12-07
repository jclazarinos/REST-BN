# syntax=docker/dockerfile:1
# Imagen de la API. Multi-stage: compila con el SDK, ejecuta con el runtime (imagen pequeña).

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 1) Solo los archivos de proyecto → la capa de restore se cachea mientras no cambien dependencias.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/RestSistem.Domain/RestSistem.Domain.csproj src/RestSistem.Domain/
COPY src/RestSistem.Application/RestSistem.Application.csproj src/RestSistem.Application/
COPY src/RestSistem.Infrastructure/RestSistem.Infrastructure.csproj src/RestSistem.Infrastructure/
COPY src/RestSistem.Api/RestSistem.Api.csproj src/RestSistem.Api/
RUN dotnet restore src/RestSistem.Api/RestSistem.Api.csproj

# 2) El código fuente.
COPY src/ src/
RUN dotnet publish src/RestSistem.Api/RestSistem.Api.csproj -c Release -o /app/publish --no-restore

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Usuario sin privilegios (incluido en las imágenes oficiales de .NET).
USER $APP_UID

ENTRYPOINT ["dotnet", "RestSistem.Api.dll"]
