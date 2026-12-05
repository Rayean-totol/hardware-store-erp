# Smart Business Hub Web Pro: License Guide

| | |
|---|---|
| Software name | SMART BUSINESS HUB |
| Product ID | **SBH-001** |
| License file | `.slmlic`, issued by **Smart License Manager Pro** |
| Signature | ECDSA P-256 (**ES256**), verified with the vendor's **public** key (`publickey.pem`) |

## 1. Integration status: read this first

The Smart License Manager Pro source code, `SLM.Licensing.dll`, the real `publickey.pem` and SLM's Installation-ID algorithm were **not available** while this version was built. Therefore:

- The verifier implements standard **ES256 (ECDSA P-256 / SHA-256)** signature checking. It accepts two common layouts, which are **provisional adapters**, not a confirmed SLM format:
  1. JSON envelope: `{"alg":"ES256","payload":"<base64 JSON claims>","signature":"<base64 64-byte r||s>"}`;
  2. JWS compact: `header.payload.signature` (base64url).
- The claim names it reads are `licenseId, productId, installationId, deviceName, customerName, customerCompany, customerEmail, customerPhone, licenseType, issuedAt, startsAt, expiresAt, modules, maxUsers, maxBranches, maxDevices, graceDays`.
- The Installation ID is computed by this app: SHA-256 of product ID, Windows MachineGuid and a per-installation seed, shown as `XXXX-XXXX-XXXX-XXXX-XXXX-XXXX`.

**This integration has not been verified against real Smart License Manager Pro output.** Before selling, a developer must:

1. Copy the real `publickey.pem` to `installer/keys/publickey.pem` and rebuild the installer. The key is **embedded at build time**, so it cannot be swapped on a customer PC.
2. Compare a real `.slmlic` with the adapters in `backend/src/SmartBusinessHub.Licensing/LicenseFormats.cs`. If SLM uses a different layout or claim names, change only `SlmClaimMapper` and/or add an `ILicenseFormat` adapter. Nothing else depends on the layout.
3. If SLM computes its own Installation ID / fingerprint, replace `InstallationId.Compute` so that both agree.
4. If `SLM.Licensing.dll` must be used, reference it from `SmartBusinessHub.Licensing` and call it from `LicenseVerifier.Verify`. The rest of the application only uses `LicenseVerificationResult`.
5. Run the licensing tests (`dotnet test`) with real sample licenses: valid, expired, wrong product, tampered.

## 2. How enforcement works

- **The server decides.** Every business transaction is checked on the server: sale, return, purchase, payment, expense, stock adjustment or transfer, journal entry, document creation, import, and so on. Hiding buttons in the browser is only a convenience; editing the web page cannot bypass the license.
- Each module (`pos`, `purchases`, `accounting`, `hardware`, …) must also be allowed by the license (`modules`, or `"*"` for all).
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

| Claim | Enforced when |
|---|---|
| `maxUsers` | Creating or re-activating a user beyond the limit is refused. |
| `maxDevices` | A new browser/device signing in beyond the limit is refused. Administrators can remove old devices under **Users → Devices**. |
| `maxBranches` | Creating or activating a branch beyond the limit is refused. |

## 5. Revocation

This version works fully **offline** and has **no online revocation check**. A revoked license keeps working on a disconnected PC until it expires. To stop a license sooner, issue licenses with shorter terms (for example monthly) and renew them. Immediate offline remote revocation is **not** supported, and no such claim is made.
