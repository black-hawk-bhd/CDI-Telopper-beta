# CDI-Telopper 2.0.0-beta.82

- **スタンバイ復帰時の旧報対策**。実行の中断を検知して復帰したとき、復帰時点で発表から1分を超えている緊急地震速報・地震・火山・津波・気象の旧報が、新着として字幕や通知音に出るのを抑えます。復帰直前1分以内の電文と、復帰後の新着・続報・取消は通常どおり処理します。
- **津波警報・注意報の現況確認**。長い中断から復帰した際は、気象庁の現況を確認し、発表中の警報・注意報の表示や解除を無音で反映します。

## Windows x64向けダウンロード

1. **.NET同梱の単一EXE版**。展開後、そのまま起動できます。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.82/CDI-Telopper-2.0.0-beta.82-win-x64-single-file.zip)
2. **軽量版**。.NET 10 Desktop Runtime（x64、10.0.14以降の10.0系）が必要です。 [ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.82/CDI-Telopper-2.0.0-beta.82-win-x64-framework-dependent.zip) · [Microsoft公式ダウンロード](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)

旧版を終了し、新しいZIPを別のフォルダーに展開してください。実行ファイル横に設定を保存している場合は、旧版の `Settings` フォルダーを新版の実行ファイルの横へコピーします。両方のZIPに気象庁の訓練用サンプルXML185件を収録しています。 [操作マニュアル](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.82/docs/USER_GUIDE.md) · [SHA-256](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.82/SHA256SUMS.txt)

旧共通IDでProject DM-D.S.SのOAuthを利用していた方は、受信を停止してから「受信」タブの「ブラウザーで認証」で再認証してください。「保存して反映」を押してから接続します。 [OAuth設定ガイド](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.82/docs/dmdata-oauth.md)
