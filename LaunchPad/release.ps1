# Új verzió kiadása:  .\release.ps1 1.0.1
# Előfeltétel:  dotnet tool install -g vpk   (ugyanaz a verzió, mint a Velopack NuGet csomagé)
#               $env:GITHUB_TOKEN = "<GitHub token, repo jogosultsággal>"
param(
	[Parameter(Mandatory = $true)][string]$Version
)

$ErrorActionPreference = "Stop"
$repo = "https://github.com/NEVED/REPO"   # ugyanaz, mint az UpdateService.GitHubRepoUrl

Remove-Item publish -Recurse -Force -ErrorAction SilentlyContinue

dotnet publish LaunchPad.csproj -c Release --self-contained -r win-x64 -o publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

vpk pack --packId LaunchPad --packVersion $Version --packDir publish --mainExe LaunchPad.exe --icon Resources\Images\Lp_Ikon.ico
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed" }

vpk upload github --repoUrl $repo --token $env:GITHUB_TOKEN --publish --releaseName "LaunchPad $Version" --tag "v$Version"
if ($LASTEXITCODE -ne 0) { throw "vpk upload failed" }

Write-Host "Kész: LaunchPad $Version feltöltve."
