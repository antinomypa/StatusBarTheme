[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    # Reuse an existing artifacts\app publish output instead of publishing again.
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\StatusBarTheme\StatusBarTheme.csproj'
$iss = Join-Path $root 'installer\StatusBarTheme.iss'
$stage = Join-Path $root 'artifacts\app'
$dist = Join-Path $root 'dist'

# Same SDK resolution as scripts\build.ps1.
$dotnet = $env:DOTNET_EXE
if (-not $dotnet) {
    $localSdk = Join-Path $root '.dotnet\dotnet.exe'
    if (Test-Path $localSdk) {
        $dotnet = $localSdk
    }
    else {
        $command = Get-Command dotnet -ErrorAction SilentlyContinue
        if ($command) {
            $dotnet = $command.Source
        }
    }
}

if (-not $dotnet) {
    throw 'Could not find .NET SDK 10.0. Install it or set DOTNET_EXE to dotnet.exe.'
}

[xml]$projectXml = Get-Content $project
$version = $projectXml.Project.PropertyGroup |
    ForEach-Object { $_.Version } |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
    Select-Object -First 1

if ([string]::IsNullOrWhiteSpace($version)) {
    throw "Could not read <Version> from $project."
}

if (-not $SkipPublish) {
    if (Test-Path $stage) {
        Remove-Item $stage -Recurse -Force
    }

    Write-Host "Publishing self-contained x64 build $version to $stage ..."
    & $dotnet publish $project -c $Configuration -r win-x64 --self-contained true -o $stage --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
}

$required = @(
    'StatusBarTheme.exe',
    'StatusBarTheme.pri',
    'native\ExplorerTAP.dll'
)

foreach ($item in $required) {
    if (-not (Test-Path (Join-Path $stage $item))) {
        throw "Publish output is missing '$item'. Run without -SkipPublish."
    }
}

$iscc = $env:ISCC_EXE
if (-not $iscc) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
    )

    $iscc = $candidates |
        Where-Object { $_ -and (Test-Path $_) } |
        Select-Object -First 1
}

if (-not $iscc) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) {
        $iscc = $command.Source
    }
}

if (-not $iscc) {
    throw 'Inno Setup 6 was not found. Install it (winget install JRSoftware.InnoSetup) or set ISCC_EXE.'
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null

Write-Host "Building installer with $iscc ..."
& $iscc $iss "/DMyAppVersion=$version"
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE"
}

$setup = Join-Path $dist "StatusBarTheme-Setup-$version-x64.exe"
if (-not (Test-Path $setup)) {
    throw "Installer output not found: $setup"
}

$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
"$hash *$([IO.Path]::GetFileName($setup))" |
    Set-Content -Path "$setup.sha256" -Encoding ASCII

$sizeMb = (Get-Item $setup).Length / 1MB
Write-Host ("Installer ready: {0} ({1:N1} MB)" -f $setup, $sizeMb)
Write-Host "SHA256: $hash"
