# Version Information

| Item | Value |
|---|---|
| Product | Smart Business Hub Web Pro |
| Version | **1.0.0** (`backend/Directory.Build.props`) |
| Release date | 2026-12-05 |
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
- SLM integration is not verified against real SLM files.
- No OCR.
- No ZATCA phase 2.
- No online license revocation.
- The Windows installer, services and Server Manager have not yet been run on Windows.
