# Smart Business Hub Web Pro

A business management web app for shops and trading businesses in Saudi Arabia: POS, inventory, purchasing, customers, double-entry accounting and reports. It is built for hardware and building-materials stores and also suits supermarkets, groceries, cafeterias and restaurants (touch POS with photos, sizes and add-ons, kitchen tickets), wholesale and general trading.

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
| Installer | NSIS: `installer/` → `SmartBusinessHubWebPro-<version>-Setup.exe` (vendor public key embedded) |
| Manuals | Printable PDF manuals (owner, installation, daily use; EN/AR, owner guide in Bengali): `docs/manuals/` → `node docs/manuals/build-manuals.cjs` |
| End-to-end test | Playwright against a real server and PostgreSQL: `e2e/run-e2e.sh` |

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
../installer/build-installer.sh              # -> artifacts/SmartBusinessHubWebPro-<version>-Setup.exe
```

## Open items before commercial release

1. **Smart License Manager Pro:** the exact SLM v1.0.x license format is implemented and tested with files produced by SLM's own code and a test key (LICENSE_GUIDE.md §1). Since 1.1.0 your vendor public key (key ID `D9DE3101BB99BC6A`) is embedded in the installer. Still to do: activate one license signed by your real SLM key on a test PC.
2. **Windows validation:** since 1.1.0, a fresh silent install and an in-place upgrade from 1.0.2 pass on GitHub's Windows runners (TEST_RESULTS.md §4). Still to do: a real customer PC, the interactive setup pages, Server Manager and a physical receipt printer.
3. **Visual C++ runtime:** add `installer/redist/vc_redist.x64.exe` to bundle it. Otherwise setup asks the user to install it.
4. **Not implemented:** OCR of purchase invoices (menus are supported since 1.1.0), ZATCA phase-2 e-invoicing (the product is not ZATCA-certified), online license revocation.
5. Code-sign the installer and executables.
