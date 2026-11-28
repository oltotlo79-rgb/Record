# docs\manual\manual.html から PDF（docs\操作記録_使用書・取扱手順書.pdf）を作る。
# Microsoft Edge のヘッドレス印刷を使う（追加のソフトは不要）。
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$html = Join-Path $here 'manual.html'
$out = Join-Path (Split-Path -Parent $here) '操作記録_使用書・取扱手順書.pdf'

$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw "Microsoft Edge が見つかりません。" }

# 普段使いの Edge と干渉しないよう、一時的なプロファイルで実行する
$edgeProfile = Join-Path $env:TEMP ("record-manual-edge-" + [guid]::NewGuid().ToString('N'))
$tmpPdf = Join-Path $env:TEMP ("record-manual-" + [guid]::NewGuid().ToString('N') + ".pdf")
$uri = ([Uri]$html).AbsoluteUri
try {
    $edgeArgs = @(
        '--headless=new', '--disable-gpu', '--no-first-run', '--no-pdf-header-footer',
        '--generate-pdf-document-outline', "--user-data-dir=$edgeProfile",
        "--print-to-pdf=$tmpPdf", $uri
    )
    $p = Start-Process -FilePath $edge -ArgumentList $edgeArgs -Wait -PassThru -WindowStyle Hidden
    if (-not (Test-Path $tmpPdf)) { throw "PDF の作成に失敗しました（終了コード $($p.ExitCode)）。" }
    Copy-Item $tmpPdf $out -Force
    Write-Host "作成しました: $out"
}
finally {
    Remove-Item $tmpPdf -Force -ErrorAction SilentlyContinue
    Remove-Item $edgeProfile -Recurse -Force -ErrorAction SilentlyContinue
}
