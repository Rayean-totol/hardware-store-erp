# SLM fixture generator (test tool)

Creates the license files in `backend/tests/SmartBusinessHub.Tests/Fixtures/slm` with **Smart License Manager Pro's own code**:

- `SLM.Data.LicenseService.Issue` and `ApplyRenewal`, which call `SLM.Licensing.LicenseSigner`;
- a temporary SLM SQLite database;
- a throw-away P-256 **test** key.

It writes only the public key (`publickey.pem`) and its SLM key ID (`keyid.txt`). The test private key exists only in memory. Then it cross-checks every file with SLM's own `LicenseVerifier`.

```bash
git clone https://github.com/Rayean-totol/smart-license-manager-pro ../smart-license-manager-pro   # tested at 52b8107
dotnet run -p:SlmSource=/path/to/smart-license-manager-pro -- /tmp/slm-out CADJ-9UKL-G9PR-SFYE-R857-3X3F 2026-12-06T12:00:00Z
```

`CADJ-9UKL-G9PR-SFYE-R857-3X3F` is the Installation ID of the test app: machine identity `test-machine-1` plus the seed in `SlmFixtureTests.cs`.

Do not commit the generated `slm.db`. It is a scratch SLM database.

Never use this tool with the real SLM signing key. It is not part of the product or its installer.
