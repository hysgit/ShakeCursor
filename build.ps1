# 使用 Windows 自带的 .NET Framework 编译器构建，输出目录与源码分开。
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force -Path bin | Out-Null
$sources = @('Program.cs', 'PointerWindow.cs', 'ShakeDetector.cs')
& $compiler /nologo /codepage:65001 /optimize+ /target:winexe /out:bin\ShakeCursor.exe @sources
if ($LASTEXITCODE) { throw '编译失败' }

# 用独立入口验证手势和透明窗口，不写注册表。
& $compiler /nologo /codepage:65001 /main:Tests /out:bin\Tests.exe @sources Tests.cs
if ($LASTEXITCODE) { throw '测试编译失败' }
& .\bin\Tests.exe
if ($LASTEXITCODE) { throw '测试失败' }
