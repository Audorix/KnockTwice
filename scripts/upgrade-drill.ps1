<#
.SYNOPSIS
  Disposable upgrade and failed-upgrade recovery drill with Docker and PostgreSQL.

.DESCRIPTION
  Follows the upgrade order in docs/database-migrations.md on throwaway data, never on a real
  installation:

    1. Starts PostgreSQL in a container, migrates it with the OLD API image and adds data: two
       accounts, a contact, an organization, a direct conversation and a message with an
       attachment.
    2. Stops the API and takes a backup (pg_dump --format=custom plus the data volume). Starts the
       NEW image and checks that /health/ready reports not ready before migrate, runs migrate
       (twice, to show it is idempotent), starts the API and checks the accounts, contact,
       organization, history and attachment (SHA-256), then sends a new message.
    3. Failed-upgrade recovery: drops the upgraded database, restores the pre-upgrade backup and
       data volume, starts the OLD image again and checks the data is exactly as before the upgrade.

  The API runs with ASPNETCORE_ENVIRONMENT=Development so the plain-HTTP test client keeps its
  sign-in cookie, and with Identity:AutoConfirmEmail so test accounts need no email. Containers,
  volumes and the network are named "ktupg-*" and removed at the end (unless -Keep). Passwords are
  generated per run and never written to disk.

  Needs Docker and both API images. Build an older release from its tag, for example:

    git worktree add --detach ../kt-1.0.0 v1.0.0
    docker build -f docker/api.Dockerfile -t knocktwice-upgrade-test/api:1.0.0 ../kt-1.0.0

  (v1.0.0 needs -p:TreatWarningsAsErrors=false added to the dotnet publish line of its
  Dockerfile: newer SDK images report CA1861 in its migration files.)

.EXAMPLE
  ./scripts/upgrade-drill.ps1 -OldImage knocktwice-upgrade-test/api:1.0.0 -NewImage ikemyle/knocktwice-api:1.1.0
#>
param(
  [Parameter(Mandatory)] [string] $OldImage,
  [string] $NewImage = 'ikemyle/knocktwice-api:1.1.0',
  [int] $Port = 5095,
  [switch] $Keep
)
# Native commands are checked through $LASTEXITCODE; 'Stop' would turn any docker stderr line
# into a terminating error in Windows PowerShell 5.1.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Net.Http
$p = 'ktupg'
$pgPass = [guid]::NewGuid().ToString('N')
$userPass = 'upgrade horse battery ' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$baseUrl = "http://127.0.0.1:$Port"
$checks = New-Object System.Collections.Generic.List[string]

function Invoke-Docker { & docker @args; if ($LASTEXITCODE -ne 0) { throw "docker $($args[0]) $($args[1]) failed ($LASTEXITCODE)" } }
function Hide-Docker { & docker @args 2>$null | Out-Null }

$conn = "Host=$p-pg;Port=5432;Database=chatx;Username=chatx;Password=$pgPass"
function Get-ApiEnv {
  @('-e', 'ASPNETCORE_ENVIRONMENT=Development', '-e', 'Database__Provider=PostgreSql',
    '-e', "Database__ConnectionString=$conn", '-e', 'Database__MigrateOnStartup=false',
    '-e', 'Setup__Completed=true', '-e', 'Setup__SettingsPath=/app/data/chatx.settings.json',
    '-e', 'Storage__Local__Path=/app/data/attachments', '-e', 'Identity__AutoConfirmEmail=true',
    '-e', 'Captcha__Provider=None', '-e', 'DemoData__Enabled=false', '-e', "App__PublicBaseUrl=$baseUrl",
    '-e', 'Email__Provider=Smtp', '-e', 'Email__Smtp__Host=localhost')
}
function Invoke-Migrate([string] $image) {
  $out = & docker run --rm --network "$p-net" -v "${p}-data:/app/data" @(Get-ApiEnv) $image migrate 2>&1
  if ($LASTEXITCODE -ne 0) { $out | Select-Object -Last 20 | Out-Host; throw "migrate with $image failed" }
}
function Start-Api([string] $image, [switch] $ExpectNotReady) {
  Invoke-Docker run -d --name "$p-api" --network "$p-net" -p "127.0.0.1:${Port}:8080" -v "${p}-data:/app/data" @(Get-ApiEnv) $image | Out-Null
  $last = ''
  for ($i = 0; $i -lt 90; $i++) {
    Start-Sleep -Milliseconds 700
    try {
      $r = Invoke-WebRequest "$baseUrl/health/ready" -UseBasicParsing -TimeoutSec 2
      if ($r.StatusCode -eq 200) { return 200 }
    } catch {
      if ($_.Exception.Response) {
        $last = [int]$_.Exception.Response.StatusCode
        if ($ExpectNotReady -and $last -eq 503) { return 503 }
      }
    }
    $state = (& docker inspect -f '{{.State.Running}}' "$p-api" 2>$null)
    if ($state -ne 'true') { & docker logs --tail 30 "$p-api" | Out-Host; throw "API ($image) stopped" }
  }
  & docker logs --tail 30 "$p-api" | Out-Host; throw "API ($image) not ready (last: $last)"
}
function Stop-Api { Hide-Docker rm -f "$p-api" }
function Invoke-Psql([string] $db, [string] $sql) {
  $sql = $sql.Replace('"', '\"') # Windows PowerShell 5.1 drops unescaped quotes in native arguments
  $out = & docker exec -e "PGPASSWORD=$pgPass" "$p-pg" psql -U chatx -d $db -v ON_ERROR_STOP=1 -tA -c $sql 2>&1
  if ($LASTEXITCODE -ne 0) { throw "psql: $out" }
  return ($out | Out-String).Trim()
}

function New-Browser {
  $h = New-Object System.Net.Http.HttpClientHandler; $h.CookieContainer = New-Object System.Net.CookieContainer
  $c = New-Object System.Net.Http.HttpClient($h); $c.BaseAddress = [Uri] $baseUrl
  [pscustomobject]@{ Client = $c; Csrf = $null; Id = $null }
}
function Send-Request($b, [string] $method, [string] $path, $body = $null, $content = $null) {
  $req = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($method)), $path)
  if ($method -ne 'GET') {
    if (-not $b.Csrf) { $b.Csrf = (Send-Request $b 'GET' '/api/v1/auth/csrf').token }
    $req.Headers.Add('X-CSRF-TOKEN', $b.Csrf)
  }
  if ($null -ne $body) { $req.Content = New-Object System.Net.Http.StringContent(($body | ConvertTo-Json -Depth 6), [Text.Encoding]::UTF8, 'application/json') }
  if ($null -ne $content) { $req.Content = $content }
  $res = $b.Client.SendAsync($req).GetAwaiter().GetResult()
  $text = $res.Content.ReadAsStringAsync().GetAwaiter().GetResult()
  if (-not $res.IsSuccessStatusCode) { throw "$method $path -> $([int]$res.StatusCode) $text" }
  if ($text) { return $text | ConvertFrom-Json }
}
function Connect-Person([string] $email) {
  $b = New-Browser
  Send-Request $b 'POST' '/api/v1/auth/login' @{ email = $email; password = $userPass; rememberMe = $false } | Out-Null
  $b.Csrf = $null; $b.Id = (Send-Request $b 'GET' '/api/v1/users/me').id; return $b
}
function Assert-That([bool] $ok, [string] $what) {
  if (-not $ok) { throw "FAILED: $what" }
  $checks.Add($what); Write-Host "  ok  $what" -ForegroundColor Green
}
function Get-Sha([byte[]] $bytes) { [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($bytes)).Replace('-', '') }
function Get-Messages($b, $convId) { @((Send-Request $b 'GET' "/api/v1/conversations/$convId/history").items | Where-Object { $_.kind -eq 'message' }) }

function Test-Data([string] $label, $direct, $attachment, [string] $sha, $organization) {
  $ana = Connect-Person 'ana@upgrade.test'; $ben = Connect-Person 'ben@upgrade.test'
  Assert-That ($null -ne $ana.Id -and $null -ne $ben.Id) "$label - both accounts sign in with their passwords"
  $orgs = @(Send-Request $ana 'GET' '/api/v1/organizations')
  Assert-That (@($orgs | Where-Object { $_.id -eq $organization.id -and $_.name -eq 'Upgrade Drill Org' }).Count -eq 1) "$label - the organization is there"
  $contacts = @(Send-Request $ben 'GET' '/api/v1/contacts')
  Assert-That (@($contacts | Where-Object { $_.user.id -eq $ana.Id }).Count -eq 1) "$label - the contact is there"
  $msg = @(Get-Messages $ben $direct.id | Where-Object { $_.body -eq 'Before the upgrade' })
  Assert-That ($msg.Count -eq 1) "$label - the message is in the history"
  Assert-That ($msg[0].attachments[0].id -eq $attachment.id) "$label - the message still refers to its attachment"
  $dl = $ben.Client.GetAsync("/api/v1/attachments/$($attachment.id)/content").GetAwaiter().GetResult()
  Assert-That $dl.IsSuccessStatusCode "$label - the attachment downloads"
  Assert-That ((Get-Sha $dl.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()) -eq $sha) "$label - the attachment content is identical (SHA-256)"
  return @{ Ana = $ana; Ben = $ben }
}

try {
  foreach ($img in @($OldImage, $NewImage)) { Invoke-Docker image inspect $img | Out-Null }
  Write-Host "==> Upgrade drill: $OldImage -> $NewImage (PostgreSQL)" -ForegroundColor Cyan
  Hide-Docker network create "$p-net"
  Invoke-Docker run -d --name "$p-pg" --network "$p-net" -e POSTGRES_DB=chatx -e POSTGRES_USER=chatx -e "POSTGRES_PASSWORD=$pgPass" -v "${p}-pg:/var/lib/postgresql" postgres:18-alpine | Out-Null
  for ($i = 0; $i -lt 60; $i++) { Start-Sleep 1; & docker exec "$p-pg" pg_isready -U chatx -d chatx 2>$null | Out-Null; if ($LASTEXITCODE -eq 0) { break } }
  Start-Sleep 2

  # 1. Old version with data ------------------------------------------------------------------
  Invoke-Migrate $OldImage
  $oldMigrations = [int](Invoke-Psql chatx 'select count(*) from "__EFMigrationsHistory"')
  Start-Api $OldImage | Out-Null
  Write-Host "  old version running ($oldMigrations migrations applied)"
  foreach ($person in @(@('ana@upgrade.test', 'Ana Upgrade'), @('ben@upgrade.test', 'Ben Upgrade'))) {
    Send-Request (New-Browser) 'POST' '/api/v1/auth/register' @{ email = $person[0]; password = $userPass; displayName = $person[1]; captchaToken = 't' } | Out-Null
  }
  $ana = Connect-Person 'ana@upgrade.test'; $ben = Connect-Person 'ben@upgrade.test'
  Send-Request $ana 'POST' '/api/v1/contacts/requests' @{ userId = $ben.Id } | Out-Null
  Send-Request $ben 'POST' '/api/v1/contacts/requests' @{ userId = $ana.Id } | Out-Null
  $direct = Send-Request $ana 'POST' '/api/v1/conversations/direct' @{ userId = $ben.Id }
  $organization = Send-Request $ana 'POST' '/api/v1/organizations' @{ name = 'Upgrade Drill Org' }
  $png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==')
  $form = New-Object System.Net.Http.MultipartFormDataContent
  $file = New-Object System.Net.Http.ByteArrayContent(, $png)
  $file.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue('image/png')
  $form.Add($file, 'file', 'upgrade.png')
  $attachment = Send-Request $ana 'POST' "/api/v1/conversations/$($direct.id)/attachments" -content $form
  Send-Request $ana 'POST' "/api/v1/conversations/$($direct.id)/messages" @{ clientMessageId = 'upg-1'; body = 'Before the upgrade'; attachmentIds = @($attachment.id) } | Out-Null
  $sha = Get-Sha $png
  Test-Data 'Old version' $direct $attachment $sha $organization | Out-Null

  # 2. Back up, then upgrade ------------------------------------------------------------------
  Stop-Api
  Invoke-Docker exec -e "PGPASSWORD=$pgPass" "$p-pg" pg_dump -U chatx -d chatx --format=custom -f /tmp/pre-upgrade.dump
  Invoke-Docker run --rm -v "${p}-data:/data" -v "${p}-backup:/backup" alpine tar czf /backup/data.tgz -C /data .
  Write-Host '  pre-upgrade backup taken (pg_dump --format=custom + data volume)'

  $status = Start-Api $NewImage -ExpectNotReady
  Assert-That ($status -eq 503) 'New version before migrate - /health/ready reports not ready'
  Stop-Api
  Invoke-Migrate $NewImage
  $newMigrations = [int](Invoke-Psql chatx 'select count(*) from "__EFMigrationsHistory"')
  Assert-That ($newMigrations -gt $oldMigrations) "Upgrade migrate applied $($newMigrations - $oldMigrations) new migrations ($oldMigrations -> $newMigrations)"
  Invoke-Migrate $NewImage
  Assert-That ([int](Invoke-Psql chatx 'select count(*) from "__EFMigrationsHistory"') -eq $newMigrations) 'Running migrate again changes nothing'
  Start-Api $NewImage | Out-Null
  Assert-That $true 'New version - /health/ready reports ready'
  $people = Test-Data 'After upgrade' $direct $attachment $sha $organization
  Send-Request $people.Ben 'POST' "/api/v1/conversations/$($direct.id)/messages" @{ clientMessageId = 'upg-2'; body = 'After the upgrade' } | Out-Null
  Assert-That (@(Get-Messages $people.Ana $direct.id | Where-Object { $_.body -eq 'After the upgrade' }).Count -eq 1) 'After upgrade - new messages can be sent and read'

  # 3. Failed-upgrade recovery: restore the pre-upgrade backup and run the old version again ----
  Stop-Api
  Invoke-Psql postgres 'DROP DATABASE chatx WITH (FORCE)' | Out-Null
  Invoke-Psql postgres 'CREATE DATABASE chatx' | Out-Null
  Invoke-Docker exec -e "PGPASSWORD=$pgPass" "$p-pg" pg_restore -U chatx -d chatx --no-owner --exit-on-error /tmp/pre-upgrade.dump
  Invoke-Docker run --rm -v "${p}-data:/data" -v "${p}-backup:/backup" alpine sh -c 'rm -rf /data/* && tar xzf /backup/data.tgz -C /data'
  Assert-That ([int](Invoke-Psql chatx 'select count(*) from "__EFMigrationsHistory"') -eq $oldMigrations) 'Recovery - the restored database is at the old schema version'
  Invoke-Migrate $OldImage
  Start-Api $OldImage | Out-Null
  $people = Test-Data 'Recovery (old version on the pre-upgrade backup)' $direct $attachment $sha $organization
  Assert-That (@(Get-Messages $people.Ben $direct.id | Where-Object { $_.body -eq 'After the upgrade' }).Count -eq 0) 'Recovery - the data is exactly as before the upgrade'
  Send-Request $people.Ana 'POST' "/api/v1/conversations/$($direct.id)/messages" @{ clientMessageId = 'upg-3'; body = 'After the recovery' } | Out-Null
  Assert-That $true 'Recovery - new messages can be sent on the recovered installation'

  Write-Host "==> Upgrade drill passed: $($checks.Count) checks" -ForegroundColor Green
}
finally {
  if (-not $Keep) {
    Stop-Api
    Hide-Docker rm -f "$p-pg"
    foreach ($v in @("$p-pg", "$p-data", "$p-backup")) { Hide-Docker volume rm $v }
    Hide-Docker network rm "$p-net"
  }
}
