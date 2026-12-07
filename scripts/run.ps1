$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root 'src\StatusBarTheme\bin\Debug\net10.0-windows10.0.19041.0\win-x64\StatusBarTheme.exe'

if (-not (Test-Path $exe)) {
    & (Join-Path $PSScriptRoot 'build.ps1') -Configuration Debug
}

Start-Process -FilePath $exe
