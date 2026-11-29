# CDI-Telopper 2.0.0-beta.78

**旧共通IDでProject DM-D.S.SのOAuthを利用していた方は、更新後に再認証してください。**

受信を停止し、「受信」タブの「ブラウザーで認証」からアカウントを認可します。「保存して反映」を押してから接続してください。[OAuth設定ガイド](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.78/docs/dmdata-oauth.md)

- CDI-Telopperに新しい共通OAuthクライアントIDを組み込みました。旧共通IDの設定は読み込み時に新IDへ切り替わります。
- 旧クライアントの登録が見つからない場合も、新IDでブラウザー認証を進められるようにしました。
- 画面と説明資料の提供元名を **Project DM-D.S.S** に統一しました。

## Windows x64向けダウンロード

1. **.NET同梱の単一EXE版**。ランタイムを別途インストールせずに起動できます。[ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.78/CDI-Telopper-2.0.0-beta.78-win-x64-single-file.zip)
2. **軽量版**。.NET 10 Desktop Runtime（x64、10.0.14以降の10.0系）が必要です。[ダウンロード](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.78/CDI-Telopper-2.0.0-beta.78-win-x64-framework-dependent.zip) · [Microsoft公式ダウンロード](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)

旧版を終了し、新しいZIPを別のフォルダーに展開してください。実行ファイル横に設定を保存している場合は、旧版の `Settings` フォルダーを新版の実行ファイルの横へコピーします。両方のZIPに気象庁の訓練用サンプルXML185件を収録しています。[操作マニュアル](https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.78/docs/USER_GUIDE.md) · [SHA-256](https://github.com/black-hawk-bhd/CDI-Telopper-beta/releases/download/v2.0.0-beta.78/SHA256SUMS.txt)
