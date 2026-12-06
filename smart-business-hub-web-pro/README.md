# Smart Business Hub Web Pro

A business management web app for shops and trading businesses in Saudi Arabia: POS, inventory, purchasing, customers, double-entry accounting and reports. It is built for hardware and building-materials stores and also suits supermarkets, groceries, wholesale and general trading.

- Runs on the shop's own Windows PC as a service and works **offline**.
- Phones, tablets and other PCs on the LAN use it through a browser.
- Available in English, Arabic (RTL) and Bangla.

This is a separate product from Smart Business Hub **Desktop**, which it does not modify.

| | |
|---|---|
| Frontend | React 18 + TypeScript PWA: `frontend/` |
| Backend | ASP.NET Core 8 Web API + EF Core + PostgreSQL: `backend/src/SmartBusinessHub.Api` |
| Licensing | ES256 `.slmlic` verification for product SBH-001: `backend/src/SmartBusinessHub.Licensing` |
| Server Manager | Windows Forms control panel: `backend/src/SmartBusinessHub.Manager` |
| Installer | NSIS: `installer/` → `SmartBusinessHubWebPro-Setup.exe` |

## Guides

- [Installation guide](docs/INSTALLATION_GUIDE.md)
- [Mobile and LAN guide](docs/MOBILE_LAN_GUIDE.md)
- [License guide](docs/LICENSE_GUIDE.md): **read §1, integration status**
- [Administrator guide](docs/ADMIN_GUIDE.md)
- [Build and deployment](docs/BUILD_AND_DEPLOY.md)
- [Test results](docs/TEST_RESULTS.md)
- [Version information](docs/VERSION.md)

## Quick start (developers)

```bash
cd frontend && npm install && npx vitest run && npm run build
cd ../backend && dotnet test                 # needs a local PostgreSQL test role (see BUILD_AND_DEPLOY.md)
../installer/build-installer.sh              # -> artifacts/SmartBusinessHubWebPro-Setup.exe
```

## Open items before commercial release

1. **Smart License Manager Pro:** since 1.0.2 the exact SLM v1.0.x license format is implemented and tested with files produced by SLM's own code and a test key (LICENSE_GUIDE.md §1). Still to do: test with a license signed by your real SLM key, and embed your real public key at build time (`installer/keys/publickey.pem`).
2. **Windows validation:** the installer, services and Server Manager were built but not run on Windows (TEST_RESULTS.md §5).
3. **Visual C++ runtime:** add `installer/redist/vc_redist.x64.exe` to bundle it. Otherwise setup asks the user to install it.
4. **Not implemented:** OCR of purchase invoices, ZATCA phase-2 e-invoicing (the product is not ZATCA-certified), online license revocation.
5. Code-sign the installer and executables.
