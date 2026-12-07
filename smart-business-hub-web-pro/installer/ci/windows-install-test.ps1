# Windows installer test (GitHub Actions windows-latest, run as administrator).
#   -Mode fresh   : silent install of a build on a clean machine; checks services, health, empty database, Installation ID,
#                   shortcuts and that the embedded license key is present.
#   -Mode upgrade : installs the OLD build, creates business data and activates a license, then installs the NEW build in
#                   place and checks that data, users, settings, Installation ID and activation are preserved.
# Test data only. The license used is a TEST license signed with a throw-away test key (backend/tests/.../Fixtures/slm).
param(
  [Parameter(Mandatory)] [ValidateSet('fresh', 'upgrade')] [string] $Mode,
  [Parameter(Mandatory)] [string] $NewSetup,
  [string] $OldSetup,
  [string] $License,
  [string] $ExpectKeyId,
  [string] $Results = "$PWD\results-$Mode.json"
)
$ErrorActionPreference = 'Stop'
$checks = [System.Collections.Generic.List[object]]::new()
function Check($name, [bool] $ok, $detail = '') {
  $checks.Add([pscustomobject]@{ name = $name; ok = $ok; detail = "$detail" })
  Write-Host ($(if ($ok) { 'PASS ' } else { 'FAIL ' }) + $name + $(if ($detail) { " — $detail" } else { '' }))
}
$base = 'http://localhost:5080'
$h = @{ 'X-SBH-Request' = '1' }
function Api($method, $url, $body, $session) {
  $p = @{ Method = $method; Uri = "$base/api$url"; Headers = $h; WebSession = $session; ContentType = 'application/json; charset=utf-8' }
  if ($null -ne $body) { $p.Body = [System.Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Depth 10)) }
  try { Invoke-RestMethod @p } catch { throw "$method $url failed: $($_.Exception.Message) $($_.ErrorDetails.Message)" }
}
function Install($exe, $label) {
  $t = Get-Date
  $p = Start-Process -FilePath $exe -ArgumentList '/S' -Wait -PassThru
  $secs = [int]((Get-Date) - $t).TotalSeconds
  Check "$label setup exited with code 0" ($p.ExitCode -eq 0) "exit $($p.ExitCode) after $secs s"
  for ($i = 0; $i -lt 90; $i++) { try { Invoke-RestMethod "$base/api/health" | Out-Null; break } catch { Start-Sleep 2 } }
  $health = try { Invoke-RestMethod "$base/api/health" } catch { $null }
  Check "$label web server answers /api/health" ($null -ne $health) ($health | ConvertTo-Json -Compress)
  foreach ($svc in 'SBHWebPro', 'SBHWebProDB') {
    $s = Get-Service $svc -ErrorAction SilentlyContinue
    Check "$label service $svc running and automatic" ($s -and $s.Status -eq 'Running' -and $s.StartType -eq 'Automatic') "$($s.Status) $($s.StartType)"
  }
  Get-Content "$env:ProgramData\SmartBusinessHubWebPro\logs\install-latest.log" -ErrorAction SilentlyContinue | Select-Object -Last 15 | ForEach-Object { Write-Host "  log: $_" }
}
function Setup-Company($session, $type) {
  Api POST '/setup' @{ companyName = 'CI Test Store'; companyNameAr = 'متجر اختبار'; vatNumber = '300000000000003'; businessType = $type; branchName = 'Main'; ownerUsername = 'owner'; ownerFullName = 'Owner'; ownerPassword = 'Owner1234' } $session | Out-Null
  Api POST '/auth/login' @{ username = 'owner'; password = 'Owner1234' } $session | Out-Null
}

try {
  if ($Mode -eq 'fresh') {
    Install $NewSetup 'Fresh install:'
    $st = Invoke-RestMethod "$base/api/setup/status"
    Check 'Fresh install starts with an empty business database (setup wizard shown)' ($st.needsSetup -eq $true) ($st | ConvertTo-Json -Compress)
    Check 'Installation ID generated' ($st.installationId -match '^[A-Z0-9]{4}(-[A-Z0-9]{4}){5}$') $st.installationId
    $lp = Invoke-RestMethod "$base/api/license/public"
    Check 'Embedded vendor public key present (status is not "public key missing")' ("$($lp.status)" -notmatch 'public.?key.?missing') $lp.status
    Check 'Business transactions blocked until activation' ($lp.allowsTransactions -eq $false)
    $desk = [Environment]::GetFolderPath('CommonDesktopDirectory')
    Check 'Desktop shortcut created' (Test-Path "$desk\Smart Business Hub Web Pro.url") (Get-ChildItem $desk -Filter 'Smart*' | ForEach-Object Name)
    $s = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    Setup-Company $s 'cafeteria'
    $lic = Api GET '/license' $null $s
    if ($ExpectKeyId) { Check "Trusted key ID is $ExpectKeyId" ("$($lic.formatNote)" -match $ExpectKeyId) $lic.formatNote }
    $prods = Api GET '/products' $null $s
    Check 'No demo products inserted' ($prods.total -eq 0) "products: $($prods.total)"
    $pg = Get-NetTCPConnection -LocalPort 5544 -State Listen -ErrorAction SilentlyContinue
    Check 'PostgreSQL listens on loopback only' ($pg -and -not ($pg | Where-Object { $_.LocalAddress -notin '127.0.0.1', '::1' })) (($pg | ForEach-Object LocalAddress) -join ',')
  }
  else {
    Install $OldSetup 'Old version:'
    $s = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    Setup-Company $s 'hardware'   # 1.0.2 has no cafeteria type; a typical existing customer
    $before = Invoke-RestMethod "$base/api/setup/status"
    Api POST '/license/activate' @{ license = (Get-Content $License -Raw) } $s | Out-Null
    $lic0 = Api GET '/license' $null $s
    Check 'Old version: test license activated' ($lic0.allowsTransactions -eq $true) $lic0.status
    $units = Api GET '/units' $null $s
    $pcs = ($units | Where-Object code -eq 'pcs').id
    $p = Api POST '/products' @{ nameEn = 'Upgrade Test Item'; nameAr = 'صنف اختبار'; baseUnitId = $pcs; sellingPrice = 10; purchasePrice = 4; active = $true; barcodes = @('6280000012345') } $s
    Api POST '/stock/adjust' @{ warehouseId = 1; type = 'opening'; lines = @(@{ productId = $p.id; quantity = 20; unitCost = 4 }) } $s | Out-Null
    $sale = Api POST '/sales' @{ lines = @(@{ productId = $p.id; quantity = 2 }); payments = @(@{ method = 'cash'; amount = 20 }) } $s
    Api POST '/customers' @{ name = 'Upgrade Customer'; phone = '0500000000'; creditLimit = 0; isContractor = $false; priceLevel = 'retail'; active = $true } $s | Out-Null

    Install $NewSetup 'Upgrade:'
    $after = Invoke-RestMethod "$base/api/setup/status"
    Check 'Version after upgrade' ($after.version -like '1.1.0*') $after.version
    Check 'Installation ID preserved' ($after.installationId -eq $before.installationId) "$($before.installationId) -> $($after.installationId)"
    Check 'Users preserved (no setup wizard)' ($after.needsSetup -eq $false)
    $s2 = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    Api POST '/auth/login' @{ username = 'owner'; password = 'Owner1234' } $s2 | Out-Null
    $lic1 = Api GET '/license' $null $s2
    Check 'Activation preserved' ($lic1.allowsTransactions -eq $true -and $lic1.licenseId -eq $lic0.licenseId) "$($lic1.status) $($lic1.licenseId)"
    $pd = Api GET "/products/$($p.id)" $null $s2
    Check 'Product preserved' ($pd.product.nameEn -eq 'Upgrade Test Item' -and $pd.product.nameAr -eq 'صنف اختبار') $pd.product.nameEn
    Check 'Stock preserved (20 - 2 = 18)' ((($pd.stock | Measure-Object quantity -Sum).Sum) -eq 18)
    Check 'Existing products keep stock tracking' ($pd.product.trackStock -eq $true)
    $sd = Api GET "/sales/$($sale.id)" $null $s2
    Check 'Sale preserved' ($sd.sale.total -eq 20) "$($sd.sale.number) $($sd.sale.total)"
    $c = Api GET '/customers?q=Upgrade' $null $s2
    Check 'Customer preserved' ($c.total -ge 1)
    $set = Api GET '/settings' $null $s2
    Check 'Settings preserved; POS mode defaults to retail after upgrade' ($set.name -eq 'CI Test Store' -and $set.posMode -eq 'retail') "$($set.name) / $($set.posMode)"
    # New 1.1.0 features on the upgraded database
    $np = Api POST '/products' @{ nameEn = 'Shawarma'; baseUnitId = $pcs; sellingPrice = 8; active = $true; trackStock = $false; barcodes = @(); options = @(@{ kind = 'size'; name = 'Large'; price = 12 }) } $s2
    $npd = Api GET "/products/$($np.id)" $null $s2
    $sale2 = Api POST '/sales' @{ lines = @(@{ productId = $np.id; quantity = 1; sizeOptionId = $npd.product.options[0].id }); payments = @(@{ method = 'cash'; amount = 12 }); orderType = 'dine_in' } $s2
    $sd2 = Api GET "/sales/$($sale2.id)" $null $s2
    Check 'New cafeteria sale works on the upgraded database' ($sd2.sale.total -eq 12 -and $sd2.sale.orderType -eq 'dine_in') "$($sd2.sale.number) $($sd2.sale.total)"
    $bk = Get-ChildItem "$env:ProgramData\SmartBusinessHubWebPro\backups" -Filter '*pre_upgrade*' -ErrorAction SilentlyContinue
    Check 'Automatic pre-upgrade database backup taken before the schema change' ($bk.Count -ge 1) (($bk | ForEach-Object Name) -join ', ')
  }
}
catch { Check "Unexpected error: $($_.Exception.Message)" $false ($_ | Out-String) }
$checks | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 $Results
$failed = @($checks | Where-Object { -not $_.ok }).Count
Write-Host "`n$($checks.Count - $failed) passed, $failed failed"
exit $(if ($failed) { 1 } else { 0 })
