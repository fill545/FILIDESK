param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$RepoUrl = "https://github.com/fill545/FILIDESK",
    [string]$GitHubToken = $env:GITHUB_TOKEN
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

[IO.File]::WriteAllBytes("app.ico",
    [Convert]::FromBase64String((Get-Content app.ico.b64 -Raw)))

msbuild FILIDESK.csproj /p:Configuration=Release /p:Platform=x64 /restore
New-Item -ItemType Directory -Force ..\publish | Out-Null
Copy-Item bin\Release\FILIDESK.exe ..\publish\
Copy-Item lib\Microsoft.Web.WebView2.Core.dll ..\publish\
Copy-Item lib\Microsoft.Web.WebView2.WinForms.dll ..\publish\
Copy-Item lib\WebView2Loader.dll ..\publish\
Copy-Item lib\Velopack.dll ..\publish\
Copy-Item lib\Newtonsoft.Json.dll ..\publish\

dotnet tool install -g vpk --version 1.2.0
try {
    vpk download github --repoUrl $RepoUrl --token $GitHubToken
} catch {
    Write-Host "Nessuna release precedente: primo pacchetto completo."
}
vpk pack --packId FILIDESK --packVersion $Version --packDir ..\publish `
    --mainExe FILIDESK.exe --packTitle FILIDESK --icon app.ico --shortcuts Desktop,StartMenuRoot
vpk upload github --repoUrl $RepoUrl --token $GitHubToken --publish `
    --releaseName "FILIDESK $Version" --tag "v$Version"
