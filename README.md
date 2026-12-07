# Online Arena – prototype til eksamensprojekt (USS & Systemintegration)

Et simpelt multiplayerspil, hvor spillerne samler mønter (`$`) i en 2D-arena. Spillet er bevidst simpelt,
fordi investorerne interesserer sig for **infrastrukturen**. Prototypen viser skalering, robusthed,
messaging, authentication og CI/CD i en microservice-arkitektur bygget i .NET 11.

## Arkitektur

```mermaid
flowchart LR
    Client[GameClient<br/>konsol] -- HTTP/REST --> GW[ApiGateway<br/>YARP + rate limiting]
    Client <-- UDP<br/>input / snapshots --> GS1[GameServer 1]
    Client <-- UDP --> GS2[GameServer 2]
    GW --> Auth[AuthService<br/>JWT + refresh]
    GW --> MM[MatchmakingService<br/>kø + server registry]
    GW --> Stats[StatsService<br/>leaderboard]
    Auth --> DB[(Microsoft SQL Server)]
    MM --> DB
    Stats --> DB
    GS1 -- register/heartbeat<br/>API key + Polly --> MM
    MM -- health checks --> GS1
    MM -- health checks --> GS2
    GS1 -- MatchStarted/MatchEnded --> MQ[(RabbitMQ<br/>topic exchange)]
    GS2 --> MQ
    MQ -- stats.match-ended --> Stats
    MQ -- matchmaking.match-ended --> MM
```

| Service | Ansvar | Kommunikation | Skalering |
|---|---|---|---|
| **ApiGateway** | Én indgang, routing, rate limiting, correlation id | REST (YARP) | X-akse (stateless) |
| **AuthService** | Registrering, login, JWT, refresh-token-rotation | REST + SQL Server | X-akse (delt DB) |
| **MatchmakingService** | Kø, server-registry, health-check-invoker, allokering | REST + events + SQL Server | Y-akse; Z-akse pr. region |
| **GameServer** | Autoritativ simulation, 20 Hz tickrate | UDP + events | X-akse: flere instanser = flere matches |
| **StatsService** | Read model / leaderboard ud fra events | RabbitMQ-consumer + REST | Uafhængig af spillets drift |
| **GameClient** | Prediction, reconciliation og interpolation | REST + UDP | – |

## Kør hele systemet (Docker)

```bash
cp .env.example .env            # valgfrit – ellers bruges udviklings-defaults
docker compose up --build
```

Microsoft SQL Server gemmer brugere, refresh-token-hashes, statistik og matchhistorik i volumen `sqlserver-data`.
Data overlever genstart og `docker compose down`, men **ikke** `docker compose down -v`.
Tabeller og databasen oprettes ved servicernes opstart; databaseadgang er nødvendig for readiness.
Eksisterende in-memory-data eller data fra den tidligere PostgreSQL-version migreres ikke automatisk.
`SQLSERVER_PASSWORD` skal opfylde SQL Servers adgangskodekrav og sættes før volumen oprettes;
ændring af variablen bagefter ændrer ikke adgangskoden i en eksisterende database. Admin-brugeren
oprettes kun, hvis den ikke allerede findes; ændring af `ADMIN_PASSWORD` ændrer ikke en eksisterende bruger.

Start derefter **to** klienter i hver sin terminal, fordi der skal to spillere til et match:

```bash
dotnet run --project services/GameClient/GameClient            # bruger http://localhost:8080
```

Indtast et nyt brugernavn og en adgangskode (mindst 6 tegn). Brugeren oprettes automatisk.

| URL | Hvad |
|---|---|
| http://localhost:8080 | API Gateway (eneste HTTP-indgang) |
| http://localhost:8080/api/stats/leaderboard | Leaderboard |
| http://localhost:8080/api/matchmaking/recent-matches | Seneste matches |
| http://localhost:8080/api/servers | Registrerede gameservere og deres health (kræver admin-JWT) |
| http://localhost:15672 | RabbitMQ management (`game` / `game-dev-password`) |

Gameservernes registrering og heartbeat er interne endpoints og routes ikke gennem gatewayen.

For at se serverstatus skal du logge ind via `POST /api/auth/login` med admin-brugeren og sende dens `accessToken` som `Authorization: Bearer <accessToken>` til `GET /api/servers`. Svaret indeholder bl.a. `isHealthy`, `currentPlayers` og `lastHeartbeatUtc`; kun admin-rollen har adgang.

**Styring i klienten:** WASD/piletaster, **P** slår prediction til/fra, **I** slår interpolation til/fra
og **Q** afslutter og forlader matchen. Hvis en spiller forlader, afsluttes matchen også for den tilbageværende spiller.

### Fejl-eksperimenter (robusthed)

```bash
docker compose stop gameserver-1     # matchmaking markerer serveren usund og bruger gameserver-2
docker compose stop rabbitmq         # spillet kører videre; events buffers i outboxen
docker compose start rabbitmq        # events leveres, og leaderboardet opdateres
docker compose stop stats            # beskeder venter i køen "stats.match-ended"
```

## Kør lokalt uden Docker (debugging)

Start SQL Server med `docker compose up -d sqlserver` og RabbitMQ med
`docker run -d -p 5672:5672 -p 15672:15672 rabbitmq:4-management`. Sæt connection string for
AuthService, MatchmakingService og StatsService, fx i PowerShell:

```powershell
$env:ConnectionStrings__SqlServer = 'Server=localhost,1433;Database=arena;User ID=sa;Encrypt=True;TrustServerCertificate=True'
$env:SqlServer__Password = 'OnlineArena_dev_123!'
```

Brug den valgte `SQLSERVER_PASSWORD`, hvis `.env` er konfigureret. Kør derefter hver service med
`dotnet run --project services/<Service>/<Service>`. Development-profilen bruger portene 5000–5003 og 5100.
Start klienten med `dotnet run --project services/GameClient/GameClient http://localhost:5000`.
OpenAPI/Scalar findes på `/scalar` på hver service i Development.

> Lokalt kan du kun køre én gameserver ad gangen, medmindre du ændrer `GameServer__UdpPort`.

## Tests

```bash
dotnet test OnlineArena.slnx --filter "Category!=E2E"         # unit-, API-, UDP- og integrationstests (alle services)
dotnet test services/AuthService/AuthService.Tests            # kun én service

# End-to-end mod hele systemet (korte matches via overlay-filen)
docker compose -f docker-compose.yml -f tests/e2e/docker-compose.e2e.yml up -d --build --wait
E2E_GATEWAY_URL=http://localhost:8080 dotnet test tests/e2e/OnlineArena.E2E.Tests
docker compose -f docker-compose.yml -f tests/e2e/docker-compose.e2e.yml down

docker run --rm --network host -v "$PWD/tests/load:/scripts" grafana/k6 run /scripts/auth-rate-limit.js
```

I PowerShell sættes variablen med `$env:E2E_GATEWAY_URL = "http://localhost:8080"`.
Integrationstestene (kategori `Integration`) starter RabbitMQ- og SQL Server-containere med Testcontainers og springes over,
hvis Docker ikke kører. I CI er `REQUIRE_DOCKER_TESTS=true` sat, så de fejler i stedet for at blive sprunget over.
E2E-testene springes over, medmindre `E2E_GATEWAY_URL` er sat.

`--network host` virker på Linux, som i CI-pipelinen. På Windows og Mac skal du i stedet køre scriptet med
`-e GATEWAY=http://host.docker.internal:8080`.

| Testtype | Hvor | Hvad testes |
|---|---|---|
| Unit | `services/<Service>/<Service>.Tests` | Spilregler, idempotens, matchmaking, tokens/JWT, outbox, prediction/reconciliation, codec |
| API (in-process) | `services/*/*.Tests/Api`, `tests/OnlineArena.TestSupport/Api` | Auth-, matchmaking- og stats-endpoints via `WebApplicationFactory`: autorisation, API-nøgle, validering, health |
| Gameserver over UDP | `services/GameServer/GameServer.Tests/GameLoopUdpTests.cs` | Rigtigt game loop over UDP med styret tid: join/JWT-afvisning, fuld server, reconnect, input-begrænsning, timeout, ugyldige pakker, match-livscyklus og events |
| Integration (`Integration`) | `tests/integration/OnlineArena.Integration.Tests`, `services/*/*.Tests/SqlServerPersistenceTests.cs` | RabbitMQ- og SQL Server-containere (Testcontainers): pub/sub, retry, outbox, persistens, idempotens og tokenrotation |
| E2E (`E2E`) | `tests/e2e/OnlineArena.E2E.Tests` + CI-jobbet `e2e-test` | Registrér → kø → match over UDP → MatchEnded via RabbitMQ → statistik, alt gennem gatewayen |
| Load/adfærd | `tests/load/auth-rate-limit.js` (k6) | Gatewayens rate limit (10 × 200/401, 2 × 429) |
| Smoke | `.github/workflows/ci.yml` | Hele systemet startes med `compose --wait` og kaldes gennem gatewayen |
| *Forslag* | – | Pact contract tests (gameserver ↔ matchmaking) |

## Pensum → kode (til rapporten)

| Begreb | Fil |
|---|---|
| REST, DTO'er, statuskoder, OpenAPI/Scalar | `services/*/*/Controllers/*.cs` |
| API key (service-til-service) | `services/Shared/Shared/Auth/InternalApiKeyAttribute.cs` |
| JWT, roller, refresh tokens med rotation | `services/AuthService/AuthService/Services/*.cs`, `services/Shared/Shared/Auth/JwtOptions.cs` |
| API gateway + rate limiting (fixed/sliding window, partitioner) | `services/ApiGateway/ApiGateway/Program.cs` |
| Typed client + Polly (retry, backoff, jitter, circuit breaker, timeout) | `services/GameServer/GameServer/Program.cs`, `Networking/MatchmakingClient.cs` |
| Service discovery: self-registration + health-check-invoker | `MatchmakingService/Domain/ServerRegistry.cs`, `Workers/Workers.cs` |
| Liveness/readiness | `services/Shared/Shared/Hosting/HealthAndLogging.cs` |
| Topic exchange, publish/subscribe (to køer, samme event) | `Shared/Messaging/*`, begge `MatchEndedConsumer` |
| Publisher confirms, persistente beskeder | `Shared/Messaging/EventPublisher.cs` |
| Manuel ack, prefetch, dead-letter queue / invalid message channel | `Shared/Messaging/RabbitConsumerBase.cs` |
| Idempotent consumer | `StatsService/Domain/StatsStore.cs` |
| Outbox + message relay | `GameServer/Networking/EventOutbox.cs` |
| Autoritativ server, tickrate, snapshots, input-rate-limit | `GameServer/Game/GameLoop.cs` |
| Client-side prediction, reconciliation, entity interpolation | `GameClient/NetcodeHelpers.cs` |
| Send–vent–process (202 Accepted + polling) | `MatchmakingController.Enqueue` |
| CQRS-read-model | `StatsService` (bygges kun ud fra events) |
| Correlation id + strukturerede JSON-logs | `UseCorrelationId()` + `appsettings.json` |
| CI/CD, multi-stage Docker | `.github/workflows/ci.yml`, `Dockerfile` |

## Bevidste forenklinger (diskutér dem i rapporten)

- Brugere, statistik og matchhistorik gemmes i SQL Server. Statistik og behandlede message-id'er gemmes
  i samme transaktion; historikken gemmer match-id'er for at afvise genleveringer. Begge tabeller med
  id'er vokser over tid og kræver en fremtidig retention-politik. Compose bruger én databasebruger til
  alle tre services; produktion kræver separate rettigheder, backup og versionsstyrede schema-migrationer.
- **Matchmaking-kø, tickets, server-registry og reservationer ligger i hukommelsen.** De nulstilles ved
  genstart og deles ikke mellem instanser; horisontal skalering kræver delt koordinering.
- **Outboxen ligger i hukommelsen.** Den overlever et RabbitMQ-udfald, men ikke et crash af gameserveren. Det
  rigtige alternativ er en transactional outbox i en database.
- **CAP:** Auth bør være CP (konsistente brugerdata). Stats er AP med eventual consistency. Gameserveren
  vælger tilgængelighed: RabbitMQ er bevidst ikke en readiness-afhængighed.
- Spilleren bliver ikke afvist, hvis matchmaking har sendt vedkommende til en anden server. Serveren
  accepterer alle gyldige JWT'er, indtil den er fuld. I produktion bør der bruges et kortlivet join-token pr. match.
- Docker Compose er udviklingsmiljøet. Produktionen kunne være Kubernetes med HPA (X-aksen),
  Agones til gameservere og blue/green eller canary for de daglige opdateringer.
