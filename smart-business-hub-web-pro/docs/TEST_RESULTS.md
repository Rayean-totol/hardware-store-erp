# Smart Business Hub Web Pro: Test Results

## Version 1.1.0, executed 2026-12-07

Every result below comes from a test run that actually completed. Test data was synthetic: a "Test Cafe" menu, test products and a **test** license signed by a throw-away key. No real business data and no real vendor-signed license were used.

### 1. Backend: `dotnet test` (xUnit, real PostgreSQL 16, Linux): **61 passed, 0 failed, 0 skipped**

There are 6 new tests for 1.1.0.

`CafeteriaAndImageTests`:
- **Cafeteria sale:** sizes and add-ons are priced on the server (Large + 2 × cheese = 28); invalid option kinds and duplicates are refused; made-to-order items create no stock movement; the order type is validated; editing a product keeps or replaces its options as intended; historical sales are unchanged.
- **POS mode setting:** saved and validated.
- **Image matching:** by SKU, by barcode, ambiguous name, mapping sheet, no match.
- **Image apply:** refused when an image already exists unless replacement is approved; non-image files are refused; works for Master library targets.
- **Templates:** they contain only headers; old CSV format still imports; `/import/validate` gives new/duplicate/error; sizes import; Master library import works.
- **`/api/users` regression test:** the Users list loads for users who were never locked. This bug, present since 1.0.0, was found by the e2e run and fixed.

`SlmFixtureTests`:
- **Embedded vendor key:** `installer/vendor-publickey.pem` is a valid P-256 key with SLM key ID **D9DE3101BB99BC6A**, and a license signed by another key is refused.

All 1.0.x tests still pass, including the SLM license-format tests and `Migrations_are_additive_only`.

### 2. Frontend: `tsc -b` clean; `vitest`: **29 passed, 0 failed**

There are 12 new menu-reading tests:
- prices and Arabic-Indic digits;
- splitting bilingual names;
- size headers;
- items with categories, sizes, Arabic names and descriptions;
- photo matching;
- splitting two menu columns;
- restoring Arabic stored in visual order;
- Arabic fragment order;
- two-column reading order under section headings;
- photo detection with a narrow gap between photos;
- serialising sizes.

### 3. End-to-end: Playwright + Chromium against the real server and PostgreSQL (Linux): **31 passed, 0 failed**

`e2e/run-e2e.sh` builds the application, starts it on an empty database, and issues a test license with Smart License Manager Pro's own code (`tools/slm-fixture-generator`). Then it drives the UI.

| Area | Checks (all passed) |
|---|---|
| Fresh database | No products before import. |
| License | SLM license pasted as text → status `valid`. |
| Smart PDF menu, text PDF | 7 items read. All 5 named items found. Arabic names read correctly. 4 embedded food photos extracted and matched. Mango Juice, which has 3 prices under a 2-size header, is flagged for review. Select all / none works. Import created 6 products with 4 photos (Chicken Shawarma: price 12 + WebP photo). Orange Juice sizes Small/صغير 8 and Large/كبير 12. Re-reading the same PDF: 6 duplicates, none pre-selected. |
| Scanned menu (PNG) with offline OCR, Arabic + English | 9 items in about 1 s. Chicken Shawarma, Falafel, Burger, Orange, Lemon and Mango found. Arabic names produced (e.g. شاورما دجاج, برجر لحم). 4 photo regions detected and matched. Manual crop assigns a photo. |
| Scanned PDF (image only) | Goes through OCR: 10 items, 4 photos. |
| Bulk images | From a ZIP, `Food001.jpg` → SKU FOOD001. A mapping sheet matches `photo-tea.jpg` → Karak tea. 3 images compressed and attached with progress. Products that already have an image are not selected until replacement is approved. |
| Cafeteria POS | 9 cards, 7 with photos. Tapping photos adds items to the bill. Server total 2 × 12 + 12 (Orange Juice Large) = 36.00. Sale saved with takeaway, size "Large / كبير" and note "less ice". VAT 4.70 (15 % inclusive). |
| Retail POS | Still available from cafeteria mode. |
| Security | No CSP violations and no page errors during the run. |

The screenshots in the manuals come from this run (`docs/manuals/screenshots`).

### 4. Windows installer on real Windows: GitHub Actions `windows-latest` (Windows Server), run [47728267225](https://github.com/Rayean-totol/hardware-store-erp/actions/runs/47728267225)

The `build` job built three installers with NSIS on Linux:
- the **production** installer, with the embedded vendor key (key ID D9DE3101BB99BC6A), SHA-256 `0840d3ed7494ae9732f29ca3fb2e767b9e56e5fc81759f2fec39a7e1b3bc2cf0`;
- a **test** build of 1.1.0 with the throw-away test key;
- a **test** build of 1.0.2 from commit `3bf5722`.

The Windows jobs then ran `installer/ci/windows-install-test.ps1`.

**Fresh installation** (production installer, silent `/S`): **12 passed, 0 failed**
- Setup exited with code 0 after 42 s.
- `/api/health` returned ok with version 1.1.0.
- Services `SBHWebPro` and `SBHWebProDB` were running and set to automatic start.
- The setup wizard was shown, meaning the business database was empty.
- An Installation ID was generated (e.g. `P9CN-EGPG-…`).
- The embedded vendor key was present: the status was "not activated", not "public key missing". The trusted key ID was **D9DE3101BB99BC6A**.
- Transactions were blocked until activation.
- The desktop shortcuts were created.
- No demo products were inserted.
- PostgreSQL listened on 127.0.0.1 only.

**In-place upgrade 1.0.2 → 1.1.0** (test builds, silent): **21 passed, 0 failed**
- **Before the upgrade, on 1.0.2:** setup, a hardware-store company, the test license activated (`valid`), a product with an Arabic name, opening stock 20, a sale of 2 (INV-000001), and a customer.
- **After installing 1.1.0 over it:**
  - setup exited with code 0 and the services were running;
  - version 1.1.0;
  - **Installation ID unchanged** (`8Z7A-M9NE-…`);
  - users kept; the **activation kept** (same license ID, `valid`);
  - the product and its Arabic name kept; stock 18; stock tracking kept;
  - the sale kept (INV-000001, 20.00); the customer kept;
  - settings kept, with POS mode `retail`;
  - a new sale with a size and dine-in worked (INV-000002, 12.00);
  - the automatic **pre-upgrade backup** `sbh-backup-…-pre_upgrade.zip` was taken before the schema change.

Two bugs found by these runs were fixed before the passing run:
- the build script failed on an empty package cache;
- the NSIS `/SD` flag was in the wrong position.

**Installer delivered:** `SmartBusinessHubWebPro-1.1.0-Setup.exe` was built locally with the same script from the same source, with the vendor key D9DE3101BB99BC6A embedded. NSIS builds are not byte-identical, so its SHA-256 (in the `.sha256` file) differs from the CI build above. The CI build could not be downloaded here, because the artifact storage host is not reachable from this build environment.

### 5. Not tested

- **A license signed with your real SLM private key.** The key is (correctly) not available here. Before giving the installer to customers, activate one real license from Smart License Manager Pro on a test PC; the License page must show "Trusted signing key ID: D9DE3101BB99BC6A".
- **A real customer PC** (Windows 10/11 desktop with SmartScreen, antivirus, a real receipt printer, phones on Wi-Fi). The Windows tests ran on GitHub's Windows Server runners.
- **Interactive (non-silent) setup pages and the Server Manager window.** CI uses silent mode.
- **Kitchen-ticket and receipt printing on a physical printer.** Only the printable layout was rendered in the browser.
- **OCR on real-world menu photos** (low light, angles, decorative fonts). Only the synthetic test menu was used. Expect corrections on real photos; uncertain items are flagged.
- **Visual C++ runtime bundling.** `installer/redist/vc_redist.x64.exe` is not included. The Windows runners already have the runtime.

---

## Version 1.0.2 (SLM license compatibility), executed 2026-12-06 on Linux

Environment:
- .NET SDK 8.0.134, PostgreSQL 16, NSIS 3.09;
- Smart License Manager Pro source at commit `52b8107`.

**No Windows machine was available.**

**Where the test licenses came from.** Every license used below was written by **SLM's own code** with a throw-away **test** key: `SLM.Data.LicenseService.Issue` / `ApplyRenewal` → `SLM.Licensing.LicenseSigner`, run by `tools/slm-fixture-generator`. SLM's own `LicenseVerifier` checked every file and gave the expected verdict. No license signed with the real vendor key was available.

| Check | Result |
|---|---|
| `dotnet test` (backend) | **55 passed, 0 failed.** 22 new SLM tests in `SlmFixtureTests.cs`. |
| Same verdict as SLM for 12 real SLM files | Passed for each file: lifetime (bound, unbound, no modules, POS+Sales only), Year1, renewed Year1, 7-day trial, grace, expired, not yet valid, other device, wrong product (SBH-002). |
| Claim mapping | Passed: product, device, type, start/expiry, customer code, user/branch/device limits, renewal expiry. |
| Signature never bypassed | Passed. Each of these is rejected:<br>• payload edited to make the license lifetime;<br>• license re-bound to another device;<br>• empty or zero signature;<br>• `algorithm` changed to `none`;<br>• a different SLM key (the error names both key IDs). |
| File variants | Passed. A UTF-8 BOM, trailing newline, non-indented JSON, PascalCase names and a lower-case Installation ID are accepted. Format version 2 and the old provisional layout are rejected with a clear message. |
| Installation ID | Passed. The algorithm is unchanged: the fixture ID computed with the 1.0.1 algorithm matches. |
| API activation on a real database (`SlmActivationTests`) | Passed:<br>• other-device, wrong-product and expired licenses are refused;<br>• a POS+Sales lifetime license blocks stock adjustment with **402** (module not licensed);<br>• a full lifetime license allows it;<br>• after a restart the license is still valid and the data is intact. |
| **In-place upgrade 1.0.1 → 1.0.2** (Production mode, real provisioner, same data folder) | **Passed.**<br>1. 1.0.1 was provisioned and the company set up. With SLM's `publickey.pem` installed by hand in `app/license/`, activating a real SLM lifetime license **reproduced the reported error "License file could not be read."**<br>2. The upgrade then followed the order setup 1.0.2 uses: keep `app/license`, replace `app`, restore it, then run the provisioner. The provisioner reported "Existing configuration found: upgrade/repair mode".<br>3. `installation.json` and `server.json` were byte-identical (sha256) before and after. The Installation ID was unchanged (`K469-…-KT8W`), and the hand-installed public key was still used (key ID shown).<br>4. Activation results on 1.0.2:<br>• wrong product and expired licenses refused;<br>• a POS+Sales license gave **402** on a stock adjustment;<br>• the full lifetime license was **valid** (type Lifetime, no expiry, limits 3/5/2); the stock adjustment returned 200 and invoice **INV-000001** was issued;<br>• the other-device license was refused.<br>5. After a restart the license was still valid, and the product created under 1.0.1 was still there. |
| Frontend | `tsc -b` passed with no errors. `vitest`: 17 passed. |
| Installer build | `SmartBusinessHubWebPro-Setup.exe` 1.0.2 built with **0 NSIS warnings**. The version resource is 1.0.2, and the payload contains the new licensing DLL. Built **without** an embedded public key, because `installer/keys/publickey.pem` is not available here. The server therefore uses the key in `app\license\publickey.pem`, which setup keeps. |

**Not tested:**
- A license signed with **your real SLM signing key**. Activate one after installing; the License page shows the trusted key ID to compare with SLM.
- Running the 1.0.2 setup on Windows, including the new step that keeps `app\license` during the upgrade (NSIS `CopyFiles`). The same order was tested on Linux with the real provisioner.
- Everything listed as not tested for 1.0.1 below still applies.

---

## Version 1.0.1 (installer fix), executed 2026-12-05 on Linux

Environment: .NET SDK 8.0.134, PostgreSQL 16 binaries, NSIS 3.09. **No Windows machine was available.**

| Check | Result |
|---|---|
| `dotnet test` (backend) | **33 passed, 0 failed.** The 29 earlier tests, plus 4 new installer tests:<br>• a tool whose background grandchild keeps the output pipe open returns at once (regression test for the 1.0.0 hang);<br>• a hung tool is stopped by its timeout;<br>• the managed `postgresql.conf` block is replaced, not duplicated;<br>• automatic recovery is refused once the server has run. |
| Root-cause reproduction | A reader that waits for end-of-output, as 1.0.0 did, blocked until it was killed when a background child held the pipe. This is the same mechanism as `pg_ctl.exe`, whose Windows command template (`"%s" /C ""%s" … >> "%s" 2>&1"` via `CreateProcessAsUser`) was confirmed in the bundled binary. |
| Scenario A: the exact state left by the failed 1.0.0 install | **Passed (2 s).** Setup stopped the leftover database server, moved the unrecoverable folder aside (kept, not deleted), initialised a new one, created the role and database, and wrote `server.json`. |
| Scenario B: re-run on a completed installation | Passed. Upgrade/repair mode; nothing changed. |
| Scenario C: web server on the provisioned database (Production mode) | Passed. `/api/health` returned `ok`. The database held only reference data (25 accounts, 6 roles, 17 units). |
| Scenario D: interrupted 1.0.1 run, saved state present | Passed. Resumed; the role password was reset to the saved one. |
| Scenario E: saved state with a wrong password | Passed. Retried from scratch after moving the folder aside. |
| Scenario F: `server.json` missing after the server had run | Passed. Refused with instructions; nothing moved or changed. |
| Installer build | `SmartBusinessHubWebPro-Setup.exe` 1.0.1 built with **0 NSIS warnings**. Version resource 1.0.1. The payload contains the new provisioner. |

**Not tested (no Windows available):**
- Running the 1.0.1 setup on Windows.
- The Windows-only code paths:
  - `pg_ctl register` with NT AUTHORITY\NetworkService, and service start/stop through the Service Control Manager;
  - `icacls` permissions, `sc.exe` creation of `SBHWebPro`, and the `/api/health` wait on Windows;
  - stopping leftover processes in the installer (PowerShell), and the firewall rule.
- Upgrade over 1.0.0 and uninstall on Windows.

**Before release:** run setup on:
1. the PC where 1.0.0 failed, which exercises the recovery path;
2. a clean Windows 10/11 machine;
3. a PC with an existing PostgreSQL / SQL Server, and confirm both remain untouched.

---

# Version 1.0.0 test results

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
