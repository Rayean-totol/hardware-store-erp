# Smart Business Hub Web Pro: Installation Guide

Version 1.1.0 · Windows 10/11 (64-bit) or Windows Server 2019+

## 1. Before you start

| Requirement | Notes |
|---|---|
| Windows 10/11 64-bit | Administrator account needed to install. |
| 2 GB free disk space | Plus room for your data and backups. |
| Microsoft Visual C++ 2015-2022 Redistributable (x64) | Used by the bundled database. Setup installs it if your copy includes it. Otherwise it stops **before changing anything** and asks you to install it from Microsoft: <https://aka.ms/vs/17/release/vc_redist.x64.exe>. |
| A license file (`.slmlic`) for product **SBH-001** | Issued by Smart License Manager Pro. You can install first and activate later. Without a license, the app opens but business transactions are blocked. |

Smart Business Hub **Desktop** is not modified. Web Pro uses different folders, services, ports and registry keys, so both can run on the same PC.

## 2. Install

1. Run `SmartBusinessHubWebPro-1.1.0-Setup.exe` and accept the Windows administrator prompt.
2. Read the notices and choose the program folder (default `C:\Program Files\Smart Business Hub Web Pro`).
3. **Network** page:
   - **Web server port**: default `5080`. If another program uses it, the next free port is chosen automatically.
   - **Allow phones, tablets and other PCs on this network (LAN)**: tick this if other devices should use the app. A Windows Firewall rule is added for the web port, on **Private and Domain networks only**.
4. Click **Install**. Setup then:
   - copies the program, the Server Manager and a private PostgreSQL 17 database server;
   - creates the data folder `C:\ProgramData\SmartBusinessHubWebPro`, restricted to SYSTEM, Administrators and the installing user;
   - creates an **empty** database `sbh_webpro`. It contains only system reference data (roles, units, chart of accounts) and **no demo records**;
   - registers two Windows services that start automatically:
     - `SBHWebProDB`: the private database, running as *NT AUTHORITY\NetworkService* and listening on `127.0.0.1:5544`, or the next free port;
     - `SBHWebPro`: the web server, restarted automatically if it stops;
   - starts both services and waits until the web server answers. Every step is logged to `logs\install-latest.log`;
   - creates shortcuts: **Smart Business Hub Web Pro** (opens the browser) and **Server Manager**.
5. On the last page, tick **Open Smart Business Hub Web Pro in the browser** and click **Finish**.

### Your existing PostgreSQL is safe

Setup never uses, stops, reconfigures or upgrades any other PostgreSQL installation:

- It uses its own binaries (`…\pgsql\17`), its own data folder (`…\ProgramData\SmartBusinessHubWebPro\pgdata`), its own service name (`SBHWebProDB`) and its own port.
- If the target data folder already contains files that are not a PostgreSQL data folder, setup **refuses to continue** and changes nothing.
- The database listens on `127.0.0.1` only and is **never** opened in the firewall.

## 3. First start (setup wizard)

Open the app (desktop shortcut, or `http://localhost:5080`). The first-run wizard asks for:

1. **Company**: name in English and Arabic, VAT number, CR number, address.
2. **Business type**: hardware, building materials, electrical, plumbing, supermarket, grocery, bakery, wholesale, retail or general trading. This enables the matching modules. You can change modules later in **Settings → Modules**.
3. **VAT**: rate (default 15%) and whether prices include VAT.
4. **Owner account**: user name and a strong password (at least 8 characters; longer is better).

Then sign in with the owner account.

## 4. Activate the license

Go to **Administration → License**:

1. Copy the **Installation ID** and send it to your vendor.
2. When you receive the `.slmlic` file, upload it (or paste its text) and click **Activate**.

See **LICENSE_GUIDE.md** for expiry, renewal and limits.

## 5. Upgrade

Run the new `SmartBusinessHubWebPro-1.1.0-Setup.exe` over the existing installation.

- Setup detects the existing configuration, stops the services, replaces the program files and starts the services again.
- A license public key installed by hand in `app\license\` is kept. A copy is also saved in `ProgramData\SmartBusinessHubWebPro\license\program-license-backup\`. The Installation ID and the activated license stay the same.
- **All data and settings are kept.** The database is not re-created.
- If the new version changes the database schema, the server first takes an automatic **pre-upgrade backup** (`backups\sbh-backup-…-pre_upgrade.zip`). Then it applies additive migrations. If that backup fails, the upgrade stops and the data is left unchanged.

## 6. Repair an unfinished or broken installation

Run `SmartBusinessHubWebPro-1.1.0-Setup.exe` again: setup is safe to repeat.

- **An earlier attempt stopped during "Preparing the database"** (for example the 1.0.0 problem): setup stops the leftover database process, which belongs to this product only. If it cannot complete the unfinished database folder, it **moves it aside** to `pgdata.incomplete-<date>`; the folder is kept, not deleted, and holds no business data. Then setup creates a clean one, registers both services, starts them and waits until the web server answers.
- **Services missing or stopped** on an installation that already has `config\server.json`: setup keeps every setting and all data, registers the missing services and starts them.
- **Protection rule:** if `config\server.json` is missing but the server has clearly run before (data-protection keys, server logs or backups exist), setup does **not** re-create anything automatically. It stops with instructions to restore `config\server.json` (a copy is kept as `server.json.previous`).

## 7. Uninstall

Use **Settings → Apps → Smart Business Hub Web Pro → Uninstall**, or the Start-menu **Uninstall** shortcut.

- Removes: program files, both services, shortcuts, the firewall rule.
- **Keeps:** `C:\ProgramData\SmartBusinessHubWebPro` (database, backups, uploads, license, document locker). Reinstalling uses this data again.
- To erase all data permanently, first copy a backup elsewhere. Then delete that folder manually.

## 8. Troubleshooting

| Problem | What to do |
|---|---|
| Browser shows "can't reach this page" | Open **Server Manager**: check that both services are *running* and see the log. Click **Start** or **Restart**. |
| Setup says the Visual C++ runtime is missing | Install it from <https://aka.ms/vs/17/release/vc_redist.x64.exe>, then run setup again. |
| "Server setup failed" | Click **Yes** to open the setup log (`C:\ProgramData\SmartBusinessHubWebPro\logs\install-latest.log`). It lists every step and the last lines of the database server log. Nothing was deleted. Fix the cause (often antivirus blocking `postgres.exe`, or low disk space) and run setup again; it resumes. |
| "Installed, but the web server has not answered yet" | It may still be starting. Wait a minute and open **Server Manager**. If it stays stopped, see `logs\server-*.log` and `logs\install-latest.log`. |
| Port already used | Setup picks the next free port. To change it later: **Server Manager → Network settings**. |
| Other devices cannot connect | See **MOBILE_LAN_GUIDE.md**. |
| "Public key missing" on the License page | The installer was built without the vendor's license public key. Either install a build made with `installer/keys/publickey.pem` (see BUILD_AND_DEPLOY.md), or copy the `publickey.pem` exported from Smart License Manager Pro (Integration SDK page) to `C:\Program Files\Smart Business Hub Web Pro\app\license\publickey.pem` and restart the `SBHWebPro` service. Setup keeps that file during upgrades. |
| "The license signature is not valid … signed with key ID X, but this installation trusts key ID Y" | The license was issued by an SLM installation with a different signing key than the installed `publickey.pem`. Export `publickey.pem` from the SLM that issued the license, or issue the license again from the matching SLM. |
| "This license is bound to device '…', not to this installation" | In SLM, the license's Device ID must be this PC's **Installation ID** (Administration → License). Issue a replacement with the correct Device ID. |

Files and folders:

| What | Where |
|---|---|
| Program | `C:\Program Files\Smart Business Hub Web Pro\` (`app`, `manager`, `pgsql\17`, `docs`) |
| Data | `C:\ProgramData\SmartBusinessHubWebPro\` (`pgdata`, `backups`, `uploads`, `locker`, `license`, `logs`, `config`) |
| Server settings | `config\server.json` (port, LAN, HTTPS certificate, database connection; contains a generated password, admin-only) |
| Logs | `logs\server-YYYYMMDD.log` (web server, kept 30 days), `logs\postgresql\` (database server), `logs\install-latest.log` and `logs\install-*.log` (each setup run), `logs\setup.log` (installer steps) |
