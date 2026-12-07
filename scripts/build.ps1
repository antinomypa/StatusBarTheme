[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$Publish
)

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\StatusBarTheme\StatusBarTheme.csproj'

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

if ($Publish) {
    $output = Join-Path $root 'publish'
    & $dotnet publish $project -c $Configuration -r win-x64 --self-contained false -o $output
}
else {
    & $dotnet build $project -c $Configuration
}

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}
