# Version Information

| Item | Value |
|---|---|
| Product | Smart Business Hub Web Pro |
| Version | **1.1.0** (`backend/Directory.Build.props`) |
| Release date | 2026-12-07 (1.0.2: 2026-12-06; 1.0.1 and 1.0.0: 2026-12-05) |
| License product ID | SBH-001 (Smart License Manager Pro, `.slmlic`, ES256) |
| Installer | `SmartBusinessHubWebPro-1.1.0-Setup.exe` (NSIS 3, x64), with a `.sha256` checksum next to it. The vendor public key for SBH-001 (SLM key ID `D9DE3101BB99BC6A`) is embedded |
| Database schema | EF Core migrations `20261205195520_InitialSchema`, `20261207000804_CafeteriaAndImages` (additive) |

## Components

| Component | Version |
|---|---|
| Web server | ASP.NET Core 8 (self-contained, win-x64), Windows service `SBHWebPro` |
| Database | PostgreSQL 17.12 (private instance, Windows service `SBHWebProDB`, 127.0.0.1:5544) |
| Data access | Entity Framework Core 8.0.11 + Npgsql |
| Frontend | React 18.3.1, TypeScript 5.6.3, Vite 5.4.11 (installable PWA) |
| Server Manager | .NET 8 Windows Forms (`SBHWebProManager.exe`) |
| Languages | English, Arabic (RTL), Bangla |
| Offline menu reading | pdf.js 6.5 (PDF text, rendering, embedded images), tesseract.js 7 (OCR, Arabic + English), served by the application |

## 1.1.0: cafeteria POS, Smart PDF menu import, bulk product images, commercial installer

**Smart PDF Menu Import** (Bulk import → Smart PDF menu):
- Reads multi-page PDFs, scanned PDFs and JPG/PNG/WebP menu photos, fully offline. PDF text comes from pdf.js; scanned pages and photos go through OCR (tesseract.js, Arabic + English). No paid service or API key is needed.
- Extracts the photographs embedded in a PDF and, on scans, detects photo regions. Each photo is cropped and matched to the nearest item.
- Reads names (English and Arabic), prices, categories (section headings), sizes (size header rows such as "Small Large") and descriptions.
- The original page is shown beside the extracted items, with boxes for items and photos. Everything is editable, and photos can be cropped by hand from the page or uploaded.
- Missing or uncertain information is marked for review and is never filled in by guessing: name missing, price missing, sizes without names, more prices than sizes, low OCR confidence.
- Duplicates: the server checks every item. Existing SKU/barcode means "Duplicate (skipped)"; an existing name means "Possible duplicate", not pre-selected. Existing products are never changed. A photo can be attached to an existing product only after confirmation, and replacing an existing photo needs a second confirmation.
- Select single items or all, and import into Products or the Master product library.

**Bulk product image import** (Bulk import → Product images):
- Accepts multiple JPG/PNG/WebP files, ZIP packages and an optional mapping sheet (Excel/CSV/TXT/TSV with `image_filename`).
- Matches automatically by SKU, barcode or name (`Food001.jpg` → SKU `FOOD001`), with preview, manual matching and choice between ambiguous matches.
- Existing images are replaced only when replacement is ticked for that product; the old file is kept on disk.
- Images are compressed in the browser (WebP, max 1200 px) and stored locally (`uploads/products`). The server checks the image type.
- Shows progress and offers a CSV report.

**Cafeteria touch POS** (Settings → Company → Point of Sale screen):
- Large photo cards with English and Arabic names and prices; tapping a card adds it to the bill.
- Category tabs, including new categories created from the POS; fast search; S/M/L card size; fullscreen.
- Large quantity buttons; dine-in/takeaway; product sizes and add-ons with extra charges; line notes and order notes.
- Kitchen tickets without prices, printed manually or automatically.
- Prices, sizes, add-ons and VAT are calculated on the server. Receipts show sizes, notes and the order type.
- The retail POS stays available (Retail view button); retail mode is the default.
- Products can have **Sizes & add-ons**, and can be marked as not stock-tracked (made to order).

**Bulk import:**
- Excel, CSV, TXT and TSV and the existing templates work unchanged.
- New optional columns: `image_filename`, `sizes`, `addons`, `track_stock`.
- New templates: hardware store, supermarket, cafeteria, bulk images. The first sheet contains only headers; the examples are on a separate sheet that is never imported. No demo products are inserted anywhere.

**Commercial installer:**
- Output is `SmartBusinessHubWebPro-<version>-Setup.exe`.
- The vendor public key (P-256, SLM key ID `D9DE3101BB99BC6A`) is embedded, so customers never copy keys. The build refuses private keys.
- Silent install (`/S`) is supported for automated tests.
- A Windows CI workflow tests a fresh install and an in-place upgrade from 1.0.2.

**Fixes:**
- `/api/users` failed (HTTP 500) when any user had never been locked; the Users page could not load. Present since 1.0.0.
- `/sales/preview` now validates the order type, as sale creation does.

**Database:**
- One additive migration: new columns `sales.order_type`, `sale_lines.note`, `sale_lines.options_text`, `products.track_stock` (default true), `company_settings.pos_mode` (default `retail`) and `company_settings.kitchen_ticket_auto`, plus a new table `product_options`.
- No column or table is dropped or changed, and existing rows keep their values.
- The server takes an automatic pre-upgrade backup before it applies the migration.

**Licensing:** unchanged from 1.0.2, apart from the public key being embedded. Installation IDs and activations are kept on upgrade.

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

See TEST_RESULTS.md and LICENSE_GUIDE.md §1. In short:
- Menu reading is heuristic.
  - OCR on photos and scans is less accurate than PDF text.
  - Unusual layouts may need manual corrections.
  - Every item must be reviewed before import, which the screen enforces for uncertain items.
- Photo detection on scans works on continuous-tone areas. Photos on busy backgrounds may need manual cropping.
- Kitchen tickets print through the browser on the receipt printer; there is no separate kitchen printer routing.
- No ZATCA phase 2.
- No online license revocation.
- Windows install and upgrade are tested only by the CI workflow on GitHub's Windows runners (see TEST_RESULTS.md). That is not a real customer PC.
