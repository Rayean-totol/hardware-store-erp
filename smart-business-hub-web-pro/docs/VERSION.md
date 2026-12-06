# Version Information

| Item | Value |
|---|---|
| Product | Smart Business Hub Web Pro |
| Version | **1.0.2** (`backend/Directory.Build.props`) |
| Release date | 2026-12-06 (1.0.1 and 1.0.0: 2026-12-05) |
| License product ID | SBH-001 (Smart License Manager Pro, `.slmlic`, ES256) |
| Installer | `SmartBusinessHubWebPro-Setup.exe` (NSIS 3, x64), with a `.sha256` checksum next to it |
| Database schema | EF Core migration `20261205195520_InitialSchema` |

## Components

| Component | Version |
|---|---|
| Web server | ASP.NET Core 8 (self-contained, win-x64), Windows service `SBHWebPro` |
| Database | PostgreSQL 17.12 (private instance, Windows service `SBHWebProDB`, 127.0.0.1:5544) |
| Data access | Entity Framework Core 8.0.11 + Npgsql |
| Frontend | React 18.3.1, TypeScript 5.6.3, Vite 5.4.11 (installable PWA) |
| Server Manager | .NET 8 Windows Forms (`SBHWebProManager.exe`) |
| Languages | English, Arabic (RTL), Bangla |

## 1.0.2: Smart License Manager Pro license compatibility

**Problem in 1.0.1:** activating a license issued by Smart License Manager Pro v1.0.2 failed with "License file could not be read."

**Root cause:**
- SLM writes `{formatVersion, algorithm, keyId, payloadBase64, signatureBase64}`, but Web Pro looked for `payload`, `signature` and `alg`.
- The claim names also differed. For example, SLM uses `issuedAtUtc` and `notBeforeUtc` where Web Pro expected `issuedAt` and `startsAt`, and SLM writes `expiresAtUtc`, `deviceId` and `userLimit`/`branchLimit`/`deviceLimit`.
- Web Pro also required a device binding that SLM treats as optional.

**Changes** (licensing only, see LICENSE_GUIDE.md §1):
- Reads SLM license files exactly. The file layout, signed bytes, ES256 P1363 signature, `keyId` and payload claim names follow the SLM source.
- The provisional layouts that SLM never produces were removed. The signature is always verified, over the exact signed bytes, before any claim is used.
- Lifetime licenses (`expiresAtUtc: null`), SLM license types, grace days and limits are supported.
- Device binding follows SLM's rule: `deviceId` = Web Pro Installation ID; no `deviceId` = not device-bound.
- Module permissions come from SLM's `modules`, without regard to letter case. An empty list means the whole product.
- If a license was signed with a different SLM key, the error names both key IDs. The License page shows the trusted key ID.
- Setup keeps a hand-installed public key (`app\license\publickey.pem`) when it upgrades.
- The Installation ID algorithm, the installation seed, the database, settings and business data are unchanged. The upgrade runs no database migration.

## 1.0.1: installer fix

**Problem in 1.0.0:** setup stopped at "Preparing the database". After that:
- the services were never registered;
- `server.json` was never written;
- running setup again failed with "Database setup failed (code 1)".

**Root cause:** during setup the database server was started with `pg_ctl start` while setup captured its output. On Windows, `pg_ctl` launches `postgres.exe` with handle inheritance, so the long-running database server kept setup's output pipes open. Setup waited forever for that output to finish. A second run then found the half-finished database folder without its configuration, and refused to continue.

**Changes:**
- On Windows the database is started only as a Windows service (`SBHWebProDB`, NT AUTHORITY\NetworkService), never as a child of setup.
- Every tool started by setup has a timeout. Setup never waits indefinitely for output.
- Setup itself now registers and starts both services. It then waits for `/api/health` and reports the result.
- **Safe recovery** from unfinished installations:
  - stops the leftover database process of this product;
  - resumes with the saved setup state, or moves the unfinished database folder aside (never deletes it);
  - refuses automatic recovery if the server has ever run.
- Full setup logging: `logs\install-latest.log`, `logs\install-*.log` and `logs\setup.log`. Database server logs go to `logs\postgresql\`.
- Re-running setup repairs missing or stopped services on existing installations without touching data.
- The installer stops only processes started from its own program folder before replacing files. Other PostgreSQL, SQL Server and application installations are not touched.

No changes to application features, licensing or data formats.

## 1.0.0: first release

- POS with barcode and multilingual search, retail/wholesale pricing, VAT-inclusive/exclusive prices, split, credit and partial payments, hold/resume, returns, 58/80 mm and A4 receipts, and a cash drawer.
- Products with EN/AR/BN names, multiple barcodes, units and conversions, duplicate detection, a master library, and Excel/CSV/text import with preview and confirmation.
- Hardware features: fractional quantities, contractors and projects, special prices, quotations, proforma invoices, delivery notes and credit notes.
- Purchases with attachments, batches/expiry and returns. Inventory with warehouses, branches, transfers, stock counts and barcode labels.
- Customers and suppliers with statements, PDF/print and WhatsApp sharing.
- Double-entry accounting: chart of accounts, journals, payments, expenses, daily cash closing, and financial/VAT reports with PDF/Excel/CSV export.
- Saudi settings: SAR, configurable VAT (15%), Hijri dates, Asia/Riyadh, ZATCA **phase-1** QR code. Not ZATCA-certified; no phase 2.
- Users, roles, permissions, devices, sessions, audit log; owner-only document locker; automatic and manual backups; restore into a new database.
- Licensing: server-side ES256 verification, read-only mode plus export after expiry, renewal without reinstall, user/device/branch limits. The file-layout adapters are provisional until checked against the SLM SDK.
- Windows installer with a private PostgreSQL, Windows services, LAN option and firewall rule. Upgrades and uninstalls keep the data. Server Manager panel.

## Known limitations

See TEST_RESULTS.md §5 and LICENSE_GUIDE.md §1. In short:
- SLM compatibility is tested with files produced by SLM's own code and a test key. It has not yet been tested with licenses signed by the real vendor key.
- No OCR.
- No ZATCA phase 2.
- No online license revocation.
- The Windows installer, services and Server Manager have not yet been run on Windows.
