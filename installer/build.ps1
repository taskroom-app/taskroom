# Builds the files of a release into dist\:
#   TaskRoom-Free-<version>-x64.zip         unpack and run
#   TaskRoom-Free-Setup-<version>-x64.exe   installer (needs Inno Setup 6.3 or later, skipped without it)
#   SHA256SUMS.txt                          checksums of both
#   RELEASE-NOTES.md                        this version's part of CHANGELOG.md, for the release page
# .NET is included, users do not have to install it. Nothing is installed or started by this script.
# Works in Windows PowerShell 5.1 and PowerShell 7. Keep this file ASCII-only.
param(
  # Checked against the version of the project, so that a tag and the program cannot differ.
  [string]$Version,
  # Folder that contains src\TaskRoom.App. Only for trying the script on another copy of the source.
  [string]$Source,
  [string]$Out,
  # Fail instead of skipping the installer when Inno Setup is missing (used on GitHub).
  [switch]$RequireInstaller
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $Source) { $Source = $root }
if (-not $Out) { $Out = Join-Path $root 'dist' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$project = Join-Path $Source 'src\TaskRoom.App\TaskRoom.App.csproj'
if (-not (Test-Path $project)) { throw "not found: $project" }

$json = dotnet msbuild $project -nologo -getProperty:Version -getProperty:AssemblyName
if ($LASTEXITCODE -ne 0) { throw "could not read the project ($LASTEXITCODE)" }
$properties = ($json -join "`n" | ConvertFrom-Json).Properties
$exe = $properties.AssemblyName
if (-not $Version) { $Version = $properties.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "the version must look like 1.2.3, not '$Version'" }
if ($Version -ne $properties.Version) { throw "asked for version $Version, but the project says $($properties.Version)" }

$layout = Join-Path $Out 'TaskRoom Free'          # also the name of the folder inside the zip
$zip = Join-Path $Out "TaskRoom-Free-$Version-x64.zip"
$setup = Join-Path $Out "TaskRoom-Free-Setup-$Version-x64.exe"
$icon = Join-Path $Out 'TaskRoomFree.ico'
New-Item -ItemType Directory $Out -Force | Out-Null
foreach ($old in $layout, $zip, $setup) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }

# ---------------- icon ----------------
# The same picture as the tray icon (TrayIconArt.cs): two windows on a blue rounded square.
Add-Type -AssemblyName System.Drawing
function New-Rounded([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath; $d = $r * 2
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure(); $p
}
function New-Picture([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $g.ScaleTransform($size / 64, $size / 64)
  $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0x1A, 0x73, 0xE8))
  $back = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(150, 255, 255, 255))
  $g.FillPath($blue, (New-Rounded 2 2 60 60 14))
  $g.FillPath($back, (New-Rounded 13 13 28 22 4))
  $g.FillPath([System.Drawing.Brushes]::White, (New-Rounded 23 27 28 22 4))
  $g.Dispose(); $bmp
}
# One picture inside an .ico: PNG for 256, a plain 32-bit bitmap for the smaller ones, which every program can read.
function Get-IconImage([int]$size) {
  $bmp = New-Picture $size
  $m = New-Object System.IO.MemoryStream
  if ($size -ge 256) { $bmp.Save($m, [System.Drawing.Imaging.ImageFormat]::Png) }
  else {
    $w = New-Object System.IO.BinaryWriter $m
    $maskRow = [int][math]::Floor(($size + 31) / 32) * 4
    foreach ($n in 40, $size, ($size * 2)) { $w.Write([int]$n) }                      # header size, width, height (picture + mask)
    $w.Write([int16]1); $w.Write([int16]32)                                          # planes, bits per pixel
    foreach ($n in 0, ($size * $size * 4 + $maskRow * $size), 0, 0, 0, 0) { $w.Write([int]$n) }
    $all = New-Object System.Drawing.Rectangle 0, 0, $size, $size
    $data = $bmp.LockBits($all, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $row = New-Object byte[] ($size * 4)
    for ($y = $size - 1; $y -ge 0; $y--) {                                           # bottom row first
      [System.Runtime.InteropServices.Marshal]::Copy([IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $row, 0, $row.Length)
      $w.Write($row)
    }
    $bmp.UnlockBits($data)
    $w.Write((New-Object byte[] ($maskRow * $size)))                                 # mask: unused, the pictures have an alpha channel
    $w.Flush()
  }
  $bmp.Dispose()
  , $m.ToArray()
}
function Save-Icon([string]$file, [int[]]$sizes) {
  $images = @($sizes | ForEach-Object { , (Get-IconImage $_) })
  $m = New-Object System.IO.MemoryStream; $w = New-Object System.IO.BinaryWriter $m
  foreach ($n in 0, 1, $sizes.Count) { $w.Write([int16]$n) }
  $at = 6 + 16 * $sizes.Count
  for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)                                                 # 0 means 256
    $w.Write($side); $w.Write($side); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$images[$i].Length); $w.Write([int]$at)
    $at += $images[$i].Length
  }
  foreach ($image in $images) { $w.Write([byte[]]$image) }
  $w.Flush(); [System.IO.File]::WriteAllBytes($file, $m.ToArray())
}
Save-Icon $icon @(16, 20, 24, 32, 40, 48, 64, 256)

# ---------------- program ----------------
# Give the programs this icon, unless the project names one itself.
$iconArgument = @()
if (-not (Select-String -Path $project -Pattern '<ApplicationIcon>' -Quiet)) { $iconArgument += "-p:ApplicationIcon=$icon" }
dotnet publish $project -c Release -r win-x64 --self-contained --artifacts-path (Join-Path $Out 'build') -o $layout `
  -p:DebugType=none @iconArgument -nologo -v q -nodeReuse:false
if ($LASTEXITCODE -ne 0) { throw "publish failed ($LASTEXITCODE)" }
Remove-Item (Join-Path $layout '*.pdb') -ErrorAction SilentlyContinue
foreach ($f in "$exe.exe", 'TaskRoom.Watchdog.exe', 'taskroomctl.exe') { if (-not (Test-Path (Join-Path $layout $f))) { throw "$f is missing" } }
foreach ($l in 'zh-Hans', 'ja', 'ko') { if (-not (Test-Path (Join-Path $layout $l))) { throw "the .NET texts for $l are missing" } }

# ---------------- licences ----------------
# This program (GPL), the desktop interface definitions (MIT), and the .NET that is included, with its own notices.
$licenses = Join-Path $layout 'licenses'
New-Item -ItemType Directory $licenses -Force | Out-Null
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $layout 'LICENSE.txt')
Copy-Item (Join-Path $PSScriptRoot 'README.txt') $layout
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.txt') $licenses
$runtime = (Get-Content (Join-Path $layout "$exe.runtimeconfig.json") -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
$packs = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
foreach ($f in $runtime) {
  $pack = Join-Path $packs "$($f.name.ToLowerInvariant()).runtime.win-x64\$($f.version)"
  $found = @(Get-ChildItem $pack -File | Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)')
  if ($found.Count -eq 0) { throw "no licence files in $pack" }
  foreach ($t in $found) { Copy-Item $t.FullName (Join-Path $licenses "$($f.name)-$($t.BaseName).txt") }
}
if (@(Get-ChildItem $licenses).Count -lt 3) { throw 'the .NET licence files were not found' }

# ---------------- zip ----------------
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($layout, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
$made = @($zip)

# ---------------- installer ----------------
$iscc = @(Get-Command ISCC.exe -ErrorAction SilentlyContinue | ForEach-Object Source)
foreach ($p in ${env:ProgramFiles(x86)}, $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs')) {
  $iscc += @(Get-ChildItem (Join-Path $p 'Inno Setup*\ISCC.exe') -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | ForEach-Object FullName)
}
if ($iscc.Count -gt 0) {
  & $iscc[0] /Qp "/DAppVersion=$Version" "/DSourceDir=$layout" "/DOutputDir=$Out" "/DIconFile=$icon" (Join-Path $PSScriptRoot 'TaskRoomFree.iss')
  if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }
  if (-not (Test-Path $setup)) { throw "Inno Setup did not make $setup" }
  $made = @($setup) + $made
}
elseif ($RequireInstaller) { throw 'Inno Setup (ISCC.exe) was not found' }
else { Write-Warning 'Inno Setup (ISCC.exe) was not found, so only the zip was made. Get it from https://jrsoftware.org/isinfo.php and run this again.' }

# ---------------- checksums and release notes ----------------
$utf8 = New-Object System.Text.UTF8Encoding $false
$sums = foreach ($f in $made) { '{0}  {1}' -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf) }
[System.IO.File]::WriteAllText((Join-Path $Out 'SHA256SUMS.txt'), ($sums -join "`n") + "`n", $utf8)

$log = [System.IO.File]::ReadAllText((Join-Path $root 'CHANGELOG.md')) -replace "`r", ''
$part = [regex]::Match($log, '(?ms)^## \[?' + [regex]::Escape($Version) + '\b[^\n]*\n(.*?)(?=^## |\z)')
if (-not $part.Success) { throw "CHANGELOG.md has no part for $Version" }
$notes = $part.Groups[1].Value.Trim() + "`n`n## Files`n`n" +
  "- ``TaskRoom-Free-Setup-$Version-x64.exe``: installer, no administrator rights needed`n" +
  "- ``TaskRoom-Free-$Version-x64.zip``: unpack anywhere and start ``TaskRoomFree.exe```n`n" +
  "Needs Windows 11 24H2 or later on a 64-bit Intel or AMD computer. The files are not code-signed, so Windows may warn you. " +
  "Compare the SHA-256 before you run them:`n`n``````text`n" + ($sums -join "`n") + "`n```````n"
[System.IO.File]::WriteAllText((Join-Path $Out 'RELEASE-NOTES.md'), $notes, $utf8)

foreach ($f in $made) { '{0}  {1:0.0} MB' -f $f, ((Get-Item $f).Length / 1MB) }
