# Data sources and attribution

## JMA XML (direct PULL feed)

An unauthenticated provider that retrieves XML directly from JMA's public feeds. CDI-Telopper is not an official JMA application.

- Supports the application's existing earthquake, tsunami, weather (including designated-river floods), volcano and Nankai Trough categories. **EEW is excluded.**
- Select “気象庁XML（60秒巡回・遅延あり）” per category and save. In production, eligible non-EEW categories can also temporarily switch to JMA XML if their selected Project DM-D.S.S, P2PQuake or AXIS source is faulted or reconnecting for at least 30 seconds and automatic fallback is enabled. Successful reconnection returns reception to the selected source.
- Polling starts are at least 60 seconds apart. Weather uses `extra.xml`. Earthquake, tsunami, volcano and Nankai Trough share `eqvol.xml`. Each required feed is checked once per cycle, regardless of how many categories select it. New telegram bodies require separate requests.
- Excludes `VPWW53`, `VPWW54` and `VPOA50`. Downloaded URLs are deduplicated within the retained history; failed downloads are retried on a later cycle.
- Publication can be delayed or interrupted. Pre-connection telegrams are not presented as new alerts, and long outages are not fully backfilled. “Connected” indicates successful polling, not a guarantee of new messages or captions.

[JMA feed documentation and usage notes](https://xml.kishou.go.jp/xmlpull.html)

### Manual history / replay

The received/past telegram window can fetch the official `eqvol_l.xml` and
`extra_l.xml` long feeds. JMA publishes several days of telegrams in these feeds,
updated hourly; this is not an unlimited historical archive or an EEW source.
Choose a supported category and 1–100 items, or a direct official XML URL under
`https://www.data.jma.go.jp/developer/xml/data/`. Only HTTPS URLs on that host and
path are accepted; redirects are disabled. Legacy live-excluded weather codes
are also excluded from feed selection. Normalization and compatibility semantics
are shared with the live JMA XML parser.

Reads are manual, serialized and bounded (8 MiB per response). Feed reads are
cached for one minute and telegram bodies in a bounded in-memory session cache,
with a 250 ms delay before each uncached telegram. Re-fetching a cached telegram
does not send another request. Partial/failed retrieval is reported as a failure,
not a successful complete history. Retrieval only fills the review list: it does
not emit captions or audio, update live API state, or enter live deduplication.
Replays remain `HistoryRehearsal` even when their visible mode label is hidden.
For older telegrams, use the NII archive or a locally saved XML file.

### NII archive retrieval

The manual NII archive source uses the [NII JMA XML database](https://agora.ex.nii.ac.jp/cps/weather/report/).
Each daily index or individual telegram request has a 60-second deadline covering
both response headers and the complete body. A timeout, interrupted connection,
or transient HTTP error (408, 429, 500, 502, 503, 504) is retried once after at
least two seconds. A longer `Retry-After` is respected; if it exceeds 30 seconds,
the request fails without an early retry. Requests remain paced at least one
second apart. Cancellation, permanent HTTP errors, oversized responses and invalid
telegram pages are not retried.

Only successfully retrieved XML is cached on disk. Failed retrieval keeps existing
cache entries for the next manual attempt and reports failure rather than a
complete result containing only part of the requested history. Timeout messages
identify whether the daily index or an individual telegram failed. Retrieval
remains separate from live state, captions and audio.

- Database: 気象庁防災情報XMLデータベース
- Provider: 国立情報学研究所 (National Institute of Informatics)
- NII license notice: [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) applies to the site's JMA XML-related content that is not combined with other services. Attribute the database by name. [Weather Risk Watch license notice](https://agora.ex.nii.ac.jp/cps/weather/typhoon/202503.html.ja)

CDI-Telopper retrieves earthquake and tsunami telegrams from this database on request. The Japan Meteorological Agency issues the original disaster telegrams.

## Other reception providers

Consult the provider's conditions before using, recording or redistributing data.

- Project DM(Disaster Mitigation)-Data Send Service (Project DM-D.S.S). [Terms](https://dmdata.jp/terms/)
- [P2PQuake API documentation](https://www.p2pquake.net/develop/json_api_v2/)
- [AXIS subscriber documentation](https://axis.prioris.jp/docs/stream/subscriber/)
- [Wolfx Open API documentation](https://wolfx.jp/docs/open-api/)
- [YDITS API and usage notes](https://www.ydits.net/api/) / [YDITS VXSE43](https://www.ydits.net/api/vxse43/)

## Place-name ruby in telegram review

The received and past telegram review window looks up place readings offline.
Open **震度観測点（電文）** (Seismic observation stations) on an earthquake
telegram to see the station names reported in it, their readings and
intensities. Readings for seismic regions and tsunami forecast areas appear
in the page text. Where a telegram supplies a code, the code-table type, code
and name must match. When the code is absent, a name and any available
prefecture context must identify a single reading.

### Japan Meteorological Agency

CDI-Telopper extracts codes, names and readings from JMA's earthquake and
volcano workbook in the individual code tables updated 2026-11-10. Sheet 24
supplies seismic regions (`AreaForecastLocalE`) and seismic observation
stations (`PointSeismicIntensity`). Sheet 31 supplies tsunami forecast areas
(`AreaTsunami`). For sheet 24, CDI-Telopper derives the prefecture code from
the parent municipality code. The derived TSV is sorted and deduplicated.
[JMA XML technical materials](https://xml.kishou.go.jp/tec_material.html)

CDI-Telopper processed the Japan Meteorological Agency's *Individual code
tables* under the Public Data
License 1.0. [JMA site terms](https://www.jma.go.jp/jma/kishou/info/coment.html) /
[Public Data License 1.0](https://www.digital.go.jp/resources/open_data/public_data_license_v1.0)

To regenerate `jma-place-readings.tsv`, download the individual code-table ZIP
and run `pwsh -File scripts/update-jma-place-readings.ps1 -ZipPath <path-to-JMA-code-tables.zip>`.
Source ZIP SHA-256 `54e287e84c0f15a2ad2227dee8cb6040fdb697b0f5bd40a5affdf18ba69931e2`.

### Japan Post

Prefecture and municipality readings come from Japan Post's UTF-8 KEN_ALL
postcode dataset (retrieved 2026-09-07). Japan Post states that it does not
assert copyright over the postcode data. [Download](https://www.post.japanpost.jp/service/search/zipcode/download/utf-zip.html) /
[Format and terms](https://www.post.japanpost.jp/service/search/zipcode/download/utf-readme.html)

Only prefecture/municipality columns are retained; katakana is converted to
hiragana and county-free municipality aliases are added. Designated-city aliases
use the shared reading prefix of their wards when it ends in the city suffix.
To regenerate `place-readings.tsv`, download and extract the official UTF-8
CSV and run
`scripts/update-place-readings.ps1 -CsvPath <path-to-utf_ken_all.csv>`.

Source ZIP SHA-256 `7d42728c4c9023e30668b1ef144fd5ffd831a417011c82d3e85ca3c35db43b15`.
