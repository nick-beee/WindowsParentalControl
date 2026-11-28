# Puts a PENDING Grace Request for a user into the database (`VmTool grace`) and declines it through the web admin
# API, so that the Session Agent shows the decline toast. Since #53, /api/request needs a Request Token from the
# Request Window, so the script does not send the request over HTTP. It signs in with the next TOTP code first.
# Run `VmTool totp setup` one time before.
param([string]$User = 'Kid', [int]$Minutes = 10, [string]$Reason = 'VM test')
$vmTool = Join-Path $PSScriptRoot '..\tools\VmTool'
$created = (dotnet run --project $vmTool -- grace $User $Minutes $Reason | Select-Object -Last 1)
if ($LASTEXITCODE -ne 0 -or $created -notmatch 'grace request (\d+)') { throw "No Grace Request: $created" }
$id = [int]$Matches[1]
$created
$code = (dotnet run --project $vmTool -- totp code | Select-Object -Last 1)
if ($LASTEXITCODE -ne 0 -or -not $code) { throw "No TOTP code: run VmTool totp setup first" }
$code = $code.Trim()
Invoke-WebRequest -UseBasicParsing -Method Post -Uri http://127.0.0.1:5050/api/admin/login -Body @{ code = $code } -SessionVariable admin | Out-Null
if (-not ($admin.Cookies.GetCookies('http://127.0.0.1:5050') | Where-Object Name -eq 'pc_admin_session')) { throw "Login failed with code $code" }
Get-Date -Format HH:mm:ss.fff
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:5050/api/admin/resolve-request -WebSession $admin -ContentType application/json `
    -Body (@{ requestId = $id; action = 'deny' } | ConvertTo-Json) | ConvertTo-Json -Compress
"declined request $id"
