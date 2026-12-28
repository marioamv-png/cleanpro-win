$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $scriptDir

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

if (-not (Test-Path $csc)) {
    throw "No se encontró el compilador C# de .NET Framework en $csc"
}

# 1. Generar icono nativo (.ico) de alta calidad si no existe
$iconPath = Join-Path $scriptDir "app.ico"
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 64, 64
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# Fondo redondeado azul cielo
$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point 0, 0),
    (New-Object System.Drawing.Point 64, 64),
    [System.Drawing.Color]::FromArgb(255, 2, 132, 199),
    [System.Drawing.Color]::FromArgb(255, 14, 165, 233)
)
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = 14
$path.AddArc(2, 2, $r, $r, 180, 90)
$path.AddArc(62 - $r, 2, $r, $r, 270, 90)
$path.AddArc(62 - $r, 62 - $r, $r, $r, 0, 90)
$path.AddArc(2, 62 - $r, $r, $r, 90, 90)
$path.CloseFigure()
$g.FillPath($bgBrush, $path)

# Dibujar silueta de limpieza / destellos blancos
$pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, 4.5)
$pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawLine($pen, 46, 14, 28, 32)

$whiteBrush = [System.Drawing.Brushes]::White
$poly = @(
    (New-Object System.Drawing.Point 24, 28),
    (New-Object System.Drawing.Point 36, 40),
    (New-Object System.Drawing.Point 22, 52),
    (New-Object System.Drawing.Point 12, 42)
)
$g.FillPolygon($whiteBrush, $poly)

# Destellos
$g.FillEllipse($whiteBrush, 44, 34, 6, 6)
$g.FillEllipse($whiteBrush, 16, 18, 5, 5)

$g.Dispose()
$bgBrush.Dispose()
$pen.Dispose()
$path.Dispose()

# Guardar PNG embebido en formato ICO moderno (compatible con Windows Vista/10/11)
$pngStream = New-Object System.IO.MemoryStream
$bmp.Save($pngStream, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $pngStream.ToArray()
$pngStream.Dispose()
$bmp.Dispose()

$icoStream = [System.IO.File]::Create($iconPath)
$bw = New-Object System.IO.BinaryWriter($icoStream)
$bw.Write([UInt16]0)   # Reserved
$bw.Write([UInt16]1)   # Type: ICO
$bw.Write([UInt16]1)   # Count: 1 image
$bw.Write([Byte]64)    # Width
$bw.Write([Byte]64)    # Height
$bw.Write([Byte]0)     # Color count
$bw.Write([Byte]0)     # Reserved
$bw.Write([UInt16]1)   # Planes
$bw.Write([UInt16]32)  # Bit count
$bw.Write([UInt32]$pngBytes.Length)
$bw.Write([UInt32]22)  # Offset to PNG data
$bw.Write($pngBytes)
$bw.Flush()
$bw.Dispose()
$icoStream.Dispose()

# 2. Compilar ejecutable WPF nativo
$outExe = Join-Path $scriptDir "LimpiadorTemp.exe"
Write-Host "Compilando $outExe ..."

& $csc `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    "/out:$outExe" `
    "/win32icon:$iconPath" `
    "/win32manifest:$(Join-Path $scriptDir 'app.manifest')" `
    "/reference:$wpfDir\PresentationCore.dll" `
    "/reference:$wpfDir\PresentationFramework.dll" `
    "/reference:$wpfDir\WindowsBase.dll" `
    "/reference:$fxDir\System.Xaml.dll" `
    "/reference:$fxDir\System.dll" `
    "/reference:$fxDir\System.Core.dll" `
    "/reference:$fxDir\System.Windows.Forms.dll" `
    (Join-Path $scriptDir "AssemblyInfo.cs") `
    (Join-Path $scriptDir "CleanerEngine.cs") `
    (Join-Path $scriptDir "DuplicateFinderEngine.cs") `
    (Join-Path $scriptDir "MainWindow.cs") `
    (Join-Path $scriptDir "Program.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Falló la compilación (código $LASTEXITCODE)."
}

Write-Host "Compilación exitosa: $outExe" -ForegroundColor Green
