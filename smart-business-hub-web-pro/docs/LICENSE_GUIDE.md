# Smart Business Hub Web Pro: License Guide

| | |
|---|---|
| Software name | SMART BUSINESS HUB |
| Product ID | **SBH-001** |
| License file | `.slmlic`, issued by **Smart License Manager Pro** |
| Signature | ECDSA P-256 (**ES256**), verified with the vendor's **public** key (`publickey.pem`) |

## 1. Smart License Manager Pro format (since 1.0.2)

Since version 1.0.2, Web Pro reads the license files written by **Smart License Manager Pro v1.0.x** exactly as they are. The format was taken from the SLM source (`Rayean-totol/smart-license-manager-pro`, `src/SLM.Licensing` and `src/SLM.Data/LicenseService.cs`).

**License file** (`.slmlic`, camelCase JSON):

```json
{
  "formatVersion": 1,
  "algorithm": "ES256",
  "keyId": "DD26C90C7FEF6A27",
  "payloadBase64": "<Base64 of the UTF-8 JSON payload>",
  "signatureBase64": "<Base64 of the 64-byte ECDSA P-256 r||s signature>"
}
```

- **Signature:** ECDSA P-256 with SHA-256, IEEE P1363 (64 bytes), over the **exact decoded payload bytes**, just like SLM's own `LicenseVerifier`. The payload is trusted only after the signature has verified.
- **Rejected:** any other `algorithm`, any other `formatVersion`, a modified payload, and a file signed by another key. When the key differs, the error message shows both key IDs.
- **`keyId`:** the first 16 hex characters of SHA-256 over the public key, as SLM computes it. The License page shows the key ID this installation trusts ("Trusted signing key ID"). Compare it with the key ID shown by SLM.

**Payload claims and how Web Pro uses them:**

| SLM claim | Use in Web Pro |
|---|---|
| `productId` | Must be **`SBH-001`**. This is the *Product code* of the product in SLM. |
| `licenseId` | Recorded with the activation. |
| `customerId` | Shown as the customer (SLM's customer code, e.g. `C000012`). SLM does not put the customer's name in the license. |
| `licenseType` | Shown as issued: `Trial1Day`, `Trial7Days`, `Trial15Days`, `Month1`, `Month3`, `Month6`, `Year1`, `Lifetime` or `Custom`. |
| `issuedAtUtc`, `notBeforeUtc` | The license is not valid before `notBeforeUtc`. |
| `expiresAtUtc` | `null` means a **lifetime** license that never expires. |
| `graceDays` | Days after expiry during which work continues, with a warning. |
| `deviceId` | If set, the license works only on the installation with that **Installation ID**. If empty, the license is not bound to a device (SLM's rule). |
| `userLimit`, `branchLimit`, `deviceLimit` | Maximum active users, branches and signed-in devices (browsers, phones, PCs). See §4. |
| `modules` | Module permissions, see §2. |

### Issuing a license for Web Pro in Smart License Manager Pro

1. **Products:** create the product with Product code **`SBH-001`**. In its Modules field enter the modules to sell, separated by commas, for example `pos, sales, quotations, purchases, inventory, accounting`. You can also enter `*` for everything, or leave the field empty.
2. **Integration SDK:** export `publickey.pem`. Web Pro needs this public key; the private key always stays in SLM.
3. **Generate License:** in *Device ID*, paste the customer's **Installation ID** from Web Pro (**Administration → License**, e.g. `CADJ-9UKL-G9PR-SFYE-R857-3X3F`). Choose the type (for example *Lifetime*) and the limits. Save the `.slmlic` file.
4. In Web Pro, upload the file under **Administration → License** and click **Activate**.

### Installation ID

The Installation ID is computed by Web Pro as before: SHA-256 of the product ID, the Windows MachineGuid and a random per-installation seed (`C:\ProgramData\SmartBusinessHubWebPro\license\installation.json`). It is shown as `XXXX-XXXX-XXXX-XXXX-XXXX-XXXX`. The 1.0.2 algorithm and the seed are unchanged, so **existing Installation IDs stay the same** after the upgrade. Matching ignores letter case, spaces and dashes.

### Public key

- **Since 1.1.0 the customer installer embeds the vendor public key** from `installer/vendor-publickey.pem`. It is a P-256 key with SLM key ID **`D9DE3101BB99BC6A`**, for product **SBH-001**. Customers do not copy any key.
- To build with a different key, put it in `installer/keys/publickey.pem`; that file overrides the vendor key. The build prints the key ID it embeds, and refuses private keys and non-P-256 keys.
- The key embedded at build time is always used first.
- Without one (development builds only), the server reads the server reads `C:\Program Files\Smart Business Hub Web Pro\app\license\publickey.pem` (admin-only folder).
- Setup 1.0.2 **keeps that file** during an upgrade. It also saves a copy in `C:\ProgramData\SmartBusinessHubWebPro\license\program-license-backup\`.

### What was tested

- The tests use license files produced by **SLM's own code**: `SLM.Data.LicenseService.Issue`/`ApplyRenewal` → `SLM.Licensing.LicenseSigner`, signed with a **test** key. Those files are in `backend/tests/SmartBusinessHub.Tests/Fixtures/slm`, and the generator is in `tools/slm-fixture-generator`.
- For every file, Web Pro gives the same verdict as SLM's own `LicenseVerifier`.
- 1.1.0 checks that the embedded vendor key is a valid P-256 public key with key ID `D9DE3101BB99BC6A`, and that a license signed by another key is refused with it.
- See TEST_RESULTS.md. No license signed with your real SLM **private** key was available here (correctly), so no real-key license was activated in the tests. Activate one license from your SLM on a test PC before giving the installer to customers.

## 2. How enforcement works

- **The server decides.** Every business transaction is checked on the server: sale, return, purchase, payment, expense, stock adjustment or transfer, journal entry, document creation, import, and so on. Hiding buttons in the browser is only a convenience; editing the web page cannot bypass the license.
- **Module permissions.** Each protected operation belongs to one module, and the license's `modules` list must allow it. Names are matched without regard to letter case.

  | Module key | Protects |
  |---|---|
  | `pos` | POS sales |
  | `sales` | Sales returns and sales documents |
  | `quotations` | Quotations, proforma invoices, converting a quotation to a sale |
  | `purchases` | Purchases and purchase returns |
  | `inventory` | Stock adjustments, transfers and stock counts |
  | `accounting` | Journal entries, payments, expenses, daily cash closing |

  `*` or `all` allows every module. An **empty** module list (no modules entered for the product in SLM) also means the whole product. A module that is not listed is refused **by the server** with "The '<module>' module is not included in your license."
- **The private signing key is never part of this software or its installer.** The build script refuses a key file that contains `PRIVATE KEY`.

| License state | What users can do |
|---|---|
| Active | Everything their role allows. |
| Grace period (`graceDays` after expiry) | Everything, with a renewal warning. |
| Expired / not activated / invalid | **Read-only:** sign in, view all records, print, run reports and **export** (PDF/Excel/CSV), make **backups**, and activate a license. No new transactions. **No data is deleted or changed.** |
| Clock moved backwards | Treated as invalid until the date/time is corrected. This protects against setting the clock back to extend a license. |

The dashboard and the top bar show the license state and the **days remaining**.

## 3. Activate or renew (no reinstall)

1. **Administration → License** shows the status, customer, type, expiry, modules and limits.
2. To renew or upgrade: upload the new `.slmlic` (or paste its text) and click **Activate**. The new license takes effect immediately and the services keep running.
3. The license file is stored in `C:\ProgramData\SmartBusinessHubWebPro\license\`. It is **not** inside app backups; keep your `.slmlic` file safe. A license is bound to the Installation ID, so a new or rebuilt PC needs a license issued for its new Installation ID.

## 4. LAN limits

| SLM claim | Enforced when |
|---|---|
| `userLimit` | Creating or re-activating a user beyond the limit is refused. |
| `deviceLimit` | A new browser/device signing in beyond the limit is refused. Administrators can remove old devices under **Users → Devices**. SLM's default is **1**, so set it to the number of PCs, phones and tablets that will use the system. |
| `branchLimit` | Creating or activating a branch beyond the limit is refused. |

## 5. Revocation

This version works fully **offline** and has **no online revocation check**. A revoked license keeps working on a disconnected PC until it expires. To stop a license sooner, issue licenses with shorter terms (for example monthly) and renew them. Immediate offline remote revocation is **not** supported, and no such claim is made.
