# 対応電文と処理経路

この表は「受信できる可能性がある形式」と「CDI-Telopperが字幕化する形式」を区別するための開発者向け資料です。契約、チャンネル、表示フィルター、電文内容によっては、対応形式でも表示されません。

## P2P地震情報API

| コード | 内容 | 正規化先 | 字幕生成 |
| --- | --- | --- | --- |
| 551 | 地震情報 | `QuakeEvent` | `QuakePageComposer` |
| 552 | 津波情報 | `TsunamiEvent` | `TsunamiPageComposer` |
| 556 | EEW | `EewEvent` | `EewPageComposer` |

P2Pの入口は `P2pEventNormalizer` です。切断後のREST復旧対象とライブ受信対象は同一ではありません。復旧処理を変更する場合は、`P2pEventSource` と `P2pRestRecoveryClient` を併せて確認します。

## YDITS API（受信を一時停止中）

本番・テストとも受信元の選択肢から外しています。実装の再有効化はWPFの `BuildFeatures.YditsProviderEnabled` で切り替えます。

| 取得先 | 内容 | 正規化先 | 表示先 |
| --- | --- | --- | --- |
| VXSE43（本番） | 一般向け緊急地震速報（警報） | `EewEvent` | 通常のEEW表示。対象地域の表示と、照合情報のない取消報の反映には非対応 |
| VXSE43（テスト） | 提供元のテスト電文 | `EewEvent` | ブラウザープレビューの受信済み電文確認。OBSへの自動送出なし |

取得と正規化は `src/EEWTelop.Infrastructure/Ydits` にあります。テスト取得は訓練扱いで、本番の外部APIを更新しません。[YDITS VXSE43の仕様](https://www.ydits.net/api/vxse43/)

## 気象庁防災情報XML系

Project DM-D.S.S、NII履歴、ローカルXML、テストライブラリ、AXISの `jmx-*` 復元結果は、共通の `JmaXmlEventNormalizer` を通ります。

| 電文 | 内容 | 正規化先 | 補足 |
| --- | --- | --- | --- |
| VXSE43 | 緊急地震速報（警報） | `EewEvent` | 警報と取消を対象 |
| VXSE45 | 緊急地震速報（地震動予報） | `EewEvent` | 警報を含む電文または取消のみ字幕対象 |
| VXSE51 | 震度速報 | `QuakeEvent` | 津波注意文も正規化対象 |
| VXSE52 | 震源に関する情報 | `QuakeEvent` | M不明、巨大地震表現を含む |
| VXSE53 | 震源・震度に関する情報 | `QuakeEvent` | 観測点・地域震度を含む |
| VXSE62 | 長周期地震動に関する観測情報 | `QuakeEvent` | 長周期階級を保持 |
| VTSE41 | 津波警報・注意報・予報 | `TsunamiEvent` | 継続状態と解除を扱う |
| VTSE51 | 津波情報 | `TsunamiEvent` | 到達予想・観測を扱う |
| VTSE52 | 沖合の津波観測情報 | `TsunamiEvent` | 情報役割を区別する |
| VYSE50 | 南海トラフ地震臨時情報 | `QuakeEvent` | 専用のIssueTypeで区別 |
| VYSE60 | 北海道・三陸沖後発地震注意情報 | `QuakeEvent` | 専用のIssueTypeで区別 |
| VFVO50 | 噴火警報・予報 | `VolcanoEvent` | 対象地域と防災文を保持 |
| VFVO56 | 噴火速報 | `VolcanoEvent` | 速報種別として区別 |
| VPWW53/54 | 旧体系の気象警報・注意報 | `WeatherWarningEvent` | 移行検証用。AXIS旧形式は後段で抑止 |
| VPWW55～61 | 2026年体系の気象警報・注意報 | `WeatherWarningEvent` | 警報種別ごとの電文 |
| VPWS50 | 気象警報・注意報まとめ | `WeatherWarningEvent` | 正規化可能だが通常購読では重複回避 |
| VPOA50 | 記録的短時間大雨情報 | `WeatherWarningEvent` | 専用InformationType |
| VPBS50 | 気象防災速報 | `WeatherWarningEvent` | 専用InformationType |
| VPBS51 | 気象防災速報（潮位） | `WeatherWarningEvent` | 専用InformationType |
| VPHW50 | 竜巻注意情報 | `WeatherWarningEvent` | 専用InformationType |
| VPHW51 | 竜巻注意情報・目撃情報付き | `WeatherWarningEvent` | 専用InformationType |
| VXKO50～89 | 指定河川洪水予報 | `WeatherWarningEvent` / `RiverFlood` | 河川・地区の見出しと本文を分離。一文・地区単位で表示し、長文のみ分割（2行固定は廃止） |

指定河川洪水予報は「気象情報」の受信元を使用します。Project DM-D.S.Sの気象購読（旧体系選択時も含む）とAXISの `jmx-meteorology`、復旧、NII・ローカルXMLに対応します。レベル2は注意報、レベル3・4は警報、レベル5は特別警報の既存フィルター・音声設定に従います。地域フィルターは対象府県で判定し、浸水想定地区一覧も対象府県に限定します。河川全体の見出しと主文は意味を変えないため原文を維持します。

Kindコード10は注意報解除、22は警報解除後も注意報が残る切替として扱い、電文取消とは区別します。Bodyや浸水想定地区が省略されている場合は情報を推測して追加しません。コードを含まない素のXMLはControl.Titleで識別し、未判明の送信区分番号を捏造せずRawTypeを `VXKO` とします。

実装は `JmaXmlEventNormalizer.RiverFlood.cs` と `WeatherWarningPageComposer.RiverFlood.cs`、回帰テストは `RiverFloodTests`。資料: [Project DM-D.S.S電文解説](https://dmdata.jp/docs/telegrams/we02810/)、[XML技術資料](https://dmdata.jp/docs/jma/manual/0281-0281.pdf)、[気象庁仕様No.10301](https://www.data.jma.go.jp/suishin/shiyou/pdf/no10301)。テストXMLは仕様に基づく合成データです。

対応外の `jmx-meteorology` 電文は、壊れた入力ではなく表示対象外として静かに無視します。対応電文を追加する場合は、検出、正規化、受信元選択、字幕生成、テストのすべてを更新します。

遠地の大規模噴火情報もVXSE53として届く場合があります。`QuakePageComposer`は、M不明・最大震度不明・観測点なしで、自由付加文に「大規模な噴火が発生しました」または「大規模噴火が発生しました」がある場合、地震概要、定型の津波案内、震度情報なしの3ページを省略します。自由付加文の噴火情報・潮位観測・津波到達予想は全文をページ分割して表示します。取消と訂正の表示は維持し、M不明だけでは省略しません。AXIS、Project DM-D.S.S、履歴・ローカルXMLで共通の表示処理です。

## AXIS

| チャンネル | 入力 | 処理 |
| --- | --- | --- |
| `eew` | AXIS専用JSON | `AxisEventNormalizer`が直接 `EewEvent`へ変換 |
| `jmx-seismology` | JMA JSON表現 | XMLへ復元後、`JmaXmlEventNormalizer`へ渡す |
| `jmx-meteorology` | JMA JSON表現 | XMLへ復元後、`JmaXmlEventNormalizer`へ渡す |
| `jmx-volcanology` | JMA JSON表現 | XMLへ復元後、`JmaXmlEventNormalizer`へ渡す |

AXISの `eew` は気象庁XML形状ではありません。`jmx-*` と同じDecoderへ統合しないでください。警報条件、取消、トークン、チャンネル契約はそれぞれ独立して確認します。

## Wolfx

| WebSocket | 入力 | 処理 |
| --- | --- | --- |
| `wss://ws-api.wolfx.jp/jma_eew` | JMA EEW JSON | 警報・取消を `EewEvent`へ変換。予報のみは無視 |
| `wss://ws-api.wolfx.jp/jma_eqlist` | JMA地震情報一覧JSON | `No1` の地震概要を取り込み、同じ公式イベントIDに詳細を取得済みの場合は詳細を保持 |
| `https://api.wolfx.jp/jma_earthquake_detail.json` | VXSE51・VXSE52・VXSE53・VXSE61・VXSE62 | HTTPで30秒以上の間隔を空けて取得し、各報告の時刻・震源・震度観測・長周期階級を `QuakeEvent` に変換 |
| `wss://ws-api.wolfx.jp/jma_tsunami` | VTSE41・VTSE51・VTSE52 | 津波の状態全体を更新。観測報は発表時刻と取消を個別に保持し、警報の信頼期限を表示と外部APIに適用 |
| `wss://ws-api.wolfx.jp/jma_special_eq` | VYSE50・VYSE51・VYSE52・VYSE60 | 製品別に `QuakeEvent` へ変換し、「南海トラフ等」の選択を適用。初回スナップショットは電文確認用 |

選択した分類ごとに独立したWebSocketを使用します。`heartbeat` を受けると同じ接続へ `ping` を返します。津波情報と特別地震情報は接続時に各キャッシュ取得コマンドを送信します。接続失敗や短時間での切断が続く場合は5秒から60秒まで再接続間隔を延ばし、HTTP 429や `Retry-After` に応じてさらに待ちます。 [Wolfx WebSocket仕様](https://wolfx.jp/docs/websocket/)

地震詳細HTTPは取得に失敗すると60秒から5分まで間隔を延ばし、HTTP 429や `Retry-After` に応じてさらに待ちます。地震詳細の観測は報告単位で取り込みます。全製品の取消が確認できた場合に地震全体の取消を反映します。接続時に取得した最新の既報は電文確認から参照できます。 [Wolfx 地震詳細API](https://wolfx.jp/docs/open-api/#jma-地震詳細-json-api)

## 追加・変更時のチェックリスト

1. 入力形式と電文コードをProvider層で受理できるか。
2. 共通の `DisasterEvent`へ情報を欠落なく正規化できるか。
3. `ProviderSelectionEventNormalizer`が正しい分類として採用するか。
4. Composerが通常、続報、取消、解除を正しく表示するか。
5. `PriorityCoordinator`の更新・優先度・継続状態を壊さないか。
6. 本番受信、履歴、ローカルXML、テストライブラリで同じ結果になるか。
7. 対応表、README、プロバイダー資料を更新したか。
