# Smart Business Hub Web Pro: Build and Deployment

## 1. Source layout

```
smart-business-hub-web-pro/
  frontend/                       React 18 + TypeScript PWA (Vite)
    src/i18n/{en,ar,bn}.ts        UI translations (English, Arabic, Bangla)
    src/__tests__/                Vitest unit tests
  backend/
    Directory.Build.props         product version (single source)
    src/SmartBusinessHub.Api/     ASP.NET Core 8 Web API + static host for the PWA; Windows service "SBHWebPro"
      Data/Migrations/            EF Core migrations (additive only)
      Provisioner.cs              installer-time setup of the private PostgreSQL instance
    src/SmartBusinessHub.Licensing/  ES256 license verification (SBH-001, .slmlic)
    src/SmartBusinessHub.Manager/    Windows Forms Server Manager (SBHWebProManager.exe)
    tests/SmartBusinessHub.Tests/    xUnit unit + integration tests (real PostgreSQL)
  installer/
    SmartBusinessHubWebPro.nsi    NSIS installer script
    build-installer.sh / .ps1     full build: frontend, publish, PostgreSQL binaries, makensis
    keys/publickey.pem            (not committed) SLM PUBLIC key, embedded at build time
    redist/vc_redist.x64.exe      (not committed, optional) Microsoft VC++ runtime
  docs/                           guides shipped with the installer
```

## 2. Prerequisites

| Tool | Version | Used for |
|---|---|---|
| .NET SDK | 8.0.x | API, licensing, Server Manager (the Manager compiles on Linux too, via `EnableWindowsTargeting`) |
| Node.js / npm | 18+ (tested with 22) | frontend, and downloading the PostgreSQL Windows binaries (`@embedded-postgres/windows-x64`) |
| NSIS | 3.x (`makensis`) | installer |
| PostgreSQL | 14+ | **only** for running the backend tests and for local development |

## 3. Development

```bash
# database for development (any local PostgreSQL; use a dedicated role/database)
createuser -P sbh_dev --createdb && createdb -O sbh_dev sbh_dev

cd backend/src/SmartBusinessHub.Api
SBH_ConnectionStrings__Main="Host=127.0.0.1;Database=sbh_dev;Username=sbh_dev;Password=…" \
ASPNETCORE_ENVIRONMENT=Development dotnet run          # http://localhost:5080

cd frontend && npm install && npm run dev               # http://localhost:5173 (proxies /api to :5080)
```

In Development only, `Licensing:PublicKeyPath` may point to a test public key. Production builds ignore that setting and use the embedded key.

## 4. Tests

```bash
# frontend: unit tests + type check
cd frontend && npx vitest run && npx tsc -b

# backend: needs a PostgreSQL role allowed to create databases (each test uses a fresh database, dropped afterwards)
#   default: Host=127.0.0.1;Port=5432;Username=sbh_test;Password=sbh_test_pw
#   override: SBH_TEST_PG="Host=…;Port=…;Username=…;Password=…"
cd backend && dotnet test
```

## 5. Build the installer

Linux:

```bash
cp /secure/location/publickey.pem installer/keys/publickey.pem   # PUBLIC key only
cp /downloads/vc_redist.x64.exe installer/redist/                # optional
installer/build-installer.sh
# -> artifacts/SmartBusinessHubWebPro-<version>-Setup.exe and .sha256 (vendor public key from installer/vendor-publickey.pem embedded; installer/keys/publickey.pem overrides it)
```

Windows (PowerShell, with `makensis.exe` on PATH):

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

The script:

1. builds the frontend into the API's `wwwroot`;
2. publishes the API (self-contained `win-x64`), embedding `installer/keys/publickey.pem` if present. It refuses a file containing a private key;
3. publishes the Server Manager as a single EXE;
4. downloads the PostgreSQL 17 Windows binaries (`PG_PKG_VERSION`, default `17.12.0-beta.19`; the npm wrapper's version, PostgreSQL 17.12);
5. compiles the NSIS script.

**Signing keys:** the private signing key belongs only in Smart License Manager Pro on the vendor's machine. Never copy it into this repository, a build machine's source tree or an installer.

**Code signing (recommended):** sign `SmartBusinessHubWebPro-<version>-Setup.exe`, `SmartBusinessHub.Api.exe` and `SBHWebProManager.exe` with your Authenticode certificate (`signtool sign /fd SHA256 /tr <timestamp-url> /td SHA256 …`). Unsigned installers trigger SmartScreen warnings.

## 6. Deployment options

| Scenario | How |
|---|---|
| Single shop PC | Run the installer, with LAN off. Use `http://localhost:5080`. |
| Shop with phones/tablets/other PCs | Installer with LAN on. Fixed IP for the server. Optionally HTTPS (MOBILE_LAN_GUIDE.md). |
| Multiple branches | One server per site. Or one central server reached over a VPN, with branches configured in Settings. The database is never exposed directly. |
| Cloud (optional) | Run the API on a Windows or Linux VM with a managed or private PostgreSQL. Set `ConnectionStrings:Main`, `Server:LanEnabled=true`, and HTTPS through a reverse proxy (IIS, nginx or Caddy). Not a requirement; the product is designed to work fully offline on site. |

Configuration keys (`config/server.json` or environment variables `SBH_<Section>__<Key>`):

| Key | Default | Meaning |
|---|---|---|
| `ConnectionStrings:Main` | (installer-generated) | PostgreSQL connection string |
| `Server:Port` | 5080 | HTTP port |
| `Server:LanEnabled` | false | false: listen on 127.0.0.1 only; true: all adapters |
| `Server:HttpsPort`, `Server:CertificatePath`, `Server:CertificatePassword` | (none) | optional HTTPS listener (`.pfx`) |
| `Security:LoginAttemptsPerMinute` | 10 | sign-in rate limit per IP |
| `SBH_DATA_ROOT` (env) | `C:\ProgramData\SmartBusinessHubWebPro` | data folder |

## 7. Database migrations

- Migrations are applied automatically when the server starts. They are **additive only**: no column or table is dropped or renamed destructively.
- On an existing installation with pending migrations, the server first writes a **pre-upgrade backup**. If that backup fails, it does not start the migration.
- There are no development reset or seed-demo commands in the production build. The only system data created is roles, units, the chart of accounts and number sequences.

To add a migration (developers):

```bash
cd backend/src/SmartBusinessHub.Api
dotnet ef migrations add <Name>      # review the generated code: it must not drop or rename data
```
