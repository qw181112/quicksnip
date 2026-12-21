Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([System.Drawing.RectangleF]$rect, [float]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2.0
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-LogoPngBytes([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($size * 0.04)
    $box = New-Object System.Drawing.RectangleF($pad, $pad, ($size - $pad * 2), ($size - $pad * 2))
    $radius = [float]($size * 0.24)
    $bgPath = New-RoundedRectPath $box $radius

    # Vibrant blue-to-cyan gradient background
    $p1 = New-Object System.Drawing.PointF($box.Left, $box.Top)
    $p2 = New-Object System.Drawing.PointF($box.Right, $box.Bottom)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $p1, $p2,
        [System.Drawing.Color]::FromArgb(255, 0, 198, 255),
        [System.Drawing.Color]::FromArgb(255, 0, 92, 230)
    )
    $g.FillPath($grad, $bgPath)

    # Subtle bright rim
    $rimPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(80, 255, 255, 255), [Math]::Max(1.0, $size * 0.03))
    $g.DrawPath($rimPen, $bgPath)

    # Crisp white viewfinder / crop brackets
    $stroke = [Math]::Max(1.8, $size * 0.095)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $stroke)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $m = $size * 0.24
    $arm = $size * 0.17
    $r = $size - $m

    # Top-left
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF($m, $m + $arm)),
        (New-Object System.Drawing.PointF($m, $m)),
        (New-Object System.Drawing.PointF($m + $arm, $m))
    ))
    # Top-right
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF($r - $arm, $m)),
        (New-Object System.Drawing.PointF($r, $m)),
        (New-Object System.Drawing.PointF($r, $m + $arm))
    ))
    # Bottom-left
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF($m, $r - $arm)),
        (New-Object System.Drawing.PointF($m, $r)),
        (New-Object System.Drawing.PointF($m + $arm, $r))
    ))
    # Bottom-right
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF($r - $arm, $r)),
        (New-Object System.Drawing.PointF($r, $r)),
        (New-Object System.Drawing.PointF($r, $r - $arm))
    ))

    # Bright gold center shutter dot for instant recognition
    $dotSize = $size * 0.24
    $dotPos = ($size - $dotSize) / 2.0
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 214, 10))
    $g.FillEllipse($dotBrush, $dotPos, $dotPos, $dotSize, $dotSize)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()

    $dotBrush.Dispose()
    $pen.Dispose()
    $rimPen.Dispose()
    $grad.Dispose()
    $bgPath.Dispose()
    $g.Dispose()
    $bmp.Dispose()
    $ms.Dispose()
    return ,$bytes
}

$sizes = @(16, 32, 48, 256)
$images = @()
foreach ($s in $sizes) {
    $images += ,(New-LogoPngBytes $s)
}

$outPath = Join-Path $PSScriptRoot "app.ico"
$fs = New-Object System.IO.FileStream($outPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICO header
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $data = $images[$i]
    $dim = if ($s -ge 256) { [byte]0 } else { [byte]$s }
    $bw.Write($dim)          # width
    $bw.Write($dim)          # height
    $bw.Write([byte]0)       # color palette
    $bw.Write([byte]0)       # reserved
    $bw.Write([UInt16]1)     # color planes
    $bw.Write([UInt16]32)    # bits per pixel
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}

for ($i = 0; $i -lt $images.Count; $i++) {
    $bw.Write($images[$i])
}

$bw.Flush()
$bw.Close()
$fs.Close()
