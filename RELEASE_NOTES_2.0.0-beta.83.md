# CDI-Telopper 2.0.0-beta.83

- **Wolfxの緊急地震速報**　仮定震源要素付きの本番警報と取消を正しく処理し、仮定値のM1.0は字幕から省きます。警報字幕の対象地域には警報区分の地域を表示します。
- **XMLテストの通知音**　テストライブラリーでXMLを「選択実行」すると、訓練音声の設定に従って区分ごとの設定音をOBSへ送出します。津波解除、音源未設定、訓練音声オフ、ミュート時は無音です。

## Windows x64向けダウンロード

1. **.NET同梱の単一EXE版**。展開後、そのまま起動できます。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.83/CDI-Telopper-2.0.0-beta.83-win-x64-single-file.zip)
2. **軽量版**。.NET 10 Desktop Runtime（x64、10.0.14以降の10.0系）が必要です。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.83/CDI-Telopper-2.0.0-beta.83-win-x64-framework-dependent.zip) · [Microsoft公式ダウンロード](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)

旧版を終了し、新しいZIPを別のフォルダーに展開してください。実行ファイル横に設定を保存している場合は、旧版の `Settings` フォルダーを新版の実行ファイルの横へコピーします。両方のZIPに気象庁の訓練用サンプルXML185件を収録しています。 [操作マニュアル](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.83/docs/USER_GUIDE.md) · [SHA-256](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.83/SHA256SUMS.txt)

旧共通IDでProject DM-D.S.SのOAuthを利用していた方は、受信を停止してから「受信」タブの「ブラウザーで認証」で再認証してください。「保存して反映」を押してから接続します。 [OAuth設定ガイド](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.83/docs/dmdata-oauth.md)
