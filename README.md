# 操作記録（Record.exe）

デスクトップに置くと、そのPCで「どのファイル・アプリを何時から何時まで開いていたか」「実際に操作していた時間」「スリープ・画面ロック・シャットダウンの時刻」を記録し、デスクトップの Excel に日付ごとのシートで出力する Windows 用アプリです。

- **使用書・取扱手順書（利用者・管理者向け PDF）: [docs/操作記録_使用書・取扱手順書.pdf](docs/操作記録_使用書・取扱手順書.pdf)**
  （原稿は [docs/manual/manual.html](docs/manual/manual.html)。`docs\manual\build-pdf.ps1` で PDF を作り直せます）
- 要件定義書: [docs/要件定義書.md](docs/要件定義書.md)
- 実装計画: [docs/superpowers/plans/2026-11-28-record-app.md](docs/superpowers/plans/2026-11-28-record-app.md)

## 使い方

1. `Record.exe` をデスクトップに置き、ダブルクリックする。
2. 「操作記録を開始します。…」で **OK** を選ぶと記録が始まる。通知領域（画面右下）にアイコンが出る。タスクバーには出ない。
3. 次回からは PC 起動（ログオン）時に自動で同じ確認が表示される。
4. 記録をやめるときは、デスクトップの `Record.exe` をもう一度ダブルクリックするか、通知領域のアイコンを右クリック →「記録を停止」→ **OK**。シャットダウンでも記録は確定する。

記録はデスクトップの `操作記録_<ユーザー名>_<年-月>.xlsx`（読み取り専用）に1分ごとに反映されます。開いたままでも更新され、開き直すと最新になります。

### 記録しないもの

キーボードの入力内容、画面の内容、ファイルの中身は記録しません。通信も一切しません。
ウィンドウタイトル（ブラウザのページタイトルを含む）とファイルのフルパスは記録されます。

### アンインストール

デスクトップから `Record.exe` を削除するだけです。内部記録は `%LOCALAPPDATA%\Record` にあり、不要なら削除できます。

## 動作環境

- Windows 10（1903 以降）/ Windows 11
- .NET Framework 4.8（Windows に標準搭載。追加インストール不要）
- 管理者権限は不要

## ビルド

.NET SDK 8 以降が必要です（できあがる EXE は .NET Framework 4.8 向け）。

```powershell
.\build.ps1            # テスト + Release ビルド → dist\Record.exe
.\build.ps1 -SkipTests # ビルドのみ
```

### 開発時の動作確認

Debug ビルドでは `--sandbox=<フォルダ>` を付けると、デスクトップ以外から起動でき、データと Excel の出力先をそのフォルダの中に閉じ込めます（スタートアップへの登録もしません）。

```powershell
dotnet build src\Record\Record.csproj
src\Record\bin\Debug\net48\Record.exe --sandbox=C:\temp\record-sandbox
```

## 配布時の注意

- 署名のない EXE は、メールや Web 経由で配布すると初回起動時に SmartScreen の警告が出ることがあります。コード署名、または社内ファイルサーバー経由での配布と「ブロックの解除」の手順案内を推奨します。
- 記録される内容と記録されない内容を、利用者に事前に説明してください。
