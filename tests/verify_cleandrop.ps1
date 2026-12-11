param(
    [switch]$UseTempBuild
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$buildScript = Join-Path $repoRoot "build.ps1"
$repoExePath = Join-Path $repoRoot "CleanDrop.exe"

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Runtime.Serialization

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        throw "ASSERTION FAILED: $Message"
    }
    Write-Host "  [PASS] $Message"
}

function Parse-KeyValues {
    param([string]$Path)
    $map = @{}
    foreach ($line in (Get-Content -Path $Path -Encoding UTF8)) {
        $eq = $line.IndexOf('=')
        if ($eq -gt 0) {
            $k = $line.Substring(0, $eq)
            $v = $line.Substring($eq + 1)
            $map[$k] = $v
        }
    }
    return $map
}

function Test-ByteArraysEqual {
    param([byte[]]$A, [byte[]]$B)
    if ($null -eq $A -or $null -eq $B) { return $false }
    if ($A.Length -ne $B.Length) { return $false }
    for ($i = 0; $i -lt $A.Length; $i++) {
        if ($A[$i] -ne $B[$i]) { return $false }
    }
    return $true
}

function Get-Crc32 {
    param([byte[]]$Data)
    [uint32]$crc = 0xFFFFFFFFL
    foreach ($b in $Data) {
        $crc = $crc -bxor $b
        for ($i = 0; $i -lt 8; $i++) {
            if (($crc -band 1) -ne 0) {
                $crc = ($crc -shr 1) -bxor 0xEDB88320L
            } else {
                $crc = $crc -shr 1
            }
        }
    }
    return [uint32]($crc -bxor 0xFFFFFFFFL)
}

function Write-UInt32BE {
    param([System.IO.Stream]$Stream, [uint32]$Val)
    $Stream.WriteByte([byte](($Val -shr 24) -band 0xFF))
    $Stream.WriteByte([byte](($Val -shr 16) -band 0xFF))
    $Stream.WriteByte([byte](($Val -shr 8) -band 0xFF))
    $Stream.WriteByte([byte]($Val -band 0xFF))
}

function Inject-PngTextChunk {
    param([string]$PngPath, [string]$Keyword, [string]$Text)
    $bytes = [System.IO.File]::ReadAllBytes($PngPath)
    $iendOffset = $bytes.Length - 12

    $typeBytes = [System.Text.Encoding]::ASCII.GetBytes("tEXt")
    $kwBytes = [System.Text.Encoding]::GetEncoding(28591).GetBytes($Keyword)
    $valBytes = [System.Text.Encoding]::UTF8.GetBytes($Text)

    $dataLen = $kwBytes.Length + 1 + $valBytes.Length
    $crcInput = New-Object byte[] (4 + $dataLen)
    [Array]::Copy($typeBytes, 0, $crcInput, 0, 4)
    [Array]::Copy($kwBytes, 0, $crcInput, 4, $kwBytes.Length)
    $crcInput[4 + $kwBytes.Length] = 0
    [Array]::Copy($valBytes, 0, $crcInput, 4 + $kwBytes.Length + 1, $valBytes.Length)
    $crc = Get-Crc32 -Data $crcInput

    $ms = New-Object System.IO.MemoryStream
    $ms.Write($bytes, 0, $iendOffset)
    Write-UInt32BE -Stream $ms -Val ([uint32]$dataLen)
    $ms.Write($crcInput, 0, $crcInput.Length)
    Write-UInt32BE -Stream $ms -Val $crc
    $ms.Write($bytes, $iendOffset, 12)
    [System.IO.File]::WriteAllBytes($PngPath, $ms.ToArray())
    $ms.Dispose()
}

function Set-AsciiExifProp {
    param([System.Drawing.Image]$Img, [int]$PropId, [string]$Text)
    $proto = [System.Drawing.Imaging.PropertyItem].GetConstructor(
        [System.Reflection.BindingFlags]'NonPublic,Instance', $null, [Type[]]@(), $null)
    $pi = $proto.Invoke(@())
    $pi.Id = $PropId
    $pi.Type = 2
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Text + "`0")
    $pi.Len = $bytes.Length
    $pi.Value = $bytes
    $Img.SetPropertyItem($pi)
}

function New-TestJpeg {
    param([string]$JpgPath)
    $bmp = New-Object System.Drawing.Bitmap(320, 240)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::FromArgb(70, 130, 190))
    $stampBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $stampFont = New-Object System.Drawing.Font("Arial", 10, [System.Drawing.FontStyle]::Bold)
    $g.DrawString("SAMPLE WM", $stampFont, $stampBrush, 232, 218)
    $stampFont.Dispose()
    $stampBrush.Dispose()
    $g.Dispose()

    Set-AsciiExifProp -Img $bmp -PropId 0x0001 -Text "N"
    Set-AsciiExifProp -Img $bmp -PropId 0x010F -Text "Canon"
    Set-AsciiExifProp -Img $bmp -PropId 0x0110 -Text "EOS R5"
    Set-AsciiExifProp -Img $bmp -PropId 0x0131 -Text "Adobe Photoshop 2026"
    Set-AsciiExifProp -Img $bmp -PropId 0x013B -Text "Jane Doe"
    Set-AsciiExifProp -Img $bmp -PropId 0x8298 -Text "Copyright 2026 Jane Doe"
    $bmp.Save($JpgPath, [System.Drawing.Imaging.ImageFormat]::Jpeg)
    $bmp.Dispose()
}

function New-TestPng {
    param([string]$PngPath)
    $pngBmp = New-Object System.Drawing.Bitmap(240, 180)
    $pg = [System.Drawing.Graphics]::FromImage($pngBmp)
    $pg.Clear([System.Drawing.Color]::FromArgb(90, 160, 110))
    $pg.Dispose()
    $pngBmp.Save($PngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBmp.Dispose()
    Inject-PngTextChunk -PngPath $PngPath -Keyword "parameters" -Text "Steps: 25, Sampler: DPM++ 2M Karras, Model: sd_xl"
    Inject-PngTextChunk -PngPath $PngPath -Keyword "Software" -Text "StableDiffusion WebUI"
}

function New-TestPdf {
    param([string]$PdfPath)
    $enc = [System.Text.Encoding]::GetEncoding(28591)

    $obj1 = "1 0 obj`n<< /Type /Catalog /Pages 2 0 R /Metadata 4 0 R >>`nendobj`n"
    $obj2 = "2 0 obj`n<< /Type /Pages /Kids [3 0 R] /Count 1 >>`nendobj`n"
    $streamBody = "BT /F1 12 Tf 72 720 Td (Hello CleanDrop) Tj ET"
    $obj3 = "3 0 obj`n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R >>`nendobj`n"
    $xmpBody = "<?xpacket begin=`"`" id=`"W5M0MpCehiHzreSzNTczkc9d`"?><x:xmpmeta xmlns:x=`"adobe:ns:meta/`"><rdf:RDF xmlns:rdf=`"http://www.w3.org/1999/02/22-rdf-syntax-ns#`"><rdf:Description xmlns:dc=`"http://purl.org/dc/elements/1.1/`"><dc:creator>Alice Secret</dc:creator></rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end=`"w`"?>"
    $obj4 = "4 0 obj`n<< /Type /Metadata /Subtype /XML /Length $($xmpBody.Length) >>`nstream`n$xmpBody`nendstream`nendobj`n"
    $obj5 = "5 0 obj`n<< /Length $($streamBody.Length) >>`nstream`n$streamBody`nendstream`nendobj`n"
    $obj6 = "6 0 obj`n<< /Title (Confidential Plan) /Author (Alice Secret) /Creator (Word 365) /Producer (Acrobat Distiller) >>`nendobj`n"

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("%PDF-1.4`n")
    $offsets = @()
    foreach ($obj in @($obj1, $obj2, $obj3, $obj4, $obj5, $obj6)) {
        $offsets += $sb.Length
        [void]$sb.Append($obj)
    }

    $xrefStart = $sb.Length
    [void]$sb.Append("xref`n0 7`n")
    [void]$sb.Append("0000000000 65535 f `n")
    foreach ($off in $offsets) {
        [void]$sb.Append(("{0:D10} 00000 n `n" -f $off))
    }
    [void]$sb.Append("trailer`n<< /Size 7 /Root 1 0 R /Info 6 0 R >>`nstartxref`n$xrefStart`n%%EOF`n")

    [System.IO.File]::WriteAllBytes($PdfPath, $enc.GetBytes($sb.ToString()))
}

function Assert-StealthJpegClean {
    param([string]$JpgPath, [string]$Label)
    $outBmp = [System.Drawing.Bitmap]::FromFile($JpgPath)
    try {
        Assert-True ($outBmp.Width -lt 320 -and $outBmp.Height -lt 240) "$Label dimensions reduced by crop+rotate ($($outBmp.Width)x$($outBmp.Height))"
        $corners = @(
            $outBmp.GetPixel(0, 0),
            $outBmp.GetPixel($outBmp.Width - 1, 0),
            $outBmp.GetPixel(0, $outBmp.Height - 1),
            $outBmp.GetPixel($outBmp.Width - 1, $outBmp.Height - 1)
        )
        $allNonBlack = $true
        foreach ($px in $corners) {
            if (($px.R + $px.G + $px.B) -lt 50) {
                $allNonBlack = $false
            }
        }
        Assert-True $allNonBlack "$Label all 4 corners are non-black (no rotation corner artifacts)"
    } finally {
        $outBmp.Dispose()
    }
}

function Assert-PdfIntegrity {
    param([byte[]]$OrigBytes, [byte[]]$CleanBytes, [string]$Label)
    Assert-True ($OrigBytes.Length -eq $CleanBytes.Length) "$Label preserves exact byte length ($($CleanBytes.Length))"
    $cleanText = [System.Text.Encoding]::GetEncoding(28591).GetString($CleanBytes)
    Assert-True ($cleanText.StartsWith("%PDF-1.4")) "$Label header intact"
    Assert-True ($cleanText.Contains("Hello CleanDrop")) "$Label page content preserved"
    Assert-True (-not $cleanText.Contains("Alice Secret") -and -not $cleanText.Contains("Word 365")) "$Label scrubbed all author/creator secrets"
    $mXref = [regex]::Match($cleanText, "startxref\s+(\d+)")
    Assert-True ($mXref.Success) "$Label startxref found"
    $xrefOff = [int]$mXref.Groups[1].Value
    Assert-True ($cleanText.Substring($xrefOff, 4) -eq "xref") "$Label startxref points directly to xref table"
}

$tempDir = Join-Path $env:TEMP ("cleandrop_test_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tempDir | Out-Null

try {
    $binDir = Join-Path $tempDir "bin"
    New-Item -ItemType Directory -Path $binDir | Out-Null
    $exePath = Join-Path $binDir "CleanDrop.exe"

    Write-Host "=== Step 1: Build CleanDrop.exe (0 errors, 0 warnings) ==="
    $builtRepoExe = $false
    if (-not $UseTempBuild) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            $repoBuildOut = & powershell -ExecutionPolicy Bypass -File $buildScript 2>&1
            $repoBuildExit = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $prevEap
        }
        $repoOutStr = ($repoBuildOut | Out-String)
        if ($repoBuildExit -eq 0 -and (Test-Path $repoExePath)) {
            $repoBuildOut | ForEach-Object { Write-Host $_ }
            Assert-True (-not ($repoOutStr -match "warning CS\d+")) "Repo build produced 0 compiler warnings"
            Copy-Item -Path $repoExePath -Destination $exePath -Force
            $builtRepoExe = $true
        } elseif ($repoOutStr -match "CS0016|used by another process") {
            Write-Host "  [INFO] Repo CleanDrop.exe is locked by a running instance; building isolated test binary."
        } else {
            $repoBuildOut | ForEach-Object { Write-Host $_ }
            throw "Build failed with exit code $repoBuildExit."
        }
    }

    if (-not $builtRepoExe) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            $tempBuildOut = & powershell -ExecutionPolicy Bypass -File $buildScript -OutExe $exePath 2>&1
            $tempBuildExit = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $prevEap
        }
        $tempBuildOut | ForEach-Object { Write-Host $_ }
        $tempOutStr = ($tempBuildOut | Out-String)
        if ($tempBuildExit -ne 0 -or -not (Test-Path $exePath)) {
            throw "Isolated build failed with exit code $tempBuildExit."
        }
        Assert-True (-not ($tempOutStr -match "warning CS\d+")) "Build produced 0 compiler warnings"
    }

    function Invoke-CleanDropAndWait {
        param([string[]]$ArgList)
        $p = Start-Process -FilePath $exePath -ArgumentList $ArgList -Wait -PassThru -NoNewWindow
        return $p.ExitCode
    }

    Write-Host "=== Step 2: Generate Synthetic Test Assets (Default Modes) ==="
    $metaDir = Join-Path $tempDir "meta_default"
    $stealthDir = Join-Path $tempDir "stealth_default"
    New-Item -ItemType Directory -Path $metaDir | Out-Null
    New-Item -ItemType Directory -Path $stealthDir | Out-Null

    $pngPath = Join-Path $metaDir "ai_render.png"
    $pdfPath = Join-Path $metaDir "secret_doc.pdf"
    $jpgPath = Join-Path $stealthDir "photo_gps.jpg"

    New-TestPng -PngPath $pngPath
    New-TestPdf -PdfPath $pdfPath
    New-TestJpeg -JpgPath $jpgPath

    $origPdfBytes = [System.IO.File]::ReadAllBytes($pdfPath)
    $origJpgBytes = [System.IO.File]::ReadAllBytes($jpgPath)

    Write-Host "=== Step 3: Verify Before-Inspection ==="
    $rJpgBefore = Join-Path $tempDir "jpg_before.txt"
    $rPngBefore = Join-Path $tempDir "png_before.txt"
    $rPdfBefore = Join-Path $tempDir "pdf_before.txt"

    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $jpgPath, "--out", $rJpgBefore)) -eq 0) "Inspect original JPEG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $pngPath, "--out", $rPngBefore)) -eq 0) "Inspect original PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $pdfPath, "--out", $rPdfBefore)) -eq 0) "Inspect original PDF succeeded"

    $kvJpgB = Parse-KeyValues $rJpgBefore
    $kvPngB = Parse-KeyValues $rPngBefore
    $kvPdfB = Parse-KeyValues $rPdfBefore

    Assert-True ([int]$kvJpgB["METADATA_COUNT"] -ge 6) "Original JPEG reports >= 6 EXIF tags ($($kvJpgB['METADATA_COUNT']))"
    Assert-True ($kvJpgB["HAS_GPS"] -eq "True") "Original JPEG flags GPS"
    Assert-True ($kvJpgB["HAS_CAMERA"] -eq "True") "Original JPEG flags Camera"
    Assert-True ($kvJpgB["WATERMARK_RISK"] -ne "None") "Original JPEG triggers watermark/provenance signal ($($kvJpgB['WATERMARK_RISK']))"

    Assert-True ([int]$kvPngB["METADATA_COUNT"] -ge 2) "Original PNG reports injected tEXt chunks ($($kvPngB['METADATA_COUNT']))"
    Assert-True ($kvPngB["HAS_AI_PROVENANCE"] -eq "True") "Original PNG flags AI provenance"

    Assert-True ([int]$kvPdfB["METADATA_COUNT"] -ge 5) "Original PDF reports /Info & XMP metadata ($($kvPdfB['METADATA_COUNT']))"

    Write-Host "=== Step 4: Verify Default --clean-meta --no-ui (In-Place Replace) ==="
    $cPngOut = Join-Path $tempDir "clean_png_default.txt"
    $cPdfOut = Join-Path $tempDir "clean_pdf_default.txt"

    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $pngPath, "--no-ui", "--out", $cPngOut)) -eq 0) "Default --clean-meta on PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $pdfPath, "--no-ui", "--out", $cPdfOut)) -eq 0) "Default --clean-meta on PDF succeeded"

    $kvPngClean = Parse-KeyValues $cPngOut
    $kvPdfClean = Parse-KeyValues $cPdfOut

    Assert-True ($kvPngClean["REPLACED_IN_PLACE"] -eq "True") "Default PNG clean reports REPLACED_IN_PLACE=True"
    Assert-True ($kvPngClean["WAS_ALREADY_CLEAN"] -eq "False") "Default PNG clean reports WAS_ALREADY_CLEAN=False"
    Assert-True ($kvPngClean["OUTPUT_PATH"] -eq $pngPath) "Default PNG clean replaces original path in-place"

    Assert-True ($kvPdfClean["REPLACED_IN_PLACE"] -eq "True") "Default PDF clean reports REPLACED_IN_PLACE=True"
    Assert-True ($kvPdfClean["WAS_ALREADY_CLEAN"] -eq "False") "Default PDF clean reports WAS_ALREADY_CLEAN=False"
    Assert-True ($kvPdfClean["OUTPUT_PATH"] -eq $pdfPath) "Default PDF clean replaces original path in-place"

    Assert-True (-not (Test-Path (Join-Path $metaDir "cleaned"))) "Default --clean-meta did NOT create a cleaned\ subfolder"

    $rPngAfter = Join-Path $tempDir "png_after.txt"
    $rPdfAfter = Join-Path $tempDir "pdf_after.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $pngPath, "--out", $rPngAfter)) -eq 0) "Inspect in-place cleaned PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $pdfPath, "--out", $rPdfAfter)) -eq 0) "Inspect in-place cleaned PDF succeeded"

    $kvPngA = Parse-KeyValues $rPngAfter
    $kvPdfA = Parse-KeyValues $rPdfAfter
    Assert-True ([int]$kvPngA["METADATA_COUNT"] -eq 0) "In-place cleaned PNG has 0 metadata entries"
    Assert-True ([int]$kvPdfA["METADATA_COUNT"] -eq 0) "In-place cleaned PDF has 0 metadata entries"

    $cleanPdfBytes = [System.IO.File]::ReadAllBytes($pdfPath)
    Assert-PdfIntegrity -OrigBytes $origPdfBytes -CleanBytes $cleanPdfBytes -Label "In-place cleaned PDF"

    Write-Host "=== Step 5: Verify Re-Running --clean-meta --no-ui on Clean Files (Force Re-Encode vs --no-force-reencode) ==="
    $cPngForce = Join-Path $tempDir "clean_png_force.txt"
    $cPdfForce = Join-Path $tempDir "clean_pdf_force.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $pngPath, "--no-ui", "--out", $cPngForce)) -eq 0) "Re-run --clean-meta (default ForceReencodeMetadata=True) on clean PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $pdfPath, "--no-ui", "--out", $cPdfForce)) -eq 0) "Re-run --clean-meta (default ForceReencodeMetadata=True) on clean PDF succeeded"

    $kvPngForce = Parse-KeyValues $cPngForce
    $kvPdfForce = Parse-KeyValues $cPdfForce
    Assert-True ($kvPngForce["WAS_ALREADY_CLEAN"] -eq "True" -and $kvPngForce["REPLACED_IN_PLACE"] -eq "True") "Forced re-encode PNG reports WAS_ALREADY_CLEAN=True and REPLACED_IN_PLACE=True"
    Assert-True ([int]$kvPngForce["AFTER_COUNT"] -eq 0) "Forced re-encode PNG has 0 metadata entries"
    Assert-True ($kvPdfForce["WAS_ALREADY_CLEAN"] -eq "True" -and $kvPdfForce["REPLACED_IN_PLACE"] -eq "True") "Forced re-encode PDF reports WAS_ALREADY_CLEAN=True and REPLACED_IN_PLACE=True"
    Assert-True ([int]$kvPdfForce["AFTER_COUNT"] -eq 0) "Forced re-encode PDF has 0 metadata entries"

    $pngMtimeBefore = (Get-Item $pngPath).LastWriteTimeUtc.Ticks
    $pngBytesBefore = [System.IO.File]::ReadAllBytes($pngPath)
    $pdfMtimeBefore = (Get-Item $pdfPath).LastWriteTimeUtc.Ticks
    $pdfBytesBefore = [System.IO.File]::ReadAllBytes($pdfPath)

    Start-Sleep -Milliseconds 120

    $cPngAgain = Join-Path $tempDir "clean_png_again.txt"
    $cPdfAgain = Join-Path $tempDir "clean_pdf_again.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $pngPath, "--no-ui", "--no-force-reencode", "--out", $cPngAgain)) -eq 0) "Re-run --clean-meta --no-force-reencode on clean PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $pdfPath, "--no-ui", "--no-force-reencode", "--out", $cPdfAgain)) -eq 0) "Re-run --clean-meta --no-force-reencode on clean PDF succeeded"

    $kvPngAgain = Parse-KeyValues $cPngAgain
    $kvPdfAgain = Parse-KeyValues $cPdfAgain

    Assert-True ($kvPngAgain["WAS_ALREADY_CLEAN"] -eq "True") "No-force-reencode PNG reports WAS_ALREADY_CLEAN=True"
    Assert-True ($kvPngAgain["REPLACED_IN_PLACE"] -eq "True") "No-force-reencode PNG reports REPLACED_IN_PLACE=True"
    Assert-True ([int]$kvPngAgain["AFTER_COUNT"] -eq 0) "No-force-reencode PNG reports 0 metadata entries"
    Assert-True ((Get-Item $pngPath).LastWriteTimeUtc.Ticks -eq $pngMtimeBefore) "No-force-reencode PNG left LastWriteTimeUtc untouched"
    Assert-True (Test-ByteArraysEqual $pngBytesBefore ([System.IO.File]::ReadAllBytes($pngPath))) "No-force-reencode PNG left bytes identical"

    Assert-True ($kvPdfAgain["WAS_ALREADY_CLEAN"] -eq "True") "No-force-reencode PDF reports WAS_ALREADY_CLEAN=True"
    Assert-True ($kvPdfAgain["REPLACED_IN_PLACE"] -eq "True") "No-force-reencode PDF reports REPLACED_IN_PLACE=True"
    Assert-True ([int]$kvPdfAgain["AFTER_COUNT"] -eq 0) "No-force-reencode PDF reports 0 metadata entries"
    Assert-True ((Get-Item $pdfPath).LastWriteTimeUtc.Ticks -eq $pdfMtimeBefore) "No-force-reencode PDF left LastWriteTimeUtc untouched"
    Assert-True (Test-ByteArraysEqual $pdfBytesBefore ([System.IO.File]::ReadAllBytes($pdfPath))) "No-force-reencode PDF left bytes identical"
    Assert-True (-not (Test-Path (Join-Path $metaDir "cleaned"))) "Re-run did NOT create cleaned\ subfolder"

    Write-Host "=== Step 6: Verify Default --clean-stealth --no-ui (Subfolder Save) ==="
    $cJpgOut = Join-Path $tempDir "clean_jpg_default.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-stealth", $jpgPath, "--no-ui", "--out", $cJpgOut)) -eq 0) "Default --clean-stealth on JPEG succeeded"

    $kvJpgClean = Parse-KeyValues $cJpgOut
    $cleanJpg = Join-Path $stealthDir "cleaned\photo_gps.jpg"
    Assert-True ($kvJpgClean["REPLACED_IN_PLACE"] -eq "False") "Default Stealth JPEG reports REPLACED_IN_PLACE=False"
    Assert-True ($kvJpgClean["WAS_ALREADY_CLEAN"] -eq "False") "Default Stealth JPEG reports WAS_ALREADY_CLEAN=False"
    Assert-True ($kvJpgClean["OUTPUT_PATH"] -eq $cleanJpg) "Default Stealth JPEG output path is cleaned\photo_gps.jpg"
    Assert-True (Test-Path $cleanJpg) "Cleaned JPEG exists in cleaned\ with original filename"
    Assert-True (Test-ByteArraysEqual $origJpgBytes ([System.IO.File]::ReadAllBytes($jpgPath))) "Original JPEG untouched by default Stealth mode"

    $rJpgAfter = Join-Path $tempDir "jpg_after.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $cleanJpg, "--out", $rJpgAfter)) -eq 0) "Inspect cleaned JPEG succeeded"
    $kvJpgA = Parse-KeyValues $rJpgAfter
    Assert-True ([int]$kvJpgA["METADATA_COUNT"] -eq 0) "Cleaned Stealth JPEG has 0 metadata entries"
    Assert-StealthJpegClean -JpgPath $cleanJpg -Label "Default Stealth JPEG"

    Write-Host "=== Step 7: Verify Toggled Modes (--use-subfolder for Meta & --replace-in-place for Stealth) ==="
    $toggleMetaDir = Join-Path $tempDir "meta_subfolder"
    $toggleStealthDir = Join-Path $tempDir "stealth_inplace"
    New-Item -ItemType Directory -Path $toggleMetaDir | Out-Null
    New-Item -ItemType Directory -Path $toggleStealthDir | Out-Null

    $subPngOrig = Join-Path $toggleMetaDir "ai_render.png"
    $subPdfOrig = Join-Path $toggleMetaDir "secret_doc.pdf"
    $ipJpgOrig = Join-Path $toggleStealthDir "photo_gps.jpg"

    New-TestPng -PngPath $subPngOrig
    New-TestPdf -PdfPath $subPdfOrig
    New-TestJpeg -JpgPath $ipJpgOrig

    $subPngOrigBytes = [System.IO.File]::ReadAllBytes($subPngOrig)
    $subPdfOrigBytes = [System.IO.File]::ReadAllBytes($subPdfOrig)

    $cSubPngOut = Join-Path $tempDir "clean_sub_png.txt"
    $cSubPdfOut = Join-Path $tempDir "clean_sub_pdf.txt"
    $cIpJpgOut = Join-Path $tempDir "clean_ip_jpg.txt"

    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $subPngOrig, "--no-ui", "--use-subfolder", "--out", $cSubPngOut)) -eq 0) "Toggled --clean-meta --use-subfolder PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", $subPdfOrig, "--no-ui", "--use-subfolder", "--out", $cSubPdfOut)) -eq 0) "Toggled --clean-meta --use-subfolder PDF succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-stealth", $ipJpgOrig, "--no-ui", "--replace-in-place", "--out", $cIpJpgOut)) -eq 0) "Toggled --clean-stealth --replace-in-place JPEG succeeded"

    $kvSubPng = Parse-KeyValues $cSubPngOut
    $kvSubPdf = Parse-KeyValues $cSubPdfOut
    $kvIpJpg = Parse-KeyValues $cIpJpgOut

    $subPngClean = Join-Path $toggleMetaDir "cleaned\ai_render.png"
    $subPdfClean = Join-Path $toggleMetaDir "cleaned\secret_doc.pdf"

    Assert-True ($kvSubPng["REPLACED_IN_PLACE"] -eq "False") "Subfolder PNG reports REPLACED_IN_PLACE=False"
    Assert-True ($kvSubPng["OUTPUT_PATH"] -eq $subPngClean -and (Test-Path $subPngClean)) "Subfolder PNG saved to cleaned\ai_render.png"
    Assert-True (Test-ByteArraysEqual $subPngOrigBytes ([System.IO.File]::ReadAllBytes($subPngOrig))) "Original PNG untouched in --use-subfolder mode"

    Assert-True ($kvSubPdf["REPLACED_IN_PLACE"] -eq "False") "Subfolder PDF reports REPLACED_IN_PLACE=False"
    Assert-True ($kvSubPdf["OUTPUT_PATH"] -eq $subPdfClean -and (Test-Path $subPdfClean)) "Subfolder PDF saved to cleaned\secret_doc.pdf"
    Assert-True (Test-ByteArraysEqual $subPdfOrigBytes ([System.IO.File]::ReadAllBytes($subPdfOrig))) "Original PDF untouched in --use-subfolder mode"
    Assert-PdfIntegrity -OrigBytes $subPdfOrigBytes -CleanBytes ([System.IO.File]::ReadAllBytes($subPdfClean)) -Label "Subfolder cleaned PDF"

    $rSubPng = Join-Path $tempDir "sub_png_after.txt"
    $rSubPdf = Join-Path $tempDir "sub_pdf_after.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $subPngClean, "--out", $rSubPng)) -eq 0) "Inspect subfolder PNG succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $subPdfClean, "--out", $rSubPdf)) -eq 0) "Inspect subfolder PDF succeeded"
    Assert-True ([int](Parse-KeyValues $rSubPng)["METADATA_COUNT"] -eq 0) "Subfolder PNG has 0 metadata entries"
    Assert-True ([int](Parse-KeyValues $rSubPdf)["METADATA_COUNT"] -eq 0) "Subfolder PDF has 0 metadata entries"

    Assert-True ($kvIpJpg["REPLACED_IN_PLACE"] -eq "True") "In-place Stealth JPEG reports REPLACED_IN_PLACE=True"
    Assert-True ($kvIpJpg["WAS_ALREADY_CLEAN"] -eq "False") "In-place Stealth JPEG reports WAS_ALREADY_CLEAN=False"
    Assert-True ($kvIpJpg["OUTPUT_PATH"] -eq $ipJpgOrig) "In-place Stealth JPEG replaced original path"
    Assert-True (-not (Test-Path (Join-Path $toggleStealthDir "cleaned"))) "In-place Stealth JPEG did NOT create cleaned\ subfolder"

    $rIpJpg = Join-Path $tempDir "ip_jpg_after.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--inspect", $ipJpgOrig, "--out", $rIpJpg)) -eq 0) "Inspect in-place Stealth JPEG succeeded"
    Assert-True ([int](Parse-KeyValues $rIpJpg)["METADATA_COUNT"] -eq 0) "In-place Stealth JPEG has 0 metadata entries"
    Assert-StealthJpegClean -JpgPath $ipJpgOrig -Label "In-place Stealth JPEG"

    # Order-independent CLI flags (flag before target path, matching ContextMenu/CLI invocations)
    $orderDir = Join-Path $tempDir "cli_arg_order"
    New-Item -ItemType Directory -Path $orderDir | Out-Null
    $ordPngReplace = Join-Path $orderDir "order_replace.png"
    $ordPngSub = Join-Path $orderDir "order_sub.png"
    New-TestPng -PngPath $ordPngReplace
    New-TestPng -PngPath $ordPngSub
    $cOrdReplace = Join-Path $tempDir "clean_ord_replace.txt"
    $cOrdSub = Join-Path $tempDir "clean_ord_sub.txt"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", "--replace-in-place", $ordPngReplace, "--no-ui", "--out", $cOrdReplace)) -eq 0) "Flag-before-path --clean-meta --replace-in-place <file> succeeded"
    Assert-True ((Invoke-CleanDropAndWait @("--clean-meta", "--use-subfolder", $ordPngSub, "--no-ui", "--out", $cOrdSub)) -eq 0) "Flag-before-path --clean-meta --use-subfolder <file> succeeded"
    $kvOrdReplace = Parse-KeyValues $cOrdReplace
    $kvOrdSub = Parse-KeyValues $cOrdSub
    Assert-True ($kvOrdReplace["REPLACED_IN_PLACE"] -eq "True" -and $kvOrdReplace["OUTPUT_PATH"] -eq $ordPngReplace -and [int]$kvOrdReplace["AFTER_COUNT"] -eq 0) "Flag-before-path --replace-in-place cleaned PNG in-place"
    Assert-True ($kvOrdSub["REPLACED_IN_PLACE"] -eq "False" -and $kvOrdSub["OUTPUT_PATH"] -eq (Join-Path $orderDir "cleaned\order_sub.png") -and [int]$kvOrdSub["AFTER_COUNT"] -eq 0) "Flag-before-path --use-subfolder cleaned PNG into cleaned\"

    Write-Host "=== Step 8: Verify AppConfig Defaults, Migration, Persistence & AuditLogger ==="
    $cfgDir = Join-Path $tempDir "cfg_test"
    New-Item -ItemType Directory -Path $cfgDir | Out-Null
    [void][System.Reflection.Assembly]::LoadFrom($exePath)

    $expectedDefaults = [ordered]@{
        BorderCropPixels            = 2
        BrightnessShiftPercent      = 0.8
        ContextMenuReplaceInPlace   = $true
        DarkMode                    = $true
        DefaultDropPreset           = [CleanDrop.Config.SanitizePreset]::MetadataOnly
        DetectCornerOverlay         = $true
        DetectLsbAnomalies          = $true
        DetectProvenanceMetadata    = $true
        DetectTiledOverlay          = $true
        DropZoneAlwaysOnTop         = $true
        DryRun                      = $false
        EnableBorderCrop            = $true
        EnableColorShift            = $true
        EnableMicroRotate           = $true
        EnableResizeAdjust          = $false
        EnableSubtleNoise           = $true
        ExpiryMode                  = [CleanDrop.Config.ClipboardExpiryMode]::TimeoutSeconds
        ForceReencodeMetadata       = $true
        HueShiftMaxDegrees          = 1.0
        ImageGuardMode              = [CleanDrop.Config.ClipboardImageGuardMode]::WarnAndAsk
        JpegQuality                 = 90
        MaxDimensionPx              = 0
        MaxPastesBeforeExpire       = 1
        MicroRotateMaxDegrees       = 0.45
        NoiseStrength               = 2
        OutputSubfolderName         = "cleaned"
        PasteFallbackTimeoutSeconds = 120
        PasteGraceDelayMs           = 250
        ReplaceInPlaceMetadata      = $true
        ReplaceInPlaceStealth       = $false
        ResizePercent               = 99
        SaturationShiftPercent      = 1.5
        ShowDiffAfterClean          = $false
        TimeoutSeconds              = 30
    }

    function Assert-AppConfigDefaults {
        param($ConfigObj, [string]$Label)
        $mismatches = @()
        foreach ($key in $expectedDefaults.Keys) {
            $expected = $expectedDefaults[$key]
            $actual = $ConfigObj.$key
            if ($expected -is [double]) {
                if ([math]::Abs(([double]$actual) - $expected) -gt 1e-9) {
                    $mismatches += "$key (expected $expected, got $actual)"
                }
            } else {
                if ($actual -ne $expected) {
                    $mismatches += "$key (expected $expected, got $actual)"
                }
            }
        }
        $detail = if ($mismatches.Count -gt 0) { " ($($mismatches -join '; '))" } else { "" }
        Assert-True ($mismatches.Count -eq 0) "$Label matches all $($expectedDefaults.Count) canonical defaults$detail"
    }

    $dataMemberProps = @([CleanDrop.Config.AppConfig].GetProperties() | Where-Object {
        $_.GetCustomAttributes([System.Runtime.Serialization.DataMemberAttribute], $false).Length -gt 0
    })
    Assert-True ($dataMemberProps.Count -eq $expectedDefaults.Count) "AppConfig [DataMember] count ($($dataMemberProps.Count)) matches expected default table ($($expectedDefaults.Count))"

    $store = New-Object CleanDrop.Config.ConfigStore([string]$cfgDir)
    $cfgObj = $store.Load()
    Assert-AppConfigDefaults -ConfigObj $cfgObj -Label "Fresh AppConfig"
    Assert-True ($cfgObj.ShowDiffAfterClean -eq $false) "Fresh AppConfig defaults ShowDiffAfterClean=False"
    Assert-True ($cfgObj.DarkMode -eq $true) "Fresh AppConfig defaults DarkMode=True"
    Assert-True ($cfgObj.DefaultDropPreset -eq [CleanDrop.Config.SanitizePreset]::MetadataOnly) "Fresh AppConfig defaults DefaultDropPreset=MetadataOnly"
    Assert-True ($cfgObj.ReplaceInPlaceMetadata -eq $true) "Fresh AppConfig defaults ReplaceInPlaceMetadata=True"
    Assert-True ($cfgObj.ReplaceInPlaceStealth -eq $false) "Fresh AppConfig defaults ReplaceInPlaceStealth=False"
    Assert-True ($cfgObj.ForceReencodeMetadata -eq $true) "Fresh AppConfig defaults ForceReencodeMetadata=True"
    Assert-True ($cfgObj.ContextMenuReplaceInPlace -eq $true) "Fresh AppConfig defaults ContextMenuReplaceInPlace=True"
    Assert-True ([CleanDrop.Sanitizer.ImageSanitizer]::ShouldReplaceInPlace($cfgObj, [CleanDrop.Config.SanitizePreset]::MetadataOnly) -eq $true) "ShouldReplaceInPlace(MetadataOnly) defaults True"
    Assert-True ([CleanDrop.Sanitizer.ImageSanitizer]::ShouldReplaceInPlace($cfgObj, [CleanDrop.Config.SanitizePreset]::Stealth) -eq $false) "ShouldReplaceInPlace(Stealth) defaults False"

    # Backward-compat: legacy config.json without new fields must still default all properties
    $legacyDir = Join-Path $tempDir "cfg_legacy"
    New-Item -ItemType Directory -Path $legacyDir | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $legacyDir "config.json"), '{"DarkMode":true,"TimeoutSeconds":30}')
    $legacyStore = New-Object CleanDrop.Config.ConfigStore([string]$legacyDir)
    $legacyCfg = $legacyStore.Load()
    Assert-AppConfigDefaults -ConfigObj $legacyCfg -Label "Legacy partial config.json"
    Assert-True ($legacyCfg.ShowDiffAfterClean -eq $false) "Legacy config.json defaults ShowDiffAfterClean=False"

    $emptyDir = Join-Path $tempDir "cfg_empty"
    New-Item -ItemType Directory -Path $emptyDir | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $emptyDir "config.json"), '{}')
    $emptyStore = New-Object CleanDrop.Config.ConfigStore([string]$emptyDir)
    $emptyCfg = $emptyStore.Load()
    Assert-AppConfigDefaults -ConfigObj $emptyCfg -Label "Empty {} config.json"

    $cfgObj.TimeoutSeconds = 45
    $cfgObj.DarkMode = $false
    $cfgObj.ShowDiffAfterClean = $true
    $cfgObj.ReplaceInPlaceMetadata = $false
    $cfgObj.ReplaceInPlaceStealth = $true
    $cfgObj.ForceReencodeMetadata = $false
    $cfgObj.ContextMenuReplaceInPlace = $false
    $store.Save($cfgObj)
    $cfgObj.TimeoutSeconds = 60
    $store.Save($cfgObj)

    $reloaded = $store.Load()
    Assert-True ((Test-Path (Join-Path $cfgDir "config.json")) -and (Test-Path (Join-Path $cfgDir "config.json.bak"))) "ConfigStore wrote config.json and config.json.bak"
    Assert-True ($reloaded.TimeoutSeconds -eq 60) "ConfigStore reloaded TimeoutSeconds=$($reloaded.TimeoutSeconds)"
    Assert-True ($reloaded.DarkMode -eq $false) "ConfigStore persisted DarkMode=False"
    Assert-True ($reloaded.ShowDiffAfterClean -eq $true) "ConfigStore persisted ShowDiffAfterClean=True"
    Assert-True ($reloaded.ReplaceInPlaceMetadata -eq $false) "ConfigStore persisted ReplaceInPlaceMetadata=False"
    Assert-True ($reloaded.ReplaceInPlaceStealth -eq $true) "ConfigStore persisted ReplaceInPlaceStealth=True"
    Assert-True ($reloaded.ForceReencodeMetadata -eq $false) "ConfigStore persisted ForceReencodeMetadata=False"
    Assert-True ($reloaded.ContextMenuReplaceInPlace -eq $false) "ConfigStore persisted ContextMenuReplaceInPlace=False"

    $cloned = $reloaded.Clone()
    Assert-True ($cloned.ShowDiffAfterClean -eq $true -and $cloned.ReplaceInPlaceMetadata -eq $false -and $cloned.ReplaceInPlaceStealth -eq $true -and $cloned.ForceReencodeMetadata -eq $false -and $cloned.ContextMenuReplaceInPlace -eq $false) "AppConfig.Clone preserves ShowDiffAfterClean and all ReplaceInPlace/ForceReencode flags"

    $logFile = Join-Path $cfgDir "cleandrop.log"
    $logger = New-Object CleanDrop.Config.AuditLogger([string]$logFile)
    $logger.Log("TEST_EVENT", 'Content="Text (12 chars)"')
    Assert-True ((Test-Path $logFile) -and (Get-Content $logFile -Raw).Contains("TEST_EVENT")) "AuditLogger wrote timestamped log entry"

    Write-Host "=== Step 9: Verify FileDrop Loop Guard & Theme Switch ==="
    $filteredOrig = [CleanDrop.UI.TrayApp]::FilterSupportedClipboardFiles([string[]]@($subPngOrig, $subPdfOrig), $reloaded.OutputSubfolderName)
    Assert-True ($filteredOrig.Length -eq 2) "FilterSupportedClipboardFiles matches supported original PNG + PDF"
    Assert-True ([CleanDrop.UI.TrayApp]::IsInsideOutputSubfolder($subPngClean, $reloaded.OutputSubfolderName)) "IsInsideOutputSubfolder flags cleaned\ PNG"
    $filteredClean = [CleanDrop.UI.TrayApp]::FilterSupportedClipboardFiles([string[]]@($subPngClean, $subPdfClean), $reloaded.OutputSubfolderName)
    Assert-True ($filteredClean.Length -eq 0) "FilterSupportedClipboardFiles skips cleaned\ files (prevents clipboard loop)"

    $sig = [CleanDrop.UI.TrayApp]::ComputeFileSignature($pngPath)
    Assert-True (-not [string]::IsNullOrEmpty($sig)) "ComputeFileSignature returns non-empty signature"
    $recentSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    [void]$recentSet.Add($sig)
    $isRecent = [System.Func[string, bool]]{ param($p) $s = [CleanDrop.UI.TrayApp]::ComputeFileSignature($p); return ($null -ne $s -and $recentSet.Contains($s)) }
    $filteredRecent = [CleanDrop.UI.TrayApp]::FilterSupportedClipboardFiles([string[]]@($pngPath, $pdfPath), $reloaded.OutputSubfolderName, $isRecent)
    Assert-True ($filteredRecent.Length -eq 1 -and $filteredRecent[0] -eq $pdfPath) "3-arg FilterSupportedClipboardFiles skips recently in-place cleaned file"

    [CleanDrop.UI.UiTheme]::SetDarkMode($true)
    Assert-True ([CleanDrop.UI.UiTheme]::IsDarkMode -eq $true) "UiTheme switches to Dark Mode"
    [CleanDrop.UI.UiTheme]::SetDarkMode($false)
    Assert-True ([CleanDrop.UI.UiTheme]::IsDarkMode -eq $false) "UiTheme switches to Light Mode"
    Assert-True (([CleanDrop.UI.UiTheme]::CreateMenuRenderer()) -ne $null) "UiTheme.CreateMenuRenderer returns renderer"

    Write-Host "=== Step 10: Verify Ephemeral Clipboard-Only File Sanitization (No New File / Original Untouched) ==="
    $clipSrcDir = Join-Path $tempDir "clip_src"
    New-Item -ItemType Directory -Path $clipSrcDir | Out-Null
    $clipOrigPdf = Join-Path $clipSrcDir "doc_copy.pdf"
    $clipOrigPng = Join-Path $clipSrcDir "img_copy.png"
    New-TestPdf -PdfPath $clipOrigPdf
    New-TestPng -PngPath $clipOrigPng

    $clipOrigPdfBytes = [System.IO.File]::ReadAllBytes($clipOrigPdf)
    $clipOrigPdfTime = (Get-Item $clipOrigPdf).LastWriteTimeUtc.Ticks
    $clipOrigPngBytes = [System.IO.File]::ReadAllBytes($clipOrigPng)
    $clipOrigPngTime = (Get-Item $clipOrigPng).LastWriteTimeUtc.Ticks

    $stagingDir = [CleanDrop.UI.TrayApp]::CreateClipboardStagingDir()
    $stagedPdf = Join-Path $stagingDir "doc_copy.pdf"
    $stagedPng = Join-Path $stagingDir "img_copy.png"

    $ephemPdfRes = [CleanDrop.Sanitizer.PdfSanitizer]::SanitizeFile($clipOrigPdf, $cfgObj, $stagedPdf)
    $ephemPngRes = [CleanDrop.Sanitizer.ImageSanitizer]::SanitizeFile($clipOrigPng, $cfgObj, [CleanDrop.Config.SanitizePreset]::MetadataOnly, $stagedPng)

    try {
        Assert-True ($ephemPdfRes.Success -and $ephemPdfRes.IsEphemeralClipboardCopy -and (-not $ephemPdfRes.ReplacedInPlace)) "Ephemeral PDF sanitize succeeded with IsEphemeralClipboardCopy=True, ReplacedInPlace=False"
        Assert-True ($ephemPngRes.Success -and $ephemPngRes.IsEphemeralClipboardCopy -and (-not $ephemPngRes.ReplacedInPlace)) "Ephemeral PNG sanitize succeeded with IsEphemeralClipboardCopy=True, ReplacedInPlace=False"
        Assert-True ((Get-ChildItem $clipSrcDir).Count -eq 2) "Source directory has NO new files and NO cleaned\ subfolder"
        Assert-True ((Get-Item $clipOrigPdf).LastWriteTimeUtc.Ticks -eq $clipOrigPdfTime -and (Test-ByteArraysEqual $clipOrigPdfBytes ([System.IO.File]::ReadAllBytes($clipOrigPdf)))) "Original PDF untouched by ephemeral clipboard sanitize"
        Assert-True ((Get-Item $clipOrigPng).LastWriteTimeUtc.Ticks -eq $clipOrigPngTime -and (Test-ByteArraysEqual $clipOrigPngBytes ([System.IO.File]::ReadAllBytes($clipOrigPng)))) "Original PNG untouched by ephemeral clipboard sanitize"
        Assert-True ((Test-Path $stagedPdf) -and ($ephemPdfRes.AfterReport.Entries.Count -eq 0)) "Staged PDF exists with 0 metadata entries"
        Assert-True ((Test-Path $stagedPng) -and ($ephemPngRes.AfterReport.Entries.Count -eq 0)) "Staged PNG exists with 0 metadata entries"
        Assert-True ([CleanDrop.UI.TrayApp]::IsInsideClipboardStaging($stagedPdf)) "IsInsideClipboardStaging detects staged PDF"
        $filteredStaged = [CleanDrop.UI.TrayApp]::FilterSupportedClipboardFiles([string[]]@($stagedPdf, $stagedPng), $reloaded.OutputSubfolderName)
        Assert-True ($filteredStaged.Length -eq 0) "FilterSupportedClipboardFiles skips staged files (prevents clipboard loop)"

        foreach ($clipUpdated in @($false, $true)) {
            $ephemPdfRes.IsClipboardUpdated = $clipUpdated
            foreach ($dark in @($true, $false)) {
                [CleanDrop.UI.UiTheme]::SetDarkMode($dark)
                $df = New-Object CleanDrop.UI.DiffForm($ephemPdfRes, $cfgObj, $null, $null)
                $df.Show()
                [System.Windows.Forms.Application]::DoEvents()
                $hasCopyBtn = $false
                $hasCopyCleanBtn = $false
                $hasDragChip = $false
                $headerTitle = ""
                $summaryText = ""
                foreach ($ctrl in $df.Controls) {
                    if ($ctrl -is [System.Windows.Forms.TableLayoutPanel]) {
                        foreach ($child in $ctrl.Controls) {
                            if ($child -is [System.Windows.Forms.Label] -and ($child.Text.StartsWith("Sanitized") -or $child.Text.StartsWith("Inspect Preview"))) {
                                $headerTitle = $child.Text
                            }
                            if ($child -is [System.Windows.Forms.TextBox]) {
                                $summaryText = $child.Text
                            }
                            if ($child -is [System.Windows.Forms.FlowLayoutPanel]) {
                                foreach ($b in $child.Controls) {
                                    if ($b.Text -eq "Copy File") { $hasCopyBtn = $true }
                                    if ($b.Text -eq "Copy Clean File") { $hasCopyCleanBtn = $true }
                                    foreach ($subC in $b.Controls) {
                                        if ($subC.Text -eq "Drag to Website") { $hasDragChip = $true }
                                    }
                                }
                            }
                        }
                    }
                }
                if ($clipUpdated) {
                    Assert-True ($headerTitle.StartsWith("Sanitized (Clipboard Only):") -and $summaryText.Contains("Clipboard updated") -and (-not $hasCopyBtn) -and (-not $hasCopyCleanBtn) -and $hasDragChip) "Clipboard-updated DiffForm omits Copy buttons, keeps 'Drag to Website', and shows Clipboard Only header (Dark=$dark)"
                } else {
                    Assert-True ($headerTitle.StartsWith("Inspect Preview (Clipboard Unchanged):") -and $summaryText.Contains("Preview only") -and (-not $hasCopyBtn) -and $hasCopyCleanBtn -and $hasDragChip) "Inspect-preview DiffForm shows 'Copy Clean File', keeps 'Drag to Website', and warns clipboard unchanged (Dark=$dark)"
                }
                $df.Close()
                $df.Dispose()
            }
        }
    } finally {
        $ephemPdfRes.Dispose()
        $ephemPngRes.Dispose()
        [CleanDrop.UI.TrayApp]::TryDeleteDirectoryQuiet($stagingDir)
    }
    Assert-True (-not (Test-Path $stagingDir)) "TryDeleteDirectoryQuiet cleaned up staging dir"

    Write-Host "`nALL VERIFICATION CHECKS PASSED!"
} finally {
    if (Test-Path $tempDir) {
        Remove-Item $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
