# Smart Business Hub Web Pro 1.0.0: Test Results

Executed on 2026-12-05 on a Linux build machine:
- .NET SDK 8.0.134, Node.js 22.23.5, PostgreSQL 16 (test server), NSIS 3.09, Chromium via Playwright 1.63.0.

Only tests that were actually run are listed. Section 5 lists what was **not** tested.

## 1. Backend: `dotnet test` (xUnit, real PostgreSQL): **29 passed, 0 failed, 0 skipped**

Integration tests start the real API on a freshly created PostgreSQL database per test and drop it afterwards.

| Area | Test | Result |
|---|---|---|
| License | Valid_envelope_license_is_accepted | Passed |
| License | Valid_jws_and_der_signatures_are_accepted | Passed |
| License | Tampered_payload_is_rejected | Passed |
| License | License_signed_with_another_key_is_rejected | Passed |
| License | Sample_product_license_is_rejected (wrong product ID) | Passed |
| License | Wrong_installation_is_rejected | Passed |
| License | Expiry_grace_and_not_yet_valid | Passed |
| License | Clock_rollback_is_detected | Passed |
| License | Malformed_and_missing_key | Passed |
| License | Modules_are_enforced_from_claims | Passed |
| License | Installation_id_is_stable_and_machine_bound | Passed |
| Security + license (API) | Auth_csrf_and_permissions_are_enforced_on_the_server | Passed |
| Security + license (API) | Login_rate_limit_returns_429 | Passed |
| Security + license (API) | User_and_device_limits_from_license | Passed |
| Security + license (API) | License_activation_rejections_expiry_renewal_and_restart (read-only on expiry, renewal without reinstall) | Passed |
| Business flow (API) | Purchase_sale_return_payments_and_accounting_are_consistent (double-entry balances, stock, VAT) | Passed |
| Business flow (API) | Concurrent_sales_never_oversell_stock | Passed |
| Business flow (API) | Import_preview_confirm_and_master_library | Passed |
| Business flow (API) | Backup_validate_restore_and_locker (restore into a new database) | Passed |
| Money / VAT | Vat_inclusive_line_splits_exactly | Passed |
| Money / VAT | Vat_exclusive_line | Passed |
| Money / VAT | Fractional_quantity_and_discount | Passed |
| Money / VAT | Rounding_is_half_away_from_zero | Passed |
| Money / VAT | Zatca_qr_tlv_round_trip (phase-1 TLV encoding) | Passed |
| Text | Arabic_search_normalization | Passed |
| Import | Csv_parser_handles_quotes_and_formula_injection | Passed |
| Database | Migrations_are_additive_only | Passed |
| Installer support | FreePort_skips_a_port_that_is_in_use | Passed |
| Installer support | FreePort_honours_the_excluded_port | Passed |

## 2. Frontend: `npx vitest run`: **17 passed, 0 failed**

The TypeScript strict type check (`tsc -b`) also passed with no errors.

- Decimal arithmetic (6): no floating-point errors, half-away-from-zero rounding identical to the server, VAT-inclusive and VAT-exclusive lines, fractional quantities.
- Formatting (4): money, Saudi mobile numbers to WhatsApp format, dates without day shift, Umm al-Qura Hijri dates.
- Translations (7): Arabic and Bangla have exactly the English keys, no empty strings, all `{placeholders}` kept. More than 90% of Arabic strings are in Arabic script and more than 85% of Bangla strings are in Bengali script (brand names and codes such as "VAT %" or "SKU" may stay in Latin script). Interpolation works.

## 3. End-to-end browser test (Playwright + Chromium): **passed**

The built app was served by the API (Development environment, test-only license key pair) on a **fresh, empty database**, with LAN mode on:

1. First-run setup (company, business type "hardware", VAT 15%, owner account), then sign in.
2. License activation with a test-signed `.slmlic` (SBH-001). Before activation the dashboard showed the license-blocked state.
3. Product created with an Arabic name, barcode and price 11.50. Opening stock 10.
4. POS: barcode scan, quantity 2, server-calculated totals (20.00 + 3.00 VAT = **23.00 SAR**), cash 50.00, change **27.00**. Invoice **INV-000001** issued.
5. Invoice preview (A4, bilingual EN/AR, ZATCA phase-1 QR code, Hijri date).
6. Dashboard KPIs and charts updated (sales 23.00, gross profit 4.00, inventory value 64.00).
7. VAT report: output VAT 3.00 on 20.00.
8. Switched to Arabic: `<html dir="rtl">`, layout mirrored. Bangla + dark theme rendered.
9. Mobile (Pixel 7 emulation): POS and off-canvas menu usable.

Browser console: only the expected `401` responses from the "am I signed in?" check before sign-in.

LAN check: `GET http://<non-loopback IP>:5080/api/health` returned `ok`, and the SPA was served over the LAN address.

Screenshots: `docs/screenshots/`.

## 4. Installer and provisioning

| Check | Result |
|---|---|
| `SmartBusinessHubWebPro-Setup.exe` compiled by `makensis` 3.09 | Built, **0 warnings**. Valid PE "Nullsoft Installer self-extracting archive". ~98 MB. |
| Installer payload listed with 7-Zip | Contains the API (`app/SmartBusinessHub.Api.exe` + `wwwroot`), `manager/SBHWebProManager.exe`, `pgsql/17/bin/{initdb,pg_ctl,postgres}.exe` and the docs. |
| `SmartBusinessHub.Manager` (WinForms) | Compiles (0 warnings) and publishes as a self-contained win-x64 EXE. |
| Provisioner, fresh install (Linux, PostgreSQL 16 binaries) | initdb, role/database created, `server.json` + `installer.ini` written. |
| Provisioner, second run (upgrade) | "Existing configuration found; keeping it". No changes. |
| Provisioner, non-empty foreign folder as data directory | Refused, nothing touched, exit code 1. |
| Provisioner, requested DB port occupied | Moved to the next free port (5545 → 5546). |
| Clean production database after provisioning + first start (Production environment) | Only system reference data: 25 accounts (chart of accounts), 6 roles, 17 units, 1 migration-history row. **0 users, 0 products, 0 sales, 0 customers.** Setup wizard requested. |

## 5. Not tested (no Windows machine or required files available)

- Running `SmartBusinessHubWebPro-Setup.exe` on Windows. Not executed:
  - service registration (`pg_ctl register`, `sc create`) and service start;
  - firewall rule, shortcuts, upgrade-over-install and uninstall;
  - the Windows ACL hardening of the data folder.
- Running the Server Manager GUI. It was compiled only.
- The Windows build of the bundled PostgreSQL 17 binaries. They were only packaged; provisioning was tested with Linux PostgreSQL 16 binaries.
- Real Smart License Manager Pro licenses. The SLM SDK/DLL, real `publickey.pem` and Installation-ID algorithm were unavailable. All license tests use a test key pair and the provisional file layouts. See LICENSE_GUIDE.md.
- Physical hardware: receipt printers, cash drawer, barcode scanners, phone camera scanning over HTTPS.
- ZATCA phase-2 (not implemented) and OCR (not implemented).

**Before release:** install on a clean Windows 10/11 VM and on a PC with an existing PostgreSQL installation; run an upgrade and an uninstall, and verify that the data folder survives; test on the real printers and scanners.
