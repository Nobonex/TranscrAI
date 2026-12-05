param([Parameter(Mandatory=$true)][string]$OutputDirectory)

Add-Type -AssemblyName System.Drawing
$root = $PSScriptRoot
$manifest = Get-Content -LiteralPath (Join-Path $root 'screens.manifest.json') -Raw | ConvertFrom-Json
$font = New-Object System.Drawing.Font('Segoe UI', 12)
$brush = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#291D25'))
$paths = @()
try {
    foreach ($mode in @('Light', 'Dark')) {
        $frames = @($manifest.frames | Where-Object { $_.theme -eq $mode })
        for ($batch = 0; $batch -lt $frames.Count; $batch += 20) {
            $sheet = New-Object System.Drawing.Bitmap(1600, 1008)
            $graphics = [System.Drawing.Graphics]::FromImage($sheet)
            try {
                $graphics.Clear([System.Drawing.ColorTranslator]::FromHtml('#D7CDD3'))
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                for ($i = 0; $i -lt 20 -and ($batch + $i) -lt $frames.Count; $i++) {
                    $frame = $frames[$batch + $i]
                    $image = [System.Drawing.Image]::FromFile((Join-Path $root $frame.preview))
                    try {
                        $x = ($i % 5) * 320
                        $y = [math]::Floor($i / 5) * 252
                        $scale = [math]::Min(312.0 / $image.Width, 212.0 / $image.Height)
                        $rect = New-Object System.Drawing.RectangleF(($x + 4), ($y + 4), ($image.Width * $scale), ($image.Height * $scale))
                        $graphics.DrawImage($image, $rect)
                        $graphics.DrawString($frame.screen, $font, $brush, [single]($x + 4), [single]($y + 220))
                    } finally { $image.Dispose() }
                }
                $path = Join-Path $OutputDirectory ($mode.ToLower() + '-' + (($batch / 20) + 1) + '.png')
                $sheet.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
                $paths += $path
            } finally {
                $graphics.Dispose()
                $sheet.Dispose()
            }
        }
    }
    ConvertTo-Json -InputObject @($paths) | Set-Content -LiteralPath (Join-Path $OutputDirectory 'sheets.json') -Encoding UTF8
} finally {
    $font.Dispose()
    $brush.Dispose()
}
