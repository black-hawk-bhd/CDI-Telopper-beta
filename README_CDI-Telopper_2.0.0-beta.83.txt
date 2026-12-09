CDI-Telopper 2.0.0-beta.83 更新ガイド
Windows 10 / Windows 11（64ビット）

Wolfxの仮定震源要素付きの本番警報・取消と、警報の対象地域の表示を修正しました。
XMLの選択実行では、訓練音声の設定に従って設定音がOBSへ送出されます。
津波解除、音源未設定、訓練音声オフ、ミュート時は無音です。

旧版を通知領域のメニューから終了し、新しいZIPを別のフォルダーに展開します。
実行ファイル横に設定を保存している場合は、旧版の Settings フォルダーを新版へコピーしてください。
CDI-Telopper.exe を起動します。この単一EXE版には .NET を同梱しています。

【旧共通IDでProject DM-D.S.SのOAuthを利用していた方】
受信を停止し、「受信」タブで「ブラウザーで認証」を押してアカウントを認可します。
「保存して反映」を押してから接続します。

【同梱の訓練XML】
「テスト」→「生データ・テストライブラリー」→「XMLフォルダーを一括登録」で
TrainingSamples フォルダーを選ぶと、気象庁のサンプルXML185件を登録できます。
出典は TrainingSamples/README.md を参照してください。

【操作マニュアル・利用規約】
日本語 https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.83/docs/USER_GUIDE.md
English https://github.com/black-hawk-bhd/CDI-Telopper-beta/blob/v2.0.0-beta.83/docs/USER_GUIDE_EN.md
利用規約と免責事項は同梱の TERMS.md を参照してください。
