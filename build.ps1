[CmdletBinding()]
param([switch]$Test,[string]$GamePath='E:\SteamLibrary\steamapps\common\Door Kickers - Action Squad')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$build=Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force -Path $build | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(!(Test-Path -LiteralPath $csc)){ $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if(!(Test-Path -LiteralPath $csc)){throw '需要 .NET Framework 4.8 的 C# 编译器。'}
$flags=@('/nologo','/optimize+','/warn:4','/warnaserror+','/codepage:65001','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
& $csc @flags /target:exe /out:out\MakeIcon.exe build\MakeIcon.cs
if($LASTEXITCODE){throw '图标程序编译失败。'}
& .\out\MakeIcon.exe .\out\SquadMap.ico
if($LASTEXITCODE){throw '图标生成失败。'}
& $csc @flags /target:winexe /platform:anycpu /win32manifest:src\app.manifest /win32icon:out\SquadMap.ico /out:out\SquadMap.exe src\*.cs
if($LASTEXITCODE){throw '小地图编译失败。'}
if($Test){
    & python .\maptools\extract_maps.py $GamePath -o .\out\maps.tsv
    if($LASTEXITCODE){throw '本机关卡提取失败。'}
    & $csc @flags /target:exe /main:SquadMap.Check /win32manifest:src\app.manifest /define:TEST_FIXTURES /out:out\Check.exe src\*.cs tests\*.cs
    if($LASTEXITCODE){throw '测试程序编译失败。'}
    Push-Location -LiteralPath $build
    try {
        & .\Check.exe .\maps.tsv
        if($LASTEXITCODE){throw '离线测试失败。'}
    } finally {Pop-Location}
}
Get-Item -LiteralPath .\out\SquadMap.exe | Select-Object FullName,Length
