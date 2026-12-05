# Smart Business Hub Web Pro: Mobile and LAN Guide

Any phone, tablet or PC on the same network can use the app in a web browser. Nothing is installed on those devices. All data stays on the server PC.

## 1. Turn on LAN access (server PC)

1. Open **Server Manager** (Start menu → Smart Business Hub Web Pro → Server Manager).
2. Under **Network settings**, tick **Allow access from other devices on this network (LAN)**.
3. Click **Save and restart server**.

The panel then:

- sets the server to listen on all network adapters;
- adds the Windows Firewall rule **"Smart Business Hub Web Pro"** for the web port on **Private** and **Domain** networks.

**Public networks are never opened.** If Windows classifies your shop's network as *Public*, switch it to *Private*: Windows Settings → Network → your connection → **Private network**.

## 2. Connect a phone or tablet

1. Connect it to the **same Wi-Fi / network** as the server PC.
2. In Server Manager, select a LAN address (for example `http://192.168.1.20:5080`) and scan the **QR code** with the phone's camera. Or type the address into the browser.
3. Sign in with your own user account.

Tips:

- Give the server PC a **fixed IP address** (a DHCP reservation in your router) so the address does not change.
- The app adapts to small screens. The POS, product lookup, stock counts and customer statements all work on phones.
- Each browser that signs in is registered as a **device**. If your license limits devices, an administrator can remove old ones under **Users → Devices**.

## 3. HTTPS (needed for the camera scanner and "install as app")

Browsers allow the **camera barcode scanner** and **installing the app (PWA)** only on secure pages. `http://localhost` on the server PC counts as secure; a LAN address over plain `http://` does **not**. Over plain HTTP on the LAN, everything else works, including USB/Bluetooth barcode scanners, which type like keyboards.

To enable HTTPS:

1. Obtain a certificate (`.pfx`) for the server's name or IP, for example from your company's internal CA. A self-signed certificate also works, but each device must trust it.
2. Copy it to `C:\ProgramData\SmartBusinessHubWebPro\config\server.pfx`.
3. Edit `config\server.json` (as administrator) and add to the `Server` section:

   ```json
   "HttpsPort": 5443,
   "CertificatePath": "C:\\ProgramData\\SmartBusinessHubWebPro\\config\\server.pfx",
   "CertificatePassword": "your-pfx-password"
   ```

4. In Server Manager, click **Save and restart server**. This also adds the HTTPS port to the firewall rule. The address list then shows `https://…:5443` addresses.

## 4. Optional cloud / remote access

The server is designed for the local network. **Never expose PostgreSQL to the internet.** The database listens on 127.0.0.1 only, and that must stay unchanged.

To reach the web app from outside the shop, use a VPN, for example your router's VPN or a mesh VPN such as WireGuard-based services. Opening the web port directly on the internet is not recommended. If you do it anyway, use HTTPS with a valid certificate, strong passwords and a reverse proxy.

## 5. Offline behaviour

- The server runs entirely on your PC and works **without internet**.
- Devices need a network connection **to the server PC** (Wi-Fi/LAN), not to the internet.
- The app's files are cached by the browser after the first visit, so the screens load quickly. Sales are always saved on the server, never only on the phone, so they cannot be lost if a device breaks.

## 6. Troubleshooting

| Symptom | Check |
|---|---|
| Phone cannot open the address | Same Wi-Fi? Network set to **Private**? LAN ticked in Server Manager? Some guest Wi-Fi networks block devices from reaching each other ("client isolation"). |
| It worked yesterday, not today | The server PC's IP changed. Use a DHCP reservation. |
| Camera button not shown in POS | Page is not HTTPS (see section 3), or the browser does not support barcode detection. Chrome and Edge on Android do. Use a hardware scanner instead. |
| "Device limit reached" | Remove an unused device in **Users → Devices**, or ask your vendor for a license with more devices. |
