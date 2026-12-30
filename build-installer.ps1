$ErrorActionPreference = "Stop"

$root      = Split-Path -Parent $MyInvocation.MyCommand.Path
$studioOut = Join-Path $root "RustyStudio\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"
$rustOut   = Join-Path $root "target\release"
$setupExe  = Join-Path $rustOut "mica-setup.exe"
$icoPath   = Join-Path $root "RustyStudio\Assets\mica-frame.ico"
$distDir   = Join-Path $root "dist"
$version   = if ($env:MICA_VERSION) { $env:MICA_VERSION } else { "2.0.3-dev.3" }
$outExe    = Join-Path $distDir "MicaFrame-Setup-$version.exe"

if (-not (Test-Path $studioOut)) { throw "Studio release output niet gevonden: $studioOut" }
if (-not (Test-Path $setupExe))  { throw "mica-setup.exe niet gevonden: $setupExe" }

$tmpBase = Join-Path $env:TEMP ("micaframe_pack_" + [Guid]::NewGuid().ToString("N"))
$stage   = Join-Path $tmpBase "stage"
$zipPath = Join-Path $tmpBase "payload.zip"

try {
    New-Item -ItemType Directory -Force $stage | Out-Null
    New-Item -ItemType Directory -Force $distDir | Out-Null

    Write-Host "Staging Mica Frame Studio..."
    Copy-Item (Join-Path $studioOut "*") $stage -Recurse -Force -Exclude "*.pdb"

    Write-Host "Staging Rust binaries..."
    foreach ($bin in @("rusty-cli.exe", "rusty-runtime.exe", "rusty-installer.exe")) {
        $src = Join-Path $rustOut $bin
        if (-not (Test-Path $src)) { throw "Ontbrekend bestand: $src" }
        Copy-Item $src (Join-Path $stage $bin) -Force
    }

    Write-Host "Compressing payload.zip..."
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stage,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )

    Write-Host "Packing $outExe..."
    if (Test-Path $outExe) { Remove-Item $outExe -Force }
    $proc = Start-Process -FilePath $setupExe -ArgumentList "--pack", "`"$zipPath`"", "`"$outExe`"", "`"$icoPath`"" -Wait -PassThru -NoNewWindow
    if ($proc.ExitCode -ne 0) { throw "mica-setup --pack mislukt (exit $($proc.ExitCode))" }

    $mb = [math]::Round((Get-Item $outExe).Length / 1MB, 1)
    Write-Host "OK: $outExe ($mb MB)"
}
finally {
    if (Test-Path $tmpBase) { Remove-Item $tmpBase -Recurse -Force -ErrorAction SilentlyContinue }
}
