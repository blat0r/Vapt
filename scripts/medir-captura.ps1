# Mede uma captura do Vapt (scripts\shot.ps1): largura de tinta de um texto, largura GDI+ de referência
# por fonte, e cor de pixels. Exemplo:
#   .\scripts\medir-captura.ps1 -Image shot.png -Region "320,165,900,205" -Text "Seu PC está em ótima forma" `
#       -Pixels "290,540;100,680;700,40"
# Fontes de referência: nomes instalados ou caminhos .ttf (carregados por PrivateFontCollection).
param(
    [Parameter(Mandatory)][string]$Image,
    [string]$Region,                # "x0,y0,x1,y1" onde o texto está (texto claro sobre fundo escuro)
    [string]$Text,
    [double]$Size = 28,             # px
    [string[]]$Fonts = @('Segoe UI Semibold', 'Segoe UI Variable Display Semibold'),
    [string]$Ttf,                   # fonte do pacote (opcional), medida em Regular
    [int]$Threshold = 200,          # luminância mínima para contar como tinta
    [string]$Pixels                 # "x,y;x,y;..."
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$bmp = [System.Drawing.Bitmap]::FromFile((Resolve-Path $Image))
try {
    if ($Region) {
        $r = [int[]]($Region -split ',')
        $minX = [int]::MaxValue; $maxX = -1
        for ($x = $r[0]; $x -lt $r[2]; $x++) {
            for ($y = $r[1]; $y -lt $r[3]; $y++) {
                $c = $bmp.GetPixel($x, $y)
                if ((0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B) -ge $Threshold) {
                    if ($x -lt $minX) { $minX = $x }
                    if ($x -gt $maxX) { $maxX = $x }
                    break
                }
            }
        }
        "Tinta: $($maxX - $minX + 1) px (x $minX..$maxX)"
    }

    if ($Text) {
        $g = [System.Drawing.Graphics]::FromImage((New-Object System.Drawing.Bitmap 1, 1))
        $g.PageUnit = [System.Drawing.GraphicsUnit]::Pixel
        $fmt = [System.Drawing.StringFormat]::GenericTypographic
        foreach ($name in $Fonts) {
            $f = New-Object System.Drawing.Font($name, [single]$Size, [System.Drawing.GraphicsUnit]::Pixel)
            '{0,-40} {1:N1}' -f $name, $g.MeasureString($Text, $f, 10000, $fmt).Width
        }
        if ($Ttf) {
            $pfc = New-Object System.Drawing.Text.PrivateFontCollection
            $pfc.AddFontFile((Resolve-Path $Ttf))
            $f = New-Object System.Drawing.Font($pfc.Families[0], [single]$Size, [System.Drawing.GraphicsUnit]::Pixel)
            '{0,-40} {1:N1}' -f ($pfc.Families[0].Name + ' (arquivo)'), $g.MeasureString($Text, $f, 10000, $fmt).Width
        }
    }

    foreach ($p in ($Pixels -split ';' | Where-Object { $_ })) {
        $xy = $p -split ','
        $c = $bmp.GetPixel([int]$xy[0], [int]$xy[1])
        'Pixel ({0}) = #{1:X2}{2:X2}{3:X2}' -f $p, $c.R, $c.G, $c.B
    }
}
finally { $bmp.Dispose() }
