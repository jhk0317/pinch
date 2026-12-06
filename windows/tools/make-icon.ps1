<#
.SYNOPSIS
  Makes windows/installer/Pinch.ico (the exe's and the installer's icon) from the Mac's Resources/AppIcon.icns.

.DESCRIPTION
  Reads the PNG images inside the .icns (the 1024 px one, else the largest), draws it at 16, 24, 32, 48, 64 and
  256 px with System.Drawing and writes them into a Windows .ico (256 px as PNG, the rest as 32-bit bitmaps). The
  result is committed (small); run this again only when the Mac icon changes.

  powershell -NoProfile -ExecutionPolicy Bypass -File windows\tools\make-icon.ps1 [-Icns Resources\AppIcon.icns] [-Output windows\installer\Pinch.ico]
#>
param(
  [string]$Icns,
  [string]$Output
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $Icns) { $Icns = Join-Path $repo 'Resources\AppIcon.icns' }
if (-not $Output) { $Output = Join-Path $repo 'windows\installer\Pinch.ico' }

# .icns: "icns", big-endian total length, then entries of (4-byte type, big-endian length including the 8-byte header, data).
$bytes = [IO.File]::ReadAllBytes((Resolve-Path $Icns).Path)
if ([Text.Encoding]::ASCII.GetString($bytes, 0, 4) -ne 'icns') { throw "$Icns is not an .icns file" }
$best = $null
$bestSide = 0
$i = 8
while ($i + 8 -le $bytes.Length) {
  $length = ([int]$bytes[$i + 4] -shl 24) -bor ([int]$bytes[$i + 5] -shl 16) -bor ([int]$bytes[$i + 6] -shl 8) -bor [int]$bytes[$i + 7]
  if ($length -lt 8 -or $i + $length -gt $bytes.Length) { throw "$Icns is damaged at byte $i" }
  # A PNG entry starts with the PNG signature (0x89 'P' 'N' 'G'); its width is big-endian at offset 16 of the PNG.
  if ($length -gt 32 -and $bytes[$i + 8] -eq 0x89 -and $bytes[$i + 9] -eq 0x50 -and $bytes[$i + 10] -eq 0x4E -and $bytes[$i + 11] -eq 0x47) {
    $o = $i + 8 + 16
    $side = ([int]$bytes[$o] -shl 24) -bor ([int]$bytes[$o + 1] -shl 16) -bor ([int]$bytes[$o + 2] -shl 8) -bor [int]$bytes[$o + 3]
    if ($side -gt $bestSide) {
      $bestSide = $side
      $best = New-Object byte[] ($length - 8)
      [Array]::Copy($bytes, $i + 8, $best, 0, $length - 8)
    }
  }
  $i += $length
}
if (-not $best) { throw "no PNG image in $Icns" }

$sourceStream = New-Object IO.MemoryStream (, $best)
$source = [Drawing.Image]::FromStream($sourceStream)
$images = @()
foreach ($size in 16, 24, 32, 48, 64, 256) {
  $bitmap = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($bitmap)
  $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
  $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
  $g.DrawImage($source, (New-Object Drawing.Rectangle 0, 0, $size, $size))
  $g.Dispose()
  $entry = New-Object IO.MemoryStream
  if ($size -ge 256) {
    $bitmap.Save($entry, [Drawing.Imaging.ImageFormat]::Png)
  } else {
    # Small sizes as a 32-bit DIB (BITMAPINFOHEADER with twice the height, bottom-up BGRA rows, then an all-clear
    # 1-bit AND mask): what every reader of .ico files understands.
    $bw = New-Object IO.BinaryWriter $entry
    $maskStride = [int][Math]::Floor(($size + 31) / 32) * 4
    $bw.Write([UInt32]40); $bw.Write([Int32]$size); $bw.Write([Int32]($size * 2)); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]0); $bw.Write([UInt32]($size * $size * 4 + $maskStride * $size)); $bw.Write([Int32]0); $bw.Write([Int32]0)
    $bw.Write([UInt32]0); $bw.Write([UInt32]0)
    $rect = New-Object Drawing.Rectangle 0, 0, $size, $size
    $lock = $bitmap.LockBits($rect, [Drawing.Imaging.ImageLockMode]::ReadOnly, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($lock.Stride * $size)
    [Runtime.InteropServices.Marshal]::Copy($lock.Scan0, $pixels, 0, $pixels.Length)
    $bitmap.UnlockBits($lock)
    for ($y = $size - 1; $y -ge 0; $y--) { $bw.Write($pixels, $y * $lock.Stride, $size * 4) }
    $bw.Write((New-Object byte[] ($maskStride * $size)))
    $bw.Flush()
  }
  $bitmap.Dispose()
  $images += , @($size, $entry.ToArray())
}
$source.Dispose()

# .ico: ICONDIR (reserved 0, type 1, count), one 16-byte ICONDIRENTRY per image, then the PNG data.
$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
  $side = $image[0]; $data = $image[1]
  $dim = if ($side -ge 256) { 0 } else { $side }
  $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([UInt16]1); $w.Write([UInt16]32)
  $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
  $offset += $data.Length
}
foreach ($image in $images) { $w.Write([byte[]]$image[1]) }
$w.Flush()
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Output) | Out-Null
[IO.File]::WriteAllBytes($Output, $out.ToArray())
Write-Host "$Output ($($out.Length) bytes, from the $bestSide px image)"
