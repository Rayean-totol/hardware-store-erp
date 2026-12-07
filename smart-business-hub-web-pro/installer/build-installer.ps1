# Builds SmartBusinessHubWebPro-<version>-Setup.exe on Windows (needs: .NET 8 SDK, Node.js 18+/npm, NSIS 3 with makensis.exe on PATH,
# and tar.exe, which ships with Windows 10 1803+). Same optional inputs as build-installer.sh:
#   installer\vendor-publickey.pem    software owner's Smart License Manager Pro PUBLIC key (committed); installer\keys\publickey.pem overrides it
#   installer\redist\vc_redist.x64.exe  Microsoft Visual C++ 2015-2022 x64 redistributable
# Usage: powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Out = if ($env:OUT) { $env:OUT } else { Join-Path $Root 'artifacts' }
$Stage = Join-Path $Out 'stage'; $Cache = Join-Path $Out 'cache'
$Version = ([xml](Get-Content (Join-Path $Root 'backend\Directory.Build.props'))).Project.PropertyGroup.Version
$PgPkg = if ($env:PG_PKG_VERSION) { $env:PG_PKG_VERSION } else { '17.12.0-beta.19' }
$PgMajor = $PgPkg.Split('.')[0]

function Step($m) { Write-Host "== $m" -ForegroundColor Cyan }
function Run($exe, [string[]]$a) { & $exe @a; if ($LASTEXITCODE -ne 0) { throw "$exe failed ($LASTEXITCODE)" } }

if (-not (Get-Command makensis.exe -ErrorAction SilentlyContinue)) { throw 'makensis.exe (NSIS 3) is not on PATH.' }
if (Test-Path $Stage) { Remove-Item $Stage -Recurse -Force }
'app','manager','pgsql','docs' | ForEach-Object { New-Item -ItemType Directory -Force (Join-Path $Stage $_) | Out-Null }
New-Item -ItemType Directory -Force $Cache | Out-Null

Step '1/5 Frontend'
Push-Location (Join-Path $Root 'frontend'); try { Run npm @('ci','--no-audit','--no-fund'); Run npm @('run','build') } finally { Pop-Location }
$www = Join-Path $Root 'backend\src\SmartBusinessHub.Api\wwwroot'
if (Test-Path $www) { Remove-Item $www -Recurse -Force }
Copy-Item (Join-Path $Root 'frontend\dist') $www -Recurse

Step '2/5 Web server'
$pub = @('publish', (Join-Path $Root 'backend\src\SmartBusinessHub.Api'), '-c','Release','-r','win-x64','--self-contained','true','-o',(Join-Path $Stage 'app'))
$key = Join-Path $Root 'installer\keys\publickey.pem'
if (-not (Test-Path $key)) { $key = Join-Path $Root 'installer\vendor-publickey.pem' }
if (Test-Path $key) {
  if (Select-String -Path $key -Pattern 'PRIVATE KEY' -Quiet) { throw "$key contains a PRIVATE key. Refusing to build." }
  $pub += "-p:SlmPublicKeyPath=$key"; Write-Host '   embedding license PUBLIC key'
} else { Write-Warning 'No license public key found: transactions stay blocked until a build with the key is installed.' }
Run dotnet $pub
Remove-Item (Join-Path $Stage 'app\*.pdb'), (Join-Path $Stage 'app\appsettings.Development.json') -ErrorAction SilentlyContinue

Step '3/5 Server Manager'
Run dotnet @('publish', (Join-Path $Root 'backend\src\SmartBusinessHub.Manager'), '-c','Release','-r','win-x64','--self-contained','true',
  '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-o',(Join-Path $Stage 'manager'))
Remove-Item (Join-Path $Stage 'manager\*.pdb') -ErrorAction SilentlyContinue

Step "4/5 PostgreSQL $PgPkg"
$tgz = Join-Path $Cache "embedded-postgres-windows-x64-$PgPkg.tgz"
if (-not (Test-Path $tgz)) {
  Push-Location $Cache; try { Run npm @('pack', "@embedded-postgres/windows-x64@$PgPkg", '--silent'); Move-Item (Get-ChildItem 'embedded-postgres-windows-x64-*.tgz' | Select-Object -First 1) $tgz -Force } finally { Pop-Location }
}
$pg = Join-Path $Cache 'pg'; if (Test-Path $pg) { Remove-Item $pg -Recurse -Force }; New-Item -ItemType Directory $pg | Out-Null
Run tar @('-xzf', $tgz, '-C', $pg)
'bin','lib','share' | ForEach-Object { Copy-Item (Join-Path $pg "package\native\$_") (Join-Path $Stage 'pgsql') -Recurse }
Remove-Item (Join-Path $Stage 'pgsql\bin\wx*.dll') -ErrorAction SilentlyContinue

Step '5/5 Documentation and installer'
Copy-Item (Join-Path $Root 'docs\*.md') (Join-Path $Stage 'docs')
Copy-Item (Join-Path $Root 'installer\LICENSE-NOTICES.txt') (Join-Path $Stage 'docs')
$defs = @("-DVERSION=$Version", "-DSTAGE=$Stage", "-DOUTFILE=$(Join-Path $Out "SmartBusinessHubWebPro-$Version-Setup.exe")", "-DPGMAJOR=$PgMajor")
$vc = Join-Path $Root 'installer\redist\vc_redist.x64.exe'
if (Test-Path $vc) { $defs += "-DVCREDIST=$vc" } else { Write-Host '   NOTE: no bundled Visual C++ redistributable; setup asks for it when missing.' }
Run makensis.exe ($defs + @('-V3', (Join-Path $Root 'installer\SmartBusinessHubWebPro.nsi')))
$exe = Join-Path $Out "SmartBusinessHubWebPro-$Version-Setup.exe"
(Get-FileHash $exe -Algorithm SHA256).Hash.ToLower() + "  SmartBusinessHubWebPro-$Version-Setup.exe" | Set-Content "$exe.sha256"
Get-Item $exe | Format-List Name, Length, LastWriteTime
