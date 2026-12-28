# Gera "Instalar Lume Widget.exe" nesta pasta. Precisa do .NET SDK 10 e do Inno Setup 6.
param([switch]$Teste, [string]$Saida = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 nao encontrado.' }
$origem = "$env:USERPROFILE\.lume-widget\build\instalador"
if (Test-Path $origem) { Remove-Item $origem -Recurse }
& $dotnet publish "$PSScriptRoot\..\LumeWidget.csproj" -c Release -r win-x64 --self-contained -p:DebugType=none -o $origem -nologo
if ($LASTEXITCODE) { throw 'Falha ao compilar o programa.' }
$opcoes = @("/DOrigem=$origem", "/O$Saida", '/Qp')
if ($Teste) { $opcoes += '/DTeste' }
& $iscc @opcoes "$PSScriptRoot\LumeWidget.iss"
if ($LASTEXITCODE) { throw 'Falha ao gerar o instalador.' }
