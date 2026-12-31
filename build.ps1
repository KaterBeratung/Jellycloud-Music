param(
    [ValidateSet("Build","Test","Start","Publish","Pack","Release")] [string]$Action = "Build"
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$localSdk = Join-Path $env:LOCALAPPDATA 'JellycloudMusic-Tools\dotnet'
if (Test-Path "$localSdk\dotnet.exe") {
    $env:DOTNET_ROOT = $localSdk
    $env:PATH = "$localSdk;$env:PATH"
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

function Stop-OnError { if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } }

if ($Action -eq 'Test') {
    dotnet run --project Tests\Checks.csproj -c Release
    exit $LASTEXITCODE
}
if ($Action -eq 'Publish') {
    dotnet publish JellycloudMusic.csproj -c Release -o .\out\Windows-x64
    exit $LASTEXITCODE
}
if ($Action -in 'Pack','Release') {
    $repository = 'https://github.com/KaterBeratung/Jellycloud-Music'
    [xml]$project = Get-Content -LiteralPath JellycloudMusic.csproj
    $version = "$($project.Project.PropertyGroup.Version)".Trim()
    # Die Versionshinweise stehen immer in beiden Sprachen da: erst unter **Deutsch**, dann unter **English**,
    # jeweils mit Stichpunkten. Die App und die Release-Seite zeigen beides.
    $notes = Get-Content -LiteralPath RELEASE_NOTES.md -Raw -Encoding UTF8
    if ($notes -notmatch '(?ms)\A\*\*Deutsch\*\*\s*?$.*?^- .*^\*\*English\*\*\s*?$.*?^- ') {
        throw 'RELEASE_NOTES.md braucht beide Sprachen: oben **Deutsch**, darunter **English**, je mit Stichpunkten.'
    }
    if ($Action -eq 'Release') {
        if (-not $env:VPK_TOKEN -and (Get-Command gh -ErrorAction SilentlyContinue)) { $env:VPK_TOKEN = gh auth token }
        if (-not $env:VPK_TOKEN) { throw 'Kein GitHub-Zugang. Bitte mit "gh auth login" anmelden oder VPK_TOKEN setzen.' }
        dotnet run --project Tests\Checks.csproj -c Release
        Stop-OnError
    }
    # Alte Ergebnisse entfernen, sonst lehnt vpk eine schon vorhandene Version ab.
    foreach ($folder in 'out\publish','out\release') {
        if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
    }
    dotnet tool restore
    Stop-OnError
    dotnet publish JellycloudMusic.csproj -c Release -o .\out\publish
    Stop-OnError
    # Das vorige Release wird für kleine Differenz-Updates gebraucht. Beim ersten Release gibt es keins.
    dotnet vpk download github --repoUrl $repository -o .\out\release
    dotnet vpk pack --packId KaterBeratung.JellycloudMusic --packVersion $version `
        --packDir .\out\publish --mainExe JellycloudMusic.exe --outputDir .\out\release --runtime win-x64 `
        --packTitle 'Jellycloud Music' --packAuthors Jellycloud --icon .\Assets\Jellycloud.ico `
        --releaseNotes .\RELEASE_NOTES.md
    Stop-OnError
    # Die Downloads heißen ohne Herausgeber davor. Die Paketkennung bleibt, sonst reißen die Updates ab.
    $assets = Get-Content -LiteralPath out\release\assets.win.json -Raw
    foreach ($pair in @{ 'Setup.exe' = 'Jellycloud-Music-Setup.exe'; 'Portable.zip' = 'Jellycloud-Music-Portable.zip' }.GetEnumerator()) {
        $original = "KaterBeratung.JellycloudMusic-win-$($pair.Key)"
        Rename-Item -LiteralPath "out\release\$original" -NewName $pair.Value
        $assets = $assets.Replace($original, $pair.Value)
    }
    [IO.File]::WriteAllText("$PSScriptRoot\out\release\assets.win.json", $assets)
    if ($Action -eq 'Release') {
        dotnet vpk upload github --repoUrl $repository -o .\out\release --publish `
            --releaseName "Jellycloud Music $version" --tag "v$version" --targetCommitish main
        Stop-OnError
    }
    exit 0
}
dotnet build JellycloudMusic.csproj -c Debug
Stop-OnError
if ($Action -eq 'Start') {
    Start-Process -FilePath "$PSScriptRoot\bin\Debug\net10.0-windows10.0.26100.0\win-x64\JellycloudMusic.exe"
}
