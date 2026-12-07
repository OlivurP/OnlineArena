# Fælles multi-stage Dockerfile. Vælg service med build-arg: --build-arg SERVICE=AuthService
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG SERVICE
WORKDIR /src
COPY Directory.Build.props ./
COPY services/Shared/Shared/Shared.csproj services/Shared/Shared/
COPY services/${SERVICE}/${SERVICE}/${SERVICE}.csproj services/${SERVICE}/${SERVICE}/
RUN dotnet restore services/${SERVICE}/${SERVICE}/${SERVICE}.csproj
COPY services/Shared/Shared/ services/Shared/Shared/
COPY services/${SERVICE}/${SERVICE}/ services/${SERVICE}/${SERVICE}/
RUN dotnet publish services/${SERVICE}/${SERVICE}/${SERVICE}.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
ARG SERVICE
ENV SERVICE_DLL=${SERVICE}.dll
WORKDIR /app
# curl bruges af Docker Compose health checks
RUN apt-get update \
 && apt-get install --yes --no-install-recommends curl \
 && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet \"$SERVICE_DLL\""]
