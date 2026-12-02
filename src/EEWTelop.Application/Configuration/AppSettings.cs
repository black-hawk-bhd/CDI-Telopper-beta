using System.Text.Json.Serialization;
using EEWTelop.Domain.Events;

namespace EEWTelop.Application.Configuration;

public sealed record AppSettings(
    int SchemaVersion,
    ProviderSettings Provider,
    FilterSettings Filter,
    DisplaySettings Display,
    ObsSettings Obs,
    AudioSettings Audio,
    HistorySettings History,
    CompatibilitySettings Compatibility,
    LogSettings Log,
    SafetySettings Safety)
{
    public const int CurrentSchemaVersion = 28;

    public OperationalSettings Operations { get; init; } = OperationalSettings.Default;

    public DesktopOverlaySettings DesktopOverlay { get; init; } = new();

    public static AppSettings CreateDefault() => new(
        SchemaVersion: CurrentSchemaVersion,
        Provider: new ProviderSettings(
            Mode: ProviderMode.Production,
            WebSocketUrl: ProviderSettings.P2pWebSocketEndpoint,
            RestBaseUrl: ProviderSettings.P2pRestBaseEndpoint)
        {
            ReceptionProvider = ReceptionProvider.P2pQuake,
        },
        Filter: new FilterSettings(
            Eew: true,
            Quake: true,
            Tsunami: true,
            HideQuakeBelowIntensity3: false)
        {
            WeatherWarning = true,
            WeatherSpecialWarnings = true,
            WeatherDangerWarnings = true,
            WeatherWarnings = true,
            WeatherAdvisories = false,
            WeatherTornadoAdvisories = true,
            WeatherRecordShortRain = true,
            WeatherDisasterPreventionBulletins = true,
            HideWeatherContinuationOnly = true,
            Volcano = true,
        },
        Display: new DisplaySettings(
            PageDurationSeconds: 4.0,
            LetterSpacingEm: 0.0,
            LineSpacing: 1.0,
            FontScale: 1.0,
            AutoHideSeconds: 45,
            BackgroundMode: BackgroundMode.Transparent,
            Width: 1920,
            Height: 1080)
        {
            EewAutoHideSeconds = 45,
            ShowTsunamiForecast = false,
            OutputTransform = OutputTransformSettings.Default,
            ProductionReplay = ProductionReplaySettings.Default,
        },
        Obs: new ObsSettings(
            Enabled: true,
            Port: 0,
            RuntimeRecovery: true)
        {
            BrowserSourceSyncEnabled = false,
            WebSocketUrl = "ws://127.0.0.1:4455",
        },
        Audio: AudioSettings.Disabled,
        History: new HistorySettings(
            Api: HistoryApi.JmaXml,
            Limit: 5,
            IntervalSeconds: 3)
        {
            NiiDate = DateOnly.FromDateTime(DateTime.Today),
            NiiContent = NiiHistoryContent.QuakeAndTsunami,
        },
        Compatibility: new CompatibilitySettings(
            EnrichQuakeById: false),
        Log: new LogSettings(
            UiMaxEntries: 250)
        {
            SaveRawProviderMessages = false,
            RawMessageRetentionDays = 7,
            RawMessageMaximumTotalMegabytes = 256,
        },
        Safety: new SafetySettings(RestoreRehearsalState: false));
}

public sealed record ProviderSettings(
    ProviderMode Mode,
    string WebSocketUrl,
    string RestBaseUrl)
{
    public const string P2pWebSocketEndpoint = "wss://api.p2pquake.net/v2/ws";
    public const string P2pRestBaseEndpoint = "https://api.p2pquake.net/v2";

    public ReceptionProvider ReceptionProvider { get; init; } = ReceptionProvider.P2pQuake;

    public ProviderRoutingSettings Routing { get; init; } = ProviderRoutingSettings.Default;

    public bool AutoConnectOnStartup { get; init; }

    public bool JmaXmlAutoFallback { get; init; } = true;

    public string DmdataApiBaseUrl { get; init; } = "https://api.dmdata.jp/v2";

    // Migration fallback only. New credentials are entered in the UI and stored
    // in DmdataProtectedCredential using Windows DPAPI for CurrentUser.
    public string DmdataCredentialEnvironmentVariable { get; init; } =
        "QTELOPPER_DMDATA_API_KEY";

    // The clear credential is never serialized. This value is a DPAPI-protected
    // payload that can be decrypted only by the Windows user who saved it.
    public string DmdataProtectedCredential { get; init; } = string.Empty;

    public DmdataAuthenticationMode DmdataAuthenticationMode { get; init; } =
        DmdataAuthenticationMode.ApiKey;

    public string DmdataOAuthClientId { get; init; } = DmdataOAuthDefaults.ClientId;

    public bool DmdataIncludeTestTelegrams { get; init; } = true;

    // DMDATA.JP sells the EEW warning and forecast classifications separately.
    // New installations use the public warning classification by default.
    public DmdataEewContractType DmdataEewContractType { get; init; } =
        DmdataEewContractType.Warning;

    // DMDATA.JP contract categories are independent. Keep uncontracted categories
    // out of Socket Start requests so a weather-only contract can connect.
    public bool DmdataReceiveEewWarnings { get; init; }

    public bool DmdataReceiveEarthquakeTelegrams { get; init; }

    public bool DmdataReceiveWeatherWarnings { get; init; }

    public bool DmdataReceiveVolcanoTelegrams { get; init; }

    // Do not request the legacy and reorganized warning telegrams together;
    // they describe overlapping states during the transition period.
    public bool DmdataUseLegacyWeatherWarningTelegrams { get; init; }

    public string AxisApiBaseUrl { get; init; } = "https://axis.prioris.jp/api/";

    // The AXIS JWT is encrypted with Windows DPAPI before it is serialized.
    public string AxisProtectedAccessToken { get; init; } = string.Empty;

    public string AxisChannel { get; init; } =
        "jmx-seismology,jmx-meteorology,jmx-volcanology,eew";

    public string WolfxEewWebSocketUrl { get; init; } =
        "wss://ws-api.wolfx.jp/jma_eew";

    public string WolfxQuakeWebSocketUrl { get; init; } =
        "wss://ws-api.wolfx.jp/jma_eqlist";

    // AXIS jmx-meteorology can deliver both the legacy aggregate warning
    // telegrams and the reorganized telegrams. Never consume both families.
    public bool AxisUseLegacyWeatherWarningTelegrams { get; init; }
}

public sealed record ProviderRoutingSettings(
    ReceptionProvider Eew,
    ReceptionProvider Quake,
    ReceptionProvider Tsunami,
    ReceptionProvider Weather,
    ReceptionProvider Volcano,
    ReceptionProvider NankaiTrough)
{
    public static ProviderRoutingSettings Default { get; } = new(
        Eew: ReceptionProvider.P2pQuake,
        Quake: ReceptionProvider.P2pQuake,
        Tsunami: ReceptionProvider.P2pQuake,
        Weather: ReceptionProvider.Disabled,
        Volcano: ReceptionProvider.Disabled,
        NankaiTrough: ReceptionProvider.Disabled);

    public static ProviderRoutingSettings AxisHybrid { get; } = new(
        Eew: ReceptionProvider.Axis,
        Quake: ReceptionProvider.P2pQuake,
        Tsunami: ReceptionProvider.P2pQuake,
        Weather: ReceptionProvider.Axis,
        Volcano: ReceptionProvider.Axis,
        NankaiTrough: ReceptionProvider.Axis);

    public static ProviderRoutingSettings FromLegacy(ReceptionProvider provider) =>
        provider switch
        {
            ReceptionProvider.Disabled => new ProviderRoutingSettings(
                ReceptionProvider.Disabled,
                ReceptionProvider.Disabled,
                ReceptionProvider.Disabled,
                ReceptionProvider.Disabled,
                ReceptionProvider.Disabled,
                ReceptionProvider.Disabled),
            ReceptionProvider.Axis => AxisHybrid,
            ReceptionProvider.ObsEarthquakeBridge => new ProviderRoutingSettings(
                ReceptionProvider.Disabled, ReceptionProvider.Disabled,
                ReceptionProvider.Disabled, ReceptionProvider.Disabled,
                ReceptionProvider.Disabled, ReceptionProvider.Disabled),
            ReceptionProvider.JmaXml => new ProviderRoutingSettings(
                ReceptionProvider.Disabled, ReceptionProvider.JmaXml, ReceptionProvider.JmaXml,
                ReceptionProvider.JmaXml, ReceptionProvider.JmaXml, ReceptionProvider.JmaXml),
            ReceptionProvider.Ydits or ReceptionProvider.YditsTest => new ProviderRoutingSettings(
                provider, ReceptionProvider.Disabled, ReceptionProvider.Disabled,
                ReceptionProvider.Disabled, ReceptionProvider.Disabled, ReceptionProvider.Disabled),
            ReceptionProvider.Dmdata => new ProviderRoutingSettings(
                ReceptionProvider.Dmdata,
                ReceptionProvider.Dmdata,
                ReceptionProvider.Dmdata,
                ReceptionProvider.Dmdata,
                ReceptionProvider.Dmdata,
                ReceptionProvider.Dmdata),
            ReceptionProvider.Wolfx => Default with
            {
                Eew = ReceptionProvider.Wolfx,
                Quake = ReceptionProvider.Wolfx,
            },
            _ => Default,
        };

    public ProviderRoutingSettings WithoutUnsupportedP2pRoutes() => this with
    {
        Weather = Weather == ReceptionProvider.P2pQuake ? ReceptionProvider.Disabled : Weather,
        Volcano = Volcano == ReceptionProvider.P2pQuake ? ReceptionProvider.Disabled : Volcano,
        NankaiTrough = NankaiTrough == ReceptionProvider.P2pQuake ? ReceptionProvider.Disabled : NankaiTrough,
    };

    public bool Uses(ReceptionProvider provider) =>
        Eew == provider || Quake == provider || Tsunami == provider ||
        Weather == provider || Volcano == provider || NankaiTrough == provider;

    public IReadOnlyList<ReceptionProvider> GetDistinctProviders() =>
        new[] { Eew, Quake, Tsunami, Weather, Volcano, NankaiTrough }
            .Where(static provider => provider != ReceptionProvider.Disabled)
            .Distinct()
            .ToArray();

    public ReceptionProvider GetCompatibilityProvider() =>
        Uses(ReceptionProvider.JmaXml)
            ? ReceptionProvider.JmaXml
            : Uses(ReceptionProvider.Axis)
            ? ReceptionProvider.Axis
            : Uses(ReceptionProvider.Dmdata)
                ? ReceptionProvider.Dmdata
                : Uses(ReceptionProvider.Wolfx)
                    ? ReceptionProvider.Wolfx
                    : Uses(ReceptionProvider.Ydits)
                    ? ReceptionProvider.Ydits
                    : Uses(ReceptionProvider.YditsTest)
                    ? ReceptionProvider.YditsTest
                    : Uses(ReceptionProvider.P2pQuake)
                        ? ReceptionProvider.P2pQuake
                        : ReceptionProvider.Disabled;

    public ReceptionProvider GetProvider(EventKind kind, bool isNankaiTrough = false) =>
        isNankaiTrough
            ? NankaiTrough
            : kind switch
            {
                EventKind.Eew => Eew,
                EventKind.Quake => Quake,
                EventKind.Tsunami => Tsunami,
                EventKind.WeatherWarning => Weather,
                EventKind.Volcano => Volcano,
                _ => Quake,
            };
}

public sealed record FilterSettings(
    bool Eew,
    bool Quake,
    bool Tsunami,
    bool HideQuakeBelowIntensity3 = false)
{
    // Null means a legacy document: resolve HideQuakeBelowIntensity3 into 1/2.
    // An explicitly empty array means no maximum-intensity exclusions.
    public JmaScale[]? ExcludedQuakeMaximumScales { get; init; }

    // Opt-in exception for the normalized EEW no-strong-shaking explanation.
    // Other category and prefecture filters still apply.
    public bool ShowQuakeWithEewNoStrongShakingComment { get; init; }

    public bool ShowNankaiTroughInformation { get; init; } = true;
    public bool ShowSubsequentEarthquakeAdvisory { get; init; } = true;
    public bool ShowRoutineNankaiCommentary { get; init; }

    public string[] QuakePrefectureCodes { get; init; } = [];

    public QuakePrefectureFilterMode QuakePrefectureMode { get; init; } =
        QuakePrefectureFilterMode.EventAndPoints;

    public bool WeatherWarning { get; init; } = true;

    public string WeatherPrefectureCode { get; init; } = string.Empty;

    // Empty means nationwide. WeatherPrefectureCode is retained for migration
    // from settings written by QTelopper 2.0.0-beta.4 and earlier.
    public string[] WeatherPrefectureCodes { get; init; } = [];

    public bool WeatherSpecialWarnings { get; init; } = true;

    public bool WeatherWarnings { get; init; } = true;

    private readonly bool? _weatherDangerWarnings;

    // Settings saved before the split used WeatherWarnings for both warning levels.
    public bool WeatherDangerWarnings
    {
        get => _weatherDangerWarnings ?? WeatherWarnings;
        init => _weatherDangerWarnings = value;
    }

    public bool WeatherAdvisories { get; init; }

    public bool WeatherTornadoAdvisories { get; init; } = true;

    public bool WeatherRecordShortRain { get; init; } = true;

    public bool WeatherDisasterPreventionBulletins { get; init; } = true;

    // Routine continuation reports are still received and logged. Suppress them
    // only when every item remaining after the other weather filters is a
    // continuation, so new announcements and releases are never hidden.
    public bool HideWeatherContinuationOnly { get; init; } = true;

    public bool Volcano { get; init; } = true;
}

public sealed record DisplaySettings(
    double PageDurationSeconds,
    double LetterSpacingEm,
    double LineSpacing,
    double FontScale,
    int AutoHideSeconds,
    BackgroundMode BackgroundMode,
    int Width,
    int Height)
{
    public const string DefaultFontFamilyName = "BIZ UDPGothic";

    public string FontFamilyName { get; init; } = DefaultFontFamilyName;

    public bool Use12HourSubtitleTime { get; init; }

    public static string NormalizeFontFamilyName(string? value)
    {
        string? name = value?.Trim();
        // Accept a single family name. WPF uses commas for family lists and # for font locations.
        return string.IsNullOrEmpty(name) || name.Contains(',') || name.Contains('#') || name.Any(char.IsControl)
            ? DefaultFontFamilyName : name;
    }

    // Opt-in presentation only. Forecasts retain the existing horizontal layout.
    public bool UseVerticalEewWarningLayout { get; init; }
    public bool HighlightEewAreaChanges { get; init; }
    public bool ShowEewEstimates { get; init; }

    // False preserves the existing right-aligned vertical warning layout.
    public bool AlignVerticalEewWarningsLeft { get; init; }

    // Keep the serialized name for compatibility. True replaces badges with subtitle text in every mode.
    public bool HideNormalInformationBadges { get; init; }

    public bool ShowLowIntensityPointsInStrongQuakes { get; init; }
    public bool HideNonJmaIntensityStations { get; init; }

    // Fixed phrases can be customized before telegrams are received. Keys are
    // stable catalog IDs; unknown keys are ignored by the display composer.
    public Dictionary<string, string> SubtitlePhraseOverrides { get; init; } = [];

    public Dictionary<string, double> TelegramPageDurationSeconds { get; init; } = [];

    public Dictionary<EventKind, SubtitleImageSettings> SubtitleImages { get; init; } = [];

    // -1 marks settings saved before the EEW-specific timer was introduced.
    // In that case EEW inherits the former common auto-hide value.
    public int EewAutoHideSeconds { get; init; } = -1;

    // The 0.2 m class is normally omitted so warnings and watches remain prominent.
    public bool ShowTsunamiForecast { get; init; }
    public bool ShowTsunamiDowngradeGradeBadge { get; init; } = true;
    public bool OmitScalePromptCautionWhenTsunamiWarningActive { get; init; }
    public bool SuppressScalePromptWhenTsunamiWarningActive { get; init; }

    public bool SeparateIntensityPagesByScale { get; init; } = true;

    // Keep the persisted key; the limit applies to all warning/advisory area lists, including releases.
    public bool LimitActiveWeatherAreaRowsToTwo { get; init; } = true;

    public OutputTransformSettings OutputTransform { get; init; } =
        OutputTransformSettings.Default;

    // Live information rotation is deliberately opt-in. Enabling it changes
    // what remains on-air after the first immediate display.
    public ProductionReplaySettings ProductionReplay { get; init; } =
        ProductionReplaySettings.Default;

    [JsonIgnore]
    public int EffectiveEewAutoHideSeconds =>
        EewAutoHideSeconds >= 0 ? EewAutoHideSeconds : AutoHideSeconds;
}

public sealed record ProductionReplayPolicy(
    bool Enabled,
    int RepeatCount,
    bool AudioOnEachCycle)
{
    // Schema 18 compatibility only. New settings never write this property.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DurationSeconds { get; init; }

    public static ProductionReplayPolicy Disabled(int repeatCount) =>
        new(false, repeatCount, false);
}

public sealed record ProductionReplaySettings(
    // Retained for saved-settings compatibility; timing now follows one complete page cycle.
    int RotationIntervalSeconds,
    int ResumeDelaySeconds,
    ProductionReplayPolicy Eew,
    ProductionReplayPolicy Quake,
    ProductionReplayPolicy Tsunami,
    ProductionReplayPolicy WeatherWarning,
    ProductionReplayPolicy Volcano)
{
    public static ProductionReplaySettings Default { get; } = new(
        RotationIntervalSeconds: 10,
        ResumeDelaySeconds: 5,
        Eew: ProductionReplayPolicy.Disabled(3),
        Quake: ProductionReplayPolicy.Disabled(3),
        Tsunami: ProductionReplayPolicy.Disabled(10),
        WeatherWarning: ProductionReplayPolicy.Disabled(5),
        Volcano: ProductionReplayPolicy.Disabled(5));

    public ProductionReplayPolicy GetPolicy(EventKind kind) => kind switch
    {
        // Old settings may still contain Enabled=true. EEW is intentionally
        // excluded from production rotation regardless of persisted values.
        EventKind.Eew => ProductionReplayPolicy.Disabled(Eew.RepeatCount),
        EventKind.Quake => Quake,
        EventKind.Tsunami => Tsunami,
        EventKind.WeatherWarning => WeatherWarning,
        EventKind.Volcano => Volcano,
        _ => ProductionReplayPolicy.Disabled(0),
    };
}

public sealed record OutputTransformSettings(
    double Scale,
    double OffsetX,
    double OffsetY,
    double CropLeft,
    double CropTop,
    double CropRight,
    double CropBottom)
{
    public static OutputTransformSettings Default { get; } = new(
        Scale: 1,
        OffsetX: 0,
        OffsetY: 0,
        CropLeft: 0,
        CropTop: 0,
        CropRight: 0,
        CropBottom: 0);
}

public sealed record DesktopOverlaySettings(bool Enabled = false, bool Topmost = true);

public sealed record ObsSettings(
    bool Enabled,
    int Port,
    bool RuntimeRecovery)
{
    public const int MinimumSnapshotIntervalMilliseconds = 50;

    public const int MaximumSnapshotIntervalMilliseconds = 1000;

    public const int DefaultSnapshotIntervalMilliseconds = 1000;

    public int SnapshotIntervalMilliseconds { get; init; } =
        DefaultSnapshotIntervalMilliseconds;

    public bool ExternalApiAutoEnableOnStartup { get; init; }

    public bool BrowserSourceSyncEnabled { get; init; }

    public string WebSocketUrl { get; init; } = "ws://127.0.0.1:4455";

    // The OBS password is encrypted for the current Windows user before serialization.
    public string WebSocketProtectedPassword { get; init; } = string.Empty;

    // Empty means the scene currently active in OBS when missing sources are created.
    public string TargetSceneName { get; init; } = string.Empty;

    // Browser audio is sent to OBS only. The legacy enum is retained so that
    // settings files written by older releases can still be deserialized.
    public ObsAudioMonitoringMode AudioMonitoringMode { get; init; } =
        ObsAudioMonitoringMode.Off;
}

public enum ObsAudioMonitoringMode
{
    Off = 0,
    MonitorOnly = 1,
    MonitorAndOutput = 2,
}

public sealed record AudioSettings(
    bool EewEnabled,
    bool TsunamiEnabled,
    bool TrainingEnabled,
    bool TestUsesProductionSound,
    bool Muted,
    bool QuakeEnabled = false,
    bool EewInitialEnabled = false,
    bool EewContinuationEnabled = false,
    bool EewCancellationEnabled = false,
    string QuakeFilePath = "",
    string TsunamiFilePath = "",
    string EewInitialFilePath = "",
    string EewContinuationFilePath = "",
    string EewCancellationFilePath = "",
    bool FileAudioConfigured = false)
{
    public AudioAnnouncementMode QuakeAnnouncementMode { get; init; }

    public AudioAnnouncementMode TsunamiAnnouncementMode { get; init; }

    public AudioAnnouncementMode WeatherAnnouncementMode { get; init; }

    public AudioAnnouncementMode GetAnnouncementMode(EventKind kind) => kind switch
    {
        EventKind.Quake => QuakeAnnouncementMode,
        EventKind.Tsunami => TsunamiAnnouncementMode,
        EventKind.WeatherWarning => WeatherAnnouncementMode,
        _ => AudioAnnouncementMode.Legacy,
    };

    public const double DefaultWeatherCoalescingSeconds = 1.5;

    public const double MaximumWeatherCoalescingSeconds = 3.0;

    public JmaScale MinimumQuakeScale { get; init; } = JmaScale.Three;

    public TsunamiGrade MinimumTsunamiGrade { get; init; } = TsunamiGrade.Watch;

    public bool WeatherSpecialWarningEnabled { get; init; }

    public bool WeatherWarningEnabled { get; init; }

    public bool WeatherAdvisoryEnabled { get; init; }

    public bool WeatherDisasterPreventionBulletinEnabled { get; init; }

    public string WeatherSpecialWarningFilePath { get; init; } = string.Empty;

    public string WeatherWarningFilePath { get; init; } = string.Empty;

    public string WeatherAdvisoryFilePath { get; init; } = string.Empty;

    public string WeatherDisasterPreventionBulletinFilePath { get; init; } = string.Empty;

    public AudioCueSetting VolcanoWarningForecastCue { get; init; } = AudioCueSetting.Disabled;

    public AudioCueSetting VolcanoEruptionFlashCue { get; init; } = AudioCueSetting.Disabled;

    // Weather telegrams for several warning levels can arrive within a fraction
    // of a second. Hold them briefly and play only the highest eligible cue.
    public double WeatherCoalescingSeconds { get; init; } =
        DefaultWeatherCoalescingSeconds;

    public double EffectiveWeatherCoalescingSeconds =>
        double.IsFinite(WeatherCoalescingSeconds)
            ? Math.Clamp(WeatherCoalescingSeconds, 0, MaximumWeatherCoalescingSeconds)
            : DefaultWeatherCoalescingSeconds;

    public bool TsunamiAdvisoryEnabled { get; init; }

    public bool TsunamiWarningEnabled { get; init; }

    public bool TsunamiMajorWarningEnabled { get; init; }

    public string TsunamiAdvisoryFilePath { get; init; } = string.Empty;

    public string TsunamiWarningFilePath { get; init; } = string.Empty;

    public string TsunamiMajorWarningFilePath { get; init; } = string.Empty;

    // Individual cue settings supersede the legacy minimum-threshold settings.
    // The legacy members above remain readable so existing settings can be migrated.
    public Dictionary<JmaScale, AudioCueSetting> QuakeScaleCues { get; init; } = [];

    public Dictionary<TsunamiGrade, AudioCueSetting> TsunamiGradeCues { get; init; } = [];

    public static AudioSettings Disabled { get; } = new(
        EewEnabled: false,
        TsunamiEnabled: false,
        TrainingEnabled: false,
        TestUsesProductionSound: true,
        Muted: false,
        FileAudioConfigured: true);
}

public sealed record AudioCueSetting(bool Enabled, string FilePath)
{
    public static AudioCueSetting Disabled { get; } = new(false, string.Empty);
}

public enum AudioAnnouncementMode
{
    Legacy = 0,
    FirstAnnouncementOnly,
    NewAnnouncementOrEscalation,
}

public sealed record HistorySettings(
    HistoryApi Api,
    int Limit,
    int IntervalSeconds)
{
    public DateOnly NiiDate { get; init; } = DateOnly.FromDateTime(DateTime.Today);

    public NiiHistoryContent NiiContent { get; init; } = NiiHistoryContent.QuakeAndTsunami;

    public string NiiReportUrl { get; init; } = string.Empty;

    public string LocalXmlFilePath { get; init; } = string.Empty;

    public bool Repeat { get; init; }

    public JmaHistoryContent JmaContent { get; init; }

    public string JmaReportUrl { get; init; } = string.Empty;

    // Keep the saved key: true replaces the decorated badge with subtitle text, never erases its label.
    public bool HideInformationBadges { get; init; }

    public bool AppendIssuedAtPage { get; init; }
}

public sealed record CompatibilitySettings(
    bool EnrichQuakeById);

public sealed record LogSettings(
    int UiMaxEntries)
{
    // Raw provider data can contain operational details and can grow quickly.
    // It is therefore opt-in and always written under the application data directory.
    public bool SaveRawProviderMessages { get; init; }

    public int RawMessageRetentionDays { get; init; } = 7;

    public int RawMessageMaximumTotalMegabytes { get; init; } = 256;
}

public sealed record SafetySettings(
    bool RestoreRehearsalState);

public sealed record OperationalSettings(
    bool Enabled,
    int TimelineRetentionDays,
    int TimelineMaximumTotalMegabytes,
    int TimelineUiMaximumEntries,
    int AlertCoalescingSeconds,
    int SourceComparisonWaitSeconds)
{
    public static OperationalSettings Default { get; } = new(
        Enabled: true,
        TimelineRetentionDays: 7,
        TimelineMaximumTotalMegabytes: 256,
        TimelineUiMaximumEntries: 1000,
        AlertCoalescingSeconds: 60,
        SourceComparisonWaitSeconds: 600);
}

public enum ProviderMode
{
    Production = 0,
    Sandbox = 1,
    Custom = 2,
}

public enum ReceptionProvider
{
    P2pQuake = 0,
    Dmdata = 1,
    Axis = 2,
    Disabled = 3,
    Wolfx = 4,
    JmaXml = 5,
    // Retained only to read beta.46 settings; migrated to Disabled. Never connect.
    ObsEarthquakeBridge = 6,
    Ydits = 7,
    YditsTest = 8,
}

public enum DmdataAuthenticationMode
{
    ApiKey = 0,
    OAuthAccessToken = 1,
}

public enum DmdataEewContractType
{
    Warning = 0,
    Forecast = 1,
}

public enum BackgroundMode
{
    Transparent = 0,
    Green = 1,
    Blue = 2,
}

public enum HistoryApi
{
    // Retained for settings files created before the P2P history sources were removed.
    JmaQuake = 0,
    History = 1,
    NiiJmaXml = 2,
    LocalJmaXml = 3,
    JmaXml = 4,
}

public enum JmaHistoryContent
{
    AllSupported = 0,
    Quake,
    Tsunami,
    Weather,
    Volcano,
}

public enum NiiHistoryContent
{
    QuakeAndTsunami = 0,
    QuakeOnly = 1,
    TsunamiOnly = 2,
    WeatherWarningsOnly = 3,
    AllSupported = 4,
    WeatherRain = 5,
    WeatherLandslide = 6,
    WeatherStormSurge = 7,
    WeatherStorm = 8,
    WeatherWave = 9,
    WeatherHeavySnow = 10,
    WeatherOtherAdvisories = 11,
}
