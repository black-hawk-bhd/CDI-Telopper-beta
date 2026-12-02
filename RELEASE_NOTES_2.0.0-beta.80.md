# CDI-Telopper 2.0.0-beta.80

- **震度速報の先頭文**を「受信前の定型文を編集」の「地震・津波」で変更できます。`最大震度{最大震度}の地震がありました` と入力すると、電文の最大震度が4の場合は「最大震度４の地震がありました」と表示します。
- **字幕の時刻表示**を「表示」タブの「字幕の時刻を午前・午後で表示（12時間表記）」で切り替えられます。初期設定では「13時20分頃」、オンにすると「午後1時20分頃」と表示します。
- **津波観測の字幕**は、電文が示す観測時刻を使い、気象庁XMLに記載された最大波の状態を表示します。

## Windows x64向けダウンロード

1. **.NET同梱の単一EXE版**。展開後、そのまま起動できます。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.80/CDI-Telopper-2.0.0-beta.80-win-x64-single-file.zip)
2. **軽量版**。.NET 10 Desktop Runtime（x64、10.0.14以降の10.0系）が必要です。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.80/CDI-Telopper-2.0.0-beta.80-win-x64-framework-dependent.zip) · [Microsoft公式ダウンロード](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)

旧版を終了してから、新しいZIPを別のフォルダーに展開してください。実行ファイル横に設定を保存している場合は、旧版の `Settings` フォルダーを新版の実行ファイルの横へコピーします。両方のZIPに気象庁の訓練用サンプルXML185件を収録しています。 [操作マニュアル](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.80/docs/USER_GUIDE.md) · [SHA-256](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.80/SHA256SUMS.txt)

過去に旧共通IDでProject DM-D.S.SのOAuthを利用していた方は、受信を停止し、「受信」タブの「ブラウザーで認証」から再認証してください。「保存して反映」を押してから受信を開始します。 [OAuth設定ガイド](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.80/docs/dmdata-oauth.md)
