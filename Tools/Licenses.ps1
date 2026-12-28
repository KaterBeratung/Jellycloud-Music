# Holt die Lizenztexte der mitgelieferten Bausteine aus den NuGet-Paketen nach Assets\Licenses und schreibt
# die Liste fuer die Seite "Lizenzen". Nach einem Paket- oder SDK-Wechsel ausfuehren, vorher einmal bauen.
# Velopack und C#/WinRT bringen keinen Text mit: Velopack-LICENSE.txt (github.com/velopack/velopack, Stand
# laut nuspec) und CsWinRT-LICENSE.txt (github.com/microsoft/CsWinRT) liegen deshalb fest im Ordner.
# Diese Datei bleibt ASCII: Windows PowerShell liest sie sonst falsch.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$target = Join-Path $root 'Assets\Licenses'
$assets = Get-Content -LiteralPath "$root\obj\project.assets.json" -Raw | ConvertFrom-Json
$packages = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
$c = [char]0x00A9

function Get-Version($id) {
    $library = $assets.libraries.PSObject.Properties.Name | Where-Object { $_ -like "$id/*" } | Select-Object -First 1
    if ($library) { return $library.Split('/')[1] }
    # Laufzeit und Windows-SDK stehen nur bei den Downloads des SDK.
    $download = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object { $_.name -eq $id }
    if (-not $download) { throw "$id fehlt in project.assets.json. Zuerst bauen." }
    return $download.version.Trim('[', ']').Split(',')[0]
}

function Get-Folder($id) { Join-Path $packages ($id.ToLowerInvariant() + '\' + (Get-Version $id)) }

function Copy-Text($title, $id, $file, $name) {
    Copy-Item -LiteralPath (Join-Path (Get-Folder $id) $file) -Destination (Join-Path $target $name) -Force
    return @{ title = $title; file = $name }
}

function New-Part($name, $package, $license, $copyright, $texts, $note = '', $link = '') {
    return [ordered]@{ name = $name; package = $package; version = (Get-Version $package); license = $license
        copyright = $copyright; note = $note; link = $link; texts = @($texts) }
}

$microsoft = "$c Microsoft Corporation. All rights reserved."
$terms = 'Microsoft Software License Terms'
$sdk = 'Microsoft.WindowsAppSDK'
$runtime = 'Microsoft.NETCore.App.Runtime.win-x64'
$winsdk = 'Microsoft.Windows.SDK.NET.Ref'
$ml = 'Microsoft.Windows.AI.MachineLearning'

$parts = @(
    New-Part '.NET Runtime' $runtime 'MIT' "Copyright (c) .NET Foundation and Contributors" @(
        Copy-Text 'Lizenz' $runtime 'LICENSE.TXT' 'DotNet-LICENSE.txt'
        Copy-Text 'Hinweise zu Bausteinen Dritter' $runtime 'THIRD-PARTY-NOTICES.TXT' 'DotNet-NOTICES.txt'
    ) 'Unter Windows stehen einzelne Dateien der Laufzeit (coreclr.dll, Microsoft.DiaSymReader.Native) unter der .NET Library License von Microsoft.' 'https://github.com/dotnet/core/blob/main/license-information-windows.md'

    New-Part 'Windows App SDK mit WinUI 3' $sdk $terms $microsoft @(
        Copy-Text 'Lizenz' $sdk 'license.txt' 'WindowsAppSDK-LICENSE.txt'
        Copy-Text 'Lizenz des Teils Windows ML' "$sdk.ML" 'license.txt' 'WindowsAppSDK-ML-LICENSE.txt'
        Copy-Text 'Hinweise zu Bausteinen Dritter' $sdk 'NOTICE.txt' 'WindowsAppSDK-NOTICE.txt'
        Copy-Text 'Hinweise zu WinUI' "$sdk.WinUI" 'NOTICE.txt' 'WinUI-NOTICE.txt'
    )

    New-Part 'Windows ML (ONNX Runtime, DirectML)' $ml $terms $microsoft @(
        Copy-Text 'Lizenz' $ml 'license.txt' 'WindowsML-LICENSE.txt'
        Copy-Text 'Hinweise zu Bausteinen Dritter' $ml 'ThirdPartyNotices.txt' 'WindowsML-NOTICES.txt'
    )

    New-Part 'Microsoft Edge WebView2 SDK' 'Microsoft.Web.WebView2' 'BSD-3-Clause' "Copyright (C) Microsoft Corporation. All rights reserved." @(
        Copy-Text 'Lizenz' 'Microsoft.Web.WebView2' 'LICENSE.txt' 'WebView2-LICENSE.txt'
        Copy-Text 'Hinweise zu Bausteinen Dritter' 'Microsoft.Web.WebView2' 'NOTICE.txt' 'WebView2-NOTICE.txt'
    )

    New-Part 'Windows SDK for .NET' $winsdk 'Windows SDK License Terms' $microsoft @() 'Microsoft.Windows.SDK.NET.dll. Das Paket nennt die Lizenz nur als Adresse.' 'https://aka.ms/WinSDKLicenseURL'

    New-Part 'System.Security.Cryptography.ProtectedData' 'System.Security.Cryptography.ProtectedData' 'MIT' $microsoft @(
        # Das Paket nennt nur "MIT"; der Text ist der von .NET.
        Copy-Text 'Lizenz' $runtime 'LICENSE.TXT' 'DotNet-LICENSE.txt'
        Copy-Text 'Hinweise zu Bausteinen Dritter' 'System.Security.Cryptography.ProtectedData' 'THIRD-PARTY-NOTICES.TXT' 'ProtectedData-NOTICES.txt'
    )

    New-Part 'System.Numerics.Tensors' 'System.Numerics.Tensors' 'MIT' $microsoft @(
        Copy-Text 'Lizenz' 'System.Numerics.Tensors' 'LICENSE.TXT' 'Tensors-LICENSE.txt'
        Copy-Text 'Hinweise zu Bausteinen Dritter' 'System.Numerics.Tensors' 'THIRD-PARTY-NOTICES.TXT' 'Tensors-NOTICES.txt'
    )

    New-Part 'Velopack' 'Velopack' 'MIT' "Copyright $c 2021 Caelan Sayler, $c 2024 Velopack Ltd." @(
        @{ title = 'Lizenz'; file = 'Velopack-LICENSE.txt' }
    ) 'Installiert und aktualisiert die App (Velopack.dll, Update.exe und das Startprogramm).' 'https://github.com/velopack/velopack'
)

# C#/WinRT kommt mit dem Windows-SDK-Paket, hat aber eine eigene Versionsnummer und Lizenz.
$winrt = (Get-Item -LiteralPath (Join-Path (Get-Folder $winsdk) 'lib\net8.0\WinRT.Runtime.dll')).VersionInfo.FileVersion
$parts += [ordered]@{ name = 'C#/WinRT'; package = 'WinRT.Runtime'; version = ($winrt.Split('.')[0..2] -join '.'); license = 'MIT'
    copyright = 'Copyright (c) Microsoft Corporation.'; note = ''; link = 'https://github.com/microsoft/CsWinRT'
    texts = @(@{ title = 'Lizenz'; file = 'CsWinRT-LICENSE.txt' }) }

$json = ConvertTo-Json -InputObject @($parts) -Depth 5
[IO.File]::WriteAllText((Join-Path $target 'components.json'), $json + "`n", (New-Object Text.UTF8Encoding $false))
"$($parts.Count) Bausteine nach $target"
