# Builds bin\YealinkTray.exe with the .NET Framework 4.8 compiler that ships with Windows.
# A running instance is stopped first, otherwise the exe is locked.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bin = Join-Path $root 'bin'
$exe = Join-Path $bin 'YealinkTray.exe'
$ico = Join-Path $bin 'YealinkTray.ico'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$refs = @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll') +
    (Get-ChildItem (Join-Path $root 'res') -Filter *.png | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" })

Get-Process YealinkTray -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force $bin | Out-Null

# Step 1: without an icon, so the exe can draw it.
& $csc /nologo /target:winexe /optimize+ "/out:$exe" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& $exe --ico $ico | Out-Null
if (-not (Test-Path $ico)) { throw 'Icon was not created' }

# Step 2: with the icon embedded in the exe.
& $csc /nologo /target:winexe /optimize+ "/out:$exe" "/win32icon:$ico" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Write-Output "Built: $exe"
