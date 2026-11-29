param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('osx-arm64', 'osx-x64', 'linux-x64', 'linux-arm64', 'win-x64', 'win-arm64')]
    [string]$RuntimeIdentifier,
    [string]$Configuration = 'Release',
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$project = Join-Path $repo 'src/Tracker.Desktop/Tracker.Desktop.csproj'
if (-not (Test-Path -LiteralPath $project)) {
    throw "Desktop project not found: $project"
}

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repo "dist/$RuntimeIdentifier"
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$markerName = '.tracker-desktop-package'
$markerContents = "org.trackerv3.desktop|$RuntimeIdentifier"
if (Test-Path -LiteralPath $OutputDirectory) {
    $existing = Get-Item -LiteralPath $OutputDirectory -Force
    if (($existing.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Refusing to replace a linked output directory: $OutputDirectory"
    }
    $markerPath = Join-Path $OutputDirectory $markerName
    if (-not (Test-Path -LiteralPath $markerPath) -or [IO.File]::ReadAllText($markerPath) -ne $markerContents) {
        throw "Refusing to replace an existing directory that is not a Tracker package: $OutputDirectory"
    }
}
$stage = Join-Path ([IO.Path]::GetTempPath()) ('tracker-desktop-' + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $stage 'publish'
$null = New-Item -ItemType Directory -Path $publish -Force

try {
    & dotnet publish $project -c $Configuration -r $RuntimeIdentifier --self-contained true `
        -p:UseAppHost=true -p:DebugType=None -p:DebugSymbols=false -o $publish `
        --configfile (Join-Path $repo 'src/NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    if (Test-Path -LiteralPath $OutputDirectory) { Remove-Item -LiteralPath $OutputDirectory -Recurse -Force }
    $null = New-Item -ItemType Directory -Path $OutputDirectory -Force
    [IO.File]::WriteAllText((Join-Path $OutputDirectory $markerName), $markerContents, [Text.UTF8Encoding]::new($false))
    $appName = 'Tracker.Desktop'

    if ($RuntimeIdentifier.StartsWith('osx-')) {
        $bundle = Join-Path $OutputDirectory 'Tracker.app'
        $macOS = Join-Path $bundle 'Contents/MacOS'
        $resources = Join-Path $bundle 'Contents/Resources'
        $null = New-Item -ItemType Directory -Path $macOS, $resources -Force
        Copy-Item -Path (Join-Path $publish '*') -Destination $macOS -Recurse -Force
        $plist = @'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>CFBundleExecutable</key><string>Tracker.Desktop</string>
  <key>CFBundleIdentifier</key><string>org.trackerv3.desktop</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleName</key><string>Tracker</string>
  <key>CFBundleDisplayName</key><string>Tracker</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSMicrophoneUsageDescription</key><string>Tracker uses the microphone only when you choose an audio recording feature.</string>
</dict>
</plist>
'@
        [IO.File]::WriteAllText((Join-Path $bundle 'Contents/Info.plist'), $plist, [Text.UTF8Encoding]::new($false))

        $png = Join-Path $repo 'src/Tracker/branding/Tracker.png'
        if (Test-Path -LiteralPath $png) {
            $iconSet = Join-Path $stage 'Tracker.iconset'
            $null = New-Item -ItemType Directory -Path $iconSet -Force
            foreach ($size in @(16, 32, 128, 256, 512)) {
                foreach ($scale in @(1, 2)) {
                    $pixels = $size * $scale
                    $suffix = if ($scale -eq 2) { "@2x" } else { '' }
                    & sips -s format png -z $pixels $pixels $png --out (Join-Path $iconSet "icon_${size}x${size}${suffix}.png") | Out-Null
                    if ($LASTEXITCODE -ne 0) { throw 'Could not create macOS icon PNGs from the existing Tracker artwork.' }
                }
            }
            & iconutil -c icns $iconSet -o (Join-Path $resources 'Tracker.icns')
            if ($LASTEXITCODE -ne 0) { throw 'Could not create Tracker.icns.' }
            (Get-Content -LiteralPath (Join-Path $bundle 'Contents/Info.plist') -Raw).Replace('</dict>', "  <key>CFBundleIconFile</key><string>Tracker</string>`n</dict>") | Set-Content -LiteralPath (Join-Path $bundle 'Contents/Info.plist') -Encoding utf8NoBOM
        }
        & chmod +x (Join-Path $macOS $appName)
        if ($LASTEXITCODE -ne 0) { throw 'Could not mark the macOS app executable.' }
    } elseif ($RuntimeIdentifier.StartsWith('linux-')) {
        Copy-Item -Path (Join-Path $publish '*') -Destination $OutputDirectory -Recurse -Force
        $launcher = @'
#!/bin/sh
APP_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
exec "$APP_DIR/Tracker.Desktop" "$@"
'@
        [IO.File]::WriteAllText((Join-Path $OutputDirectory 'Tracker'), $launcher.Replace("`r`n", "`n") + "`n", [Text.UTF8Encoding]::new($false))
        & chmod +x (Join-Path $OutputDirectory 'Tracker') (Join-Path $OutputDirectory $appName)
        if ($LASTEXITCODE -ne 0) { throw 'Could not mark the Linux app executable.' }
        [IO.File]::WriteAllText((Join-Path $OutputDirectory 'README.txt'), "Run ./Tracker to start Tracker.`n", [Text.UTF8Encoding]::new($false))
    } else {
        Copy-Item -Path (Join-Path $publish '*') -Destination $OutputDirectory -Recurse -Force
        [IO.File]::WriteAllText((Join-Path $OutputDirectory 'README.txt'), "Run Tracker.Desktop.exe to start Tracker.`r`n", [Text.UTF8Encoding]::new($false))
    }

    foreach ($name in @('LICENSE', 'NOTICE')) {
        Copy-Item -LiteralPath (Join-Path $repo $name) -Destination (Join-Path $OutputDirectory "$name.txt")
    }
    $licenseDir = Join-Path $OutputDirectory 'licenses'
    $null = New-Item -ItemType Directory -Path $licenseDir -Force
    Copy-Item -Path (Join-Path $repo 'src/Tracker/licenses/*') -Destination $licenseDir -Force
    Copy-Item -Path (Join-Path $repo 'src/Tracker.Desktop/licenses/*') -Destination $licenseDir -Force
    $assetsPath = Join-Path $repo 'src/Tracker.Desktop/obj/project.assets.json'
    if (-not (Test-Path -LiteralPath $assetsPath)) { throw 'NuGet restore assets are missing after publish.' }
    $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json
    $packageFolders = @($assets.packageFolders.PSObject.Properties.Name)
    $packageLicenses = [Collections.Generic.List[string]]::new()
    foreach ($libraryProperty in $assets.libraries.PSObject.Properties) {
        $library = $libraryProperty.Value
        if ($library.type -ne 'package') { continue }
        $separator = $libraryProperty.Name.LastIndexOf('/')
        if ($separator -lt 1) { continue }
        $packageId = $libraryProperty.Name.Substring(0, $separator)
        $version = $libraryProperty.Name.Substring($separator + 1)
        $packagePath = $null
        foreach ($packageFolder in $packageFolders) {
            $candidate = Join-Path $packageFolder $library.path
            if (Test-Path -LiteralPath $candidate) { $packagePath = $candidate; break }
        }
        if (-not $packagePath) { continue }

        $nuspec = Get-ChildItem -LiteralPath $packagePath -Filter '*.nuspec' -File | Select-Object -First 1
        $licenseDescription = 'license metadata unavailable'
        if ($nuspec) {
            [xml]$manifest = Get-Content -LiteralPath $nuspec.FullName -Raw
            $licenseNode = $manifest.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='license']")
            if ($licenseNode) {
                $licenseType = $licenseNode.GetAttribute('type')
                $licenseValue = $licenseNode.InnerText.Trim()
                $licenseDescription = "$licenseType $licenseValue".Trim()
                if ($licenseType -eq 'file' -and $licenseValue) {
                    $licenseFile = [IO.Path]::GetFullPath((Join-Path $packagePath $licenseValue))
                    $packagePrefix = [IO.Path]::GetFullPath($packagePath) + [IO.Path]::DirectorySeparatorChar
                    if ($licenseFile.StartsWith($packagePrefix, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $licenseFile -PathType Leaf)) {
                        $destinationName = "NuGet-$packageId-$version-$([IO.Path]::GetFileName($licenseFile))"
                        Copy-Item -LiteralPath $licenseFile -Destination (Join-Path $licenseDir $destinationName) -Force
                    }
                }
            } else {
                $metadataLicenseUrl = $manifest.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='licenseUrl']")
                if ($metadataLicenseUrl) { $licenseDescription = "licenseUrl $($metadataLicenseUrl.InnerText.Trim())" }
            }
        }
        $packageLicenses.Add("$packageId $version — $licenseDescription")
        foreach ($document in Get-ChildItem -LiteralPath $packagePath -File | Where-Object { $_.Name -match '^(?i:LICENSE|NOTICE|THIRD[-.]PARTY[-.]NOTICES)' }) {
            $destinationName = "NuGet-$packageId-$version-$($document.Name)"
            Copy-Item -LiteralPath $document.FullName -Destination (Join-Path $licenseDir $destinationName) -Force
        }
    }
    $packageLicenses.Sort([StringComparer]::OrdinalIgnoreCase)
    [IO.File]::WriteAllLines((Join-Path $licenseDir 'NuGet-Package-Licenses.txt'), [string[]]$packageLicenses, [Text.UTF8Encoding]::new($false))
    $sdkBase = (& dotnet --info | Select-String -Pattern '^\s*Base Path:\s*(.+)$' | Select-Object -First 1).Matches.Groups[1].Value.Trim()
    if ($sdkBase) {
        $dotnetRoot = Split-Path -Parent (Split-Path -Parent $sdkBase.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar))
        foreach ($runtimeNotice in @(@('LICENSE.txt', 'Microsoft.NET.Runtime-LICENSE.txt'), @('ThirdPartyNotices.txt', 'Microsoft.NET.Runtime-THIRD-PARTY-NOTICES.txt'))) {
            $source = Join-Path $dotnetRoot $runtimeNotice[0]
            if (-not (Test-Path -LiteralPath $source)) { throw "The .NET runtime distribution is missing $($runtimeNotice[0])." }
            Copy-Item -LiteralPath $source -Destination (Join-Path $licenseDir $runtimeNotice[1]) -Force
        }
    } else {
        throw 'Could not locate the .NET SDK Base Path to collect its runtime license files.'
    }
    $readme = [IO.File]::ReadAllText((Join-Path $repo 'README.md'))
    $noticeStart = $readme.IndexOf('## Third-party notices', [StringComparison]::Ordinal)
    if ($noticeStart -lt 0) { throw 'README third-party notices section is missing.' }
    $notices = $readme.Substring($noticeStart).Replace('src/Tracker/licenses/', 'licenses/').Replace('src/Tracker.Desktop/licenses/', 'licenses/')
    $notices = $notices -replace '(?i)\s*Development assistance:[^.]*\.', ''
    $notices += "`n`nThe self-contained .NET runtime notices are included in licenses/Microsoft.NET.Runtime-THIRD-PARTY-NOTICES.txt with licenses/Microsoft.NET.Runtime-LICENSE.txt.`n"
    $notices += "The resolved NuGet package license expressions and included license files are cataloged in licenses/NuGet-Package-Licenses.txt.`n"
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'THIRD_PARTY_NOTICES.md'), $notices, [Text.UTF8Encoding]::new($false))

    if ($RuntimeIdentifier.StartsWith('osx-')) {
        $resources = Join-Path $OutputDirectory 'Tracker.app/Contents/Resources'
        $null = New-Item -ItemType Directory -Path (Join-Path $resources 'licenses') -Force
        Copy-Item -Path (Join-Path $licenseDir '*') -Destination (Join-Path $resources 'licenses') -Force
        foreach ($name in @('LICENSE.txt', 'NOTICE.txt', 'THIRD_PARTY_NOTICES.md')) {
            Copy-Item -LiteralPath (Join-Path $OutputDirectory $name) -Destination $resources -Force
        }
        if (Get-Command codesign -ErrorAction SilentlyContinue) {
            $bundle = Join-Path $OutputDirectory 'Tracker.app'
            & codesign --force --deep --sign - $bundle
            if ($LASTEXITCODE -ne 0) { throw 'Could not ad-hoc sign the macOS app bundle.' }
            & codesign --verify --deep --strict $bundle
            if ($LASTEXITCODE -ne 0) { throw 'Ad-hoc macOS bundle signature verification failed.' }
        } else {
            Write-Warning 'codesign is unavailable; the app bundle is unsigned.'
        }
    }

    Write-Output "Desktop package: $OutputDirectory"
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
