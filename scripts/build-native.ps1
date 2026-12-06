$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputDir = Join-Path $projectRoot 'dist\Desktop Buddy Native'
$outputExe = Join-Path $outputDir '桌面搭子.exe'
$releaseZip = Join-Path $projectRoot 'dist\Desktop-Buddy-Windows-x64.zip'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$speechFolder = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Speech'
$speechDll = Get-ChildItem -LiteralPath $speechFolder -Filter 'System.Speech.dll' -Recurse -File | Select-Object -First 1 -ExpandProperty FullName

if (-not (Test-Path -LiteralPath $compiler)) { throw '未找到 Windows .NET Framework C# 编译器。' }
if (-not $speechDll) { throw '未找到 Windows System.Speech.dll。' }

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
$icon = Join-Path $projectRoot 'native\desktop-buddy.ico'
$iconOption = "/win32icon:$icon"
& $compiler /nologo /target:winexe /platform:x64 "/out:$outputExe" $iconOption /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$speechDll" (Join-Path $projectRoot 'native\DesktopIcons.cs') (Join-Path $projectRoot 'native\DesktopBuddy.cs')
if ($LASTEXITCODE -ne 0) { throw "编译失败：$LASTEXITCODE" }

Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination $outputDir -Force
@'
桌面搭子 · 使用说明

1. 双击“桌面搭子.exe”。程序在系统托盘运行，不会出现单独的主界面。
2. 回到桌面，把鼠标移到原本的桌面图标上，停留约半秒。
3. 图标会暂时变成跳跃、旋转或摇摆的小角色，并用带笑声或哭腔的中文语音说话。移开鼠标后恢复原图标。
4. 同一个图标多次悬停会轮换台词。托盘图标右键可以静音、试听不同语气、刷新图标位置或退出。

原本的图标和快捷方式不会被修改，双击照常使用。
'@ | Set-Content -LiteralPath (Join-Path $outputDir '使用说明.txt') -Encoding UTF8

if (Test-Path -LiteralPath $releaseZip) { Remove-Item -LiteralPath $releaseZip -Force }
Compress-Archive -Path (Join-Path $outputDir '*') -DestinationPath $releaseZip -CompressionLevel Optimal
Write-Output "已生成：$outputExe"
Write-Output "已打包：$releaseZip"
