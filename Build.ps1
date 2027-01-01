#Requires -Version 7.0
# Compile without restore, first-run SDK setup, signing or launching the application.
[CmdletBinding()]
param([string] $OutputDirectory = (Join-Path $PSScriptRoot '..\..\05-成品交付\V1.5.1'))
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'src'
$work = Join-Path $PSScriptRoot 'build'
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$compiler = Join-Path $env:ProgramFiles 'dotnet\sdk\10.0.401\Roslyn\bincore\csc.dll'
$refs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
foreach ($path in $dotnet,$compiler,(Join-Path $refs 'mscorlib.dll')) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "缺少构建工具 $path" }
}
[void][IO.Directory]::CreateDirectory($work)
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$target = Join-Path $OutputDirectory 'CodexLink-1.5.1.exe'
if (Test-Path -LiteralPath $target) { throw '目标版本已存在，请指定新的 -OutputDirectory。' }

# Original link mark for the distributed installer. The desktop uses the local app icon.
function New-CodexLinkIcon([string] $File) {
    Add-Type -AssemblyName System.Drawing
    $frames = [System.Collections.Generic.List[byte[]]]::new()
    $sizes = 16,24,32,48,64,128,256
    foreach ($side in $sizes) {
        $bitmap = [Drawing.Bitmap]::new($side,$side)
        $g = [Drawing.Graphics]::FromImage($bitmap)
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform(($side / 256.0),($side / 256.0))
        $shape = [Drawing.Drawing2D.GraphicsPath]::new()
        $shape.AddArc(7,7,108,108,180,90)
        $shape.AddArc(141,7,108,108,270,90)
        $shape.AddArc(141,141,108,108,0,90)
        $shape.AddArc(7,141,108,108,90,90)
        $shape.CloseFigure()
        $background = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(25,0),[Drawing.Point]::new(210,245),[Drawing.Color]::FromArgb(35,58,96),[Drawing.Color]::FromArgb(9,19,37))
        $g.FillPath($background,$shape)
        $g.TranslateTransform(128,128)
        $g.RotateTransform(-43)
        $white = [Drawing.Pen]::new([Drawing.Color]::White,21)
        $aqua = [Drawing.Pen]::new([Drawing.Color]::FromArgb(72,224,205),21)
        foreach ($pen in @($white,$aqua)) {
            $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
        }
        $g.DrawArc($white,-106,-39,78,78,90,180)
        $g.DrawLine($white,-67,-39,-14,-39)
        $g.DrawLine($white,-67,39,-14,39)
        $g.DrawArc($aqua,28,-39,78,78,270,180)
        $g.DrawLine($aqua,14,-39,67,-39)
        $g.DrawLine($aqua,14,39,67,39)
        $g.DrawLine($white,-40,0,40,0)
        $buffer = [IO.MemoryStream]::new()
        $bitmap.Save($buffer,[Drawing.Imaging.ImageFormat]::Png)
        $frames.Add($buffer.ToArray())
        foreach ($item in @($buffer,$white,$aqua,$background,$shape,$g,$bitmap)) { $item.Dispose() }
    }
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($File))
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        for ($i=0; $i -lt $frames.Count; $i++) {
            $n = $sizes[$i] % 256
            $writer.Write([byte[]]@($n,$n,0,0,1,0,32,0))
            $writer.Write([int]$frames[$i].Length)
            $writer.Write([int]$offset)
            $offset += $frames[$i].Length
        }
        foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
    } finally { $writer.Dispose() }
}
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$oldHome = $env:DOTNET_CLI_HOME
$oldOpt = $env:DOTNET_CLI_TELEMETRY_OPTOUT
try {
    $env:TEMP = $env:TMP = $env:DOTNET_CLI_HOME = $work
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $icon = Join-Path $work 'CodexLink.ico'
    New-CodexLinkIcon $icon
    $flags = @('/noconfig','/nostdlib+','/nologo','/target:winexe','/platform:x64','/optimize+',
               '/deterministic+','/debug-','/langversion:7.3','/utf8output','/codepage:65001','/warn:4','/warnaserror+',
               "/win32manifest:$source\app.manifest","/win32icon:$icon","/out:$target")
    foreach ($library in 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Runtime.Serialization','System.Xml') {
        $flags += "/reference:$refs\$library.dll"
    }
    & $dotnet exec $compiler @flags "$source\Diagnostics.cs" "$source\Journal.cs" "$source\Panel.cs" "$source\Program.cs" "$source\Installer.cs" "$source\Proxy.cs" "$source\DesktopGuard.cs" "$source\ConfirmDialog.cs" "$source\NetworkDialog.cs" "$source\NetworkProbe.cs" "$source\ProbeNotice.cs"
    if ($LASTEXITCODE -ne 0) { throw "编译失败 $LASTEXITCODE" }
    Get-Item -LiteralPath $target | Select-Object FullName,Length
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    $env:DOTNET_CLI_HOME = $oldHome
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $oldOpt
}

