# ZUNICO AI Invoice to POS Pro (Android)

Native Android app (Kotlin, Jetpack Compose, Material 3, Room, MVVM) that turns supplier
invoice photos/PDFs into the exact ZUNICO POS product import workbook.

Workflow: Invoice photo / PDF → Claude vision analysis → automatic data entry → review →
generate POS Excel → save to Downloads / share on WhatsApp.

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

Room, version 1, schema exported to `app/schemas/`. No destructive migration fallback:
future schema changes must add explicit `Migration`s in `data/AppDatabase.kt`.

## Strings

Edit `tools/strings.tsv` (key, en, ar, bn) and run `python3 tools/gen_strings.py`.
