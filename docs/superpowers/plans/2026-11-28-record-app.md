# 操作記録（Record.exe）実装計画

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.
> 本計画はユーザーの選択により「この会話内で直接実装」する。コード全文は計画に重複させず、各タスクの責務・インターフェース・テスト観点を定義する。

**Goal:** [要件定義書](../../要件定義書.md) を満たす、.NET Framework 4.8 向けの単一EXE `Record.exe` を作る。

**Architecture:** 観測（Win32フック・電源/セッション通知・離席判定・ファイル特定）で得た事象を、時刻付きの「イベント」として1本のパイプライン（専用スレッドのキュー）に流す。パイプラインはイベントを内部記録（ジャーナル）に追記し、純粋ロジックの `Tracker`（逐次状態機械）に適用する。`Tracker` が持つ区間・ファイル期間から `ReportBuilder` が日ごとのレポートを作り、`XlsxWriter` が月ごとのExcelを生成、`WorkbookExporter` が読み取り専用属性を扱いながらデスクトップへ安全に書き込む。起動時はジャーナルを再生して `Tracker` を復元する（異常終了の補完もこの再生で自然に行われる）。

**Tech Stack:** C# (LangVersion latest) / .NET Framework 4.8 / WinForms（NotifyIcon・メッセージループのみ）/ P/Invoke / COM遅延バインディング / System.IO.Compression（xlsx生成）/ xUnit（テストのみ）/ .NET 8 SDK（ビルドのみ）

---

## ファイル構成

```
Record.sln
build.ps1                         … Releaseビルドして dist\Record.exe を作る
src/Record/
  Record.csproj                   … net48 WinExe。NuGetの実行時依存なし（単一EXE）
  app.ico                         … アプリ／通知領域アイコン
  Program.cs                      … エントリ。配置確認・多重起動・自動起動登録・開始確認
  App/
    AppInfo.cs                    … アプリ名・パス類（デスクトップ、%LOCALAPPDATA%\Record）
    Messages.cs                   … ポップアップ文言
    AutoStart.cs                  … HKCU\...\Run 登録、デスクトップ配置判定
    SingleInstance.cs             … Mutex と、既存インスタンスへの停止確認要求
    RecorderApp.cs                … ApplicationContext。各部品の配線・タイマー・停止処理
    TrayIcon.cs                   … NotifyIcon と右クリックメニュー
    ErrorLog.cs                   … error.log（1MB超で作り直し）
  Win32/
    NativeMethods.cs              … P/Invoke 定義
    HiddenWindow.cs               … 非表示トップレベル窓。電源・セッション・蓋・終了通知、IPCメッセージ受信
    ForegroundWatcher.cs          … SetWinEventHook（前面切替＋前面プロセス限定のタイトル変更）
    IdleMonitor.cs                … GetLastInputInfo による離席判定＋時刻ジャンプ（隠れスリープ）検知
  Capture/
    AppCategory.cs                … プロセス名→分類（Office/Explorer/Pdf/Editor/Browser/Other）
    TitleParser.cs                … ウィンドウタイトル→ファイル名（純粋関数）
    ProcessInfo.cs                … PID→実行ファイルパス・表示名（キャッシュ）
    ComExecutor.cs                … 専用STAスレッド＋タイムアウト付き実行（応答なしなら即フォールバック）
    ComHelper.cs                  … リフレクション経由のCOM呼び出しと確実な解放
    OfficeProbe.cs                … Excel/Word/PowerPoint のアクティブ文書・開いている文書一覧
    ExplorerProbe.cs              … Shell.Application から hwnd のフォルダパス
    WindowResolver.cs             … ウィンドウ→(key, app, name, path) を確定
    OpenItemMonitor.cs            … 開いている項目の追跡と1分ごとの OPEN/CLOSE 判定
  Core/
    RecordEvent.cs                … イベント型（種類・時刻・項目）
    Tracker.cs                    … 逐次状態機械（区間・ファイル期間・時点記録を生成）
    Models.cs                     … Segment / FileSpan / Marker / DayReport の行
    ReportBuilder.cs              … 5秒吸収・同種結合・0時分割・アクティブ合計計算
    EventPipeline.cs              … 単一ワーカースレッド。ジャーナル追記→Tracker適用
  Storage/
    JournalCodec.cs               … イベント⇔1行テキスト（タブ区切り・エスケープ）
    JournalStore.cs               … 日ごとのファイルへ追記・flush・再生・13か月保持
  Excel/
    XlsxWriter.cs                 … 最小限のOffice Open XML生成（インライン文字列・スタイル）
    WorkbookExporter.cs           … 月ファイル名、日シート生成、一時ファイル→置換、読み取り専用の付け外し
tests/Record.Tests/
  Record.Tests.csproj             … net48 xUnit
  TitleParserTests.cs / JournalCodecTests.cs / TrackerTests.cs / ReportBuilderTests.cs / XlsxWriterTests.cs / WorkbookExporterTests.cs
```

## 設計上の決定（要件定義書の補足）

- **イベント種類**: `START` `STOP(user|shutdown|logoff)` `HB` `FG(key,app,name,path)` `IDLE` `BUSY` `LOCK` `UNLOCK` `SLEEP` `RESUME` `SWOUT` `SWIN` `LIDCLOSE` `LIDOPEN` `OPEN(key,app,name,path)` `CLOSE(key)`。
- **キー**: パスがあれば `P|小文字パス`、なければ `T|アプリ名|名前`。
- **Tracker の状態**: フラグ sleeping / switchedOut / locked / idle と現在の前面項目。種別の優先度は スリープ＞ユーザー切替＞画面ロック＞離席＞アクティブ。イベント適用後に（種別, 項目）が変われば現区間を閉じて新区間を開く。遷移時刻は現区間の開始時刻より前にしない（IDLEの遡りもここで制限）。UNLOCK/RESUME/SWIN は idle を解除する。
- **セッション境界**: `START` 時に前セッションが STOP なしで開いていれば、最後のイベント時刻で全てを閉じ「中断（推定）」の区間を START まで置く。STOP 済みなら理由に応じて「記録停止」「停止中（シャットダウン・再起動）」「停止中（ログオフ）」。
- **ファイル期間**: FG（前面で初登場）または OPEN（Office一覧）で開始、CLOSE/STOP/中断で終了。レポートでは、FG由来でアクティブ合計5秒未満の期間を除外し、同じキーで間隔60秒以内の期間を結合する。
- **非Officeの「閉じた」判定**: 1分ごとに、ウィンドウが消えた、またはタイトルが記録時と変わった場合に CLOSE。
- **ジャーナルのファイル**: イベントの時刻ではなく**書き込んだ日付**のファイルに追記する（再生順＝適用順を保証）。起動時は「前月1日の31日前」以降のファイルを再生。
- **隠れスリープ検知**: Modern Standby 等で PBT_APMSUSPEND が来ない場合に備え、10秒タイマーの間隔が90秒を超えたら、前回時刻で SLEEP・現在時刻で RESUME を発行する。
- **区別しないもの**: スリープと休止状態、シャットダウンと再起動は Windows の通知で確実に区別できないため、それぞれ「スリープ」「停止中（シャットダウン・再起動）」にまとめる（要件定義書を更新する）。
- **Excel 時刻**: シート日付からの日数の小数を `[hh]:mm:ss` で出力（0時分割の終端 24:00:00 を表示可能にする）。
- **出力対象の月**: 当月は記録中なら毎分。日付が変わった直後は前日の月も1回書く。それ以外は Tracker の日別バージョンが変わった日を含む月のみ。

---

### Task 0: 開発環境とひな形

**Files:** Create `Record.sln`, `src/Record/Record.csproj`, `tests/Record.Tests/Record.Tests.csproj`, `.gitignore`, `build.ps1`, `src/Record/app.ico`

- [ ] .NET 8 SDK を winget で導入し `dotnet --version` を確認
- [ ] net48 WinExe（System.Windows.Forms / System.Drawing / System.IO.Compression / Microsoft.CSharp 参照、`DebugType=embedded`、`InternalsVisibleTo Record.Tests`）とテストプロジェクトを作成
- [ ] `dotnet build` が通り、出力が `Record.exe` 単体（＋.config のみ）であることを確認
- [ ] コミット

### Task 1: TitleParser と AppCategory（TDD）

- [ ] テスト: Office「見積.xlsx - Excel」→「見積.xlsx」、「[読み取り専用]」「[互換モード]」除去、メモ帳の先頭「*」除去、VS Code「● a.cs - proj - Visual Studio Code」→「a.cs」、サクラのフルパスタイトル→パス取得、Acrobat、ブラウザのPDF判定、空タイトル→「(タイトルなし)」
- [ ] 実装 → テスト通過 → コミット

### Task 2: RecordEvent と JournalCodec（TDD）

- [ ] テスト: 全イベント種類の往復、タブ・改行・バックスラッシュを含むフィールドの往復、壊れた行は null
- [ ] 実装 → テスト通過 → コミット

### Task 3: Tracker（TDD）

- [ ] テスト: FG切替で区間が分かれる／IDLE の遡り（現区間開始より前にしない）／BUSY で復帰／LOCK中のIDLE無視と優先度／SLEEP・RESUME／LIDの時点記録／STOP理由ごとの空白区間／STOPなしSTARTで「中断（推定）」／OPEN・CLOSE・FGによるファイル期間／日別バージョンの更新
- [ ] 実装 → テスト通過 → コミット

### Task 4: ReportBuilder（TDD）

- [ ] テスト: 5秒未満の吸収、同種隣接結合、0時分割（区間・ファイル期間）、アクティブ合計、開いている期間の「（開いている）」、FG由来5秒未満の除外、60秒以内の再オープン結合、空白区間のみの日はシートなし
- [ ] 実装 → テスト通過 → コミット

### Task 5: XlsxWriter と WorkbookExporter（TDD）

- [ ] テスト: 生成した xlsx を ZipArchive で開き、必須パーツ・シート名・セル値・スタイル番号・XMLの整形式を確認／ファイル名のサニタイズ／新規作成時に読み取り専用属性が付く／既存の読み取り専用ファイルを更新できる／ロック中は false を返し元ファイルが壊れない
- [ ] 実装 → テスト通過 → コミット

### Task 6: JournalStore と EventPipeline

- [ ] テスト: 追記→再生で同じイベント列、書き込み日のファイルに入る、13か月より古いファイルの削除
- [ ] EventPipeline（BlockingCollection＋専用スレッド、Flush待ち）を実装 → コミット

### Task 7: Win32 層（NativeMethods / HiddenWindow / ForegroundWatcher / IdleMonitor）

- [ ] 非表示トップレベル窓（WS_EX_TOOLWINDOW）で WM_POWERBROADCAST・WTS通知・GUID_LIDSWITCH_STATE_CHANGE・WM_ENDSESSION・登録メッセージを受信
- [ ] 前面切替フックと、前面プロセスに限定したタイトル変更フック（500msデバウンス）
- [ ] 離席判定（10秒周期、5分）と時刻ジャンプ検知
- [ ] ビルド通過 → コミット

### Task 8: Capture 層（ProcessInfo / ComExecutor / ComHelper / OfficeProbe / ExplorerProbe / WindowResolver / OpenItemMonitor）

- [ ] ComExecutor: 専用STAスレッド、1秒タイムアウト、実行中は即 null
- [ ] OfficeProbe: GetActiveObject→アクティブ文書と文書一覧、全COMオブジェクトを解放
- [ ] WindowResolver: 分類→パス／名前／キー、失敗時はタイトル解析
- [ ] OpenItemMonitor: 追跡辞書と1分ごとの OPEN/CLOSE
- [ ] ビルド通過 → コミット

### Task 9: App 層（Program / AutoStart / SingleInstance / RecorderApp / TrayIcon / ErrorLog）

- [ ] 起動フロー（配置確認→多重起動→自動起動登録→開始確認→記録開始）、DEBUGビルドのみ `--allow-anywhere`
- [ ] 停止確認（ダブルクリック／メニュー）、終了処理（STOP→flush→出力）、WM_ENDSESSION 処理
- [ ] 1分タイマー（HB・OPEN/CLOSE判定・Excel出力・ジャーナルの確実な書き出し）
- [ ] ビルド通過 → コミット

### Task 10: 結合確認と技術検証

- [ ] `--allow-anywhere` で起動し、実機でウィンドウ切替・離席・ロック・Excel/エクスプローラーのパス取得を確認、出力 xlsx を確認
- [ ] V-1（読み取り専用で開いているExcelファイルの更新）を検証し、結果を要件定義書に反映
- [ ] CPU・メモリを計測
- [ ] build.ps1 で dist\Record.exe を作成、README（ビルド・配布手順）を書く → コミット
