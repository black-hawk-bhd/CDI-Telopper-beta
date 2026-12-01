# CDI-Telopper 2.0.0-beta.79

訓練用XMLを再登録したあと、テストライブラリーの一覧更新でエラーが出る不具合を修正しました。「ファイルを登録」と「XMLフォルダーを一括登録」の両方に適用されます。同じXMLを再登録すると別のケースとして追加されます。

## Windows x64向けダウンロード

1. **.NET同梱の単一EXE版**。ランタイムを別途インストールせずに起動できます。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.79/CDI-Telopper-2.0.0-beta.79-win-x64-single-file.zip)
2. **軽量版**。.NET 10 Desktop Runtime（x64、10.0.14以降の10.0系）が必要です。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.79/CDI-Telopper-2.0.0-beta.79-win-x64-framework-dependent.zip) · [Microsoft公式ダウンロード](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)

旧版を終了し、新しいZIPを別のフォルダーに展開してください。実行ファイル横に設定を保存している場合は、旧版の `Settings` フォルダーを新版の実行ファイルの横へコピーします。両方のZIPに気象庁の訓練用サンプルXML185件を収録しています。 [操作マニュアル](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.79/docs/USER_GUIDE.md) · [SHA-256](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.79/SHA256SUMS.txt)

旧共通IDでProject DM-D.S.SのOAuthを利用していた方は、更新後に受信を停止した状態で「受信」タブの「ブラウザーで認証」から再認証し、「保存して反映」を押してから接続してください。 [OAuth設定ガイド](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.79/docs/dmdata-oauth.md)
