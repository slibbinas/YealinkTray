# Kompiliuoja bin\YealinkTray.exe Windows esančiu .NET Framework 4.8 kompiliatoriumi.
# Paleista programa sustabdoma, nes kitaip exe failas užrakintas.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bin = Join-Path $root 'bin'
$exe = Join-Path $bin 'YealinkTray.exe'
$ico = Join-Path $bin 'YealinkTray.ico'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$refs = '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    "/resource:$root\res\headset.png,headset.png", "/resource:$root\res\laptop.png,laptop.png"

Get-Process YealinkTray -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force $bin | Out-Null

# 1 žingsnis: be piktogramos, kad exe galėtų ją nupiešti.
& $csc /nologo /target:winexe /optimize+ "/out:$exe" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Kompiliavimas nepavyko' }
& $exe --ico $ico | Out-Null
if (-not (Test-Path $ico)) { throw 'Piktograma nesukurta' }

# 2 žingsnis: su piktograma exe faile.
& $csc /nologo /target:winexe /optimize+ "/out:$exe" "/win32icon:$ico" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Kompiliavimas nepavyko' }
Write-Output "Sukompiliuota: $exe"
