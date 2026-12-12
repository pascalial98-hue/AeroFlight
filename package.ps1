# Run from PowerShell 7 after building the Release configuration.
# Only explicitly listed files enter the Dalamud archive.
#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $manifest = Get-Content -Raw -LiteralPath 'AeroFlight.json' | ConvertFrom-Json -AsHashtable
    $dll = (Resolve-Path -LiteralPath 'bin/Release/net10.0-windows7.0/AeroFlight.dll').Path
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($dll)
    if ($assembly.Name -ne 'AeroFlight' -or $manifest.InternalName -ne $assembly.Name -or
        $assembly.Version.ToString() -ne $manifest.AssemblyVersion) {
        throw 'Manifest and built assembly disagree. Rebuild first.'
    }
    $root = 'https://raw.githubusercontent.com/pascalial98-hue/AeroFlight/main/'
    foreach ($asset in @($manifest.IconUrl) + $manifest.ImageUrls) {
        if (!$asset.StartsWith($root + 'assets/') -or !(Test-Path -LiteralPath $asset.Substring($root.Length) -PathType Leaf)) {
            throw "Missing image $asset"
        }
    }
    $stage = Join-Path $PSScriptRoot ('artifacts/release-' + $manifest.AssemblyVersion)
    [void][IO.Directory]::CreateDirectory($stage)
    $files = @($dll, 'AeroFlight.json', 'LICENSE.md', 'NOTICE.md', 'README.md')
    $paths = foreach ($file in $files) {
        Copy-Item -LiteralPath $file -Destination $stage -Force -PassThru | Select-Object -ExpandProperty FullName
    }
    $zip = Join-Path $stage 'AeroFlight.zip'
    Compress-Archive -LiteralPath $paths -DestinationPath $zip -CompressionLevel Optimal -Force
    Copy-Item -LiteralPath $zip -Destination 'AeroFlight.zip' -Force
    $manifest.TestingAssemblyVersion = $manifest.AssemblyVersion
    $manifest.TestingDalamudApiLevel = $manifest.DalamudApiLevel
    $manifest.DownloadLinkInstall = $root + 'AeroFlight.zip'
    $manifest.DownloadLinkUpdate = $manifest.DownloadLinkInstall
    $manifest.DownloadLinkTesting = $manifest.DownloadLinkInstall
    $manifest.IsHide = $false
    $manifest.IsTestingExclusive = $false
    $manifest.LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    ConvertTo-Json -InputObject @($manifest) -Depth 8 | Set-Content -LiteralPath 'repo.json' -Encoding utf8NoBOM
    Get-FileHash -LiteralPath 'AeroFlight.zip', $dll
}
finally {
    Pop-Location
}
