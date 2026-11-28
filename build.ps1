# Record.exe をビルドして dist\Record.exe に置く。
#   .\build.ps1            … テスト実行 + Release ビルド
#   .\build.ps1 -SkipTests … Release ビルドのみ
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if (-not $SkipTests) {
    dotnet test tests\Record.Tests\Record.Tests.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw "テストが失敗しました。" }
}

dotnet build src\Record\Record.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "ビルドが失敗しました。" }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item (Join-Path $root 'src\Record\bin\Release\net48\Record.exe') (Join-Path $dist 'Record.exe') -Force
Write-Host "作成しました: $(Join-Path $dist 'Record.exe')"
