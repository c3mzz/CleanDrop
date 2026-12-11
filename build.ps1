param(
    [string]$OutExe = (Join-Path $PSScriptRoot "CleanDrop.exe")
)

$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "C# compiler not found at $csc"
}

$srcDir = Join-Path $PSScriptRoot "src"
$csFiles = Get-ChildItem -Path $srcDir -Filter "*.cs" -Recurse | Sort-Object FullName | ForEach-Object { $_.FullName }
if (-not $csFiles -or $csFiles.Count -eq 0) {
    throw "No .cs source files found under $srcDir"
}

Add-Type -AssemblyName System.Drawing

function New-CleanDropIco {
    param([string]$IcoPath)

    $sizes = @(16, 32, 48)
    $pngBlobs = @()

    foreach ($sz in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($sz, $sz)
        try {
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try {
                $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
                $g.Clear([System.Drawing.Color]::Transparent)

                $s = $sz / 32.0
                $shield = [System.Drawing.PointF[]]@(
                    (New-Object System.Drawing.PointF((16 * $s), (2 * $s))),
                    (New-Object System.Drawing.PointF((28 * $s), (6 * $s))),
                    (New-Object System.Drawing.PointF((27 * $s), (17 * $s))),
                    (New-Object System.Drawing.PointF((16 * $s), (30 * $s))),
                    (New-Object System.Drawing.PointF((5 * $s), (17 * $s))),
                    (New-Object System.Drawing.PointF((4 * $s), (6 * $s)))
                )
                $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(24, 30, 42))
                $accent = [System.Drawing.Color]::FromArgb(59, 130, 246)
                $borderPen = New-Object System.Drawing.Pen($accent, [float](2.2 * $s))
                $g.FillPolygon($bgBrush, $shield)
                $g.DrawPolygon($borderPen, $shield)

                $dropPath = New-Object System.Drawing.Drawing2D.GraphicsPath
                $dropPath.AddBezier((16 * $s), (7 * $s), (22 * $s), (14 * $s), (21 * $s), (22 * $s), (16 * $s), (22 * $s))
                $dropPath.AddBezier((16 * $s), (22 * $s), (11 * $s), (22 * $s), (10 * $s), (14 * $s), (16 * $s), (7 * $s))
                $dropBrush = New-Object System.Drawing.SolidBrush($accent)
                $g.FillPath($dropBrush, $dropPath)

                $dropBrush.Dispose()
                $dropPath.Dispose()
                $borderPen.Dispose()
                $bgBrush.Dispose()
            } finally {
                $g.Dispose()
            }

            $ms = New-Object System.IO.MemoryStream
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $pngBlobs += ,$ms.ToArray()
            $ms.Dispose()
        } finally {
            $bmp.Dispose()
        }
    }

    $fs = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # ICONDIR header
        $bw.Write([UInt16]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]$sizes.Count)

        $offset = 6 + (16 * $sizes.Count)
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $sz = $sizes[$i]
            $blob = $pngBlobs[$i]
            $bw.Write([Byte]$(if ($sz -eq 256) { 0 } else { $sz }))
            $bw.Write([Byte]$(if ($sz -eq 256) { 0 } else { $sz }))
            $bw.Write([Byte]0)
            $bw.Write([Byte]0)
            $bw.Write([UInt16]1)
            $bw.Write([UInt16]32)
            $bw.Write([UInt32]$blob.Length)
            $bw.Write([UInt32]$offset)
            $offset += $blob.Length
        }
        for ($i = 0; $i -lt $pngBlobs.Count; $i++) {
            $bw.Write($pngBlobs[$i])
        }
    } finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

$tempIco = Join-Path $env:TEMP ("cleandrop_" + [Guid]::NewGuid().ToString("N") + ".ico")
try {
    New-CleanDropIco -IcoPath $tempIco

    $cscArgs = @(
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/optimize+",
        "/warn:4",
        "/win32icon:$tempIco",
        "/out:$OutExe",
        "/reference:System.dll",
        "/reference:System.Core.dll",
        "/reference:System.Drawing.dll",
        "/reference:System.Windows.Forms.dll",
        "/reference:System.Runtime.Serialization.dll"
    ) + $csFiles

    $output = & $csc @cscArgs 2>&1
    $exitCode = $LASTEXITCODE
    if ($output) {
        $output | ForEach-Object { Write-Host $_ }
    }
    if ($exitCode -ne 0) {
        throw "csc.exe failed with exit code $exitCode"
    }

    $info = Get-Item $OutExe
    $kb = [Math]::Round($info.Length / 1024.0, 1)
    Write-Host "Built $OutExe ($kb KB) with 0 errors."
} finally {
    if (Test-Path $tempIco) {
        Remove-Item $tempIco -Force -ErrorAction SilentlyContinue
    }
}
