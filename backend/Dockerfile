# Consultorio.Api — imagen para Render (Web Service tipo Docker).
# Contexto de build: la carpeta backend/ (en Render: Root Directory = backend).

# ---------- Build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Primero solo el .csproj: la restauración de paquetes queda en caché mientras no cambien las dependencias
COPY Consultorio.Api/Consultorio.Api.csproj Consultorio.Api/
RUN dotnet restore Consultorio.Api/Consultorio.Api.csproj

COPY Consultorio.Api/ Consultorio.Api/
RUN dotnet publish Consultorio.Api/Consultorio.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---------- Runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# ASPNETCORE_FORWARDEDHEADERS_ENABLED: Render termina HTTPS en su proxy; con esto la API toma el
# esquema https de X-Forwarded-Proto.
# Proxy__EncabezadoIp: de ahí sale la IP real del cliente (ver Infrastructure/IpCliente.cs).
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    Proxy__EncabezadoIp=CF-Connecting-IP \
    DOTNET_RUNNING_IN_CONTAINER=true \
    PORT=10000

COPY --from=build /app/publish .

# Usuario sin privilegios incluido en la imagen oficial
USER app

EXPOSE 10000

# Render define PORT al iniciar el contenedor; la API escucha en ese puerto (10000 por defecto)
ENTRYPOINT ["sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT} exec dotnet Consultorio.Api.dll"]
