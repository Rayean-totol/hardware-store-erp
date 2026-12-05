# Smart Business Hub Web Pro: Administrator Guide

## 1. Users, roles and permissions (Administration → Users)

- **Users**: create one account per person. Never share accounts. Each user has a role, a default branch, a language (English / العربية / বাংলা) and an active flag. An administrator can reset a password; the user must then choose a new one at the next sign-in.
- **Roles**: six system roles are created at installation:

  | Role | Typical use |
  |---|---|
  | Owner | Everything, including the private **document locker**. |
  | Administrator | Everything except the locker. |
  | Manager | Daily operations. No users/roles, license, backup, server or company settings. |
  | Cashier | POS sales, view products/customers/sales. |
  | Accountant | Accounting, payments, expenses, reports. |
  | Inventory staff | Products, import, stock adjustments, counts, transfers, labels. |

  You can create custom roles and tick individual permissions. Sensitive POS permissions include discounts, price override and credit sales.
- **Devices**: every browser that signs in. Remove lost or old devices here; this also frees a device slot under the license limit.
- **Sessions / Login history**: see who is signed in and from where. You can end a session.

Security defaults:
- Five failed sign-ins lock the account for 15 minutes.
- Sign-in attempts are rate-limited per IP address.
- Sessions last 12 hours.
- Passwords are stored as salted hashes, never in plain text.

## 2. Audit log (Administration → Audit)

All create, update, delete and post actions, sign-ins, license changes, backups and restores are recorded with the user, IP address, time and the changed values. The audit log cannot be edited from the app.

## 3. Settings (Administration → Settings)

- **Company**: names (EN/AR), VAT and CR numbers, address and logo. These appear on invoices and in the ZATCA QR code.
- **Modules**: enable or disable modules for the business type. Disabling a module hides it but **keeps its data**.
- **Numbering**: prefixes and next numbers for invoices, returns, quotations, purchases and so on. Numbers are gap-free; a number is never reused.
- **Branches and warehouses**, limited by the license's `maxBranches`.
- **Tax**: VAT rate (default 15%), prices including or excluding VAT.
- **Receipt**: default paper (A4, 80 mm, 58 mm).

## 4. Backups (Administration → Backup and restore)

- **Automatic daily backup** at the configured time (default 23:00, Asia/Riyadh). The last 30 automatic backups are kept.
- **Manual backup**: click **Create backup** before big changes.
- A backup is a `.zip` with the full database, uploads, the document locker and data-protection keys, plus a SHA-256 checksum. Files are stored in `C:\ProgramData\SmartBusinessHubWebPro\backups`.
- **Copy backups to another place regularly** (USB disk, NAS, cloud folder). A backup kept on the same disk does not protect against disk failure or theft.
- **Restore**: upload or choose a backup → **Validate** → type `RESTORE` to confirm. The restore:
  1. takes a safety backup of the current state;
  2. loads the backup into a **new** database, leaving the current database untouched;
  3. switches the server to it, then signs everyone out.

  The previous database is kept, so nothing is overwritten.

## 5. Document locker (owner only)

A private place for licenses, contracts, CR/VAT certificates and similar documents. Only the **Owner** role can open it. Files are stored on the server and included in backups.

## 6. Server Manager (Start menu → Server Manager)

The panel needs administrator rights and shows:

- **Server status**: web server and database services, health check, version, license status and days left, and the Installation ID.
- **Start / Stop / Restart**.
- **Addresses**: localhost and LAN addresses, with a **QR code** for phones and a copy button.
- **Network settings**: change the web port and turn LAN access on or off. The panel updates the firewall rule and the shortcuts, then restarts the server.
- **Backups and data**: the latest backup (warns when it is older than 7 days) and buttons to open the folders.
- **Server log**: the latest lines, plus a button to open the logs folder.

## 7. Printing, receipts and cash drawer

- **Receipts**: choose 58 mm, 80 mm or A4 on the sale screen, or set the default in Settings. In the browser's print dialog, select the receipt printer and set margins to *None*.
- **Cash drawer**, two supported methods:
  1. **Printer driver (recommended)**: most receipt-printer drivers have an "open cash drawer" option, for example *Peripheral → Cash Drawer → Open before printing*. The drawer then opens with every receipt.
  2. **Direct serial kick**: in Chrome or Edge on the server PC, or on a PC with the drawer attached via USB-serial, the POS shows an **Open drawer** button. It sends the standard ESC/POS drawer pulse through Web Serial. The button only appears where the browser supports Web Serial, on a secure page (localhost or HTTPS).
- **Labels**: Inventory → Labels prints barcode labels (EAN-13, EAN-8 or Code 128) on A4 label sheets.

## 8. Products: OCR and imports

- **Purchase invoice attachments**: scans and photos of supplier invoices are stored with the purchase. **Automatic OCR is not included in this version.** Lines are entered by the user, and **product data is never changed automatically** from an attachment.
- **Bulk import (Excel/CSV/text)**:
  1. Upload the file and map the columns.
  2. Review the **preview**: errors and duplicate warnings appear per row.
  3. **Confirm** to import only the valid rows. Nothing is saved before you confirm, and existing products are not overwritten.

## 9. ZATCA / VAT

Invoices show the seller, VAT number, time, total and VAT in a **ZATCA phase-1 (simplified invoice) TLV QR code**. Dates are shown in both Gregorian and Hijri, time zone Asia/Riyadh.

This version is **not certified by ZATCA** and does **not** implement phase-2 (FATOORA) e-invoicing: no XML/UBL generation, cryptographic stamp or clearance/reporting API. Do not describe it as ZATCA-compliant. The VAT report is for review before filing.

## 10. Routine checklist

| When | Task |
|---|---|
| Daily | Daily cash closing (Finance → Daily cash closing). Check that the automatic backup ran (Server Manager). |
| Weekly | Copy the latest backups to external storage. Review low-stock and expiring items. |
| Monthly | Review the audit log, users and devices. Run the VAT report. Check the license days remaining. |
| Before any upgrade | Create a manual backup and copy it elsewhere. |
