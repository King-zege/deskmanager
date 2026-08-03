param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\src\DeskManager.App\Assets'))

Add-Type -AssemblyName System.Drawing
[System.IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null

function New-DeskManagerAsset {
    param([string]$Name, [int]$Width, [int]$Height, [bool]$Glyph = $true)
    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $graphics.Clear([System.Drawing.Color]::FromArgb(255, 17, 18, 22))
            if ($Glyph) {
                $diameter = [Math]::Min($Width, $Height) * 0.7
                $left = ($Width - $diameter) / 2
                $top = ($Height - $diameter) / 2
                $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 65, 214, 184))
                try { $graphics.FillEllipse($brush, $left, $top, $diameter, $diameter) } finally { $brush.Dispose() }
                $fontSize = [Math]::Max(12, [Math]::Min($Width, $Height) * 0.38)
                $font = [System.Drawing.Font]::new('Segoe UI', $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
                $textBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 17, 18, 22))
                $format = [System.Drawing.StringFormat]::new()
                try {
                    $format.Alignment = [System.Drawing.StringAlignment]::Center
                    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
                    $graphics.DrawString('D', $font, $textBrush, [System.Drawing.RectangleF]::new(0, 0, $Width, $Height), $format)
                } finally { $format.Dispose(); $textBrush.Dispose(); $font.Dispose() }
            }
        } finally { $graphics.Dispose() }
        $bitmap.Save((Join-Path $OutputDirectory $Name), [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}

New-DeskManagerAsset 'StoreLogo.png' 50 50
New-DeskManagerAsset 'Square44x44Logo.png' 44 44
New-DeskManagerAsset 'Square150x150Logo.png' 150 150
New-DeskManagerAsset 'Square310x310Logo.png' 310 310
New-DeskManagerAsset 'Wide310x150Logo.png' 310 150
New-DeskManagerAsset 'SplashScreen.png' 620 300
