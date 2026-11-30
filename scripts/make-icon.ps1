# Gera assets/Vapt.ico (multi-tamanho, entradas PNG) e assets/Vapt.png.
# Desenho: o Monograma do Vapt 2 (V com a perna esquerda em traço técnico + raio lilás com ponto de solda)
# sobre uma placa berinjela de cantos 22%. Geometria em uma caixa de 64 unidades, como no mockup v9.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\assets'))

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function ConvertTo-Points($pairs) {
    [System.Drawing.PointF[]]@(foreach ($p in $pairs) { New-Object System.Drawing.PointF ([single]$p[0]), ([single]$p[1]) })
}

function New-IconBitmap([int]$size) {
    $ink = [System.Drawing.Color]::FromArgb(255, 0xf4, 0xf1, 0xfa)
    $accent = [System.Drawing.Color]::FromArgb(255, 0xb7, 0x94, 0xff)
    $tileBg = [System.Drawing.Color]::FromArgb(255, 0x1f, 0x1a, 0x29)
    $tileBorder = [System.Drawing.Color]::FromArgb(255, 0x4a, 0x42, 0x58)

    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Placa: margem de 1/64, cantos de 22% e borda fina de 1 px (ou 1/64, o que for maior).
    $s = [single]$size
    # Até 48 px a placa cai em pixels inteiros (sem anel de meio pixel); de 64 para cima mantém 1/64.
    $m = [single]$(if ($size -le 24) { 0 } elseif ($size -le 48) { 1 } else { $s / 64 })
    $bw = [single]([math]::Max(1, [math]::Floor($s / 64)))
    $tile = New-RoundedPath $m $m ($s - 2 * $m) ($s - 2 * $m) ($s * 0.22)
    $fill = New-Object System.Drawing.SolidBrush $tileBg
    $g.FillPath($fill, $tile)
    $edge = New-Object System.Drawing.Pen $tileBorder, $bw
    $inset = New-RoundedPath ($m + $bw / 2) ($m + $bw / 2) ($s - 2 * $m - $bw) ($s - 2 * $m - $bw) ($s * 0.22 - $bw / 2)
    $g.DrawPath($edge, $inset)

    # Glifo na caixa de 64 unidades: escala 0.92 até 24 px, 0.82 de 32 a 48 e 0.7 de 64 para cima,
    # centralizado pela caixa real do desenho (x 8..57, y 8..58), não pela caixa de 64.
    $k = $s / 64
    $gs = if ($size -le 24) { 0.92 } elseif ($size -le 48) { 0.82 } else { 0.7 }
    $g.TranslateTransform([single](32 * $k - 32.5 * $gs * $k), [single](32 * $k - 33 * $gs * $k))
    $g.ScaleTransform([single]($gs * $k), [single]($gs * $k))

    $small = $size -le 48
    $leg = ConvertTo-Points @(@(8, 12), @(19, 12), @(30.5, 45), @(26.5, 56))
    $bolt = ConvertTo-Points @(@(45, 8), @(29, 38), @(38.5, 38), @(31, 58), @(57, 27), @(46.5, 27), @(52.5, 8))

    $boltBrush = New-Object System.Drawing.SolidBrush $accent
    $g.FillPolygon($boltBrush, $bolt)
    if ($small) {
        # 16-48 px: V cheio, sem ponto de solda nem cota, para continuar nítido.
        $inkBrush = New-Object System.Drawing.SolidBrush $ink
        $g.FillPolygon($inkBrush, $leg)
        $inkBrush.Dispose()
    }
    else {
        # Ponto de solda: quadrado de 6.8 unidades no topo do raio, vazado.
        $padPen = New-Object System.Drawing.Pen $accent, 2
        $padPen.LineJoin = 'Miter'
        $g.FillRectangle($fill, [single]45.3, [single]4.6, [single]6.8, [single]6.8)
        $g.DrawRectangle($padPen, [single]45.3, [single]4.6, [single]6.8, [single]6.8)
        $padPen.Dispose()
        # Perna esquerda em contorno (traço técnico) e a marca de cota no topo a 55%.
        $legPen = New-Object System.Drawing.Pen $ink, ($(if ($size -ge 96) { 2 } else { 2.6 }))
        $legPen.LineJoin = 'Round'
        $g.DrawPolygon($legPen, $leg)
        $dimPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(140, $ink)), 1.2
        $g.DrawLine($dimPen, [single]8, [single]7.5, [single]8, [single]10)
        $g.DrawLine($dimPen, [single]19, [single]7.5, [single]19, [single]10)
        $g.DrawLine($dimPen, [single]8, [single]8.8, [single]19, [single]8.8)
        $legPen.Dispose(); $dimPen.Dispose()
    }

    $boltBrush.Dispose(); $fill.Dispose(); $edge.Dispose(); $tile.Dispose(); $inset.Dispose(); $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($sz in $sizes) {
    $bmp = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($sz -eq 256) { $bmp.Save((Join-Path $OutDir 'Vapt.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'Vapt.ico'), $out.ToArray())
Write-Host "Icone gerado em $OutDir"
