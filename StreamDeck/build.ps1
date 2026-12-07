param([string]$Dotnet = 'dotnet', [string]$StreamDeckCli = 'streamdeck')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    python build-assets.py
    if ($LASTEXITCODE) { throw 'Nie udało się utworzyć ikon.' }
    & $Dotnet publish Plugin/Plugin.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o pl.ttc.mikrofonator3000.sdPlugin/bin
    if ($LASTEXITCODE) { throw 'Nie udało się zbudować wtyczki.' }
    & $StreamDeckCli pack pl.ttc.mikrofonator3000.sdPlugin --output dist --force
    if ($LASTEXITCODE) { throw 'Nie udało się spakować wtyczki.' }
} finally { Pop-Location }
