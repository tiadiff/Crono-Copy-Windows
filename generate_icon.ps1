Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 32, 32
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# Draw clipboard board
$g.FillRectangle([System.Drawing.Brushes]::DarkSlateGray, 4, 6, 24, 24)
# Draw paper
$g.FillRectangle([System.Drawing.Brushes]::WhiteSmoke, 6, 10, 20, 18)
# Draw clip
$g.FillRectangle([System.Drawing.Brushes]::Silver, 10, 2, 12, 6)
$g.FillRectangle([System.Drawing.Brushes]::DimGray, 12, 4, 8, 4)

# Draw a clock face (Crono) on the paper
$g.DrawEllipse([System.Drawing.Pens]::DarkRed, 10, 14, 12, 12)
$g.DrawLine([System.Drawing.Pens]::DarkRed, 16, 20, 16, 16)
$g.DrawLine([System.Drawing.Pens]::DarkRed, 16, 20, 20, 20)

$hicon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hicon)
$fs = New-Object System.IO.FileStream("c:\MAMP\htdocs\cronocopy-windows\icon.ico", [System.IO.FileMode]::Create)
$icon.Save($fs)
$fs.Close()
$icon.Dispose()
$bmp.Dispose()
$g.Dispose()
