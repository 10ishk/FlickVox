[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$csprojPath = Join-Path $repoRoot 'src\FlickVox\FlickVox.csproj'
$distDir = Join-Path $repoRoot 'dist'
$nsiPath = Join-Path $repoRoot 'installer\FlickVox.nsi'
$iconPath = Join-Path $repoRoot 'src\FlickVox\Assets\FlickVox.ico'
$welcomeBmp = Join-Path $repoRoot 'installer\assets\welcome.bmp'
$headerBmp = Join-Path $repoRoot 'installer\assets\header.bmp'

[xml]$csproj = Get-Content -LiteralPath $csprojPath
$version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
if ([string]::IsNullOrWhiteSpace($version)) {
    throw "Could not read <Version> from $csprojPath"
}

function Find-DotNetSdk {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'FlickVox-build-sdk\dotnet.exe'),
        (Join-Path $env:LOCALAPPDATA 'QuickSpeak-build-sdk\dotnet.exe')
    )
    $cmd = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($cmd) { $candidates = @($cmd.Source) + $candidates }

    foreach ($exe in $candidates) {
        if ($exe -and (Test-Path -LiteralPath $exe)) {
            $sdks = & $exe --list-sdks 2>$null
            if ($LASTEXITCODE -eq 0 -and ($sdks | Where-Object { $_ -match '^10\.' })) {
                return $exe
            }
        }
    }
    throw 'Could not locate a .NET 10 SDK. Install .NET 10 SDK or set it in %LOCALAPPDATA%\FlickVox-build-sdk.'
}

function Find-MakeNsis {
    $candidates = @(
        'C:\Program Files (x86)\NSIS\makensis.exe',
        'C:\Program Files\NSIS\makensis.exe'
    )
    $cmd = Get-Command makensis.exe -ErrorAction SilentlyContinue
    if ($cmd) { $candidates = @($cmd.Source) + $candidates }

    foreach ($exe in $candidates) {
        if ($exe -and (Test-Path -LiteralPath $exe)) {
            return $exe
        }
    }
    throw 'Could not locate makensis.exe. Install NSIS 3 (winget install NSIS.NSIS).'
}

$dotnet = Find-DotNetSdk
$makensis = Find-MakeNsis

Write-Host "Publishing FlickVox $version (win-x64 self-contained)..."
$publishDir = Join-Path $repoRoot "src\FlickVox\bin\Release\installer-publish-$([guid]::NewGuid().ToString('N'))"
& $dotnet publish $csprojPath -c Release -r win-x64 --self-contained true -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $publishDir -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Destination $publishDir -Force
$sdkRoot = Split-Path -Parent $dotnet
Copy-Item -LiteralPath (Join-Path $sdkRoot 'LICENSE.txt') -Destination (Join-Path $publishDir 'DOTNET-LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $sdkRoot 'ThirdPartyNotices.txt') -Destination (Join-Path $publishDir 'DOTNET-ThirdPartyNotices.txt')

$assets = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $csprojPath) 'obj\project.assets.json') -Raw | ConvertFrom-Json
$naudioPackage = $assets.libraries.PSObject.Properties | Where-Object { $_.Name -like 'NAudio/*' } | Select-Object -First 1
$naudioLicense = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object {
    Join-Path $_ (Join-Path $naudioPackage.Value.path 'license.txt')
} | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (!$naudioLicense) { throw 'The restored NAudio license is missing.' }
Copy-Item -LiteralPath $naudioLicense -Destination (Join-Path $publishDir 'NAudio-LICENSE.txt')

$sourceAssets = Join-Path (Split-Path -Parent $csprojPath) 'Assets'
$fontNotices = New-Item -ItemType Directory -Path (Join-Path $publishDir 'Assets\Fonts')
Copy-Item -Path (Join-Path $sourceAssets 'Fonts\*.txt') -Destination $fontNotices.FullName
Copy-Item -LiteralPath (Join-Path $sourceAssets 'Fluent-Icons-LICENSE.txt') -Destination (Join-Path $publishDir 'Assets')

# Uninstall uses the exact payload list. Nonempty directories and unrelated files survive.
$removePayload = "$publishDir.remove-payload.nsh"
$removeCommands = @(
    Get-ChildItem -LiteralPath $publishDir -File -Recurse | ForEach-Object {
        $relative = $_.FullName.Substring($publishDir.Length + 1)
        'Delete "$INSTDIR\{0}"' -f $relative.Replace('$', '$$')
    }
    Get-ChildItem -LiteralPath $publishDir -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
        $relative = $_.FullName.Substring($publishDir.Length + 1)
        'RMDir "$INSTDIR\{0}"' -f $relative.Replace('$', '$$')
    }
)
[IO.File]::WriteAllLines($removePayload, [string[]]$removeCommands)

New-Item -ItemType Directory -Force -Path $distDir | Out-Null
$installerName = "FlickVox-$version-x64-setup.exe"
$outFile = Join-Path $distDir $installerName
$shaFile = "$outFile.sha256"
$temporaryInstaller = Join-Path $distDir "FlickVox-$([guid]::NewGuid().ToString('N')).tmp"

Write-Host "Building NSIS installer $installerName..."
& $makensis `
    "/DAPP_VERSION=$version" `
    "/DPUBLISH_DIR=$publishDir" `
    "/DICON_PATH=$iconPath" `
    "/DWELCOME_BMP=$welcomeBmp" `
    "/DHEADER_BMP=$headerBmp" `
    "/DREMOVE_PAYLOAD=$removePayload" `
    "/DOUT_FILE=$temporaryInstaller" `
    $nsiPath
if ($LASTEXITCODE -ne 0) {
    throw "makensis failed with exit code $LASTEXITCODE."
}

Move-Item -LiteralPath $temporaryInstaller -Destination $outFile -Force
$hash = (Get-FileHash -LiteralPath $outFile -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText($shaFile, "$hash *$installerName`n")

$sizeMb = [math]::Round((Get-Item -LiteralPath $outFile).Length / 1MB, 2)
Write-Host "Built $outFile ($sizeMb MB)"
Write-Host "SHA-256: $hash ($shaFile)"
