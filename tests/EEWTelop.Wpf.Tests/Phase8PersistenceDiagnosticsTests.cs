using System.IO.Compression;
using System.Text.Json.Nodes;
using EEWTelop.Application.Configuration;
using EEWTelop.Application.Diagnostics;
using EEWTelop.Application.Logging;
using EEWTelop.Application.Persistence;
using EEWTelop.Domain.Events;
using EEWTelop.Infrastructure.Diagnostics;
using EEWTelop.Infrastructure.Logging;
using EEWTelop.Infrastructure.Settings;
using EEWTelop.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EEWTelop.Wpf.Tests;

[TestClass]
public sealed class Phase8PersistenceDiagnosticsTests
{
    private static readonly System.Text.Json.JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };
    private string _directory = string.Empty;
    public TestContext TestContext { get; set; } = null!;

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"eewtelop-phase8-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LegacyWarningSettingSeedsBothFiltersAndTheyCanThenBeSavedIndependently(bool legacyWarnings)
    {
        string path = Path.Combine(_directory, "legacy-warning-filter.json");
        var legacyJson = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(AppSettings.CreateDefault(), CamelCaseJson))!.AsObject();
        var filter = legacyJson["filter"]!.AsObject();
        filter.Remove("weatherDangerWarnings");
        filter["weatherWarnings"] = legacyWarnings;
        await File.WriteAllTextAsync(path, legacyJson.ToJsonString(), TestContext.CancellationToken);
        var store = new JsonSettingsStore(path, new UiLogBuffer());

        var saved = await store.LoadAsync(TestContext.CancellationToken);
        var editor = new SettingsEditorViewModel(saved);
        Assert.AreEqual(legacyWarnings, editor.FilterWeatherWarnings);
        Assert.AreEqual(legacyWarnings, editor.FilterWeatherDangerWarnings);
        editor.FilterWeatherDangerWarnings = !legacyWarnings;
        await store.SaveAsync(editor.ToSettings(saved), TestContext.CancellationToken);

        var reloaded = new SettingsEditorViewModel(await store.LoadAsync(TestContext.CancellationToken));
        Assert.AreEqual(legacyWarnings, reloaded.FilterWeatherWarnings);
        Assert.AreEqual(!legacyWarnings, reloaded.FilterWeatherDangerWarnings);
        reloaded.ResetFilterSettings();
        Assert.IsTrue(reloaded.FilterWeatherWarnings);
        Assert.IsTrue(reloaded.FilterWeatherDangerWarnings);
    }

    [TestMethod]
    [DataRow("Sandbox", false)]
    [DataRow("Production", true)]
    public async Task PreviousP2pSettingsMigrateToProductionWithoutStartingFormerSandboxAutomatically(
        string mode, bool expectedAutoConnect)
    {
        string path = Path.Combine(_directory, "legacy-p2p-settings.json");
        var routing = ProviderRoutingSettings.Default with
        {
            Weather = ReceptionProvider.Disabled,
            Volcano = ReceptionProvider.Disabled,
            NankaiTrough = ReceptionProvider.Disabled,
        };
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings legacy = defaults with
        {
            SchemaVersion = 27,
            Provider = defaults.Provider with { Routing = routing, AutoConnectOnStartup = true },
        };
        var json = System.Text.Json.JsonSerializer.SerializeToNode(legacy, CamelCaseJson)!.AsObject();
        var provider = json["provider"]!.AsObject();
        provider["mode"] = mode;
        if (mode == "Sandbox")
        {
            provider["webSocketUrl"] = "wss://api-realtime-sandbox.p2pquake.net/v2/ws";
            provider["restBaseUrl"] = "https://api-v2-sandbox.p2pquake.net/v2";
        }
        await File.WriteAllTextAsync(path, json.ToJsonString(), TestContext.CancellationToken);
        var store = new JsonSettingsStore(path, new UiLogBuffer());

        AppSettings settings = await store.LoadAsync(TestContext.CancellationToken);
        Assert.AreEqual(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.AreEqual(routing, settings.Provider.Routing);
        Assert.AreEqual(ProviderMode.Production, settings.Provider.Mode);
        Assert.AreEqual(ProviderSettings.P2pWebSocketEndpoint, settings.Provider.WebSocketUrl);
        Assert.AreEqual(ProviderSettings.P2pRestBaseEndpoint, settings.Provider.RestBaseUrl);
        Assert.AreEqual(expectedAutoConnect, settings.Provider.AutoConnectOnStartup);
        Assert.AreEqual(expectedAutoConnect, (await store.LoadAsync(TestContext.CancellationToken)).Provider.AutoConnectOnStartup);

        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.CancellationToken))!;
        Assert.AreEqual(AppSettings.CurrentSchemaVersion, saved["schemaVersion"]!.GetValue<int>());
        Assert.AreEqual("Production", saved["provider"]!["mode"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task LegacyPageNumberSettingIsIgnoredWhileOtherDisplaySettingsLoad()
    {
        string path = Path.Combine(_directory, "legacy-page-number.json");
        var legacyJson = System.Text.Json.JsonSerializer.SerializeToNode(
            AppSettings.CreateDefault(), CamelCaseJson)!.AsObject();
        var display = legacyJson["display"]!.AsObject();
        display["showPageIndicator"] = true;
        display["pageDurationSeconds"] = 6;
        await File.WriteAllTextAsync(path, legacyJson.ToJsonString(), TestContext.CancellationToken);
        var store = new JsonSettingsStore(path, new UiLogBuffer());

        AppSettings settings = await store.LoadAsync(TestContext.CancellationToken);
        Assert.AreEqual(6d, settings.Display.PageDurationSeconds);
        await store.SaveAsync(settings, TestContext.CancellationToken);
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.CancellationToken))!;
        Assert.IsFalse(saved["display"]!.AsObject().ContainsKey("showPageIndicator"));
    }

    [TestMethod]
    public async Task SettingsRoundTripUsesSchemaVersionAndLeavesNoTemporaryFile()
    {
        const string logoPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNgYAAAAAMAASsJTYQAAAAASUVORK5CYII=";
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings expected = AppSettings.CreateDefault() with
        {
            Provider = AppSettings.CreateDefault().Provider with
            {
                ReceptionProvider = ReceptionProvider.Dmdata,
                Mode = ProviderMode.Custom,
                WebSocketUrl = "wss://custom.invalid/ws",
                RestBaseUrl = "https://custom.invalid/v2",
                DmdataReceiveEarthquakeTelegrams = true,
            },
            Filter = AppSettings.CreateDefault().Filter with
            {
                HideQuakeBelowIntensity3 = true,
                HideWeatherContinuationOnly = false,
                WeatherPrefectureCodes = ["01", "43"],
                WeatherWarnings = false,
                WeatherAdvisories = true,
            },
            Display = AppSettings.CreateDefault().Display with
            {
                PageDurationSeconds = 7.5,
                Use12HourSubtitleTime = true,
                TelegramPageDurationSeconds = new() { ["VXSE51"] = 2.5, ["VXSE53"] = 8.5 },
                SubtitleImages = new() { [EventKind.Quake] = new("logo.png", logoPng, 50, 75, 120) },
                FontScale = 1.25,
                LetterSpacingEm = 0.2,
                LineSpacing = 1.5,
                BackgroundMode = BackgroundMode.Blue,
                OutputTransform = new OutputTransformSettings(2, 10, 20, 30, 40, 50, 60),
                EewAutoHideSeconds = 18,
                ProductionReplay = ProductionReplaySettings.Default with
                {
                    RotationIntervalSeconds = 12,
                    ResumeDelaySeconds = 3,
                    Tsunami = new ProductionReplayPolicy(true, 10, false),
                    WeatherWarning = new ProductionReplayPolicy(true, 90, true),
                },
            },
            DesktopOverlay = new DesktopOverlaySettings(Enabled: true, Topmost: false),
            Obs = AppSettings.CreateDefault().Obs with
            {
                SnapshotIntervalMilliseconds = 50,
                BrowserSourceSyncEnabled = true,
                WebSocketProtectedPassword = "protected-value",
                TargetSceneName = "QTelopper Test",
                AudioMonitoringMode = ObsAudioMonitoringMode.MonitorAndOutput,
            },
            Audio = AppSettings.CreateDefault().Audio with
            {
                MinimumQuakeScale = JmaScale.SixLower,
                MinimumTsunamiGrade = TsunamiGrade.Warning,
                WeatherSpecialWarningEnabled = true,
                WeatherWarningEnabled = true,
                WeatherAdvisoryEnabled = true,
                WeatherDisasterPreventionBulletinEnabled = true,
                WeatherSpecialWarningFilePath = "weather-level5.wav",
                WeatherWarningFilePath = "weather-level4-3.mp3",
                WeatherAdvisoryFilePath = "weather-level2.ogg",
                WeatherDisasterPreventionBulletinFilePath = "weather-bulletin.wav",
                VolcanoWarningForecastCue = new AudioCueSetting(true, " volcano-warning.wav "),
                VolcanoEruptionFlashCue = new AudioCueSetting(false, "volcano-flash.mp3"),
                TsunamiAdvisoryEnabled = true,
                TsunamiWarningEnabled = true,
                TsunamiMajorWarningEnabled = true,
                TsunamiAdvisoryFilePath = "tsunami-advisory.wav",
                TsunamiWarningFilePath = "tsunami-warning.wav",
                TsunamiMajorWarningFilePath = "tsunami-major.wav",
            },
            Log = AppSettings.CreateDefault().Log with
            {
                SaveRawProviderMessages = true,
                RawMessageRetentionDays = 14,
                RawMessageMaximumTotalMegabytes = 1024,
            },
        };

        await store.SaveAsync(expected);
        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(ReceptionProvider.Dmdata, actual.Provider.ReceptionProvider);
        Assert.AreEqual(ProviderMode.Production, actual.Provider.Mode);
        Assert.AreEqual("wss://api.p2pquake.net/v2/ws", actual.Provider.WebSocketUrl);
        Assert.AreEqual("https://api.p2pquake.net/v2", actual.Provider.RestBaseUrl);
        Assert.AreEqual(7.5, actual.Display.PageDurationSeconds);
        Assert.IsTrue(new SettingsEditorViewModel(actual).Use12HourSubtitleTime);
        Assert.AreEqual(1, actual.Display.FontScale);
        Assert.AreEqual(0, actual.Display.LetterSpacingEm);
        Assert.AreEqual(1, actual.Display.LineSpacing);
        Assert.AreEqual(BackgroundMode.Transparent, actual.Display.BackgroundMode);
        Assert.AreEqual(OutputTransformSettings.Default, actual.Display.OutputTransform);
        Assert.AreEqual(18, actual.Display.EewAutoHideSeconds);
        Assert.AreEqual(2.5, actual.Display.TelegramPageDurationSeconds["VXSE51"]);
        Assert.AreEqual(8.5, actual.Display.TelegramPageDurationSeconds["VXSE53"]);
        Assert.AreEqual(new SubtitleImageSettings("logo.png", logoPng, 50, 75, 120), actual.Display.SubtitleImages[EventKind.Quake]);
        Assert.AreEqual(12, actual.Display.ProductionReplay.RotationIntervalSeconds);
        Assert.AreEqual(3, actual.Display.ProductionReplay.ResumeDelaySeconds);
        Assert.IsTrue(actual.Display.ProductionReplay.Tsunami.Enabled);
        Assert.AreEqual(10, actual.Display.ProductionReplay.Tsunami.RepeatCount);
        Assert.IsTrue(actual.Display.ProductionReplay.WeatherWarning.AudioOnEachCycle);
        Assert.AreEqual(expected.DesktopOverlay, actual.DesktopOverlay);
        Assert.IsTrue(actual.Obs.BrowserSourceSyncEnabled);
        Assert.AreEqual(50, actual.Obs.SnapshotIntervalMilliseconds);
        Assert.AreEqual("protected-value", actual.Obs.WebSocketProtectedPassword);
        Assert.AreEqual("QTelopper Test", actual.Obs.TargetSceneName);
        Assert.AreEqual(
            ObsAudioMonitoringMode.Off,
            actual.Obs.AudioMonitoringMode);
        Assert.AreEqual(JmaScale.SixLower, actual.Audio.MinimumQuakeScale);
        Assert.AreEqual(TsunamiGrade.Warning, actual.Audio.MinimumTsunamiGrade);
        Assert.IsTrue(actual.Audio.WeatherSpecialWarningEnabled);
        Assert.IsTrue(actual.Audio.WeatherWarningEnabled);
        Assert.IsTrue(actual.Audio.WeatherAdvisoryEnabled);
        Assert.IsTrue(actual.Audio.WeatherDisasterPreventionBulletinEnabled);
        Assert.AreEqual(
            "weather-level5.wav",
            actual.Audio.WeatherSpecialWarningFilePath);
        Assert.AreEqual("weather-level4-3.mp3", actual.Audio.WeatherWarningFilePath);
        Assert.AreEqual("weather-level2.ogg", actual.Audio.WeatherAdvisoryFilePath);
        Assert.AreEqual(new AudioCueSetting(true, "volcano-warning.wav"), actual.Audio.VolcanoWarningForecastCue);
        Assert.AreEqual(new AudioCueSetting(false, "volcano-flash.mp3"), actual.Audio.VolcanoEruptionFlashCue);
        Assert.AreEqual(
            "weather-bulletin.wav",
            actual.Audio.WeatherDisasterPreventionBulletinFilePath);
        Assert.IsTrue(actual.Audio.TsunamiAdvisoryEnabled);
        Assert.IsTrue(actual.Audio.TsunamiWarningEnabled);
        Assert.IsTrue(actual.Audio.TsunamiMajorWarningEnabled);
        Assert.AreEqual("tsunami-advisory.wav", actual.Audio.TsunamiAdvisoryFilePath);
        Assert.AreEqual("tsunami-warning.wav", actual.Audio.TsunamiWarningFilePath);
        Assert.AreEqual("tsunami-major.wav", actual.Audio.TsunamiMajorWarningFilePath);
        Assert.IsTrue(actual.Filter.HideQuakeBelowIntensity3);
        Assert.IsFalse(actual.Filter.HideWeatherContinuationOnly);
        Assert.HasCount(2, actual.Filter.WeatherPrefectureCodes);
        Assert.AreEqual("01", actual.Filter.WeatherPrefectureCodes[0]);
        Assert.AreEqual("43", actual.Filter.WeatherPrefectureCodes[1]);
        Assert.IsFalse(actual.Filter.WeatherWarnings);
        Assert.IsTrue(actual.Filter.WeatherAdvisories);
        Assert.IsTrue(actual.Log.SaveRawProviderMessages);
        Assert.AreEqual(14, actual.Log.RawMessageRetentionDays);
        Assert.AreEqual(1024, actual.Log.RawMessageMaximumTotalMegabytes);
        Assert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [TestMethod]
    public async Task AxisSelectionAndProtectedTokenSurviveSettingsRoundTrip()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "axis-settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings expected = AppSettings.CreateDefault() with
        {
            Provider = AppSettings.CreateDefault().Provider with
            {
                ReceptionProvider = ReceptionProvider.Axis,
                AxisApiBaseUrl = "https://axis.prioris.jp/api/",
                AxisProtectedAccessToken = "protected-token-placeholder",
                AxisChannel = "jmx-seismology,jmx-meteorology",
            },
        };

        await store.SaveAsync(expected);
        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.ReceptionProvider);
        Assert.AreEqual(ProviderMode.Production, actual.Provider.Mode);
        Assert.AreEqual(
            "protected-token-placeholder",
            actual.Provider.AxisProtectedAccessToken);
        Assert.AreEqual(
            "jmx-seismology,jmx-meteorology,jmx-volcanology,eew",
            actual.Provider.AxisChannel);
    }

    [TestMethod]
    public async Task DmdataSelectionAndProtectedCredentialSurviveSettingsRoundTrip()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "dmdata-settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings expected = AppSettings.CreateDefault() with
        {
            Provider = AppSettings.CreateDefault().Provider with
            {
                ReceptionProvider = ReceptionProvider.Dmdata,
                DmdataProtectedCredential = "protected-credential-placeholder",
                DmdataCredentialEnvironmentVariable = string.Empty,
                DmdataReceiveEarthquakeTelegrams = true,
            },
        };

        await store.SaveAsync(expected);
        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(ReceptionProvider.Dmdata, actual.Provider.ReceptionProvider);
        Assert.AreEqual(
            "protected-credential-placeholder",
            actual.Provider.DmdataProtectedCredential);
        Assert.AreEqual(string.Empty, actual.Provider.DmdataCredentialEnvironmentVariable);
    }

    [TestMethod]
    [DataRow("CId.uzdSVBCQXiQ0uNIyB5sPXhHxXV0P34wSqbZpImi5SemD", true)]
    [DataRow("CId.custom-client", false)]
    public async Task StoredOAuthClientIdIsMigratedOnlyForThePreviousEmbeddedClient(string storedClientId, bool useCurrentClient)
    {
        string path = Path.Combine(_directory, "oauth-client-settings.json");
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings saved = defaults with { Provider = defaults.Provider with { DmdataOAuthClientId = storedClientId } };
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(saved, CamelCaseJson),
            TestContext.CancellationToken);
        var store = new JsonSettingsStore(path, new UiLogBuffer());
        string expectedClientId = useCurrentClient ? DmdataOAuthDefaults.ClientId : storedClientId;

        AppSettings loaded = await store.LoadAsync(TestContext.CancellationToken);
        Assert.AreEqual(expectedClientId, loaded.Provider.DmdataOAuthClientId);
        await store.SaveAsync(loaded, TestContext.CancellationToken);
        JsonNode persisted = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.CancellationToken))!;
        Assert.AreEqual(expectedClientId, persisted["provider"]!["dmdataOAuthClientId"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task SchemaTwentyOneDmdataSettingsMigrateWithoutDiscardingLegacyEnvironmentName()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "dmdata-schema-21.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            SchemaVersion = 21,
            Provider = AppSettings.CreateDefault().Provider with
            {
                ReceptionProvider = ReceptionProvider.Dmdata,
                DmdataCredentialEnvironmentVariable = "QTELOPPER_LEGACY_DMDATA_KEY",
                DmdataReceiveEarthquakeTelegrams = true,
            },
        };
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(
            legacy,
            CamelCaseJson));

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(
            "QTELOPPER_LEGACY_DMDATA_KEY",
            actual.Provider.DmdataCredentialEnvironmentVariable);
        Assert.AreEqual(string.Empty, actual.Provider.DmdataProtectedCredential);
    }

    [TestMethod]
    public async Task SchemaElevenAxisSettingsEnableAllSupportedJmaChannels()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "axis-schema-11.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            SchemaVersion = 11,
            Provider = AppSettings.CreateDefault().Provider with
            {
                ReceptionProvider = ReceptionProvider.Axis,
                AxisChannel = "jmx-seismology",
            },
        };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));
        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(
            "jmx-seismology,jmx-meteorology,jmx-volcanology,eew",
            actual.Provider.AxisChannel);
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "SettingsMigrated"));
    }

    [TestMethod]
    public async Task SchemaTwelveSettingsGainSafeDetailedWeatherFilterDefaults()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "weather-schema-12.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            SchemaVersion = 12,
        };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));
        JsonNode legacyDocument = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        JsonObject legacyFilter = legacyDocument["filter"]!.AsObject();
        legacyFilter.Remove("weatherPrefectureCode");
        legacyFilter.Remove("weatherSpecialWarnings");
        legacyFilter.Remove("weatherWarnings");
        legacyFilter.Remove("weatherAdvisories");
        legacyFilter.Remove("weatherTornadoAdvisories");
        legacyFilter.Remove("weatherRecordShortRain");
        legacyFilter.Remove("weatherDisasterPreventionBulletins");
        legacyFilter.Remove("hideWeatherContinuationOnly");
        await File.WriteAllTextAsync(path, legacyDocument.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.IsTrue(actual.Filter.WeatherSpecialWarnings);
        Assert.IsTrue(actual.Filter.WeatherWarnings);
        Assert.IsFalse(actual.Filter.WeatherAdvisories);
        Assert.IsTrue(actual.Filter.WeatherTornadoAdvisories);
        Assert.IsTrue(actual.Filter.WeatherRecordShortRain);
        Assert.IsTrue(actual.Filter.WeatherDisasterPreventionBulletins);
        Assert.IsTrue(actual.Filter.HideWeatherContinuationOnly);
    }

    [TestMethod]
    public async Task SchemaFourteenSettingsGainOptInRawArchiveDefaults()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "raw-archive-schema-14.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with { SchemaVersion = 14 };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));
        JsonNode legacyDocument = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        JsonObject legacyLog = legacyDocument["log"]!.AsObject();
        legacyLog.Remove("saveRawProviderMessages");
        legacyLog.Remove("rawMessageRetentionDays");
        legacyLog.Remove("rawMessageMaximumTotalMegabytes");
        await File.WriteAllTextAsync(path, legacyDocument.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.IsFalse(actual.Log.SaveRawProviderMessages);
        Assert.AreEqual(7, actual.Log.RawMessageRetentionDays);
        Assert.AreEqual(256, actual.Log.RawMessageMaximumTotalMegabytes);
    }

    [TestMethod]
    public async Task SettingsInspectionUsesTheSameEnumConvertersAsNormalLoading()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "inspect-settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings expected = AppSettings.CreateDefault();
        await store.SaveAsync(expected);

        (AppSettings actual, int sourceSchema) =
            JsonSettingsStore.ReadAndNormalizeDocument(path);

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, sourceSchema);
        Assert.AreEqual(expected.Provider.Mode, actual.Provider.Mode);
        Assert.AreEqual(expected.Provider.ReceptionProvider, actual.Provider.ReceptionProvider);
    }

    [TestMethod]
    [DataRow("0")]
    [DataRow("1")]
    [DataRow("\"JmaQuake\"")]
    [DataRow("\"History\"")]
    public async Task LegacyP2pHistorySourceLoadsAsJmaXml(string legacyApi)
    {
        string path = Path.Combine(_directory, "legacy-history.json");
        AppSettings defaults = AppSettings.CreateDefault();
        var document = System.Text.Json.JsonSerializer.SerializeToNode(defaults, CamelCaseJson)!.AsObject();
        document["history"]!["api"] = JsonNode.Parse(legacyApi);
        document["history"]!["limit"] = 17;
        await File.WriteAllTextAsync(path, document.ToJsonString(), TestContext.CancellationToken);
        var store = new JsonSettingsStore(path, new UiLogBuffer());

        AppSettings settings = await store.LoadAsync(TestContext.CancellationToken);
        var editor = new SettingsEditorViewModel(settings);

        Assert.AreEqual(HistoryApi.JmaXml, settings.History.Api);
        Assert.AreEqual(HistoryApi.JmaXml, editor.HistoryApi);
        Assert.AreEqual(17, editor.HistoryLimit);
        Assert.AreEqual(defaults.Provider.Routing, settings.Provider.Routing);
    }

    [TestMethod]
    public async Task SchemaFifteenTsunamiAudioMigratesToSeparateGradeFiles()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "tsunami-audio-schema-15.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            SchemaVersion = 15,
            Audio = AudioSettings.Disabled with
            {
                TsunamiEnabled = true,
                TsunamiFilePath = "legacy-tsunami.wav",
                MinimumTsunamiGrade = TsunamiGrade.Warning,
            },
        };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));
        JsonNode legacyDocument = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        JsonObject legacyAudio = legacyDocument["audio"]!.AsObject();
        legacyAudio.Remove("tsunamiAdvisoryEnabled");
        legacyAudio.Remove("tsunamiWarningEnabled");
        legacyAudio.Remove("tsunamiMajorWarningEnabled");
        legacyAudio.Remove("tsunamiAdvisoryFilePath");
        legacyAudio.Remove("tsunamiWarningFilePath");
        legacyAudio.Remove("tsunamiMajorWarningFilePath");
        await File.WriteAllTextAsync(path, legacyDocument.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.IsFalse(actual.Audio.TsunamiAdvisoryEnabled);
        Assert.IsTrue(actual.Audio.TsunamiWarningEnabled);
        Assert.IsTrue(actual.Audio.TsunamiMajorWarningEnabled);
        Assert.AreEqual("legacy-tsunami.wav", actual.Audio.TsunamiWarningFilePath);
        Assert.AreEqual("legacy-tsunami.wav", actual.Audio.TsunamiMajorWarningFilePath);
    }

    [TestMethod]
    public async Task InvalidSettingsAreMovedAsideAndDefaultsAreLoadedWithWarning()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "settings.json");
        await File.WriteAllTextAsync(path, "{ invalid json");
        var store = new JsonSettingsStore(path, logs);

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(
            System.Text.Json.JsonSerializer.Serialize(AppSettings.CreateDefault(), CamelCaseJson),
            System.Text.Json.JsonSerializer.Serialize(actual, CamelCaseJson));
        Assert.IsFalse(File.Exists(path));
        Assert.HasCount(1, Directory.GetFiles(_directory, "settings.corrupt-*.json"));
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "SettingsRecovered"));
    }

    [TestMethod]
    public async Task LegacySettingsKeepPageDurationAndUseFormerCommonTimerForEew()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            Display = AppSettings.CreateDefault().Display with
            {
                AutoHideSeconds = 27,
                PageDurationSeconds = 3.5,
            },
        };
        await store.SaveAsync(legacy);
        JsonNode document = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        JsonObject display = document["display"]!.AsObject();
        display.Remove("eewAutoHideSeconds");
        display.Remove("telegramPageDurationSeconds");
        display["quakeAutoHideSeconds"] = 0;
        display["tsunamiAutoHideSeconds"] = 45;
        display["weatherWarningAutoHideSeconds"] = 15;
        await File.WriteAllTextAsync(path, document.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(27, actual.Display.AutoHideSeconds);
        Assert.AreEqual(27, actual.Display.EewAutoHideSeconds);
        Assert.AreEqual(3.5, actual.Display.PageDurationSeconds);
        Assert.IsFalse(actual.Display.Use12HourSubtitleTime);
        Assert.IsEmpty(actual.Display.TelegramPageDurationSeconds);

        await store.SaveAsync(actual);
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path))!["display"]!.AsObject();
        Assert.IsFalse(saved.ContainsKey("quakeAutoHideSeconds"));
        Assert.IsFalse(saved.ContainsKey("tsunamiAutoHideSeconds"));
        Assert.IsFalse(saved.ContainsKey("weatherWarningAutoHideSeconds"));
    }

    [TestMethod]
    public async Task SchemaOneSettingsAreMigratedWithoutLosingPreferences()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            SchemaVersion = 1,
            Filter = AppSettings.CreateDefault().Filter with
            {
                HideQuakeBelowIntensity3 = true,
            },
            Display = AppSettings.CreateDefault().Display with
            {
                PageDurationSeconds = 8,
            },
        };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(
                legacy,
                CamelCaseJson));
        JsonNode document = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        document["display"]!["topmost"] = true;
        document["obs"]!["mode"] = "WindowCapture";
        document["audio"]!["volume"] = 0.8;
        document["audio"]!["outputDeviceId"] = "legacy-device";
        await File.WriteAllTextAsync(path, document.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(8, actual.Display.PageDurationSeconds);
        Assert.IsTrue(actual.Filter.HideQuakeBelowIntensity3);
        JsonNode persisted = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.AreEqual(AppSettings.CurrentSchemaVersion, persisted["schemaVersion"]!.GetValue<int>());
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "SettingsMigrated"));
        Assert.IsEmpty(Directory.GetFiles(_directory, "settings.corrupt-*.json"));
    }

    [TestMethod]
    public async Task SchemaTwentyTwoSettingsIgnoreAndRemoveLegacyDesktopOverlay()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with { SchemaVersion = 22 };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));
        JsonNode document = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        document["display"]!["desktopOverlay"] = new JsonObject
        {
            ["enabled"] = true,
            ["left"] = 120d,
            ["top"] = 80d,
        };
        await File.WriteAllTextAsync(path, document.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        JsonNode persisted = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.IsNull(persisted["display"]!["desktopOverlay"]);
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "SettingsMigrated"));
    }

    [TestMethod]
    public async Task SchemaTwentyThreeAxisSelectionMigratesToRequestedHybridRoutes()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "axis-schema-23.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings legacy = defaults with
        {
            SchemaVersion = 23,
            Provider = defaults.Provider with
            {
                ReceptionProvider = ReceptionProvider.Axis,
            },
        };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.Eew);
        Assert.AreEqual(ReceptionProvider.P2pQuake, actual.Provider.Routing.Quake);
        Assert.AreEqual(ReceptionProvider.P2pQuake, actual.Provider.Routing.Tsunami);
        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.Weather);
        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.Volcano);
        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.NankaiTrough);
    }

    [TestMethod]
    public async Task SchemaTwentyFourRoutingMigratesAndPreservesDisabledCategories()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "routing-schema-24.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings defaults = AppSettings.CreateDefault();
        ProviderRoutingSettings routing = ProviderRoutingSettings.FromLegacy(
            ReceptionProvider.Disabled) with
        {
            Eew = ReceptionProvider.Axis,
            Quake = ReceptionProvider.P2pQuake,
        };
        AppSettings legacy = defaults with
        {
            SchemaVersion = 24,
            Provider = defaults.Provider with
            {
                ReceptionProvider = ReceptionProvider.Axis,
                Routing = routing,
                DmdataReceiveEewWarnings = true,
                DmdataReceiveEarthquakeTelegrams = true,
                DmdataReceiveWeatherWarnings = true,
                DmdataReceiveVolcanoTelegrams = true,
            },
        };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.Eew);
        Assert.AreEqual(ReceptionProvider.P2pQuake, actual.Provider.Routing.Quake);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Tsunami);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Weather);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Volcano);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.NankaiTrough);
        Assert.AreEqual("eew", actual.Provider.AxisChannel);
        Assert.IsFalse(actual.Provider.DmdataReceiveEewWarnings);
        Assert.IsFalse(actual.Provider.DmdataReceiveEarthquakeTelegrams);
        Assert.IsFalse(actual.Provider.DmdataReceiveWeatherWarnings);
        Assert.IsFalse(actual.Provider.DmdataReceiveVolcanoTelegrams);
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "SettingsMigrated"));
    }

    [TestMethod]
    [DataRow(ReceptionProvider.P2pQuake, ReceptionProvider.Disabled)]
    [DataRow(ReceptionProvider.JmaXml, ReceptionProvider.JmaXml)]
    public async Task LoadingExistingSettingsClearsOnlyUnsupportedP2pRoutes(
        ReceptionProvider storedWeatherProvider, ReceptionProvider expectedWeatherProvider)
    {
        string path = Path.Combine(_directory, "legacy-p2p-routes.json");
        var store = new JsonSettingsStore(path, new UiLogBuffer());
        AppSettings defaults = AppSettings.CreateDefault();
        var routing = defaults.Provider.Routing with
        {
            Weather = storedWeatherProvider,
            Volcano = ReceptionProvider.P2pQuake,
            NankaiTrough = ReceptionProvider.P2pQuake,
        };
        AppSettings stored = defaults with
        {
            Provider = defaults.Provider with { Routing = routing, ReceptionProvider = routing.GetCompatibilityProvider() },
        };
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(stored, CamelCaseJson));

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(routing with
        {
            Weather = expectedWeatherProvider,
            Volcano = ReceptionProvider.Disabled,
            NankaiTrough = ReceptionProvider.Disabled,
        }, actual.Provider.Routing);
        Assert.AreEqual(actual.Provider.Routing.GetCompatibilityProvider(), actual.Provider.ReceptionProvider);
    }

    [TestMethod]
    public void SchemaTwentyFiveMigrationPreservesLegacyForecastContract()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings legacy = defaults with
        {
            SchemaVersion = 25,
            Provider = defaults.Provider with
            {
                DmdataEewContractType = DmdataEewContractType.Warning,
            },
        };

        AppSettings actual = JsonSettingsStore.NormalizeDocument(legacy);

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(DmdataEewContractType.Forecast,
            actual.Provider.DmdataEewContractType);
    }

    [TestMethod]
    public async Task SchemaThreeSettingsGainSafeNiiHistoryDefaults()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "settings.json");
        var store = new JsonSettingsStore(path, logs);
        AppSettings legacy = AppSettings.CreateDefault() with { SchemaVersion = 3 };
        await File.WriteAllTextAsync(
            path,
            System.Text.Json.JsonSerializer.Serialize(legacy, CamelCaseJson));
        JsonNode document = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        document["history"]!.AsObject().Remove("niiDate");
        document["history"]!.AsObject().Remove("niiContent");
        await File.WriteAllTextAsync(path, document.ToJsonString());

        AppSettings actual = await store.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.AreEqual(DateOnly.FromDateTime(DateTime.Today), actual.History.NiiDate);
        Assert.AreEqual(NiiHistoryContent.QuakeAndTsunami, actual.History.NiiContent);
        Assert.AreEqual(string.Empty, actual.History.NiiReportUrl);
        Assert.AreEqual(string.Empty, actual.History.LocalXmlFilePath);
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "SettingsMigrated"));
    }

    [TestMethod]
    public async Task InvalidStateIsMovedAsideAndEmptyStateIsLoadedWithWarning()
    {
        var logs = new UiLogBuffer();
        string path = Path.Combine(_directory, "state.json");
        await File.WriteAllTextAsync(path, "{ invalid json");
        var store = new JsonDisplayStateStore(path, logs);

        DisplayStateDocument actual = await store.LoadAsync();

        Assert.AreEqual(DisplayStateDocument.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.IsNull(actual.Current);
        Assert.IsFalse(File.Exists(path));
        Assert.HasCount(1, Directory.GetFiles(_directory, "state.corrupt-*.json"));
        Assert.IsTrue(logs.GetSnapshot().Any(entry => entry.EventName == "StateRecovered"));
    }

    [TestMethod]
    public async Task DiagnosticsZipRedactsCredentialsQueriesAndLogUrls()
    {
        string path = Path.Combine(_directory, "diagnostics.zip");
        AppSettings settings = AppSettings.CreateDefault() with
        {
            Provider = new ProviderSettings(
                ProviderMode.Custom,
                "wss://alice:open-sesame@example.invalid/ws?token=top-secret&room=1",
                "https://example.invalid/api?apikey=top-secret"),
        };
        var snapshot = new DiagnosticsSnapshot(
            DiagnosticsSnapshot.CurrentSchemaVersion,
            DateTimeOffset.UtcNow,
            "1.0.0",
            Environment.Version.ToString(),
            Environment.OSVersion.VersionString,
            "Stopped",
            null,
            0,
            "停止中",
            0,
            "EewInitial",
            "Completed",
            DateTimeOffset.UtcNow,
            settings,
            [new AppLogEntry(
                DateTimeOffset.UtcNow,
                AppLogLevel.Warning,
                "CustomUrl",
                "Failed wss://alice:open-sesame@example.invalid/ws?token=top-secret")]);
        var writer = new ZipDiagnosticsBundleWriter();

        await writer.WriteAsync(path, snapshot);

        using ZipArchive archive = ZipFile.OpenRead(path);
        Assert.AreEqual(7, archive.Entries.Count);
        string contents = string.Join("\n", archive.Entries.Select(ReadEntry));
        Assert.DoesNotContain("open-sesame", contents);
        Assert.DoesNotContain("top-secret", contents);
        Assert.Contains("redacted", contents);
        Assert.Contains("lastObsAudioCue", contents);
        Assert.Contains("EewInitial", contents);
        Assert.Contains("lastObsAudioPlaybackResult", contents);
        Assert.Contains("Completed", contents);
        Assert.Contains("settings.redacted.json", string.Join(',', archive.Entries.Select(e => e.Name)));
        Assert.Contains("operations/provider-connections.json", string.Join(',', archive.Entries.Select(e => e.FullName)));
    }

    [TestMethod]
    public async Task FileLogSanitizesUrlCredentialsAndCompleteQuery()
    {
        string logDirectory = Path.Combine(_directory, "logs");
        using var writer = new FileAppLogWriter(logDirectory);
        await writer.WriteAsync(new AppLogEntry(
            DateTimeOffset.UtcNow,
            AppLogLevel.Error,
            "ConnectionFailed",
            "wss://user:password@example.invalid/ws?token=secret&value=1"));

        string contents = await File.ReadAllTextAsync(Directory.GetFiles(logDirectory, "*.log")[0]);
        string fileName = Path.GetFileName(Directory.GetFiles(logDirectory, "*.log")[0]);

        Assert.StartsWith("CDI-Telopper-", fileName);
        Assert.DoesNotContain("password", contents);
        Assert.DoesNotContain("token=secret", contents);
        Assert.Contains("redacted", contents);
    }

    [TestMethod]
    public async Task FileLogPreservesExceptionStackAndSanitizesUrls()
    {
        string logDirectory = Path.Combine(_directory, "exception-logs");
        using var writer = new FileAppLogWriter(logDirectory);
        Exception exception;
        try
        {
            ThrowLoggedException();
            throw new InvalidOperationException("The test exception was not thrown.");
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        await writer.WriteAsync(new AppLogEntry(
            DateTimeOffset.UtcNow,
            AppLogLevel.Critical,
            "UiUnhandledException",
            "The first UI failure was captured.",
            exception));

        string contents = await File.ReadAllTextAsync(Directory.GetFiles(logDirectory, "*.log")[0]);

        Assert.Contains("ThrowLoggedException", contents);
        Assert.DoesNotContain("top-secret", contents);
        Assert.Contains("redacted", contents);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ThrowLoggedException() =>
        throw new InvalidOperationException(
            "Failure at https://example.invalid/fault?token=top-secret");

    private static string ReadEntry(ZipArchiveEntry entry)
    {
        using Stream stream = entry.Open();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
