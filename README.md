# tool_m365_remind

指定した時刻に通知するリマインダーを、Outlook予定表の予定として登録する。通知を待つ常駐プロセスは持たない。届けるのはOutlook（Androidを含む）の予定リマインダー。

画面は Microsoft.UI.Reactor（WinUI）、実行は .NET 11 の File-based Apps。Graph API は `GraphReminders.cs`、画面は `App.cs`。

## 動かし方

.NET 11 SDK と Windows x64 が要る。

```powershell
dotnet run --file App.cs -a x64
```

初回だけ、Entra に公開クライアントを作る。

1. アプリの登録を作り、サポートアカウントは組織アカウントにする。
2. リダイレクトURIはパブリッククライアントの `https://login.microsoftonline.com/common/oauth2/nativeclient`。アプリも同じURIを指定している。
3. 委任されたアクセス許可 `Calendars.ReadWrite` を付ける。管理者の同意が要るテナントでは、情シスに同意を頼む。
4. アプリケーション（クライアント）IDをアプリの欄へ貼り、サインインする。

設定とトークンは `%LOCALAPPDATA%\tool_m365_remind` に保存する。トークンは現在のWindowsユーザーの DPAPI で保護する。

## 使い方

文言、日付、時刻、繰り返し（なし / 毎日 / 平日 / 毎週 / 毎月）を入れて登録する。時刻は東京時間（Tokyo Standard Time）の壁時計として送る。件名は `[R] ` で始まる。開始の5分後に終わる空き予定で、通知は開始時刻ちょうど（0分前）。

一覧と削除は、その印の付いた予定だけが対象。繰り返しはシリーズ1件として表示し、削除するとシリーズ全体が消える。

単発は、東京の現在の分より前には登録できない。今の分は登録できる。日付と時刻の初期値は東京時間で、分の切り上げが日付をまたぐときは翌日になる。

## 確認

予定JSONの組み立ては、次で確認できる。

```powershell
dotnet run --file remind-check.cs
```

指定時刻に Outlook for Android へ通知が届くことは、実機で確認する。このリポジトリのビルドだけでは確認できない。
