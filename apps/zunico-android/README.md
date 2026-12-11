# ZUNICO AI Invoice to POS Pro (Android)

Native Android app (Kotlin, Jetpack Compose, Material 3, Room, MVVM) that turns supplier
invoice photos/PDFs into the exact ZUNICO POS product import workbook.

Workflow: Invoice photo / PDF → Claude vision analysis → automatic data entry → review →
Generate POS Excel (one `Product_Import.xlsx`) → download / share → confirm imported.

Bengali installation and usage guide: [INSTALL_BN.md](INSTALL_BN.md)

## Main features

- **Capture**: ML Kit document scanner (auto crop, perspective, cleanup), camera, gallery
  (multiple images), PDF (multi-page). Pages can be rotated, reordered and removed. Images are
  EXIF-rotated, resized and contrast-levelled before upload.
- **AI extraction**: official Anthropic Java SDK, structured JSON output with a strict
  schema. The prompt tells the model to copy only printed values, return `null` plus an
  `uncertain_fields` entry for anything unreadable, never translate or invent names/prices,
  and keep supplier item codes separate from barcodes. Every invoice file (all pages) is sent
  in one request. If AI fails, the invoice and its pages are kept as a `Failed` record.
- **Validation**: qty × rate − discount vs line total, subtotal, VAT and grand total
  (±0.05), GTIN check digits, barcode = supplier ref rejected, missing values, "page X of Y"
  when not all pages were uploaded, duplicate invoice (same supplier + number) detection.
- **Products**: create from invoice line, link to existing product or POS product, skip;
  match by barcode / item code / supplier ref / name + size + brand (different sizes are never
  merged). Never auto-merges or overwrites. Item codes and in-store EAN-13 barcodes
  (prefix 20–29) generated only on request; every barcode ever used is kept in a permanent
  history and never reused.
- **Pricing**: purchase rate = invoice net rate; markup %, VAT inclusive/exclusive display,
  rounding, bulk edit, box / half-box prices only when pieces-per-box is known. Invoice
  qty is kept separately from initial stock qty (QTY column defaults to 0).
- **Excel** (offline, real XLSX, written by `excel/XlsxWriter.kt`):
  - `Product_Import.xlsx` — one sheet `Sheet1`, row 1 headers
    `CATEGORY ITEMCODE ITEMNAME MRP SRATE PRATE VAT CST PTAX BARCODE MANFACTURE LLANG QTY _ _ UNIT`
    (N and O empty), item codes / barcodes as text, prices numeric, no formulas.
  - `Purchase_Rate_Update.xlsx` (ITEMCODE, PRATE) — **experimental, not verified in POS**.
  - `Sale_Rate_Update.xlsx` (ITEMCODE, SRATE).
  - `Invoice_Record.xlsx` (invoices + lines with real invoice qty).
  - `Product_Photo_Review.xlsx` (embedded photos for review; the POS does not import photos).
  Files go to `Download/ZUNICO/<date-time>/` via MediaStore and can be shared to WhatsApp.
- **Records**: invoices, original files, suppliers, products, barcode / price / export
  history. Statuses: Draft, Ready, Exported, Imported — manually confirmed, Failed, Hold.
  Generating Excel only marks items *Exported*; *Imported* is set only when you confirm it.
- **POS list import** (XLSX/CSV export from the POS) for duplicate checking. The app never
  touches the POS SQL database.
- Languages: English, Arabic (RTL), Bengali.

## Version 1.1 (AI scanner fix)

- Fixed HTTP 400 "Schema contains 32 parameters with union types, exceeding the maximum
  limit of 16". The extraction schema now has **zero** union types: every value is a required
  plain string (`""` = not printed / unreadable), flags are `"yes" | "no" | ""` string enums,
  all objects have `additionalProperties: false`.
- `ai/SchemaValidator.kt` checks the schema before every request (no unions, all properties
  required, closed objects, no unsupported keywords).
- `ai/AiInvoiceResponse.kt`: separate string-only response model and safe mapping to the
  domain model. Empty → null; a present but unreadable number → null and flagged for review.
  Unknown prices/quantities are never turned into 0. Room models are unchanged.
- Cut-off replies (output limit) with several uploaded files are re-read one file per request
  and merged (`ai/ExtractionMerge.kt`); invalid/incomplete JSON is retried once, then the
  invoice is kept as Failed.
- **Retry AI Analysis** on failed invoices and in the scan failure dialog: reuses the saved
  pages and the same invoice record (no re-upload, no duplicate record); AI runs are serialized.

## Version 1.2 (fast bulk invoice → one POS Excel)

- **Bulk upload**: many photos and PDFs at once (Upload / Scan). Each PDF starts a new
  invoice; on photos the user ticks "new invoice starts here". Invoices are read one after the
  other in the background (`data/BulkProcessor.kt`); the progress card stays on Home.
- **Automatic preparation** (`Repository.autoPrepare`): after reading, a row with no existing
  match becomes a new product (item code from the settings counter), a row with exactly one
  match is linked (the existing product is not changed), and rows with problems (missing
  name/qty/price, wrong row total, invalid barcode, AI unsure about a key value) or several
  possible matches wait. Rows of a probable duplicate invoice are not used until the user says
  "not a duplicate". No per-row clicks.
- **Required for export** (`data/Readiness.kt`): ITEMCODE, ITEMNAME, PRATE. Conflicts that keep
  a product out of the file: item code or barcode already in the POS list, same barcode twice,
  same name + size as a POS product, same name + size + brand as an older product (can be
  cleared with "Not a duplicate"). Selling price, category and barcode are optional and never
  block. Barcodes are never invented: only the printed one, or — if *Settings → Automatic →
  in-store barcode* is on — a generated 20–29 EAN-13 that is never reused.
- **Missing Information** screen: problem invoices (retry AI / not a duplicate), rows to fix
  (fix → becomes a product automatically), products not ready, and bulk edit (selling price by
  markup or fixed value, category, unit, VAT, generate codes/barcodes, hold).
- **Excel**: one button, *Generate POS Excel*, writes only `Product_Import.xlsx` with every
  ready, not-yet-exported product from all invoices (tested up to 10,000 rows). Download Excel
  / Share Excel (one Android share sheet). SRATE is 0 when no selling price is set (as in V1.0),
  or empty if *Settings → Leave SRATE empty* is on. QTY is always 0 (no opening stock).
  Purchase/sale rate updates, invoice records and photo review moved to *Advanced tools*.
- **Confirm Imported**: sharing/downloading marks products *Exported* only. One bulk button
  (Excel screen, Exports history, Product Library) marks them *Imported — confirmed* after you
  checked them in the POS. Exported products are not offered again unless "include exported" is
  ticked.
- **Product Library**: compact Excel-style table (code, name, size, category, PRATE, SRATE,
  VAT, barcode, unit, status), search, status and category filters, select all, tap a cell to
  edit, bulk edit, export all eligible in one file.
- **POS template check** (*Settings → POS Excel format*): pick an XLSX that imported
  successfully into ZUNICO POS. The app compares sheet name and all 16 headers with its format;
  if only the header text or sheet name differ, the exact headers of that file can be adopted.
- Database v2: `MIGRATION_1_2` only adds `products.duplicateOk` (default 0). All data kept.

### Not verified in the real ZUNICO POS (test with 1–2 products first)

- The original/previously successful ZUNICO Excel files were not available while building
  V1.2; the format follows the specification given (Sheet1, 16 columns, `MANFACTURE`). Use the
  template check above with a real file.
- Whether the POS accepts an empty SRATE, an empty CATEGORY or an empty BARCODE.
- QTY = 0 behaviour, purchase-rate update file, any photo import (the POS does not import photos).

## API key

No key is in the source or APK. Enter a Claude API key in **Settings → AI**. It is
encrypted with an Android Keystore AES-GCM key and excluded from backups. Default model
`claude-opus-5-5` (changeable in Settings). Internet is used only for AI calls.

## Build

Requirements: JDK 17, Android SDK 35.

```
./gradlew :app:testDebugUnitTest      # unit + Robolectric tests
./gradlew :app:assembleRelease        # app/build/outputs/apk/release/app-release.apk
```

Release signing reads `keystore.properties` (gitignored):

```
storeFile=zunico-release.jks
storePassword=...
keyAlias=zunico
keyPassword=...
```

Without it the release APK is signed with the debug key. **Always sign updates with the
same key**, otherwise Android requires uninstalling first, which deletes the app's data.

Live AI test (optional, uses your key and costs API credit):

```
ANTHROPIC_API_KEY=... INVOICE_PAGES=/path/p1.jpg,/path/p2.jpg ./gradlew :app:testDebugUnitTest --tests '*ClaudeRequestTest*'
```

## Database

Room, version 2 (v1→v2 adds `products.duplicateOk`), schema exported to `app/schemas/`. No destructive migration fallback:
future schema changes must add explicit `Migration`s in `data/AppDatabase.kt`.

## Strings

Edit `tools/strings.tsv` (key, en, ar, bn) and run `python3 tools/gen_strings.py`.
