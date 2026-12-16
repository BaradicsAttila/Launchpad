# LaunchPad - interactive release (Velopack + GitHub Releases)
# Run:       .\release.ps1
# Optional:  .\release.ps1 1.0.3   (skips the version question)
param(
  [string]$Version
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

function Ask-YesNo([string]$question, [bool]$default = $false) {
  $hint = if ($default) { "[Y/n]" } else { "[y/N]" }
  while ($true) {
    $answer = (Read-Host "$question $hint").Trim().ToLower()
    if ($answer -eq "") { return $default }
    if ($answer -in @("y", "yes")) { return $true }
    if ($answer -in @("n", "no")) { return $false }
    Write-Host "Please answer y (yes) or n (no)." -ForegroundColor Yellow
  }
}

function Run([string]$label, [scriptblock]$command) {
  Write-Host "`n>>> $label" -ForegroundColor Cyan
  & $command
  if ($LASTEXITCODE -ne 0) { throw "$label failed (exit code: $LASTEXITCODE)." }
}

function Get-LatestRelease([string]$owner, [string]$name) {
  try {
    $release = Invoke-RestMethod "https://api.github.com/repos/$owner/$name/releases/latest" `
      -Headers @{ "User-Agent" = "LaunchPad-release" } -TimeoutSec 15
    return ([string]$release.tag_name).TrimStart("v", "V")
  }
  catch {
    return $null   # no release yet, or no internet connection
  }
}

function Read-Token {
  $secure = Read-Host "Enter your GitHub token (hidden while typing)" -AsSecureString
  $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
  try { return ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)).Trim() }
  finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

function Main {
  Write-Host ""
  Write-Host "=== LaunchPad release ===" -ForegroundColor Green

  # ---- 1) Repo URL, read from UpdateService.cs (so it only lives in one place)
  $servicePath = Join-Path $PSScriptRoot "Services\UpdateService.cs"
  if (-not (Test-Path $servicePath)) { throw "Cannot find $servicePath. Keep this script in the project root." }

  $serviceText = Get-Content $servicePath -Raw
  if ($serviceText -notmatch 'GitHubRepoUrl\s*=\s*"([^"]+)"') { throw "Cannot find GitHubRepoUrl in UpdateService.cs." }

  $repo = $Matches[1].Trim().TrimEnd("/")
  if ($repo -match "NEVED/REPO") { throw "UpdateService.cs still contains the NEVED/REPO placeholder. Set it to your own repo URL." }
  if ($repo -notmatch 'github\.com/([^/]+)/([^/]+?)(\.git)?$') { throw "Cannot understand the repo URL: $repo" }
  $owner = $Matches[1]
  $repoName = $Matches[2]

  # ---- 2) Tools
  if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "dotnet was not found." }
  if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw "vpk was not found. Install it with: dotnet tool install -g vpk --version <version of the Velopack package>" }

  # ---- 3) What is the latest release?
  Write-Host "Repo: $repo"
  $latest = Get-LatestRelease $owner $repoName
  if ($latest) { Write-Host "Latest release on GitHub: $latest" }
  else { Write-Host "No release on GitHub yet (or it could not be reached)." }

  Write-Host ""
  if (-not (Ask-YesNo "Release a new version now?" $false)) {
    Write-Host "OK, nothing was done." -ForegroundColor Yellow
    return
  }

  # ---- 4) Version number
  $suggest = "1.0.0"
  if ($latest -match '^(\d+)\.(\d+)\.(\d+)$') { $suggest = "$($Matches[1]).$($Matches[2]).$([int]$Matches[3] + 1)" }

  while ($true) {
    if (-not $Version) {
      $typed = (Read-Host "New version number (Enter = $suggest)").Trim()
      $Version = if ($typed -eq "") { $suggest } else { $typed.TrimStart("v", "V") }
    }

    if ($Version -notmatch '^\d+\.\d+\.\d+$') {
      Write-Host "The version must look like number.number.number (e.g. 1.0.1)." -ForegroundColor Yellow
      $Version = $null
      continue
    }

    if ($latest -match '^\d+\.\d+\.\d+$' -and ([version]$Version) -le ([version]$latest)) {
      Write-Host "$Version is not newer than the latest release ($latest). Enter a higher one." -ForegroundColor Yellow
      $Version = $null
      continue
    }

    break
  }

  # ---- 5) Token
  if (-not $env:GITHUB_TOKEN) {
    Write-Host "`nNo GitHub token is set in this window." -ForegroundColor Yellow
    $token = Read-Token
    if ($token.Length -lt 20) { throw "That does not look like a valid token (too short)." }
    $env:GITHUB_TOKEN = $token

    if (Ask-YesNo "Remember the token for this Windows account so you don't have to type it next time? (stored as plain text in your account)" $false) {
      [Environment]::SetEnvironmentVariable("GITHUB_TOKEN", $token, "User")
      Write-Host "Saved (user environment variable)." -ForegroundColor DarkGray
    }
  }

  # ---- 6) Confirmation
  Write-Host ""
  Write-Host "Summary:" -ForegroundColor Green
  Write-Host "  Version: $Version"
  Write-Host "  Repo:    $repo"
  Write-Host "  Steps:   update csproj version, publish, pack, upload to GitHub Releases"
  if (-not (Ask-YesNo "Go ahead?" $true)) {
    Write-Host "Cancelled, nothing was uploaded." -ForegroundColor Yellow
    return
  }

  # ---- 7) Update <Version> in the csproj (so a development build shows the right number too)
  $csproj = Join-Path $PSScriptRoot "LaunchPad.csproj"
  $csprojText = [IO.File]::ReadAllText($csproj)
  if ($csprojText -match '<Version>[^<]*</Version>') {
    $updated = [regex]::Replace($csprojText, '<Version>[^<]*</Version>', "<Version>$Version</Version>")
    [IO.File]::WriteAllText($csproj, $updated, (New-Object Text.UTF8Encoding($true)))
    Write-Host "LaunchPad.csproj <Version> set to $Version" -ForegroundColor DarkGray
  }

  # vpk asks for .NET 9; this lets it run on a newer installed .NET instead.
  $env:DOTNET_ROLL_FORWARD = "Major"

  # ---- 8) Release
  Remove-Item (Join-Path $PSScriptRoot "publish") -Recurse -Force -ErrorAction SilentlyContinue

  Run "Build and publish" {
    dotnet publish LaunchPad.csproj -c Release --self-contained -r win-x64 -o publish
  }

  Run "Package (vpk pack)" {
    vpk pack --packId LaunchPad --packVersion $Version --packDir publish --mainExe LaunchPad.exe --icon Resources\Images\Lp_Ikon.ico
  }

  Run "Upload to GitHub (vpk upload)" {
    vpk upload github --repoUrl $repo --token $env:GITHUB_TOKEN --publish --releaseName "LaunchPad $Version" --tag "v$Version"
  }

  Write-Host ""
  Write-Host "Done! LaunchPad $Version has been uploaded." -ForegroundColor Green
  Write-Host "Installed apps will find it on their next check (about 20 seconds after start, then every 6 hours)."

  if (Ask-YesNo "Open the Releases page in the browser?" $true) {
    Start-Process "$repo/releases"
  }
}

try {
  Main
}
catch {
  Write-Host ""
  Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
}

Write-Host ""
Read-Host "Press Enter to exit" | Out-Null
