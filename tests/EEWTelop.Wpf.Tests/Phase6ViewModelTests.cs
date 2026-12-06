using System.Runtime.CompilerServices;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using EEWTelop.Application.Abstractions;
using EEWTelop.Application.Audio;
using EEWTelop.Application.Configuration;
using EEWTelop.Application.Coordination;
using EEWTelop.Application.Display;
using EEWTelop.Application.Events;
using EEWTelop.Application.History;
using EEWTelop.Application.Logging;
using EEWTelop.Application.Operations;
using EEWTelop.Application.Testing;
using EEWTelop.Domain.Events;
using EEWTelop.Infrastructure.Axis.Security;
using EEWTelop.Infrastructure.Dmdata.Normalization;
using EEWTelop.Infrastructure.Dmdata.Security;
using EEWTelop.Infrastructure.Operations;
using EEWTelop.Infrastructure.P2P.Configuration;
using EEWTelop.Infrastructure.Settings;
using EEWTelop.Wpf.Bootstrap;
using EEWTelop.Wpf.Obs;
using EEWTelop.Wpf.Services;
using EEWTelop.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EEWTelop.Wpf.Tests;

[TestClass]
public sealed partial class Phase6ViewModelTests
{
    private static readonly string[] EmbeddedClientWeatherScopes =
        ["socket.start", "socket.close", "telegram.get.weather"];

    private static readonly string[] TrayReceptionStates =
    [
        "CDI-Telopper｜受信状態 接続中…",
        "CDI-Telopper｜受信状態 接続済み",
        "CDI-Telopper｜受信状態 再接続待機中",
        "CDI-Telopper｜受信状態 要確認",
        "CDI-Telopper｜受信状態 切断中（手動）",
    ];

    [TestMethod]
    public async Task HiddenContinuationStillUpdatesAnnouncementBaselineWithoutEvaluatingAudio()
    {
        var clock = new FakeClock();
        var weather = new WeatherWarningEvent(EventId.Create("audio-observer-weather"), "test", clock.UtcNow,
            clock.UtcNow, "audio-observer-weather", SourceMode.Production,
            new IssueInfo("気象台", clock.UtcNow, "VPWW56", CorrectionType.None), "継続",
            [new WeatherWarningItem("東京都", "130000", "大雨特別警報", "02",
                WeatherWarningLevel.SpecialWarning, "継続", true)], false);
        var policy = new ObservingAudioPolicy();
        AppServices services = CreateServices(ProviderConnectionState.Stopped, suppliedClock: clock,
            suppliedNormalizer: new StubNormalizer(weather), audioPolicy: policy);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        await services.ReceptionService.ProcessAsync(new RawProviderMessage("test", "{}", SourceMode.Production, clock.UtcNow));
        Assert.AreSame(weather, policy.LastObserved);
        Assert.AreEqual(0, policy.EvaluateCount);
    }

    [TestMethod]
    public async Task AutomaticRedisplayDoesNotEvaluateAudioInNewAnnouncementModes()
    {
        var policy = new ObservingAudioPolicy();
        AppServices services = CreateServices(ProviderConnectionState.Stopped, audioPolicy: policy);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        QuakeEvent quake = CreateHistoryQuake();
        AudioSettings audio = services.InitialSettings.Audio with { QuakeAnnouncementMode = AudioAnnouncementMode.FirstAnnouncementOnly };
        viewModel.PlayEventAudio(quake, audio, isRepeatedDisplay: true);
        Assert.AreEqual(0, policy.EvaluateCount);
        viewModel.PlayEventAudio(quake, audio);
        Assert.AreEqual(1, policy.EvaluateCount);
        viewModel.PlayEventAudio(quake, audio with { QuakeAnnouncementMode = AudioAnnouncementMode.Legacy }, isRepeatedDisplay: true);
        Assert.AreEqual(2, policy.EvaluateCount);
    }

    private sealed class ObservingAudioPolicy : IAudioPolicy
    {
        public DisasterEvent? LastObserved { get; private set; }
        public int EvaluateCount { get; private set; }
        public void Observe(DisasterEvent disasterEvent) => LastObserved = disasterEvent;
        public AudioDecision Evaluate(DisasterEvent disasterEvent, AudioSettings settings)
        {
            EvaluateCount++;
            return new AudioDecision(false, null, string.Empty, "silent test policy");
        }
    }

    [TestMethod]
    public void DistributionSettingsExposeEnabledProvidersAndSupportedPresentationOptions()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults);

        var expectedProviders = new List<ReceptionProvider> { ReceptionProvider.P2pQuake };
        if (BuildFeatures.DmdataProviderEnabled)
        {
            expectedProviders.Add(ReceptionProvider.Dmdata);
            Assert.AreEqual("Project DM-D.S.S", editor.EewAndQuakeProviderOptions
                .Single(option => option.Value == ReceptionProvider.Dmdata).Label);
        }
        if (BuildFeatures.AxisProviderEnabled)
        {
            expectedProviders.Add(ReceptionProvider.Axis);
        }
        expectedProviders.Add(ReceptionProvider.Disabled);
        expectedProviders.Add(ReceptionProvider.Wolfx);
        if (BuildFeatures.DmdataProviderEnabled) expectedProviders.Add(ReceptionProvider.JmaXml);
        if (BuildFeatures.YditsProviderEnabled)
        {
            expectedProviders.Add(ReceptionProvider.Ydits);
            expectedProviders.Add(ReceptionProvider.YditsTest);
        }
        Assert.IsFalse(editor.EewAndQuakeProviderOptions.Any(option => option.Value == ReceptionProvider.JmaXml));
        Assert.AreEqual(BuildFeatures.DmdataProviderEnabled,
            editor.EarthquakeProviderOptions.Any(option => option.Value == ReceptionProvider.JmaXml));
        CollectionAssert.AreEqual(expectedProviders, editor.ReceptionProviders.ToArray());
        Assert.IsTrue(editor.EewAndQuakeProviderOptions.Any(option =>
            option.Value == ReceptionProvider.Wolfx));
        Assert.IsTrue(editor.TsunamiProviderOptions.Any(option =>
            option.Value == ReceptionProvider.Wolfx));
        Assert.IsTrue(editor.SpecialEarthquakeProviderOptions.Any(option =>
            option.Value == ReceptionProvider.Wolfx));
        Assert.IsFalse(editor.CommercialProviderOptions.Any(option =>
            option.Value == ReceptionProvider.Wolfx));
        Assert.IsFalse(editor.IsWolfxQuakeProvider);
        editor.QuakeProvider = ReceptionProvider.Wolfx;
        Assert.IsTrue(editor.IsWolfxQuakeProvider);
        editor.TsunamiProvider = ReceptionProvider.Wolfx;
        editor.NankaiTroughProvider = ReceptionProvider.Wolfx;
        ProviderRoutingSettings savedRouting = JsonSettingsStore.NormalizeDocument(editor.ToSettings(defaults)).Provider.Routing;
        Assert.AreEqual(ReceptionProvider.Wolfx, savedRouting.Tsunami);
        Assert.AreEqual(ReceptionProvider.Wolfx, savedRouting.NankaiTrough);
        CollectionAssert.AreEqual(
            new[] { BackgroundMode.Transparent },
            editor.BackgroundModes.ToArray());
        Assert.HasCount(1, editor.ObsAudioMonitoringModes);
        Assert.AreEqual(
            ObsAudioMonitoringMode.Off,
            editor.ObsAudioMonitoringModes[0].Value);
        HistoryApi[] expectedHistorySources = !BuildFeatures.DmdataProviderEnabled
            ? []
            : BuildFeatures.ExtendedFeaturesEnabled
                ? [HistoryApi.NiiJmaXml, HistoryApi.LocalJmaXml, HistoryApi.JmaXml]
                : [HistoryApi.JmaXml];
        CollectionAssert.AreEqual(expectedHistorySources, editor.HistoryApis.Select(option => option.Value).ToArray());
        Assert.IsTrue(editor.NiiHistoryContents.Any(option =>
            option.Value == NiiHistoryContent.WeatherWarningsOnly));
        Assert.IsTrue(editor.NiiHistoryContents.Any(option =>
            option.Value == NiiHistoryContent.AllSupported));
        NiiHistoryContent[] individualWeatherContents =
        [
            NiiHistoryContent.WeatherRain,
            NiiHistoryContent.WeatherLandslide,
            NiiHistoryContent.WeatherStormSurge,
            NiiHistoryContent.WeatherStorm,
            NiiHistoryContent.WeatherWave,
            NiiHistoryContent.WeatherHeavySnow,
            NiiHistoryContent.WeatherOtherAdvisories,
        ];
        Assert.IsTrue(individualWeatherContents.All(value =>
            editor.NiiHistoryContents.Any(option => option.Value == value)));
    }

    [TestMethod]
    public void ProviderRoutingOverridesStaleDmdataSubscriptionFlags()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings configured = defaults with
        {
            Provider = defaults.Provider with
            {
                DmdataReceiveEewWarnings = true,
                DmdataReceiveEarthquakeTelegrams = true,
                DmdataReceiveWeatherWarnings = true,
                DmdataReceiveVolcanoTelegrams = true,
                DmdataUseLegacyWeatherWarningTelegrams = true,
            },
        };
        var editor = new SettingsEditorViewModel(configured);

        AppSettings saved = editor.ToSettings(configured);

        Assert.IsFalse(saved.Provider.DmdataReceiveEewWarnings);
        Assert.IsFalse(saved.Provider.DmdataReceiveEarthquakeTelegrams);
        Assert.IsFalse(saved.Provider.DmdataReceiveWeatherWarnings);
        Assert.IsFalse(saved.Provider.DmdataReceiveVolcanoTelegrams);
        Assert.IsFalse(saved.Provider.DmdataUseLegacyWeatherWarningTelegrams);
    }

    [TestMethod]
    public void DmdataCredentialIsProtectedForCurrentWindowsUserWhenSettingsAreSaved()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults)
        {
            DmdataCredential = "direct-api-key",
        };

        AppSettings saved = editor.ToSettings(defaults);

        Assert.AreNotEqual("direct-api-key", saved.Provider.DmdataProtectedCredential);
        Assert.AreEqual(
            "direct-api-key",
            DmdataCredentialProtector.Unprotect(saved.Provider.DmdataProtectedCredential));
        Assert.AreEqual(string.Empty, saved.Provider.DmdataCredentialEnvironmentVariable);
    }

    [TestMethod]
    public void DmdataOAuthCredentialIsNotExposedOrReinterpretedAsAnApiKey()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings legacy = defaults with
        {
            Provider = defaults.Provider with
            {
                DmdataAuthenticationMode = DmdataAuthenticationMode.OAuthAccessToken,
                DmdataProtectedCredential = DmdataCredentialProtector.Protect("legacy-oauth-token"),
            },
        };

        var editor = new SettingsEditorViewModel(legacy);
        AppSettings saved = editor.ToSettings(legacy);

        CollectionAssert.AreEqual(
            new[] { DmdataAuthenticationMode.ApiKey, DmdataAuthenticationMode.OAuthAccessToken },
            editor.DmdataAuthenticationModes.ToArray());
        Assert.AreEqual(string.Empty, editor.DmdataCredential);
        Assert.AreEqual(DmdataAuthenticationMode.OAuthAccessToken, saved.Provider.DmdataAuthenticationMode);
        Assert.AreEqual(string.Empty, saved.Provider.DmdataProtectedCredential);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DmdataOAuthAuthorizationUsesSelectedCategoriesAndKeepsTokensOutOfSettings(bool includeContracts)
    {
        AppSettings settings = AppSettings.CreateDefault();
        var oauth = new FakeDmdataOAuthService();
        await using var viewModel = new ControlWindowViewModel(
            CreateServices(ProviderConnectionState.Stopped, dmdataOAuthService: oauth), settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        viewModel.Settings.DmdataAuthenticationMode = DmdataAuthenticationMode.OAuthAccessToken;
        viewModel.Settings.DmdataOAuthClientId = "CId.client";
        viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
        bool browserOpened = false;
        await viewModel.AuthorizeDmdataOAuthAsync(_ => browserOpened = true, includeContractList: includeContracts);
        Assert.IsTrue(browserOpened);
        Assert.AreEqual("CId.client", oauth.ClientId);
        CollectionAssert.Contains(oauth.Scopes.ToArray(), "telegram.get.weather");
        CollectionAssert.DoesNotContain(oauth.Scopes.ToArray(), "eew.get.warning");
        Assert.AreEqual(includeContracts, oauth.Scopes.Contains("contract.list", StringComparer.Ordinal));
        await viewModel.SaveSettingsAsync();
        AppSettings saved = viewModel.Settings.ToSettings(settings);
        Assert.AreEqual(DmdataAuthenticationMode.OAuthAccessToken, saved.Provider.DmdataAuthenticationMode);
        Assert.AreEqual("CId.client", saved.Provider.DmdataOAuthClientId);
        Assert.AreEqual(string.Empty, saved.Provider.DmdataProtectedCredential);
        await viewModel.RevokeDmdataOAuthAsync();
        Assert.IsTrue(oauth.Revoked);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t ")]
    public void EmptyOAuthClientIdIsRestoredAndSavedAsEmbeddedClient(string? clientId)
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings legacy = defaults with
        { Provider = defaults.Provider with { DmdataOAuthClientId = clientId! } };
        var editor = new SettingsEditorViewModel(legacy);
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, editor.DmdataOAuthClientId);
        editor.DmdataOAuthClientId = string.Empty;
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, editor.ToSettings(legacy).Provider.DmdataOAuthClientId);
    }

    [TestMethod]
    public async Task PreviousCommonOAuthSessionPromptsAndUsesTheCurrentClientForAuthorization()
    {
        const string previousClientId = "CId.uzdSVBCQXiQ0uNIyB5sPXhHxXV0P34wSqbZpImi5SemD";
        AppSettings defaults = AppSettings.CreateDefault();
        ProviderRoutingSettings routing = defaults.Provider.Routing with { Eew = ReceptionProvider.Dmdata };
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with
            {
                Routing = routing,
                ReceptionProvider = routing.GetCompatibilityProvider(),
                DmdataAuthenticationMode = DmdataAuthenticationMode.OAuthAccessToken,
                DmdataOAuthClientId = previousClientId,
            },
        };
        var oauth = new FakeDmdataOAuthService
        {
            Session = new DmdataOAuthSessionInfo(previousClientId, "socket.start socket.close eew.get.warning",
                DateTimeOffset.UnixEpoch),
        };
        AppServices services = CreateServices(ProviderConnectionState.Stopped, suppliedSettings: settings,
            dmdataOAuthService: oauth);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());

        StringAssert.Contains(viewModel.DmdataOAuthStatusText, "再認証");
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, viewModel.Settings.DmdataOAuthClientId);
        bool browserOpened = false;
        await viewModel.AuthorizeDmdataOAuthAsync(_ => browserOpened = true);
        Assert.IsTrue(browserOpened);
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, oauth.ClientId);
        await viewModel.SaveSettingsAsync();
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, (await services.SettingsStore.LoadAsync()).Provider.DmdataOAuthClientId);
    }

    [TestMethod]
    public void ResetReceptionSettingsRestoresEmbeddedOAuthClientId()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults) { DmdataOAuthClientId = "CId.custom" };
        Assert.AreEqual("CId.custom", editor.ToSettings(defaults).Provider.DmdataOAuthClientId);
        editor.ResetReceptionSettings();
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, editor.DmdataOAuthClientId);
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, editor.ToSettings(defaults).Provider.DmdataOAuthClientId);
    }

    [TestMethod]
    public void TelegramPageDurationEditorLoadsRoundsInheritsAndResets()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Display = defaults.Display with
            {
                PageDurationSeconds = 4.5,
                TelegramPageDurationSeconds = new() { ["VXSE51"] = 2.5, ["VXSE53"] = 8 },
            },
        };
        var editor = new SettingsEditorViewModel(settings);
        var scalePrompt = editor.TelegramPageDurations.Single(row => row.Key == "VXSE51");
        var detailedQuake = editor.TelegramPageDurations.Single(row => row.Key == "VXSE53");
        Assert.AreEqual(2.5, scalePrompt.Seconds);
        Assert.AreEqual(8.0, detailedQuake.Seconds);

        scalePrompt.Seconds = 0;
        detailedQuake.Seconds = 6.25;
        DisplaySettings updated = editor.ToSettings(settings).Display;
        Assert.AreEqual(4.5, updated.PageDurationSeconds);
        Assert.HasCount(1, updated.TelegramPageDurationSeconds);
        Assert.AreEqual(6.5, updated.TelegramPageDurationSeconds["VXSE53"]);

        editor.ResetDisplaySettings();
        Assert.AreEqual(0.0, detailedQuake.Seconds);
        Assert.IsEmpty(editor.ToSettings(settings).Display.TelegramPageDurationSeconds);
    }

    [TestMethod]
    public async Task OAuthAuthorizationWorksWithoutEnteringAClientId()
    {
        AppSettings settings = AppSettings.CreateDefault();
        var oauth = new FakeDmdataOAuthService();
        await using var viewModel = new ControlWindowViewModel(
            CreateServices(ProviderConnectionState.Stopped, dmdataOAuthService: oauth), settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        viewModel.Settings.DmdataAuthenticationMode = DmdataAuthenticationMode.OAuthAccessToken;
        viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
        bool browserOpened = false;
        await viewModel.AuthorizeDmdataOAuthAsync(_ => browserOpened = true);
        Assert.IsTrue(browserOpened);
        Assert.AreEqual(DmdataOAuthDefaults.ClientId, oauth.ClientId);
        CollectionAssert.AreEqual(
            EmbeddedClientWeatherScopes, oauth.Scopes.ToArray());
        Assert.AreEqual(string.Empty, viewModel.Settings.ToSettings(settings).Provider.DmdataProtectedCredential);
    }

    [TestMethod]
    public async Task DmdataOAuthWaitingCanBeCancelledAndBlocksConnect()
    {
        AppSettings settings = AppSettings.CreateDefault();
        var oauth = new FakeDmdataOAuthService { WaitForCancellation = true };
        await using var viewModel = new ControlWindowViewModel(
            CreateServices(ProviderConnectionState.Stopped, dmdataOAuthService: oauth), settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        viewModel.Settings.DmdataOAuthClientId = "CId.client";
        viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
        Task pending = viewModel.AuthorizeDmdataOAuthAsync(static _ => { });
        Assert.IsTrue(viewModel.IsDmdataOAuthBusy);
        Assert.IsFalse(viewModel.ConnectCommand.CanExecute(null));
        viewModel.CancelDmdataOAuth();
        await pending;
        Assert.IsFalse(viewModel.IsDmdataOAuthBusy);
        Assert.IsTrue(viewModel.ConnectCommand.CanExecute(null));
    }

    [TestMethod]
    [DataRow(nameof(SettingsEditorViewModel.DmdataCredential))]
    [DataRow(nameof(SettingsEditorViewModel.DmdataAuthenticationMode))]
    [DataRow(nameof(SettingsEditorViewModel.DmdataOAuthClientId))]
    [DataRow(nameof(SettingsEditorViewModel.DmdataApiBaseUrl))]
    public async Task DmdataAuthenticationChangesDiscardPendingContractInformation(string propertyName)
    {
        var completion = new TaskCompletionSource<DmdataContractSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var contracts = new FakeDmdataContractService(_ => completion.Task);
        AppSettings settings = AppSettings.CreateDefault();
        await using var viewModel = new ControlWindowViewModel(
            CreateServices(ProviderConnectionState.Stopped, dmdataContractService: contracts), settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        Task pending = viewModel.DmdataContracts.RefreshAsync();
        switch (propertyName)
        {
            case nameof(SettingsEditorViewModel.DmdataCredential): viewModel.Settings.DmdataCredential = "new-test-key"; break;
            case nameof(SettingsEditorViewModel.DmdataAuthenticationMode): viewModel.Settings.DmdataAuthenticationMode = DmdataAuthenticationMode.OAuthAccessToken; break;
            case nameof(SettingsEditorViewModel.DmdataOAuthClientId): viewModel.Settings.DmdataOAuthClientId = "CId.new-client"; break;
            case nameof(SettingsEditorViewModel.DmdataApiBaseUrl): viewModel.Settings.DmdataApiBaseUrl = "https://example.invalid/v2"; break;
            default: Assert.Fail("Unknown test property"); break;
        }
        completion.SetResult(new DmdataContractSnapshot(
            [new("92", 1, "地震・津波関連", "telegram.earthquake", 15, 350, null, true, 1)], DateTimeOffset.UtcNow));
        await pending;
        Assert.AreEqual(0, viewModel.DmdataContracts.Items.Count);
        Assert.AreEqual(string.Empty, viewModel.DmdataContracts.RetrievedAtText);
        StringAssert.Contains(viewModel.DmdataContracts.StatusText, "認証設定が変更");
        Assert.AreEqual(1, contracts.Calls);
    }

    [TestMethod]
    public async Task ContractRetrievalAndOAuthAuthorizationDoNotOverlap()
    {
        var completion = new TaskCompletionSource<DmdataContractSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var contracts = new FakeDmdataContractService(_ => completion.Task);
        var oauth = new FakeDmdataOAuthService { WaitForCancellation = true };
        AppSettings settings = AppSettings.CreateDefault();
        await using var viewModel = new ControlWindowViewModel(
            CreateServices(ProviderConnectionState.Stopped, dmdataOAuthService: oauth, dmdataContractService: contracts), settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        viewModel.Settings.DmdataAuthenticationMode = DmdataAuthenticationMode.OAuthAccessToken;
        viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
        Task retrieval = viewModel.DmdataContracts.RefreshAsync();
        Assert.IsFalse(viewModel.CanManageDmdataOAuth);
        await viewModel.AuthorizeDmdataOAuthAsync(_ => Assert.Fail("Unexpected browser launch"), includeContractList: true);
        await viewModel.RevokeDmdataOAuthAsync();
        Assert.IsFalse(oauth.Revoked);
        completion.SetResult(new DmdataContractSnapshot([], DateTimeOffset.UtcNow));
        await retrieval;
        Assert.IsTrue(viewModel.CanManageDmdataOAuth);

        Task authorization = viewModel.AuthorizeDmdataOAuthAsync(static _ => { }, includeContractList: true);
        Assert.IsFalse(viewModel.DmdataContracts.CanRefresh);
        await viewModel.DmdataContracts.RefreshAsync();
        Assert.AreEqual(1, contracts.Calls);
        viewModel.CancelDmdataOAuth();
        await authorization;
        Assert.IsTrue(viewModel.DmdataContracts.CanRefresh);
    }

    [TestMethod]
    public async Task ContractRetrievalDoesNotChangeActiveReceptionOrRequestOAuthAuthorization()
    {
        var contracts = new FakeDmdataContractService(_ => Task.FromResult(new DmdataContractSnapshot([], DateTimeOffset.UtcNow)));
        var oauth = new FakeDmdataOAuthService();
        AppSettings settings = AppSettings.CreateDefault();
        await using var viewModel = new ControlWindowViewModel(
            CreateServices(ProviderConnectionState.Connected, dmdataOAuthService: oauth, dmdataContractService: contracts), settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        Assert.IsTrue(viewModel.DmdataContracts.CanRefresh);
        await viewModel.DmdataContracts.RefreshAsync();
        Assert.AreEqual(1, contracts.Calls);
        Assert.AreEqual(ProviderConnectionState.Connected, viewModel.ConnectionState);
        Assert.AreEqual(string.Empty, oauth.ClientId);
        Assert.IsFalse(oauth.Revoked);
    }

    [TestMethod]
    public async Task ProfileReplacementClearsContractsAndTracksOnlyTheNewSettingsEditor()
    {
        string directory = Path.Combine(Path.GetTempPath(), "qt-contract-profile-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonSettingsProfileStore(directory);
            AppSettings settings = AppSettings.CreateDefault();
            await store.SaveAsync("contract-test", settings, "test");
            var contracts = new FakeDmdataContractService(_ => Task.FromResult(new DmdataContractSnapshot(
                [new("92", 1, "地震・津波関連", "telegram.earthquake", 15, 350, null, true, 1)], DateTimeOffset.UtcNow)));
            await using var viewModel = new ControlWindowViewModel(
                CreateServices(ProviderConnectionState.Stopped, dmdataContractService: contracts, profileStore: store), settings,
                new FakeConfirmationService(), new ImmediateUiDispatcher());
            SettingsEditorViewModel oldEditor = viewModel.Settings;
            await viewModel.DmdataContracts.RefreshAsync();
            Assert.AreEqual(1, viewModel.DmdataContracts.Items.Count);
            viewModel.SelectedProfileName = "contract-test";
            viewModel.ApplyProfileCommand.Execute(null);
            await WaitUntilAsync(() => viewModel.OperationalStatusText.StartsWith("プロファイルを適用しました", StringComparison.Ordinal));
            Assert.AreNotSame(oldEditor, viewModel.Settings);
            Assert.AreEqual(0, viewModel.DmdataContracts.Items.Count);
            await viewModel.DmdataContracts.RefreshAsync();
            oldEditor.DmdataOAuthClientId = "CId.old-editor";
            Assert.AreEqual(1, viewModel.DmdataContracts.Items.Count);
            viewModel.Settings.DmdataOAuthClientId = "CId.new-editor";
            Assert.AreEqual(0, viewModel.DmdataContracts.Items.Count);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task OAuthAuthorizationBlocksProfileReplacement()
    {
        string directory = Path.Combine(Path.GetTempPath(), "qt-oauth-profile-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonSettingsProfileStore(directory);
            AppSettings settings = AppSettings.CreateDefault();
            await store.SaveAsync("oauth-test", settings, "test");
            var oauth = new FakeDmdataOAuthService { WaitForCancellation = true };
            await using var viewModel = new ControlWindowViewModel(
                CreateServices(ProviderConnectionState.Stopped, dmdataOAuthService: oauth, profileStore: store), settings,
                new FakeConfirmationService(), new ImmediateUiDispatcher());
            viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
            viewModel.SelectedProfileName = "oauth-test";
            SettingsEditorViewModel editor = viewModel.Settings;
            Task authorization = viewModel.AuthorizeDmdataOAuthAsync(static _ => { });
            Assert.IsTrue(viewModel.IsDmdataOAuthBusy);
            Assert.IsFalse(viewModel.ApplyProfileCommand.CanExecute(null));
            // A direct command call must obey the guard as well as the disabled UI.
            viewModel.ApplyProfileCommand.Execute(null);
            Assert.AreSame(editor, viewModel.Settings);
            Assert.IsFalse(viewModel.OperationalStatusText.StartsWith("プロファイルを適用しました", StringComparison.Ordinal));
            viewModel.CancelDmdataOAuth();
            await authorization;
            Assert.IsTrue(viewModel.ApplyProfileCommand.CanExecute(null));
            viewModel.ApplyProfileCommand.Execute(null);
            await WaitUntilAsync(() => viewModel.OperationalStatusText.StartsWith("プロファイルを適用しました", StringComparison.Ordinal));
            Assert.AreNotSame(editor, viewModel.Settings);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task OAuthStartedWhileProfileLoadsBlocksThePendingReplacement()
    {
        AppSettings settings = AppSettings.CreateDefault();
        var store = new DelayedSettingsProfileStore();
        var oauth = new FakeDmdataOAuthService { WaitForCancellation = true };
        var dispatcher = new SignalingUiDispatcher();
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            suppliedSettings: settings, dmdataOAuthService: oauth, profileStore: store);
        await using var viewModel = new ControlWindowViewModel(
            services, settings, new FakeConfirmationService(), dispatcher);
        viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
        viewModel.SelectedProfileName = "delayed-profile";
        SettingsEditorViewModel editor = viewModel.Settings;
        int replacements = 0;
        viewModel.SettingsEditorChanged += (_, _) => replacements++;

        viewModel.ApplyProfileCommand.Execute(null);
        await store.LoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(viewModel.ApplyProfileCommand.CanExecute(null));
        Task authorization = viewModel.AuthorizeDmdataOAuthAsync(static _ => { });
        try
        {
            Assert.IsTrue(viewModel.IsDmdataOAuthBusy);
            Task profileUiCompleted = dispatcher.CaptureNextSynchronousInvocation();
            store.LoadCompletion.SetResult(new SettingsProfileDocument(
                SettingsProfileDocument.CurrentSchemaVersion, "delayed-profile", DateTimeOffset.UtcNow,
                "test", settings with { Display = settings.Display with { PageDurationSeconds = 9 } }));
            // Wait for the post-load UI guard, not an arbitrary delay or the disabled command.
            await profileUiCompleted.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.AreSame(editor, viewModel.Settings);
            Assert.AreEqual(0, replacements);
            Assert.IsTrue(viewModel.IsDmdataOAuthBusy);
            Assert.IsFalse(viewModel.OperationalStatusText.StartsWith("プロファイルを適用しました", StringComparison.Ordinal));
            Assert.AreEqual(settings, await services.SettingsStore.LoadAsync());
        }
        finally
        {
            viewModel.CancelDmdataOAuth();
            await authorization;
        }
    }

    private sealed class DelayedSettingsProfileStore : ISettingsProfileStore
    {
        public TaskCompletionSource<bool> LoadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<SettingsProfileDocument> LoadCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> List() => ["delayed-profile"];
        public Task<SettingsProfileDocument> LoadAsync(string name, AppSettings currentSettings,
            CancellationToken cancellationToken = default)
        {
            LoadStarted.TrySetResult(true);
            return LoadCompletion.Task;
        }
        public Task SaveAsync(string name, AppSettings settings, string applicationVersion,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string name, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ExportAsync(string name, string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SettingsProfileDocument> ImportAsync(string path, AppSettings currentSettings,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class SignalingUiDispatcher : IUiDispatcher
    {
        private TaskCompletionSource<bool>? _nextSynchronousInvocation;
        public Task<bool> CaptureNextSynchronousInvocation()
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _nextSynchronousInvocation, completion);
            return completion.Task;
        }
        public void Invoke(Action action)
        {
            action();
            Interlocked.Exchange(ref _nextSynchronousInvocation, null)?.TrySetResult(true);
        }
        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            action();
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDmdataContractService(Func<CancellationToken, Task<DmdataContractSnapshot>> response) : IDmdataContractService
    {
        public int Calls { get; private set; }
        public Task<DmdataContractSnapshot> GetAsync(ProviderSettings settings, CancellationToken cancellationToken)
        {
            Calls++;
            return response(cancellationToken);
        }
    }

    [TestMethod]
    public async Task FaultedActiveReceptionCanBeStoppedBeforeOAuthReauthorization()
    {
        AppSettings settings = AppSettings.CreateDefault();
        var oauth = new FakeDmdataOAuthService();
        var source = new FaultedActiveConfigurableEventSource();
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            suppliedSettings: settings, suppliedEventSource: source, dmdataOAuthService: oauth);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        viewModel.Settings.WeatherProvider = ReceptionProvider.Dmdata;
        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => source.IsReaderActive && viewModel.ConnectionState == ProviderConnectionState.Faulted);
        Assert.IsFalse(viewModel.CanManageDmdataOAuth);
        Assert.IsFalse(viewModel.ConnectCommand.CanExecute(null));
        Assert.IsTrue(viewModel.DisconnectCommand.CanExecute(null));

        viewModel.DisconnectCommand.Execute(null);
        await WaitUntilAsync(() => !source.IsReaderActive && viewModel.CanManageDmdataOAuth);
        Assert.IsTrue(source.StopCount > 0);
        Assert.IsFalse(viewModel.DisconnectCommand.CanExecute(null));
        bool browserOpened = false;
        await viewModel.AuthorizeDmdataOAuthAsync(_ => browserOpened = true);
        Assert.IsTrue(browserOpened);
    }

    private sealed class FakeDmdataOAuthService : IDmdataOAuthService
    {
        public DmdataOAuthSessionInfo? Session { get; init; }
        public string ClientId { get; private set; } = string.Empty;
        public IReadOnlyList<string> Scopes { get; private set; } = [];
        public bool Revoked { get; private set; }
        public bool WaitForCancellation { get; init; }
        public async Task AuthorizeAsync(string clientId, IReadOnlyList<string> scopes,
            Action<Uri> openBrowser, CancellationToken cancellationToken)
        {
            ClientId = clientId;
            Scopes = scopes;
            openBrowser(new Uri("https://manager.dmdata.jp/account/oauth2/v1/auth"));
            if (WaitForCancellation) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        public Task<string> GetAccessTokenAsync(string clientId, IReadOnlyList<string> scopes,
            CancellationToken cancellationToken, string? rejectedAccessToken = null) => Task.FromResult("test-token");
        public Task RevokeAsync(CancellationToken cancellationToken)
        {
            Revoked = true;
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public void ReceptionResetLeavesDmdataContractCategoriesUnselected()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults);

        editor.ResetReceptionSettings();

        Assert.IsFalse(editor.DmdataReceiveEewWarnings);
        Assert.IsFalse(editor.DmdataReceiveEarthquakeTelegrams);
        Assert.IsFalse(editor.DmdataReceiveWeatherWarnings);
        Assert.IsFalse(editor.DmdataReceiveVolcanoTelegrams);
        Assert.AreEqual(DmdataEewContractType.Warning, editor.DmdataEewContractType);
    }

    [TestMethod]
    public void DmdataEewContractSelectionRoundTripsThroughEditor()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings configured = defaults with
        {
            Provider = defaults.Provider with
            {
                Routing = defaults.Provider.Routing with
                {
                    Eew = ReceptionProvider.Dmdata,
                },
                ReceptionProvider = ReceptionProvider.Dmdata,
                DmdataEewContractType = DmdataEewContractType.Forecast,
            },
        };
        var editor = new SettingsEditorViewModel(configured);

        Assert.AreEqual(DmdataEewContractType.Forecast, editor.DmdataEewContractType);
        editor.DmdataEewContractType = DmdataEewContractType.Warning;

        AppSettings saved = editor.ToSettings(configured);

        Assert.AreEqual(DmdataEewContractType.Warning,
            saved.Provider.DmdataEewContractType);
        Assert.IsTrue(saved.Provider.DmdataReceiveEewWarnings);
    }

    [TestMethod]
    public void SettingsAreClampedAndProductionConfirmationCannotBeDisabled()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults)
        {
            PageDurationSeconds = 30.4,
            LetterSpacingEm = 1,
            LineSpacing = 0.1,
            FontScale = 4,
            Width = 10,
            Height = 10,
            ObsPort = 99999,
            ObsSnapshotIntervalMilliseconds = 1,
            ObsAudioMonitoringMode = ObsAudioMonitoringMode.MonitorAndOutput,
            HistoryLimit = 999,
            HistoryApi = HistoryApi.LocalJmaXml,
            LocalHistoryXmlFilePath = @" C:\test-data\sample.xml ",
            HideQuakeBelowIntensity3 = true,
            HideWeatherContinuationOnly = false,
            EewAutoHideSeconds = 9999,
            ProductionReplayRotationIntervalSeconds = 999,
            ProductionReplayResumeDelaySeconds = -5,
            ProductionReplayTsunamiEnabled = true,
            ProductionReplayTsunamiRepeatCount = 999999,
            ProductionReplayTsunamiAudioEachCycle = true,
            NiiHistoryDate = new DateTime(2010, 1, 1),
            NiiHistoryContent = NiiHistoryContent.TsunamiOnly,
            HistoryRepeat = true,
            OutputScale = 99,
            OutputOffsetX = 9000,
            OutputOffsetY = -9000,
            OutputCropLeft = 1900,
            OutputCropRight = 1900,
        };

        AppSettings result = editor.ToSettings(defaults);

        Assert.AreEqual(30, result.Display.PageDurationSeconds);
        Assert.AreEqual(0, result.Display.LetterSpacingEm);
        Assert.AreEqual(1, result.Display.LineSpacing);
        Assert.AreEqual(1, result.Display.FontScale);
        Assert.AreEqual(defaults.Display.AutoHideSeconds, result.Display.AutoHideSeconds);
        Assert.AreEqual(3600, result.Display.EewAutoHideSeconds);
        Assert.AreEqual(300, result.Display.ProductionReplay.RotationIntervalSeconds);
        Assert.AreEqual(0, result.Display.ProductionReplay.ResumeDelaySeconds);
        Assert.IsTrue(result.Display.ProductionReplay.Tsunami.Enabled);
        Assert.AreEqual(100, result.Display.ProductionReplay.Tsunami.RepeatCount);
        Assert.IsTrue(result.Display.ProductionReplay.Tsunami.AudioOnEachCycle);
        Assert.IsFalse(result.Display.ProductionReplay.Eew.Enabled);
        Assert.AreEqual(320, result.Display.Width);
        Assert.AreEqual(180, result.Display.Height);
        Assert.AreEqual(65535, result.Obs.Port);
        Assert.AreEqual(50, result.Obs.SnapshotIntervalMilliseconds);
        Assert.AreEqual(ObsAudioMonitoringMode.Off, result.Obs.AudioMonitoringMode);
        Assert.AreEqual(100, result.History.Limit);
        Assert.AreEqual(
            BuildFeatures.DmdataProviderEnabled && BuildFeatures.ExtendedFeaturesEnabled
                ? HistoryApi.LocalJmaXml
                : HistoryApi.JmaXml,
            result.History.Api);
        Assert.AreEqual(@"C:\test-data\sample.xml", result.History.LocalXmlFilePath);
        Assert.AreEqual(new DateOnly(2012, 12, 1), result.History.NiiDate);
        Assert.AreEqual(NiiHistoryContent.TsunamiOnly, result.History.NiiContent);
        Assert.IsTrue(result.History.Repeat);
        Assert.AreEqual(OutputTransformSettings.Default, result.Display.OutputTransform);
        Assert.IsTrue(result.Filter.HideQuakeBelowIntensity3);
        Assert.IsFalse(result.Filter.HideWeatherContinuationOnly);
        Assert.IsFalse(result.Audio.EewEnabled);
        Assert.IsFalse(result.Audio.TsunamiEnabled);
        Assert.IsFalse(result.Audio.QuakeEnabled);
        Assert.IsFalse(result.Audio.Muted);
        Assert.IsTrue(result.Audio.TestUsesProductionSound);
        Assert.IsTrue(result.Audio.QuakeScaleCues.Values.All(static cue =>
            !cue.Enabled && string.IsNullOrEmpty(cue.FilePath)));
        Assert.IsTrue(result.Audio.TsunamiGradeCues.Values.All(static cue =>
            !cue.Enabled && string.IsNullOrEmpty(cue.FilePath)));
    }

    [TestMethod]
    public void EditorOpensOldSandboxSettingsWithAutomaticConnectionOff()
    {
        AppSettings legacy = AppSettings.CreateDefault() with
        {
            Provider = new ProviderSettings(
                ProviderMode.Sandbox,
                ProviderOptions.Production.WebSocketUri.AbsoluteUri,
                ProviderOptions.Production.RestBaseUri.AbsoluteUri)
            {
                AutoConnectOnStartup = true,
            },
        };

        var editor = new SettingsEditorViewModel(legacy);

        Assert.IsFalse(editor.AutoConnectOnStartup);
        ProviderSettings saved = editor.ToSettings(legacy).Provider;
        Assert.AreEqual(ProviderMode.Production, saved.Mode);
        Assert.IsFalse(saved.AutoConnectOnStartup);
        Assert.AreEqual(legacy.Provider.Routing, saved.Routing);
    }

    [TestMethod]
    public void UserSelectedAudioSettingsAreSaved()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings configured = defaults with
        {
            Audio = new AudioSettings(
                EewEnabled: true,
                TsunamiEnabled: true,
                TrainingEnabled: false,
                TestUsesProductionSound: true,
                Muted: false,
                QuakeEnabled: true,
                EewInitialEnabled: true,
                EewContinuationEnabled: true,
                EewCancellationEnabled: true,
                QuakeFilePath: "quake.wav",
                TsunamiFilePath: "tsunami.mp3",
                EewInitialFilePath: "initial.wav",
                EewContinuationFilePath: "continue.ogg",
                EewCancellationFilePath: "cancel.wav",
                FileAudioConfigured: true)
            {
                MinimumQuakeScale = JmaScale.FiveUpper,
                MinimumTsunamiGrade = TsunamiGrade.Warning,
                WeatherSpecialWarningEnabled = true,
                WeatherWarningEnabled = true,
                WeatherAdvisoryEnabled = true,
                WeatherDisasterPreventionBulletinEnabled = true,
                WeatherSpecialWarningFilePath = "weather-level5.wav",
                WeatherWarningFilePath = "weather-level4-3.mp3",
                WeatherAdvisoryFilePath = "weather-level2.ogg",
                WeatherDisasterPreventionBulletinFilePath = "weather-bulletin.wav",
                WeatherCoalescingSeconds = 2.75,
                TsunamiAdvisoryEnabled = true,
                TsunamiWarningEnabled = true,
                TsunamiMajorWarningEnabled = true,
                TsunamiAdvisoryFilePath = "tsunami-advisory.wav",
                TsunamiWarningFilePath = "tsunami-warning.wav",
                TsunamiMajorWarningFilePath = "tsunami-major.wav",
            },
        };
        var editor = new SettingsEditorViewModel(configured);

        AppSettings saved = editor.ToSettings(configured);

        Assert.AreEqual(configured.Audio.MinimumQuakeScale, saved.Audio.MinimumQuakeScale);
        Assert.AreEqual(configured.Audio.EewInitialFilePath, saved.Audio.EewInitialFilePath);
        Assert.AreEqual(configured.Audio.WeatherCoalescingSeconds,
            saved.Audio.WeatherCoalescingSeconds);
        Assert.IsTrue(saved.Audio.WeatherDisasterPreventionBulletinEnabled);
        Assert.AreEqual(
            "weather-bulletin.wav",
            saved.Audio.WeatherDisasterPreventionBulletinFilePath);
        Assert.HasCount(9, saved.Audio.QuakeScaleCues);
        Assert.IsFalse(saved.Audio.QuakeScaleCues[JmaScale.Four].Enabled);
        Assert.IsTrue(saved.Audio.QuakeScaleCues[JmaScale.FiveUpper].Enabled);
        Assert.AreEqual("quake.wav",
            saved.Audio.QuakeScaleCues[JmaScale.Seven].FilePath);
        Assert.HasCount(4, saved.Audio.TsunamiGradeCues);
        Assert.IsTrue(saved.Audio.TsunamiGradeCues[TsunamiGrade.Watch].Enabled);
        Assert.AreEqual("tsunami-advisory.wav",
            saved.Audio.TsunamiGradeCues[TsunamiGrade.Watch].FilePath);
    }

    [TestMethod]
    public void WeatherAudioCoalescingSettingDefaultsAndClampsToSupportedRange()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults);

        Assert.AreEqual(
            AudioSettings.DefaultWeatherCoalescingSeconds,
            editor.WeatherAudioCoalescingSeconds);

        editor.WeatherAudioCoalescingSeconds = 9;
        AppSettings maximum = editor.ToSettings(defaults);
        Assert.AreEqual(
            AudioSettings.MaximumWeatherCoalescingSeconds,
            maximum.Audio.WeatherCoalescingSeconds);

        editor.WeatherAudioCoalescingSeconds = -1;
        AppSettings minimum = editor.ToSettings(defaults);
        Assert.AreEqual(0, minimum.Audio.WeatherCoalescingSeconds);
    }

    [TestMethod]
    public void ResetAudioSettingsClearsOnlyTheEditableAudioConfiguration()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings configured = defaults with
        {
            Audio = defaults.Audio with
            {
                Muted = true,
                TestUsesProductionSound = false,
                EewInitialEnabled = true,
                EewInitialFilePath = "eew.wav",
                WeatherSpecialWarningEnabled = true,
                WeatherSpecialWarningFilePath = "weather.wav",
                WeatherDisasterPreventionBulletinEnabled = true,
                WeatherDisasterPreventionBulletinFilePath = "bulletin.wav",
                VolcanoWarningForecastCue = new AudioCueSetting(true, "volcano-warning.wav"),
                VolcanoEruptionFlashCue = new AudioCueSetting(true, "volcano-flash.mp3"),
                WeatherCoalescingSeconds = 3,
                QuakeScaleCues = new Dictionary<JmaScale, AudioCueSetting>
                {
                    [JmaScale.Seven] = new(true, "quake7.wav"),
                },
                TsunamiGradeCues = new Dictionary<TsunamiGrade, AudioCueSetting>
                {
                    [TsunamiGrade.MajorWarning] = new(true, "major.wav"),
                },
            },
        };
        var editor = new SettingsEditorViewModel(configured);
        double originalPageDuration = editor.PageDurationSeconds;

        editor.ResetAudioSettings();
        AppSettings reset = editor.ToSettings(configured);

        Assert.IsFalse(reset.Audio.Muted);
        Assert.IsTrue(reset.Audio.TestUsesProductionSound);
        Assert.IsFalse(reset.Audio.EewEnabled);
        Assert.IsFalse(reset.Audio.QuakeEnabled);
        Assert.IsFalse(reset.Audio.TsunamiEnabled);
        Assert.IsFalse(reset.Audio.WeatherSpecialWarningEnabled);
        Assert.IsFalse(reset.Audio.WeatherWarningEnabled);
        Assert.IsFalse(reset.Audio.WeatherAdvisoryEnabled);
        Assert.IsFalse(reset.Audio.WeatherDisasterPreventionBulletinEnabled);
        Assert.AreEqual(AudioCueSetting.Disabled, reset.Audio.VolcanoWarningForecastCue);
        Assert.AreEqual(AudioCueSetting.Disabled, reset.Audio.VolcanoEruptionFlashCue);
        Assert.AreEqual(
            AudioSettings.DefaultWeatherCoalescingSeconds,
            reset.Audio.WeatherCoalescingSeconds);
        Assert.IsTrue(reset.Audio.QuakeScaleCues.Values.All(static cue =>
            !cue.Enabled && string.IsNullOrEmpty(cue.FilePath)));
        Assert.IsTrue(reset.Audio.TsunamiGradeCues.Values.All(static cue =>
            !cue.Enabled && string.IsNullOrEmpty(cue.FilePath)));
        Assert.IsTrue(string.IsNullOrEmpty(reset.Audio.EewInitialFilePath));
        Assert.IsTrue(string.IsNullOrEmpty(reset.Audio.WeatherSpecialWarningFilePath));
        Assert.IsTrue(string.IsNullOrEmpty(
            reset.Audio.WeatherDisasterPreventionBulletinFilePath));
        Assert.AreEqual(originalPageDuration, editor.PageDurationSeconds);
    }

    [TestMethod]
    public void EachSettingsSectionCanReturnToItsDefaultValuesIndependently()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults)
        {
            ReceptionProvider = ReceptionProvider.Axis,
            DmdataCredential = "dmdata-secret",
            AxisAccessToken = "secret",
            FilterEew = false,
            FilterWeatherAdvisories = true,
            PageDurationSeconds = 20,
            Use12HourSubtitleTime = true,
            ProductionReplayEewEnabled = true,
            ProductionReplayEewRepeatCount = 99,
            Width = 1280,
            Height = 720,
            ObsEnabled = false,
            ObsPort = 12345,
            ObsBrowserSourceSyncEnabled = true,
            ObsWebSocketPassword = "password",
            HistoryApi = HistoryApi.LocalJmaXml,
            LocalHistoryXmlFilePath = "sample.xml",
            SaveRawProviderMessages = true,
            RawMessageRetentionDays = 90,
            EnrichQuakeById = true,
        };
        editor.SetWeatherPrefectureCodes(["13", "27"]);
        editor.SetSubtitlePhraseOverrides(new Dictionary<string, string>
        {
            ["tsunami.attention"] = "edited",
        });

        editor.ResetReceptionSettings();
        Assert.AreEqual(defaults.Provider.ReceptionProvider, editor.ReceptionProvider);
        Assert.AreEqual(string.Empty, editor.DmdataCredential);
        Assert.AreEqual(string.Empty, editor.AxisAccessToken);
        Assert.AreEqual(20, editor.PageDurationSeconds);
        Assert.IsTrue(editor.ToSettings(defaults).Display.Use12HourSubtitleTime);

        editor.ResetFilterSettings();
        Assert.AreEqual(defaults.Filter.Eew, editor.FilterEew);
        Assert.AreEqual(defaults.Filter.WeatherAdvisories, editor.FilterWeatherAdvisories);
        Assert.IsEmpty(editor.WeatherPrefectureCodes);

        editor.ResetCompatibilityAndSafetySettings();
        Assert.AreEqual(defaults.Compatibility.EnrichQuakeById, editor.EnrichQuakeById);

        editor.ResetDisplaySettings();
        Assert.AreEqual(defaults.Display.PageDurationSeconds, editor.PageDurationSeconds);
        Assert.IsFalse(editor.Use12HourSubtitleTime);
        Assert.IsEmpty(editor.SubtitlePhraseOverrides);

        editor.ResetProductionReplaySettings();
        Assert.AreEqual(
            defaults.Display.ProductionReplay.Eew.Enabled,
            editor.ProductionReplayEewEnabled);
        Assert.AreEqual(
            defaults.Display.ProductionReplay.Eew.RepeatCount,
            editor.ProductionReplayEewRepeatCount);

        editor.ResetCanvasSettings();
        Assert.AreEqual(defaults.Display.Width, editor.Width);
        Assert.AreEqual(defaults.Display.Height, editor.Height);

        editor.ResetObsLocalViewSettings();
        Assert.AreEqual(defaults.Obs.Enabled, editor.ObsEnabled);
        Assert.AreEqual(defaults.Obs.Port, editor.ObsPort);

        editor.ResetObsWebSocketSettings();
        Assert.AreEqual(defaults.Obs.BrowserSourceSyncEnabled, editor.ObsBrowserSourceSyncEnabled);
        Assert.AreEqual(string.Empty, editor.ObsWebSocketPassword);

        editor.ResetHistorySettings();
        Assert.AreEqual(defaults.History.Api, editor.HistoryApi);
        Assert.AreEqual(defaults.History.LocalXmlFilePath, editor.LocalHistoryXmlFilePath);

        editor.ResetLogSettings();
        Assert.AreEqual(defaults.Log.SaveRawProviderMessages, editor.SaveRawProviderMessages);
        Assert.AreEqual(defaults.Log.RawMessageRetentionDays, editor.RawMessageRetentionDays);
    }

    [TestMethod]
    public void InformationProvidersCanBeSelectedAndSavedIndependently()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults)
        {
            EewProvider = ReceptionProvider.Axis,
            QuakeProvider = ReceptionProvider.P2pQuake,
            TsunamiProvider = ReceptionProvider.P2pQuake,
            WeatherProvider = ReceptionProvider.Dmdata,
            VolcanoProvider = ReceptionProvider.Axis,
            NankaiTroughProvider = ReceptionProvider.Dmdata,
            AxisAccessToken = "axis-token",
            DmdataCredential = "dmdata-key",
        };

        Assert.AreEqual("jmx-volcanology,eew", editor.AxisChannel);
        editor.EewProvider = ReceptionProvider.P2pQuake;
        Assert.AreEqual("jmx-volcanology", editor.AxisChannel);
        editor.EewProvider = ReceptionProvider.Axis;
        Assert.AreEqual("jmx-volcanology,eew", editor.AxisChannel);

        AppSettings actual = editor.ToSettings(defaults);

        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.Eew);
        Assert.AreEqual(ReceptionProvider.P2pQuake, actual.Provider.Routing.Quake);
        Assert.AreEqual(ReceptionProvider.P2pQuake, actual.Provider.Routing.Tsunami);
        Assert.AreEqual(ReceptionProvider.Dmdata, actual.Provider.Routing.Weather);
        Assert.AreEqual(ReceptionProvider.Axis, actual.Provider.Routing.Volcano);
        Assert.AreEqual(ReceptionProvider.Dmdata, actual.Provider.Routing.NankaiTrough);
        Assert.IsTrue(actual.Provider.DmdataReceiveWeatherWarnings);
        Assert.IsTrue(actual.Provider.DmdataReceiveEarthquakeTelegrams);
    }

    [TestMethod]
    public void DisabledCategoriesAreSavedWithoutEnablingUnusedProviderContracts()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var editor = new SettingsEditorViewModel(defaults)
        {
            EewProvider = ReceptionProvider.Disabled,
            QuakeProvider = ReceptionProvider.P2pQuake,
            TsunamiProvider = ReceptionProvider.Disabled,
            WeatherProvider = ReceptionProvider.Disabled,
            VolcanoProvider = ReceptionProvider.Disabled,
            NankaiTroughProvider = ReceptionProvider.Disabled,
        };

        AppSettings actual = editor.ToSettings(defaults);

        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Eew);
        Assert.AreEqual(ReceptionProvider.P2pQuake, actual.Provider.Routing.Quake);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Tsunami);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Weather);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.Volcano);
        Assert.AreEqual(ReceptionProvider.Disabled, actual.Provider.Routing.NankaiTrough);
        Assert.IsFalse(actual.Provider.DmdataReceiveEewWarnings);
        Assert.IsFalse(actual.Provider.DmdataReceiveEarthquakeTelegrams);
        Assert.IsFalse(actual.Provider.DmdataReceiveWeatherWarnings);
        Assert.IsFalse(actual.Provider.DmdataReceiveVolcanoTelegrams);
        Assert.IsTrue(editor.EarthquakeProviderOptions.Any(option =>
            option.Value == ReceptionProvider.Disabled && option.Label == "受信しない"));
    }

    [TestMethod]
    public async Task ReviewCategoryFiltersListWithoutRemovingStoredTelegrams()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped);
        var vm = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        try
        {
            var quake = TestScenarioCatalog.Create(DateTimeOffset.UtcNow).First(s => s.Event is QuakeEvent).Event;
            var item = new ReceivedTelegramViewModel(quake, new PageComposer().Compose(quake, services.InitialSettings.Display));
            vm.ReceivedTelegrams.Add(item);
            vm.SelectedReceivedTelegram = item;
            Assert.AreEqual(1, vm.ReviewTelegramsView.Cast<object>().Count());
            vm.SelectedReviewCategory = TelegramReviewCategory.Eew;
            Assert.IsTrue(vm.ReviewTelegramsView.IsEmpty);
            Assert.IsNull(vm.SelectedReceivedTelegram);
            Assert.AreEqual(1, vm.ReceivedTelegrams.Count);
            var hidden = new ReceivedTelegramViewModel(
                quake, item.Program, "最大震度フィルター", isHiddenByDisplayFilter: true);
            vm.ReceivedTelegrams.Add(hidden);
            Assert.IsTrue(vm.ReviewTelegramsView.IsEmpty);
            vm.SelectedReviewCategory = TelegramReviewCategory.Quake;
            Assert.AreEqual(2, vm.ReviewTelegramsView.Cast<object>().Count());
            Assert.AreSame(item, vm.SelectedReceivedTelegram);

            vm.ShowOnlyFilterHiddenTelegrams = true;
            Assert.AreSame(hidden, vm.ReviewTelegramsView.Cast<object>().Single());
            Assert.AreSame(hidden, vm.SelectedReceivedTelegram);
            vm.SelectedReviewCategory = TelegramReviewCategory.Eew;
            Assert.IsTrue(vm.ReviewTelegramsView.IsEmpty);
            Assert.IsNull(vm.SelectedReceivedTelegram);
            vm.SelectedReviewCategory = TelegramReviewCategory.Quake;
            vm.ShowOnlyFilterHiddenTelegrams = false;
            Assert.AreEqual(2, vm.ReviewTelegramsView.Cast<object>().Count());
            Assert.HasCount(2, vm.ReceivedTelegrams);
        }
        finally { await vm.DisposeAsync(); }
    }

    [TestMethod]
    public async Task ManualDisconnectRequiresConfirmationButCancellationKeepsConnection()
    {
        var confirmation = new FakeConfirmationService { DisconnectResult = false };
        AppServices services = CreateServices(ProviderConnectionState.Connected);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            confirmation,
            new ImmediateUiDispatcher());

        viewModel.DisconnectCommand.Execute(null);

        Assert.AreEqual(1, confirmation.DisconnectCallCount);
        Assert.AreEqual(ProviderConnectionState.Connected, viewModel.ConnectionState);

        confirmation.DisconnectResult = true;
        viewModel.DisconnectCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.ConnectionState == ProviderConnectionState.Stopped);

        Assert.AreEqual(2, confirmation.DisconnectCallCount);
        Assert.AreEqual(ProviderConnectionState.Stopped, viewModel.ConnectionState);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task TrayTooltipFollowsTheCurrentReceptionState()
    {
        var clock = new FakeClock();
        var source = new FakeEventSource(clock.UtcNow, ProviderConnectionState.Stopped);
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped, clock, suppliedEventSource: source);
        await using var viewModel = new ControlWindowViewModel(
            services, services.InitialSettings, new FakeConfirmationService(), new ImmediateUiDispatcher());

        Assert.AreEqual("CDI-Telopper｜受信状態 切断中（手動）", viewModel.TrayReceptionText);
        var updates = new List<string>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ControlWindowViewModel.TrayReceptionText))
            {
                updates.Add(viewModel.TrayReceptionText);
            }
        };

        source.SetConnectionState(ProviderConnectionState.Connecting);
        source.SetConnectionState(ProviderConnectionState.Connected);
        source.SetConnectionState(ProviderConnectionState.Connected);
        source.SetConnectionState(ProviderConnectionState.Reconnecting);
        source.SetConnectionState(ProviderConnectionState.Faulted);
        await source.StopAsync();

        CollectionAssert.AreEqual(TrayReceptionStates, updates);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WeatherVolcanoAndNankaiHaveAVisibleDefaultSelection(bool useLegacyRouting)
    {
        AppSettings settings = AppSettings.CreateDefault();
        if (useLegacyRouting)
        {
            settings = settings with
            {
                Provider = settings.Provider with
                {
                    Routing = settings.Provider.Routing with
                    {
                        Weather = ReceptionProvider.P2pQuake,
                        Volcano = ReceptionProvider.P2pQuake,
                        NankaiTrough = ReceptionProvider.P2pQuake,
                    },
                },
            };
        }

        InspectControlWindow(settings, window =>
        {
            ComboBox[] selectors =
            [
                (ComboBox)window.FindName("WeatherSourceSelector"),
                (ComboBox)window.FindName("VolcanoSourceSelector"),
                (ComboBox)window.FindName("NankaiTroughSourceSelector"),
            ];
            ArrangeControlWindow(window);
            AssertDisabledReceptionSelections(selectors);

            SettingsEditorViewModel editor = window.ViewModel.Settings;
            ReceptionProvider availableProvider = editor.CommercialProviderOptions[^1].Value;
            editor.WeatherProvider = availableProvider;
            editor.VolcanoProvider = availableProvider;
            editor.NankaiTroughProvider = availableProvider;
            window.ViewModel.ResetReceptionSettingsCommand.Execute(null);
            ArrangeControlWindow(window);
            AssertDisabledReceptionSelections(selectors);
        });
    }

    private static void AssertDisabledReceptionSelections(IEnumerable<ComboBox> selectors)
    {
        foreach (var selector in selectors)
        {
            var selected = Assert.IsInstanceOfType<ReceptionProviderOption>(selector.SelectedItem);
            Assert.AreEqual(ReceptionProvider.Disabled, selected.Value);
            Assert.AreEqual("受信しない", selected.Label);
        }
    }

    [STATestMethod]
    public void MultipleApiStatusesAndReconnectCountsAreBoundToTheControlWindow()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var routing = defaults.Provider.Routing with { Quake = ReceptionProvider.Wolfx };
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with { Routing = routing, ReceptionProvider = routing.GetCompatibilityProvider() },
        };
        var p2p = new FakeEventSource(DateTimeOffset.UtcNow, ProviderConnectionState.Stopped);
        var wolfx = new FakeEventSource(DateTimeOffset.UtcNow, ProviderConnectionState.Stopped);
        var source = new RoutedProviderEventSource(settings.Provider, new Dictionary<ReceptionProvider, IEventSource>
        {
            [ReceptionProvider.P2pQuake] = p2p,
            [ReceptionProvider.Wolfx] = wolfx,
        });

        InspectControlWindow(settings, window =>
        {
            ArrangeControlWindow(window);
            var summary = (ItemsControl)window.FindName("ProviderStatusSummary");
            var table = (StackPanel)window.FindName("ProviderStatusTable");
            ItemsControl rows = table.Children.OfType<ItemsControl>().Single();
            Assert.AreEqual(Visibility.Visible, summary.Visibility);
            Assert.AreEqual(Visibility.Visible, table.Visibility);
            Assert.HasCount(2, rows.Items);
            Assert.HasCount(2, summary.Items);

            string? trayUpdate = null;
            window.ViewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ControlWindowViewModel.TrayReceptionText))
                {
                    trayUpdate = window.ViewModel.TrayReceptionText;
                }
            };

            p2p.SetConnectionState(ProviderConnectionState.Faulted);
            wolfx.SetConnectionState(ProviderConnectionState.Connected);
            trayUpdate = null;
            wolfx.SetConnectionState(ProviderConnectionState.Reconnecting);
            ArrangeControlWindow(window);
            Assert.AreEqual(ProviderConnectionState.Faulted, window.ViewModel.ConnectionState);
            Assert.AreEqual(new ProviderConnectionRow("P2P", "要確認", 0), rows.Items[0]);
            Assert.AreEqual(new ProviderConnectionRow("Wolfx", "再接続待機中", 1), rows.Items[1]);
            Assert.AreEqual("Wolfx  再接続待機中", ((ProviderConnectionRow)summary.Items[1]).SummaryText);
            Assert.AreEqual(window.ViewModel.TrayReceptionText, trayUpdate);
            Assert.Contains("P2P  要確認（再接続 0回）", window.ViewModel.TrayReceptionText);
            Assert.Contains("Wolfx  再接続待機中（再接続 1回）", window.ViewModel.TrayReceptionText);

            source.ConfigureProvider(defaults.Provider);
            ArrangeControlWindow(window);
            Assert.AreEqual(Visibility.Collapsed, summary.Visibility);
            Assert.AreEqual(Visibility.Collapsed, table.Visibility);
            Assert.AreEqual("CDI-Telopper｜受信状態 要確認", trayUpdate);
        }, source);
    }

    [TestMethod]
    public void TrayTooltipDirectsToMenuWhenAllProviderDetailsWillNotFit()
    {
        ProviderConnectionRow[] providers =
        [
            new("P2P", "再接続待機中", int.MaxValue),
            new("Project DM-D.S.S", "再接続待機中", int.MaxValue),
            new("AXIS", "再接続待機中", int.MaxValue),
            new("Wolfx", "再接続待機中", int.MaxValue),
            new("気象庁XML", "再接続待機中", int.MaxValue),
            new("YDITSテスト", "再接続待機中", int.MaxValue),
        ];
        string text = ControlWindowViewModel.FormatTrayReceptionText("再接続待機中", providers);
        Assert.AreEqual("CDI-Telopper｜API別の受信状態・再接続回数は右クリック", text);
    }

    [STATestMethod]
    public void ApiModeSummaryShowsItsLastCharacterWithinTheMinimumWindowSize()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var routing = defaults.Provider.Routing with
        {
            Eew = ReceptionProvider.YditsTest, Quake = ReceptionProvider.Wolfx,
            Weather = ReceptionProvider.JmaXml, Volcano = ReceptionProvider.JmaXml,
            NankaiTrough = ReceptionProvider.JmaXml,
        };
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with { Routing = routing, ReceptionProvider = routing.GetCompatibilityProvider() },
        };
        InspectControlWindow(settings, window =>
        {
            ArrangeControlWindow(window);
            var text = (TextBlock)window.FindName("ApiModeSummary");
            var sidebar = (ScrollViewer)window.FindName("ControlSidebar");
            Assert.AreEqual(window.ViewModel.ApiModeText, text.Text);
            StringAssert.StartsWith(text.Text, "緊急地震速報 ");
            StringAssert.EndsWith(text.Text, BuildFeatures.DmdataProviderEnabled
                ? "気象 気象庁XML / 火山 気象庁XML / 南海トラフ等 気象庁XML"
                : "南海トラフ等 受信しない");
            Rect lastCharacter = text.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            Assert.IsTrue(!lastCharacter.IsEmpty && lastCharacter.Top > 0 &&
                lastCharacter.Right <= text.ActualWidth + 1 && lastCharacter.Bottom <= text.ActualHeight + 1);
            Assert.IsTrue(sidebar.ScrollableHeight > 0);

            var eewSource = (TextBlock)window.FindName("EewSourceLabel");
            Assert.AreEqual("緊急地震速報", eewSource.Text);
            var eewClear = (Button)window.FindName("ClearEewDisplayButton");
            Assert.AreEqual("緊急地震速報", eewClear.Content);
            var typeface = new Typeface(eewClear.FontFamily, eewClear.FontStyle, eewClear.FontWeight, eewClear.FontStretch);
            var buttonText = new FormattedText((string)eewClear.Content, CultureInfo.CurrentUICulture, eewClear.FlowDirection,
                typeface, eewClear.FontSize, Brushes.White, VisualTreeHelper.GetDpi(eewClear).PixelsPerDip);
            Assert.IsLessThanOrEqualTo(
                eewClear.ActualWidth - eewClear.Padding.Left - eewClear.Padding.Right + 1, buttonText.WidthIncludingTrailingWhitespace);
        });
    }

    [STATestMethod]
    public void ObsUrlCopyLabelsFitInTheSidebarAndUseTheCorrespondingUrls()
    {
        InspectControlWindow(AppSettings.CreateDefault(), window =>
        {
            ArrangeControlWindow(window);
            var sidebar = (ScrollViewer)window.FindName("ControlSidebar");
            Button[] buttons = ((StackPanel)sidebar.Content).Children.OfType<Border>()
                .Select(border => border.Child).OfType<StackPanel>()
                .SelectMany(panel => panel.Children.OfType<UniformGrid>())
                .SelectMany(grid => grid.Children.OfType<Button>()).ToArray();
            (string Label, string UrlProperty)[] expected =
            [
                ("地震・火山スーパー／音声 URLをコピー", nameof(ControlWindowViewModel.ObsUrlText)),
                ("津波スーパー／音声 URLをコピー", nameof(ControlWindowViewModel.TsunamiObsUrlText)),
                ("気象スーパー／音声 URLをコピー", nameof(ControlWindowViewModel.WeatherObsUrlText)),
            ];

            foreach ((string label, string urlProperty) in expected)
            {
                Button button = buttons.Single(candidate => Equals(candidate.Content, label));
                var binding = System.Windows.Data.BindingOperations.GetBinding(button, Button.CommandParameterProperty);
                Assert.AreEqual(urlProperty, binding?.Path.Path);
                if (button.Visibility == Visibility.Collapsed) continue;

                var typeface = new Typeface(button.FontFamily, button.FontStyle, button.FontWeight, button.FontStretch);
                var text = new FormattedText(label, CultureInfo.CurrentUICulture, button.FlowDirection,
                    typeface, button.FontSize, Brushes.White, VisualTreeHelper.GetDpi(button).PixelsPerDip);
                double contentWidth = button.ActualWidth - button.Padding.Left - button.Padding.Right;
                Assert.IsLessThanOrEqualTo(contentWidth + 1, text.WidthIncludingTrailingWhitespace, label);
            }
        });
    }

    [STATestMethod]
    public void ControlWindowExpanderHeadersUseLightText()
    {
        InspectControlWindow(AppSettings.CreateDefault(), window =>
        {
            AssertExpanderHeaderUsesLightText((Expander)window.FindName("DmdataOAuthDetails"));
            AssertExpanderHeaderUsesLightText((Expander)window.FindName("SelectedTestCaseDetails"));
        });
    }

    [STATestMethod]
    public void SpecialEarthquakeSourceShowsBothInformationNamesAtMinimumWindowWidth()
    {
        InspectControlWindow(AppSettings.CreateDefault(), window =>
        {
            ArrangeControlWindow(window);
            var label = (TextBlock)window.FindName("SpecialEarthquakeSourceLabel");
            var selector = (ComboBox)window.FindName("NankaiTroughSourceSelector");
            Assert.AreEqual("南海トラフ地震の情報\n北海道・三陸沖後発地震注意情報", label.Text);
            Assert.AreSame(label, System.Windows.Automation.AutomationProperties.GetLabeledBy(selector));
            Rect lastCharacter = label.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            Assert.IsTrue(!lastCharacter.IsEmpty && lastCharacter.Right <= label.ActualWidth + 1);
            Assert.IsTrue(selector.ActualWidth > 0);
            Point labelOrigin = label.TranslatePoint(default, selector);
            Assert.AreEqual(selector.ActualHeight / 2, labelOrigin.Y + label.ActualHeight / 2, 1);
        });
    }

    [STATestMethod]
    public void SettingsTabsLimitTheirContentWidthAndAdaptToTheMinimumWindowWidth()
    {
        const double maxContentWidth = 960;
        string[] headers = ["受信", "フィルター", "表示", "出力", "音声", "バージョン情報"];
        InspectControlWindow(AppSettings.CreateDefault(), window =>
        {
            var sidebar = (ScrollViewer)window.FindName("ControlSidebar");
            var tabs = ((Grid)sidebar.Parent).Children.OfType<TabControl>().Single();
            foreach (string header in headers)
            {
                var tab = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Header, header));
                tabs.SelectedItem = tab;
                var scroll = (ScrollViewer)tab.Content;
                var content = (FrameworkElement)scroll.Content;
                ArrangeControlWindow(window, width: 1920);
                Assert.AreEqual(maxContentWidth, content.ActualWidth, 1, header);
                Assert.IsGreaterThan(maxContentWidth, scroll.ViewportWidth, header);

                ArrangeControlWindow(window);
                Assert.IsLessThan(maxContentWidth, content.ActualWidth, header);
                Assert.AreEqual(scroll.ViewportWidth, content.ActualWidth, 1, header);
            }
        });
    }

    [STATestMethod]
    public void TestLibraryFiltersAlignInTheSameRow()
    {
        InspectControlWindow(AppSettings.CreateDefault(), window =>
        {
            var sidebar = (ScrollViewer)window.FindName("ControlSidebar");
            var tabControl = ((Grid)sidebar.Parent).Children.OfType<TabControl>().Single();
            tabControl.SelectedItem = tabControl.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, "テスト"));
            ArrangeControlWindow(window);

            var details = (Expander)window.FindName("SelectedTestCaseDetails");
            var row = ((StackPanel)details.Parent).Children.OfType<UniformGrid>().Single();
            ComboBox[] filters = row.Children.OfType<ComboBox>().ToArray();
            Assert.HasCount(2, filters);
            Point left = filters[0].TranslatePoint(default, row);
            Point right = filters[1].TranslatePoint(default, row);
            Assert.IsTrue(filters[0].ActualHeight > 0);
            Assert.AreEqual(left.Y, right.Y, 0.01);
            Assert.AreEqual(filters[0].ActualHeight, filters[1].ActualHeight, 0.01);
            Assert.AreEqual(filters[0].ActualWidth, filters[1].ActualWidth, 0.01);
        });
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReimportingTestXmlPreservesSelectedCaseDetails(bool importFolder)
    {
        string directory = Directory.CreateTempSubdirectory("qt-library-reimport-").FullName;
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(directory, "source")).FullName;
            string xml = Path.Combine(source, "sample_dmdata_VXSE51.xml");
            File.WriteAllText(xml, "<Report><Control><Title>震度速報</Title></Control></Report>");
            var library = new FileTestCaseLibrary(Path.Combine(directory, "library"));

            InspectControlWindow(AppSettings.CreateDefault(), window =>
            {
                var sidebar = (ScrollViewer)window.FindName("ControlSidebar");
                var tabs = ((Grid)sidebar.Parent).Children.OfType<TabControl>().Single();
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, "テスト"));
                var details = (Expander)window.FindName("SelectedTestCaseDetails");
                details.IsExpanded = true;
                ArrangeControlWindow(window);

                ControlWindowViewModel viewModel = window.ViewModel;
                CompleteUiTask(window.Dispatcher, viewModel.ImportTestFilesAsync([xml]));
                var cases = ((StackPanel)details.Parent).Children.OfType<ListBox>().Single();
                cases.SelectedIndex = 0;
                string selectedId = viewModel.SelectedLibraryCase!.Manifest.Id;

                Task import = importFolder
                    ? viewModel.ImportTestXmlFolderAsync(source)
                    : viewModel.ImportTestFilesAsync([xml]);
                CompleteUiTask(window.Dispatcher, import);
                ArrangeControlWindow(window);

                Assert.HasCount(2, viewModel.TestLibraryCases);
                Assert.AreEqual(selectedId, viewModel.SelectedLibraryCase?.Manifest.Id);
                var provider = ((Grid)details.Content).Children.OfType<TextBox>().Single(box => Grid.GetRow(box) == 2);
                Assert.AreEqual(ProviderDisplayNames.Dmdata, provider.Text);
            }, testCaseLibrary: library);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertExpanderHeaderUsesLightText(Expander expander)
    {
        expander.ApplyTemplate();
        var header = Assert.IsInstanceOfType<ToggleButton>(expander.Template.FindName("HeaderSite", expander));
        var foreground = Assert.IsInstanceOfType<SolidColorBrush>(header.Foreground);
        Assert.AreEqual(Colors.White, foreground.Color);
    }

    [STATestMethod]
    public void TelegramReviewShowsTheFilePickerBeneathTheSelectedXmlSource()
    {
        if (!BuildFeatures.DmdataProviderEnabled || !BuildFeatures.ExtendedFeaturesEnabled) return;
        InspectControlWindow(AppSettings.CreateDefault(), control =>
        {
            var review = new TelegramReviewWindow(control.ViewModel);
            try
            {
                var expander = (Expander)review.FindName("HistorySettingsExpander");
                var selector = (ComboBox)review.FindName("HistorySourceSelector");
                var panel = (StackPanel)review.FindName("LocalXmlHistorySettings");
                var browse = (Button)review.FindName("BrowseHistoryXmlButton");
                var path = (TextBox)review.FindName("LocalXmlHistoryPath");
                expander.IsExpanded = true;
                ArrangeControlWindow(review);
                Assert.AreEqual(Visibility.Collapsed, panel.Visibility);

                selector.SelectedValue = HistoryApi.LocalJmaXml;
                ArrangeControlWindow(review);
                Assert.AreEqual(HistoryApi.LocalJmaXml, control.ViewModel.Settings.HistoryApi);
                Assert.AreEqual(Visibility.Visible, panel.Visibility);
                Assert.IsTrue(browse.IsEnabled);
                Assert.AreSame(control.ViewModel.BrowseHistoryXmlFileCommand, browse.Command);
                Assert.AreSame(review, browse.CommandParameter);
                var scroll = (ScrollViewer)expander.Content;
                Point buttonBottom = browse.TranslatePoint(new Point(0, browse.ActualHeight), scroll);
                Assert.IsTrue(browse.ActualHeight > 0 && buttonBottom.Y <= scroll.ViewportHeight);

                const string selectedPath = @"C:\test-data\past.xml";
                control.ViewModel.Settings.LocalHistoryXmlFilePath = selectedPath;
                ArrangeControlWindow(review);
                Assert.AreEqual(selectedPath, path.Text);
            }
            finally
            {
                review.Close();
            }
        });
    }

    private static void ArrangeControlWindow(Window window, double? width = null)
    {
        window.Dispatcher.Invoke(static () => { }, DispatcherPriority.DataBind);
        var size = new Size(width ?? window.MinWidth, window.MinHeight);
        var layout = (FrameworkElement)window.Content;
        layout.Measure(size);
        layout.Arrange(new Rect(size));
        layout.UpdateLayout();
    }

    private static void InspectControlWindow(
        AppSettings settings, Action<ControlWindow> inspect, IEventSource? source = null, ITestCaseLibrary? testCaseLibrary = null)
    {
        AppSettings isolated = settings with
        {
            Obs = settings.Obs with { Enabled = false, BrowserSourceSyncEnabled = false },
        };
        var window = new ControlWindow(CreateServices(
            ProviderConnectionState.Stopped, suppliedSettings: isolated, suppliedEventSource: source,
            testCaseLibrary: testCaseLibrary));
        try
        {
            inspect(window);
        }
        finally
        {
            CompleteUiTask(window.Dispatcher, window.DisposeAsync().AsTask());
            window.Close();
        }
    }

    private static void CompleteUiTask(Dispatcher dispatcher, Task task)
    {
        // Keep WPF dispatching UI updates while a service completes its work.
        var frame = new DispatcherFrame();
        _ = task.ContinueWith(
            _ => dispatcher.BeginInvoke(() => frame.Continue = false),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    [TestMethod]
    [DataRow(false, ReceptionProvider.P2pQuake, 0)]
    [DataRow(true, ReceptionProvider.P2pQuake, 1)]
    [DataRow(true, ReceptionProvider.Disabled, 0)]
    public async Task StartupConnectUsesSavedSettingAndReceptionRouting(
        bool enabled, ReceptionProvider provider, int expectedStarts)
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with
            {
                ReceptionProvider = provider,
                Routing = ProviderRoutingSettings.FromLegacy(provider),
                AutoConnectOnStartup = enabled,
            },
        };
        var source = new FaultedActiveConfigurableEventSource();
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            suppliedSettings: settings, suppliedEventSource: source);
        await using var viewModel = new ControlWindowViewModel(
            services, settings, new FakeConfirmationService(), new ImmediateUiDispatcher());

        viewModel.Settings.AutoConnectOnStartup = !enabled;
        viewModel.StartReceptionOnStartup();
        viewModel.StartReceptionOnStartup();

        Assert.AreEqual(expectedStarts, source.ReadCount);
        if (provider == ReceptionProvider.Disabled)
        {
            Assert.Contains("すべての情報を受信しない設定", viewModel.ReceptionStatusText);
        }
    }

    [TestMethod]
    public async Task SavingStartupConnectDoesNotStartOrRestartCurrentReception()
    {
        AppSettings settings = AppSettings.CreateDefault();
        var source = new FaultedActiveConfigurableEventSource();
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            suppliedSettings: settings, suppliedEventSource: source);
        await using var viewModel = new ControlWindowViewModel(
            services, settings, new FakeConfirmationService(), new ImmediateUiDispatcher());

        viewModel.Settings.AutoConnectOnStartup = true;
        await viewModel.SaveSettingsAsync();
        Assert.IsTrue((await services.SettingsStore.LoadAsync()).Provider.AutoConnectOnStartup);
        Assert.AreEqual(0, source.ReadCount);

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => source.IsReaderActive);
        viewModel.Settings.ResetReceptionSettings();
        await viewModel.SaveSettingsAsync();

        Assert.IsFalse((await services.SettingsStore.LoadAsync()).Provider.AutoConnectOnStartup);
        Assert.AreEqual(1, source.ReadCount);
        Assert.AreEqual(0, source.StopCount);
        Assert.IsTrue(source.IsReaderActive);
    }

    [TestMethod]
    public async Task StartupConnectSurvivesJsonReloadAndDefaultsOffInExistingFiles()
    {
        string directory = Directory.CreateTempSubdirectory("cdi-startup-connect-").FullName;
        string path = Path.Combine(directory, "settings.json");
        try
        {
            AppSettings defaults = AppSettings.CreateDefault();
            var store = new JsonSettingsStore(path, new UiLogBuffer());
            var editor = new SettingsEditorViewModel(defaults) { AutoConnectOnStartup = true };
            await store.SaveAsync(editor.ToSettings(defaults));
            Assert.IsTrue(new SettingsEditorViewModel(await store.LoadAsync()).AutoConnectOnStartup);

            JsonObject document = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
            Assert.IsTrue(document["provider"]!.AsObject().Remove("autoConnectOnStartup"));
            await File.WriteAllTextAsync(path, document.ToJsonString());
            Assert.IsFalse((await store.LoadAsync()).Provider.AutoConnectOnStartup);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
    }

    [TestMethod]
    public async Task SavingProviderSettingsRestartsFaultedButActiveReception()
    {
        AppSettings settings = AppSettings.CreateDefault();
        var source = new FaultedActiveConfigurableEventSource();
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            suppliedSettings: settings,
            suppliedEventSource: source);
        var viewModel = new ControlWindowViewModel(
            services,
            settings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() =>
            source.IsReaderActive &&
            viewModel.ConnectionState == ProviderConnectionState.Faulted);
        Assert.IsTrue(source.IsReaderActive);

        viewModel.Settings.EewProvider = ReceptionProvider.Disabled;
        await viewModel.SaveSettingsAsync();
        await WaitUntilAsync(() => source.ReadCount == 2 && source.IsReaderActive);

        Assert.AreEqual(1, source.StopCount);
        Assert.AreEqual(2, source.ReadCount);
        Assert.IsTrue(source.IsReaderActive);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task SavingDisplaySettingsDoesNotRestartActiveReceptionWithStoredCredentials()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with
            {
                ReceptionProvider = ReceptionProvider.Axis,
                Routing = ProviderRoutingSettings.AxisHybrid,
                AxisProtectedAccessToken = AxisCredentialProtector.Protect("axis-token"),
            },
        };
        var source = new FaultedActiveConfigurableEventSource();
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            suppliedSettings: settings,
            suppliedEventSource: source);
        var viewModel = new ControlWindowViewModel(
            services,
            settings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() =>
            source.IsReaderActive &&
            viewModel.ConnectionState == ProviderConnectionState.Faulted);

        viewModel.Settings.PageDurationSeconds += 1;
        await viewModel.SaveSettingsAsync();

        Assert.AreEqual(0, source.StopCount);
        Assert.AreEqual(1, source.ReadCount);
        Assert.IsTrue(source.IsReaderActive);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task DmdataConnectionIsIdentifiedAsDmdataInsteadOfP2p()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with
            {
                ReceptionProvider = ReceptionProvider.Dmdata,
                Mode = ProviderMode.Production,
            },
        };
        AppServices services = CreateServices(
            ProviderConnectionState.Connected,
            suppliedSettings: settings);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        StringAssert.Contains(viewModel.ApiModeText, "Project DM-D.S.S");
        Assert.DoesNotContain("P2P地震情報", viewModel.ApiModeText);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task DisconnectedTestLibraryRunRequestsBrowserMonitorAndOutputsToObs()
    {
        string directory = Path.Combine(Path.GetTempPath(), "qtelopper-wpf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var library = new FileTestCaseLibrary(Path.Combine(directory, "library"));
            string xml = Path.Combine(directory, "sample.xml");
            await File.WriteAllTextAsync(xml,
                "<Report><Control><Title>震源・震度に関する情報</Title></Control></Report>");
            await library.ImportFilesAsync("未接続リハーサル", [xml]);
            QuakeEvent quake = CreateHistoryQuake();
            AppServices services = CreateServices(
                ProviderConnectionState.Stopped,
                suppliedNormalizer: new StubNormalizer(quake),
                testCaseLibrary: library);
            var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
            var viewModel = new ControlWindowViewModel(
                services,
                services.InitialSettings,
                new FakeConfirmationService(),
                new ImmediateUiDispatcher(),
                obsStore);
            bool previewRequested = false;
            viewModel.ShowBrowserMonitorRequested += (_, _) => previewRequested = true;
            viewModel.SelectedLibraryCase = viewModel.TestLibraryCases.Single();

            viewModel.RunLibraryCaseCommand.Execute(null);
            await WaitUntilAsync(() =>
                previewRequested && viewModel.Overlay.HasProgram && obsStore.Read().HasProgram);

            Assert.AreEqual(ProviderConnectionState.Stopped, viewModel.ConnectionState);
            Assert.IsTrue(previewRequested);
            Assert.IsTrue(viewModel.Overlay.HasProgram);
            Assert.IsTrue(obsStore.Read().HasProgram);
            Assert.AreEqual("テストライブラリ／訓練", viewModel.Overlay.RehearsalLabel);
            StringAssert.Contains(viewModel.SelectedLibraryCase.ResultText, "合格");
            await viewModel.DisposeAsync();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("VXKOXX", "16_01_01_220728_VXKOii.xml", "○○川上流", false)]
    [DataRow("VXKOXX", "16_08_01_260312_VXKOii.xml", "小矢部川", false)]
    [DataRow("VXKOXX", "16_08_02_260312_VXKOii.xml", "黒部川", false)]
    [DataRow("VXKOXX", "16_14_01_251222_VXKOii.xml", "常呂川", true)]
    [DataRow("VPWW61", "15_16_07_250825_VPWW61.xml", "雷注意報", false)]
    public async Task LibraryAdvisoryCasesCanBeRehearsedWithDefaultDisplayFilters(
        string folder, string fileName, string expectedText, bool isRelease)
    {
        string directory = Directory.CreateTempSubdirectory("qt-advisory-library-").FullName;
        try
        {
            string sample = OperationalFeaturesTests.FindRepositoryFile("jmaxml_20261118_CDI-Telopper", "気象情報", folder, fileName);
            var library = new FileTestCaseLibrary(directory);
            await library.ImportFilesAsync(fileName, [sample]);
            var normalizer = new JmaXmlEventNormalizer(new EventSignatureBuilder());
            AppServices services = CreateServices(ProviderConnectionState.Stopped,
                suppliedNormalizer: normalizer, testCaseLibrary: library);
            var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
            await using var vm = new ControlWindowViewModel(services, services.InitialSettings,
                new FakeConfirmationService(), new ImmediateUiDispatcher(), obsStore);
            OperationalTestCaseViewModel testCase = vm.TestLibraryCases.Single();
            vm.SelectedLibraryCase = testCase;

            vm.RunLibraryCaseCommand.Execute(null);
            await WaitUntilAsync(() => testCase.ResultText != "未実行");

            Assert.StartsWith("合格", testCase.ResultText);
            await WaitUntilAsync(() => obsStore.Read(ObsViewChannel.Weather, services.Clock.UtcNow).HasProgram);
            ObsViewSnapshot snapshot = obsStore.Read(ObsViewChannel.Weather, services.Clock.UtcNow);
            Assert.IsTrue(snapshot.HasProgram);
            Assert.AreEqual(SourceMode.HistoryRehearsal, snapshot.SourceMode);
            Assert.AreEqual("テストライブラリ／訓練", snapshot.RehearsalLabel);
            Assert.IsTrue(snapshot.Blocks.Any(block => block.Badge.Contains(expectedText, StringComparison.Ordinal) ||
                block.PrimaryText.Contains(expectedText, StringComparison.Ordinal)));
            Assert.AreEqual(isRelease, snapshot.Blocks.Any(block => block.StyleToken == DisplayStyleTokens.WeatherCancel));
            Assert.IsFalse(vm.Settings.FilterWeatherAdvisories);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(true, "合格 (1入力 / 0ページ)（非表示: 警戒レベルフィルター）")]
    [DataRow(false, "非表示: 種別フィルター:気象情報")]
    public async Task LibraryAdvisoryCasesReportSuppressionWhenExpectedOrWeatherIsDisabled(bool expectsNoDisplay, string verdict)
    {
        string directory = Directory.CreateTempSubdirectory("qt-advisory-filter-").FullName;
        try
        {
            var library = new FileTestCaseLibrary(directory);
            string sample = OperationalFeaturesTests.FindRepositoryFile("jmaxml_20261118_CDI-Telopper", "気象情報",
                "VXKOXX", "16_08_01_260312_VXKOii.xml");
            TestCaseManifest manifest = await library.ImportFilesAsync("氾濫注意報", [sample]);
            if (expectsNoDisplay)
            {
                await library.UpdateAsync(manifest with
                {
                    Expectation = manifest.Expectation with { PageCount = 0, SuppressionReason = "警戒レベルフィルター" },
                });
            }

            AppSettings defaults = AppSettings.CreateDefault();
            AppSettings settings = defaults with { Filter = defaults.Filter with { WeatherWarning = expectsNoDisplay } };
            var normalizer = new JmaXmlEventNormalizer(new EventSignatureBuilder());
            AppServices services = CreateServices(ProviderConnectionState.Stopped,
                suppliedSettings: settings, suppliedNormalizer: normalizer, testCaseLibrary: library);
            var obsStore = new ObsSnapshotStore(settings.Display, services.Clock.UtcNow);
            await using var vm = new ControlWindowViewModel(services, settings,
                new FakeConfirmationService(), new ImmediateUiDispatcher(), obsStore);
            OperationalTestCaseViewModel testCase = vm.TestLibraryCases.Single();
            vm.SelectedLibraryCase = testCase;

            vm.RunLibraryCaseCommand.Execute(null);
            await WaitUntilAsync(() => testCase.ResultText != "未実行");

            Assert.AreEqual(verdict, testCase.ResultText);
            Assert.IsFalse(obsStore.Read(ObsViewChannel.Weather, services.Clock.UtcNow).HasProgram);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task TrainingXmlFolderUpdatesTheListAndFiltersByCategoryAndTelegramType()
    {
        string directory = Directory.CreateTempSubdirectory("qt-library-folder-").FullName;
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(directory, "source")).FullName;
            await File.WriteAllTextAsync(Path.Combine(source, "a_VPBS50.xml"), "<Report />");
            await File.WriteAllTextAsync(Path.Combine(source, "b_VPHW50.xml"), "<Report />");
            await File.WriteAllTextAsync(Path.Combine(source, "c_VXSE51.xml"), "<Report />");
            await File.WriteAllTextAsync(Path.Combine(source, "broken.xml"), "<Report>");
            var library = new FileTestCaseLibrary(Path.Combine(directory, "library"));
            AppServices services = CreateServices(ProviderConnectionState.Stopped, testCaseLibrary: library);
            await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
                new FakeConfirmationService(), new ImmediateUiDispatcher());

            await viewModel.ImportTestXmlFolderAsync(source);

            Assert.HasCount(3, viewModel.TestLibraryCases);
            StringAssert.Contains(viewModel.TestLibraryFolderImportStatus, "XMLを3件登録");
            StringAssert.Contains(viewModel.TestLibraryFolderImportStatus, "broken.xml");
            Assert.IsFalse(viewModel.Overlay.HasProgram);
            viewModel.SelectedTestLibraryKind = viewModel.TestLibraryKindOptions.Single(item => item.Kind == EventKind.WeatherWarning);
            Assert.HasCount(2, viewModel.TestLibraryCases);
            viewModel.SelectedTestLibraryTelegramType = "VPBS50";
            OperationalTestCaseViewModel bulletin = viewModel.TestLibraryCases.Single();
            Assert.AreEqual("a_VPBS50", bulletin.Name);
            bulletin.ResultText = "合格";
            viewModel.TestLibrarySearchText = "c_VXSE51";
            Assert.IsEmpty(viewModel.TestLibraryCases);
            viewModel.TestLibrarySearchText = string.Empty;
            Assert.AreSame(bulletin, viewModel.TestLibraryCases.Single());
            Assert.AreEqual("合格", viewModel.TestLibraryCases.Single().ResultText);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task StartingProductionClearsTestOutputAndKeepsTestsBlockedUntilReceptionStops()
    {
        var source = new FaultedActiveConfigurableEventSource();
        AppServices services = CreateServices(ProviderConnectionState.Stopped, suppliedEventSource: source);
        var store = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            store);
        viewModel.SelectedScenario = viewModel.Scenarios.Single(item => item.Id == "detail-scale");

        Assert.IsTrue(viewModel.RunTestCommand.CanExecute(null));
        viewModel.RunTestCommand.Execute(null);
        Assert.AreEqual("操作テスト／訓練", viewModel.Overlay.RehearsalLabel);
        Assert.IsTrue(store.Read(ObsViewChannel.General, services.Clock.UtcNow).HasProgram);

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => source.IsReaderActive && viewModel.ConnectionState == ProviderConnectionState.Faulted);
        Assert.IsFalse(viewModel.RunTestCommand.CanExecute(null));
        Assert.IsTrue(services.IngestionPipeline.BlockTestMessages);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(store.Read(ObsViewChannel.General, services.Clock.UtcNow).HasProgram);

        viewModel.RunTestCommand.Execute(null);
        Assert.IsFalse(viewModel.Overlay.HasProgram);

        viewModel.DisconnectCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.RunTestCommand.CanExecute(null));
        Assert.IsFalse(services.IngestionPipeline.BlockTestMessages);
    }

    [TestMethod]
    [DataRow(ProviderConnectionState.Connected)]
    [DataRow(ProviderConnectionState.Stale)]
    [DataRow(ProviderConnectionState.Connecting)]
    [DataRow(ProviderConnectionState.Reconnecting)]
    public async Task UnsavedRoutingCannotAllowTestsDuringProduction(ProviderConnectionState connectionState)
    {
        AppServices services = CreateServices(connectionState);
        await using var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());
        viewModel.Settings.ReceptionProvider = ReceptionProvider.Disabled;

        Assert.IsFalse(viewModel.RunTestCommand.CanExecute(null));
        viewModel.RunTestCommand.Execute(null);

        Assert.IsFalse(viewModel.Overlay.HasProgram);
    }

    [TestMethod]
    [DataRow(ReceptionProvider.P2pQuake, ReceptionProvider.Disabled, false)]
    [DataRow(ReceptionProvider.YditsTest, ReceptionProvider.Disabled, true)]
    [DataRow(ReceptionProvider.YditsTest, ReceptionProvider.P2pQuake, false)]
    [DataRow(ReceptionProvider.YditsTest, ReceptionProvider.JmaXml, false)]
    public async Task TestAvailabilityAccountsForLiveAndTestOnlyProviders(
        ReceptionProvider eew, ReceptionProvider quake, bool expected)
    {
        AppSettings defaults = AppSettings.CreateDefault();
        var routing = new ProviderRoutingSettings(eew, quake, ReceptionProvider.Disabled,
            ReceptionProvider.Disabled, ReceptionProvider.Disabled, ReceptionProvider.Disabled);
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with
            {
                Routing = routing,
                ReceptionProvider = routing.GetCompatibilityProvider(),
            },
        };
        AppServices services = CreateServices(ProviderConnectionState.Connected, suppliedSettings: settings);
        await using var viewModel = new ControlWindowViewModel(
            services, settings, new FakeConfirmationService(), new ImmediateUiDispatcher());

        Assert.AreEqual(expected, viewModel.RunTestCommand.CanExecute(null));
        Assert.AreEqual(!expected, services.IngestionPipeline.BlockTestMessages);
    }

    [TestMethod]
    [DataRow(ProviderConnectionState.Connected)]
    [DataRow(ProviderConnectionState.Stale)]
    public async Task UnsavedRoutingCannotStartHistoryRehearsalDuringProduction(ProviderConnectionState connectionState)
    {
        QuakeEvent quake = CreateHistoryQuake();
        var historyLoader = new FakeHistoryRehearsalLoader([quake]);
        AppServices services = CreateServices(connectionState, historyLoader: historyLoader);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());
        viewModel.Settings.ReceptionProvider = ReceptionProvider.Disabled;

        Assert.IsFalse(viewModel.StartHistoryRehearsalCommand.CanExecute(null));
        viewModel.StartHistoryRehearsalCommand.Execute(null);

        Assert.IsFalse(viewModel.IsHistoryRehearsalRunning);
        Assert.AreEqual(0, historyLoader.LoadCount);
        Assert.AreEqual("本番接続中は開始できません", viewModel.HistoryRehearsalStatusText);
        viewModel.SelectedHistoryItem = new HistoryReplayItemViewModel(
            "履歴", quake, services.PageComposer.Compose(quake, services.InitialSettings.Display));

        Assert.IsFalse(viewModel.PlaySelectedHistoryCommand.CanExecute(null));
        viewModel.PlaySelectedHistoryCommand.Execute(null);

        Assert.IsFalse(viewModel.IsHistoryRehearsalRunning);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.AreEqual("本番接続中は開始できません", viewModel.HistoryRehearsalStatusText);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task EewComparisonImmediatelyReplacesThePreviousComparison()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.SelectedScenario = viewModel.Scenarios.Single(item => item.Id == "detail-scale");
        viewModel.RunTestCommand.Execute(null);
        Assert.IsFalse(viewModel.Overlay.IsEewProgram);

        viewModel.SelectedScenario = viewModel.Scenarios.Single(item => item.Id == "eew-warning");
        viewModel.RunTestCommand.Execute(null);

        Assert.IsTrue(viewModel.Overlay.IsEewProgram);
        Assert.AreEqual("操作テスト／訓練", viewModel.Overlay.RehearsalLabel);
        StringAssert.Contains(viewModel.Overlay.AccessibleText, "緊急地震速報");
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task EveryEewTrainingStageCanBeSelectedAndDisplayedIndividually()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());
        var expectedHeaders = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["eew-warning"] = "緊急地震速報（気象庁）",
            ["eew-cancel"] = "緊急地震速報（取消）",
        };

        foreach ((string scenarioId, string expectedHeader) in expectedHeaders)
        {
            viewModel.SelectedScenario = viewModel.Scenarios.Single(item => item.Id == scenarioId);
            viewModel.RunTestCommand.Execute(null);

            Assert.IsTrue(viewModel.Overlay.IsEewProgram);
            Assert.AreEqual("操作テスト／訓練", viewModel.Overlay.RehearsalLabel);
            Assert.AreEqual(expectedHeader, viewModel.Overlay.Blocks[0].PrimaryText);
        }

        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task HistoryRehearsalCanBeStartedDisplayedAndStopped()
    {
        var historyLoader = new FakeHistoryRehearsalLoader([CreateHistoryQuake()]);
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            historyLoader: historyLoader);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.StartHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.Overlay.RehearsalLabel == "履歴リハーサル／訓練");

        Assert.IsTrue(viewModel.IsHistoryRehearsalRunning);
        Assert.AreEqual("履歴リハーサル／訓練", viewModel.Overlay.RehearsalLabel);
        Assert.AreEqual(1, historyLoader.LoadCount);
        Assert.AreEqual(1, viewModel.HistoryItems.Count);
        Assert.IsNotNull(viewModel.SelectedHistoryItem);
        viewModel.StopHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsHistoryRehearsalRunning);

        Assert.IsFalse(viewModel.IsHistoryRehearsalRunning);
        Assert.AreEqual("停止処理中…", viewModel.HistoryRehearsalStatusText);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task ReviewingAnExternalXmlWithoutAPathPromptsForFileSelection()
    {
        if (!BuildFeatures.DmdataProviderEnabled || !BuildFeatures.ExtendedFeaturesEnabled) return;
        var historyLoader = new FakeHistoryRehearsalLoader([CreateHistoryQuake()]);
        AppServices services = CreateServices(ProviderConnectionState.Stopped, historyLoader: historyLoader);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher());
        viewModel.Settings.HistoryApi = HistoryApi.LocalJmaXml;

        viewModel.LoadHistoryForReviewCommand.Execute(null);
        Assert.AreEqual(0, historyLoader.LoadCount);
        Assert.IsFalse(viewModel.IsTelegramHistoryLoading);
        Assert.Contains("外部JMA XMLファイルを選択してください", viewModel.TelegramReviewStatusText);
    }

    [TestMethod]
    public async Task FetchedHistoryUsesTheSavedDisplayFilterForReviewAndCanBeReplayedManually()
    {
        QuakeEvent quake = CreateHistoryQuake();
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with { Filter = defaults.Filter with { Quake = false } };
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            suppliedSettings: settings, historyLoader: new FakeHistoryRehearsalLoader([quake]));
        var obsStore = new ObsSnapshotStore(settings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), obsStore);
        viewModel.Settings.FilterQuake = true;

        viewModel.LoadHistoryForReviewCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsTelegramHistoryLoading);

        ReceivedTelegramViewModel item = viewModel.ReceivedTelegrams.Single();
        Assert.AreSame(quake, item.Event);
        Assert.IsTrue(item.IsHiddenByDisplayFilter);
        Assert.Contains("フィルター非表示", item.DetailText);
        Assert.IsNotEmpty(item.Pages);
        Assert.AreSame(item, viewModel.SelectedReceivedTelegram);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(obsStore.Read().HasProgram);

        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.IsTrue(obsStore.Read().HasProgram);
        Assert.AreEqual(SourceMode.HistoryRehearsal, obsStore.Read().SourceMode);
    }

    [TestMethod]
    public async Task PastTelegramsCanBeReviewedWithoutSendingUntilOperatorRedisplaysOne()
    {
        QuakeEvent quake = CreateHistoryQuake();
        var historyLoader = new FakeHistoryRehearsalLoader([quake]);
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            historyLoader: historyLoader);
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);

        viewModel.LoadHistoryForReviewCommand.Execute(null);
        await WaitUntilAsync(() =>
            viewModel.ReceivedTelegrams.Count == 1 && !viewModel.IsTelegramHistoryLoading);

        ReceivedTelegramViewModel item = viewModel.ReceivedTelegrams.Single();
        Assert.AreEqual(1, historyLoader.LoadCount);
        Assert.AreEqual("過去電文", item.SourceText);
        Assert.IsNotEmpty(item.Pages);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(obsStore.Read().HasProgram);

        viewModel.SelectedReceivedTelegram = item;
        Assert.IsFalse(viewModel.CanUseProductionReplayMode);
        Assert.IsTrue(viewModel.IsPastInformationReplayMode);
        viewModel.IsProductionReplayMode = true;
        Assert.IsTrue(viewModel.IsPastInformationReplayMode);
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);

        Assert.IsTrue(viewModel.Overlay.HasProgram);
        Assert.IsTrue(obsStore.Read().HasProgram);
        Assert.AreEqual(
            BuildExpectedReplayLabel("過去情報", quake.IssuedAt, services.Clock.UtcNow),
            viewModel.Overlay.RehearsalLabel);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task HistoryRehearsalRemovesDisabledAdvisoriesFromMixedWarningTelegram()
    {
        DateTimeOffset issuedAt = new(2026, 8, 13, 15, 40, 0, TimeSpan.FromHours(9));
        var mixedWeather = new WeatherWarningEvent(
            EventId.Create("history-mixed-weather"),
            "nii-jma-xml",
            issuedAt,
            issuedAt,
            "HISTORY-MIXED-WEATHER",
            SourceMode.HistoryRehearsal,
            new IssueInfo("熊本地方気象台", issuedAt, "VPWW53", CorrectionType.None),
            "熊本県の警報・注意報を更新しました。",
            [
                new WeatherWarningItem(
                    "御船町", "4344100", "大雨警報", "03",
                    WeatherWarningLevel.Warning, "継続", IsActive: true),
                new WeatherWarningItem(
                    "御船町", "4344100", "雷注意報", "14",
                    WeatherWarningLevel.Advisory, "継続", IsActive: true),
            ],
            isCancelled: false);
        AppSettings settings = AppSettings.CreateDefault() with
        {
            Filter = AppSettings.CreateDefault().Filter with
            {
                WeatherWarnings = true,
                WeatherAdvisories = false,
                HideWeatherContinuationOnly = false,
            },
        };
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            historyLoader: new FakeHistoryRehearsalLoader([mixedWeather]),
            suppliedSettings: settings);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.StartHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.HistoryItems.Count == 1);

        WeatherWarningEvent filtered = Assert.IsInstanceOfType<WeatherWarningEvent>(
            viewModel.HistoryItems.Single().DisasterEvent);
        Assert.HasCount(1, filtered.Items);
        Assert.AreEqual("大雨警報", filtered.Items[0].KindName);
        Assert.IsFalse(viewModel.HistoryItems.Single().Program.Pages.Any(static page =>
            page.AccessibleText.Contains("雷注意報", StringComparison.Ordinal)));
        viewModel.StopHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsHistoryRehearsalRunning);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task HistoryRehearsalIsBlockedWhileProductionIsConnected()
    {
        var historyLoader = new FakeHistoryRehearsalLoader([CreateHistoryQuake()]);
        AppServices services = CreateServices(
            ProviderConnectionState.Connected,
            historyLoader: historyLoader);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.StartHistoryRehearsalCommand.Execute(null);

        Assert.AreEqual(0, historyLoader.LoadCount);
        Assert.IsFalse(viewModel.IsHistoryRehearsalRunning);
        Assert.AreEqual("本番接続中は開始できません", viewModel.HistoryRehearsalStatusText);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task HistoryRehearsalFailureIsShownAndRecordedInUiLog()
    {
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            historyLoader: new FailingHistoryRehearsalLoader());
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.StartHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsHistoryRehearsalRunning);

        StringAssert.Contains(viewModel.HistoryRehearsalStatusText, "失敗");
        Assert.IsTrue(viewModel.Logs.Any(entry => entry.EventName == "HistoryRehearsalLoading"));
        UiLogEntryViewModel failure = viewModel.Logs.Single(
            entry => entry.EventName == "HistoryRehearsalFailed");
        Assert.AreEqual(AppLogLevel.Error, failure.Level);
        StringAssert.Contains(failure.Message, "履歴テスト失敗");
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task ViewModelLogCollectionsStayAtFixedLimit()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());
        for (int index = 0; index < 300; index++)
        {
            await services.UiLogs.WriteAsync(new AppLogEntry(
                DateTimeOffset.UnixEpoch.AddSeconds(index),
                AppLogLevel.Information,
                $"event-{index}",
                $"message-{index}"));
        }

        Assert.HasCount(250, viewModel.Logs);
        Assert.HasCount(250, viewModel.VisibleLogs);
        Assert.AreEqual("event-50", viewModel.Logs[0].EventName);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task ReceivedMessageAddsSafeDebugSummaryWithoutRawPayload()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped);
        var source = (FakeEventSource)services.EventSource;
        const string rawOnlyText = "この本文は記録しない";
        source.Enqueue(new RawProviderMessage(
            "p2pquake",
            $$"""
              {
                "code": 554,
                "id": "ignored-event",
                "issue": { "serial": 8 },
                "body": "{{rawOnlyText}}"
              }
              """,
            SourceMode.Sandbox,
            new DateTimeOffset(2026, 8, 1, 2, 3, 4, 567, TimeSpan.Zero)));
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher())
        {
            MinimumLogLevel = AppLogLevel.Debug,
        };

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.Logs.Any(
            entry => entry.EventName == "ProviderMessageReceived"));

        UiLogEntryViewModel summary = viewModel.Logs.Single(
            entry => entry.EventName == "ProviderMessageReceived");
        Assert.AreEqual(AppLogLevel.Debug, summary.Level);
        StringAssert.Contains(summary.Message, "受信時刻=");
        StringAssert.Contains(summary.Message, "コード=554");
        StringAssert.Contains(summary.Message, "イベントID=ignored-event");
        StringAssert.Contains(summary.Message, "種別=不明");
        StringAssert.Contains(summary.Message, "処理結果=対象外");
        StringAssert.Contains(summary.Message, "報番号=8");
        Assert.DoesNotContain(rawOnlyText, summary.Message);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task FilterHiddenProductionTelegramCanBeReviewedWithoutOutput()
    {
        QuakeEvent quake = CreateQuake(SourceMode.Production, "review-filter-hidden-quake");
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with { Filter = defaults.Filter with { Quake = false } };
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            suppliedSettings: settings, suppliedNormalizer: new StubNormalizer(quake));
        services.IngestionPipeline.UpdateSettings(settings.Display, settings.Filter);
        var obsStore = new ObsSnapshotStore(settings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), obsStore);
        long audioSequence = obsStore.Read().AudioSequence;

        await services.ReceptionService.ProcessAsync(
            new RawProviderMessage("p2pquake", "{}", SourceMode.Production, services.Clock.UtcNow));

        ReceivedTelegramViewModel item = viewModel.ReceivedTelegrams.Single();
        Assert.AreSame(quake, item.Event);
        Assert.IsTrue(item.IsHiddenByDisplayFilter);
        Assert.Contains("フィルター非表示（種別フィルター:地震情報）", item.DisplayText);
        Assert.IsNotEmpty(item.Pages);
        Assert.AreSame(item, viewModel.SelectedReceivedTelegram);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(obsStore.Read().HasProgram);
        Assert.AreEqual(audioSequence, obsStore.Read().AudioSequence);

        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.Contains("現在の表示フィルターで非表示", viewModel.TelegramReviewStatusText);
        Assert.IsFalse(obsStore.Read().HasProgram);

        viewModel.Settings.FilterQuake = true;
        await viewModel.SaveSettingsAsync();
        Assert.IsFalse(obsStore.Read().HasProgram);
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.IsTrue(obsStore.Read().HasProgram);
        Assert.AreEqual(SourceMode.HistoryRehearsal, obsStore.Read().SourceMode);
    }

    [TestMethod]
    public async Task ReceivedProductionTelegramCanBeClearedAndRedisplayedDuringLiveReception()
    {
        QuakeEvent quake = CreateQuake(SourceMode.Production, "received-production-quake");
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            suppliedNormalizer: new StubNormalizer(quake));
        var source = (FakeEventSource)services.EventSource;
        source.Enqueue(new RawProviderMessage(
            "p2pquake",
            "{}",
            SourceMode.Production,
            services.Clock.UtcNow));
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.ReceivedTelegrams.Count == 1);
        Assert.HasCount(1, viewModel.ReceivedTelegrams);
        source.SetConnectionState(ProviderConnectionState.Connected);
        Assert.IsFalse(viewModel.RunTestCommand.CanExecute(null));

        viewModel.ClearQuakeDisplayCommand.Execute(null);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(obsStore.Read().HasProgram);

        viewModel.SelectedReceivedTelegram = viewModel.ReceivedTelegrams.Single();
        Assert.IsTrue(viewModel.CanUseProductionReplayMode);
        Assert.IsTrue(viewModel.IsProductionReplayMode);
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);

        Assert.IsTrue(viewModel.Overlay.HasProgram);
        Assert.IsTrue(obsStore.Read().HasProgram);
        Assert.AreEqual(
            BuildExpectedReplayLabel(string.Empty, quake.IssuedAt, services.Clock.UtcNow),
            viewModel.Overlay.RehearsalLabel);

        viewModel.IsPastInformationReplayMode = true;
        Assert.IsTrue(viewModel.RedisplayReceivedTelegramCommand.CanExecute(null));
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);

        Assert.AreEqual(
            BuildExpectedReplayLabel("過去情報", quake.IssuedAt, services.Clock.UtcNow),
            viewModel.Overlay.RehearsalLabel);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public async Task ProductionReplayCountDoesNotRestorePersistentTsunamiAfterFinalCycle(int repeatCount)
    {
        var clock = new FakeClock();
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Display = defaults.Display with
            {
                PageDurationSeconds = 1,
                ProductionReplay = defaults.Display.ProductionReplay with
                {
                    RotationIntervalSeconds = 300,
                    ResumeDelaySeconds = 300,
                    Tsunami = new ProductionReplayPolicy(true, repeatCount, false),
                },
            },
        };
        TsunamiEvent scenario = (TsunamiEvent)TestScenarioCatalog.Create(clock.UtcNow)
            .Single(item => item.Id == "tsunami-watch")
            .Event;
        var tsunami = new TsunamiEvent(
            scenario.Id,
            scenario.Provider,
            scenario.IssuedAt,
            clock.UtcNow,
            scenario.Signature,
            SourceMode.Production,
            scenario.Issue,
            scenario.Areas,
            scenario.IsCancelled,
            clock.UtcNow.AddHours(1),
            scenario.ObservationAsOf)
        {
            WarningStateChanged = scenario.WarningStateChanged,
        };
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            clock,
            suppliedSettings: settings,
            suppliedNormalizer: new StubNormalizer(tsunami));
        var source = (FakeEventSource)services.EventSource;
        source.Enqueue(new RawProviderMessage(
            "p2pquake",
            "{}",
            SourceMode.Production,
            clock.UtcNow));
        var obsStore = new ObsSnapshotStore(settings.Display, clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            settings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.ReceivedTelegrams.Count == 1);
        Assert.IsTrue(obsStore.Read(ObsViewChannel.Tsunami, clock.UtcNow).HasProgram);
        clock.Advance(TimeSpan.FromSeconds(10));
        if (repeatCount > 1)
        {
            await WaitUntilAsync(() => services.UiLogs.GetSnapshot().Any(entry =>
                entry.EventName == "ProductionReplayAdvanced"));
        }

        clock.Advance(TimeSpan.FromSeconds(10));
        await WaitUntilAsync(() => !viewModel.Overlay.HasProgram);

        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(obsStore.Read().HasProgram);
        Assert.IsFalse(obsStore.Read(ObsViewChannel.Tsunami, clock.UtcNow).HasProgram);
        clock.Advance(TimeSpan.FromDays(1));
        Assert.IsFalse(obsStore.Read(ObsViewChannel.Tsunami, clock.UtcNow).HasProgram);
        Assert.AreEqual(repeatCount - 1, services.UiLogs.GetSnapshot().Count(entry => entry.EventName == "ProductionReplayAdvanced"));
        Assert.IsNull(services.DisplayCoordinator.Evaluate().CurrentProgram);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task IncomingTsunamiWarningClearsOnlyTheLinkedScalePromptFromObs(bool matchingId)
    {
        var clock = new FakeClock();
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Display = defaults.Display with { SuppressScalePromptWhenTsunamiWarningActive = true },
        };
        var warning = (TsunamiEvent)TestScenarioCatalog.Create(clock.UtcNow)
            .Single(item => item.Id == "tsunami-watch").Event;
        var tsunami = new TsunamiEvent(warning.Id, warning.Provider, clock.UtcNow, clock.UtcNow, warning.Signature,
            SourceMode.Production, warning.Issue, warning.Areas, isCancelled: false, expireAt: clock.UtcNow.AddHours(1))
        {
            JmaEarthquakeIds = [EventId.Create("20260731205810")],
        };
        QuakeEvent quake = CreateQuake(SourceMode.Production, "scale-prompt-obs", QuakeIssueType.ScalePrompt) with
        {
            JmaEarthquakeId = EventId.Create(matchingId ? "20260731205810" : "20260731205811"),
        };
        AppServices services = CreateServices(ProviderConnectionState.Stopped, clock,
            suppliedSettings: settings, suppliedNormalizer: new StubNormalizer(tsunami));
        var store = new ObsSnapshotStore(settings.Display, clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);
        DisplayProgram program = services.PageComposer.Compose(quake, settings.Display);
        services.DisplayCoordinator.Apply(program);
        store.PublishProgram(quake, program, settings.Display, clock.UtcNow);
        Assert.IsTrue(store.Read(ObsViewChannel.General, clock.UtcNow).HasProgram);
        ((FakeEventSource)services.EventSource).Enqueue(new RawProviderMessage("p2pquake", "{}", SourceMode.Production, clock.UtcNow));

        viewModel.ConnectCommand.Execute(null);
        await WaitUntilAsync(() => store.Read(ObsViewChannel.Tsunami, clock.UtcNow).HasProgram);

        Assert.IsTrue(store.Read(ObsViewChannel.Tsunami, clock.UtcNow).HasProgram);
        Assert.AreEqual(!matchingId, store.Read(ObsViewChannel.General, clock.UtcNow).HasProgram);
    }

    [TestMethod]
    public async Task CategoryClearRemovesOnlyTheRequestedKind()
    {
        var clock = new FakeClock();
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock);
        DisplayProgram quake = CreateSubtitleEditProgram(
            "clear-quake", EventKind.Quake, OverlayPriority.Quake,
            EndPolicy.LoopUntilReplaced, "地震", clock.UtcNow);
        DisplayProgram eew = CreateSubtitleEditProgram(
            "keep-eew", EventKind.Eew, OverlayPriority.Eew,
            EndPolicy.AutoHide, "緊急地震速報", clock.UtcNow.AddSeconds(1));
        services.DisplayCoordinator.Apply(quake);
        services.DisplayCoordinator.Apply(eew);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        viewModel.ClearQuakeDisplayCommand.Execute(null);

        CoordinatorSnapshot snapshot = services.DisplayCoordinator.Evaluate();
        Assert.IsNotNull(snapshot.CurrentProgram);
        Assert.AreEqual(EventKind.Eew, snapshot.CurrentProgram.Kind);
        Assert.IsFalse(snapshot.PendingPrograms.Any(static program => program.Kind == EventKind.Quake));
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task WeatherCategoryClearRemovesWeatherAndKeepsOtherKinds()
    {
        var clock = new FakeClock();
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock);
        DisplayProgram quake = CreateSubtitleEditProgram(
            "keep-quake", EventKind.Quake, OverlayPriority.Quake,
            EndPolicy.LoopUntilReplaced, "地震", clock.UtcNow);
        DisplayProgram weather = CreateSubtitleEditProgram(
            "clear-weather", EventKind.WeatherWarning, OverlayPriority.WeatherWarning,
            EndPolicy.LoopUntilReplaced, "気象", clock.UtcNow.AddSeconds(1));
        services.DisplayCoordinator.Apply(weather);
        services.DisplayCoordinator.Apply(quake);
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);

        viewModel.ClearWeatherDisplayCommand.Execute(null);

        CoordinatorSnapshot snapshot = services.DisplayCoordinator.Evaluate();
        Assert.IsNotNull(snapshot.CurrentProgram);
        Assert.AreEqual(EventKind.Quake, snapshot.CurrentProgram.Kind);
        Assert.IsFalse(snapshot.PendingPrograms.Any(static program =>
            program.Kind == EventKind.WeatherWarning));
        Assert.AreNotEqual(EventKind.WeatherWarning, obsStore.Read().Kind);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task ObsServerStatusClientCountAndUrlCopyAreBoundToViewModel()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped);
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        var obsServer = new FakeObsServer();
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore,
            obsServer);
        string copied = string.Empty;
        viewModel.CopyTextRequested += (_, text) => copied = text;

        await WaitUntilAsync(() => obsServer.StartCount == 1);
        Assert.AreEqual("稼働中 127.0.0.1:18432", viewModel.ObsStatusText);
        Assert.AreEqual(obsServer.OverlayUrl, viewModel.ObsUrlText);
        obsServer.SetClientCount(2);
        Assert.AreEqual(2, viewModel.ObsClientCount);

        viewModel.CopyObsUrlCommand.Execute(null);
        Assert.AreEqual(obsServer.OverlayUrl, copied);

        viewModel.Settings.ObsSnapshotIntervalMilliseconds = 50;
        await viewModel.SaveSettingsAsync();
        Assert.AreEqual(50, obsServer.SnapshotIntervalMilliseconds);

        viewModel.Settings.ObsEnabled = false;
        await viewModel.SaveSettingsAsync();
        Assert.AreEqual(1, obsServer.StopCount);
        Assert.AreEqual("無効", viewModel.ObsStatusText);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    [DataRow(AudioCueId.QuakeIntensity4, ObsViewChannel.General)]
    [DataRow(AudioCueId.EewInitial, ObsViewChannel.Eew)]
    [DataRow(AudioCueId.TsunamiWarning, ObsViewChannel.Tsunami)]
    [DataRow(AudioCueId.WeatherWarning, ObsViewChannel.Weather)]
    public async Task ObsAudioRequiresTheMatchingCategoryClient(AudioCueId cue, ObsViewChannel channel)
    {
        string audioPath = Path.Combine(Path.GetTempPath(), "cdi-route-client-" + Guid.NewGuid().ToString("N") + ".wav");
        await File.WriteAllBytesAsync(audioPath, [0]);
        try
        {
            AppServices services = CreateServices(ProviderConnectionState.Stopped);
            var store = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
            var server = new FakeObsServer
            {
                AudioClients = new Dictionary<ObsViewChannel, int>
                {
                    [channel == ObsViewChannel.General ? ObsViewChannel.Eew : ObsViewChannel.General] = 1,
                },
            };
            await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
                new FakeConfirmationService(), new ImmediateUiDispatcher(), store, server);
            await WaitUntilAsync(() => server.StartCount == 1);
            server.SetClientCount(1);
            viewModel.SetAudioFilePath(cue, audioPath);
            long before = store.Read().AudioSequence;
            viewModel.TestAudioCommand.Execute(cue);
            await WaitUntilAsync(() => viewModel.Logs.Any(entry => entry.EventName == "ObsAudioNoClient"));
            Assert.AreEqual(before, store.Read().AudioSequence);
            server.AudioClients[channel] = 1;
            server.SetClientCount(2);
            viewModel.TestAudioCommand.Execute(cue);
            await WaitUntilAsync(() => store.Read(channel, services.Clock.UtcNow).AudioCue == cue.ToString());
            foreach (ObsViewChannel candidate in Enum.GetValues<ObsViewChannel>())
                Assert.AreEqual(candidate == channel ? "play" : string.Empty,
                    store.Read(candidate, services.Clock.UtcNow).AudioAction);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    [TestMethod]
    public async Task ObsAudioTestCannotBeQueuedWhileProductionIsConnected()
    {
        AppServices services = CreateServices(ProviderConnectionState.Connected);
        var obsStore = new ObsSnapshotStore(
            services.InitialSettings.Display,
            services.Clock.UtcNow);
        var obsServer = new FakeObsServer();
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore,
            obsServer);
        await WaitUntilAsync(() => obsServer.StartCount == 1);
        obsServer.SetClientCount(1);
        long audioSequenceBeforeTest = obsStore.Read().AudioSequence;

        Assert.IsFalse(viewModel.TestAudioCommand.CanExecute(AudioCueId.EewInitial));

        // Exercise the method-level safety guard as well. RelayCommand.Execute
        // itself does not enforce CanExecute when called programmatically.
        viewModel.TestAudioCommand.Execute(AudioCueId.EewInitial);
        await WaitUntilAsync(() => viewModel.Logs.Any(
            entry => entry.EventName == "AudioTestBlockedInProduction"));

        Assert.AreEqual(audioSequenceBeforeTest, obsStore.Read().AudioSequence);
        Assert.IsFalse(viewModel.Logs.Any(entry => entry.EventName == "AudioTestQueued"));
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task EewAudioCancelsPendingWeatherAndSuppressesLaterTsunamiAudio()
    {
        string audioPath = Path.Combine(
            Path.GetTempPath(),
            $"cdi-eew-priority-{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(audioPath, [0]);
        try
        {
            AppSettings defaults = AppSettings.CreateDefault();
            AudioSettings audio = AudioSettings.Disabled with
            {
                EewEnabled = true,
                EewInitialEnabled = true,
                EewContinuationEnabled = true,
                EewInitialFilePath = audioPath,
                EewContinuationFilePath = audioPath,
                TestUsesProductionSound = true,
                WeatherWarningEnabled = true,
                WeatherWarningFilePath = audioPath,
                WeatherCoalescingSeconds = 0.1,
                TsunamiGradeCues = new Dictionary<TsunamiGrade, AudioCueSetting>
                {
                    [TsunamiGrade.Warning] = new(true, audioPath),
                },
            };
            AppSettings settings = defaults with { Audio = audio };
            AppServices services = CreateServices(
                ProviderConnectionState.Stopped,
                suppliedSettings: settings,
                audioPolicy: new AudioPolicy());
            var obsStore = new ObsSnapshotStore(settings.Display, services.Clock.UtcNow);
            var obsServer = new FakeObsServer();
            var viewModel = new ControlWindowViewModel(
                services,
                settings,
                new FakeConfirmationService(),
                new ImmediateUiDispatcher(),
                obsStore,
                obsServer);
            await WaitUntilAsync(() => obsServer.StartCount == 1);
            obsServer.SetClientCount(1);
            IReadOnlyList<TestScenario> scenarios =
                TestScenarioCatalog.Create(services.Clock.UtcNow);
            DisasterEvent weather = scenarios.Single(item =>
                item.Id == "weather-warning").Event;
            DisasterEvent eew = scenarios.Single(item =>
                item.Id == "eew-warning").Event;
            DisasterEvent tsunami = scenarios.Single(item =>
                item.Id == "tsunami-warning").Event;
            AudioDecision expectedEew = new AudioPolicy().Evaluate(eew, audio);
            Assert.IsTrue(expectedEew.ShouldPlay, expectedEew.Reason);
            Assert.AreEqual(AudioCueId.EewInitial, expectedEew.Cue);
            Assert.AreEqual(1, obsServer.ClientCount);

            viewModel.PlayEventAudio(weather, audio);
            viewModel.PlayEventAudio(eew, audio);
            await WaitUntilAsync(() =>
                obsStore.Read().AudioCue == AudioCueId.EewInitial.ToString());
            long eewSequence = obsStore.Read().AudioSequence;

            viewModel.PlayEventAudio(tsunami, audio);
            await WaitUntilAsync(() => viewModel.Logs.Any(entry =>
                entry.EventName == "AudioSuppressedByEew"));
            await Task.Delay(250);

            Assert.AreEqual(eewSequence, obsStore.Read().AudioSequence);
            Assert.AreEqual(
                AudioCueId.EewInitial.ToString(),
                obsStore.Read().AudioCue,
                string.Join(" | ", viewModel.Logs.Select(static entry =>
                    $"{entry.EventName}:{entry.Message}")));
            await viewModel.DisposeAsync();
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    [TestMethod]
    public async Task ClearDisplayCommandClearsWpfObsAndCoordinatorWithoutStoppingReception()
    {
        AppServices services = CreateServices(ProviderConnectionState.Connected);
        QuakeEvent quake = CreateQuake(SourceMode.Production, "live-clear-display");
        services.DisplayCoordinator.Apply(
            services.PageComposer.Compose(quake, services.InitialSettings.Display));
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);
        Assert.IsTrue(viewModel.Overlay.HasProgram);

        viewModel.ClearDisplayCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.Logs.Any(entry => entry.EventName == "DisplayCleared"));

        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(obsStore.Read().HasProgram);
        Assert.IsNull(services.DisplayCoordinator.Evaluate().CurrentProgram);
        Assert.AreEqual(ProviderConnectionState.Connected, viewModel.ConnectionState);
        StringAssert.Contains(viewModel.ReceptionStatusText, "受信は継続中");
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    [DataRow(QuakeIssueType.NankaiTroughCommentary, "VYSE52", "定例解説")]
    [DataRow(QuakeIssueType.NankaiTroughTemporaryInformation, "VYSE50", "南海トラフ地震の情報")]
    [DataRow(QuakeIssueType.SubsequentEarthquakeAdvisory, "VYSE60", "北海道・三陸沖後発地震注意情報")]
    public async Task SavingSpecialQuakeFilterOffClearsItsTelopButPreservesReview(
        QuakeIssueType type, string code, string suppressionText)
    {
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with { Filter = defaults.Filter with { ShowRoutineNankaiCommentary = true } };
        AppServices services = CreateServices(ProviderConnectionState.Stopped, suppliedSettings: settings);
        services.IngestionPipeline.UpdateSettings(settings.Display, settings.Filter);
        QuakeEvent bulletin = CreateQuake(SourceMode.Production, $"{code}-telop", type, code) with
        {
            IsRoutineNankaiCommentary = type == QuakeIssueType.NankaiTroughCommentary,
        };
        DisplayProgram program = services.PageComposer.Compose(bulletin, services.InitialSettings.Display);
        services.DisplayCoordinator.Apply(program);
        var store = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);
        var review = new ReceivedTelegramViewModel(bulletin, program);
        viewModel.ReceivedTelegrams.Add(review);
        viewModel.SelectedReceivedTelegram = review;
        Assert.IsTrue(store.Read(ObsViewChannel.General, services.Clock.UtcNow).HasProgram);

        SetDisplay(false);
        await viewModel.SaveSettingsAsync();

        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(store.Read(ObsViewChannel.General, services.Clock.UtcNow).HasProgram);
        Assert.AreSame(review, viewModel.SelectedReceivedTelegram);
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.IsFalse(store.Read().HasProgram);
        StringAssert.Contains(viewModel.TelegramReviewStatusText, suppressionText);

        SetDisplay(true);
        await viewModel.SaveSettingsAsync();
        Assert.IsFalse(store.Read().HasProgram);
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.IsTrue(store.Read().HasProgram);
        Assert.AreEqual(SourceMode.HistoryRehearsal, store.Read().SourceMode);

        void SetDisplay(bool enabled)
        {
            switch (type)
            {
                case QuakeIssueType.NankaiTroughCommentary:
                    viewModel.Settings.ShowRoutineNankaiCommentary = enabled;
                    break;
                case QuakeIssueType.NankaiTroughTemporaryInformation:
                    viewModel.Settings.ShowNankaiTroughInformation = enabled;
                    break;
                case QuakeIssueType.SubsequentEarthquakeAdvisory:
                    viewModel.Settings.ShowSubsequentEarthquakeAdvisory = enabled;
                    break;
            }
        }
    }

    [TestMethod]
    public async Task SubtitleEditUpdatesPreviewAndObsWithoutChangingCoordinatorOrReplayingAudio()
    {
        AppServices services = CreateServices(ProviderConnectionState.Connected);
        QuakeEvent quake = CreateQuake(SourceMode.Production, "live-subtitle-edit");
        services.DisplayCoordinator.Apply(
            services.PageComposer.Compose(quake, services.InitialSettings.Display));
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);
        DisplayProgram? source = null;
        DisplayProgram? editable = null;
        viewModel.EditSubtitleRequested += (original, displayed) =>
        {
            source = original;
            editable = displayed;
        };

        viewModel.EditSubtitleCommand.Execute(null);
        Assert.IsNotNull(source);
        Assert.IsNotNull(editable);
        long audioSequence = obsStore.Read().AudioSequence;
        DisplayPage originalPage = editable.Pages[0];
        DisplayBlock originalBlock = originalPage.Blocks[0];
        var editedBlock = originalBlock with { PrimaryText = "手動編集テスト" };
        var editedPage = originalPage with
        {
            Blocks = [editedBlock, .. originalPage.Blocks.Skip(1)],
            AccessibleText = "手動編集テスト",
        };
        DisplayProgram edited = editable with
        {
            Pages = [editedPage, .. editable.Pages.Skip(1)],
        };

        Assert.IsTrue(viewModel.TryApplySubtitleEdit(source, edited));

        Assert.IsTrue(viewModel.Overlay.Blocks.Any(
            block => block.PrimaryText == "手動編集テスト"));
        Assert.IsTrue(obsStore.Read().Blocks.Any(
            block => block.PrimaryText == "手動編集テスト"));
        Assert.IsFalse(services.DisplayCoordinator.Evaluate().CurrentProgram!.Pages
            .SelectMany(static page => page.Blocks)
            .Any(block => block.PrimaryText == "手動編集テスト"));
        Assert.AreEqual(audioSequence, obsStore.Read().AudioSequence);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task PendingSubtitleEditingIsDisabled()
    {
        var clock = new FakeClock();
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock);
        DisplayProgram quake = CreateSubtitleEditProgram(
            "pending-weather",
            EventKind.WeatherWarning,
            OverlayPriority.WeatherWarning,
            EndPolicy.LoopUntilReplaced,
            "待機中の元本文",
            clock.UtcNow);
        DisplayProgram eew = CreateSubtitleEditProgram(
            "active-eew",
            EventKind.Eew,
            OverlayPriority.Eew,
            EndPolicy.AutoHide,
            "表示中の緊急地震速報",
            clock.UtcNow.AddSeconds(1));
        services.DisplayCoordinator.Apply(quake);
        services.DisplayCoordinator.Apply(eew);
        var obsStore = new ObsSnapshotStore(services.InitialSettings.Display, clock.UtcNow);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher(),
            obsStore);
        Assert.IsFalse(viewModel.EditPendingSubtitleCommand.CanExecute(null));
        viewModel.EditPendingSubtitleCommand.Execute(null);
        Assert.IsFalse(viewModel.Overlay.Blocks.Any(
            block => block.PrimaryText == "表示前に編集済み"));
        Assert.IsFalse(obsStore.Read().Blocks.Any(
            block => block.PrimaryText == "表示前に編集済み"));
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    public async Task FifteenSecondRuntimeGapRequestsObsWebSocketRecovery()
    {
        var clock = new FakeClock();
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock);
        var viewModel = new ControlWindowViewModel(
            services,
            services.InitialSettings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        clock.Advance(TimeSpan.FromSeconds(16));
        await WaitUntilAsync(() =>
            ((FakeEventSource)services.EventSource).LastReconnectReason == ReconnectReason.RuntimeGap);

        Assert.AreEqual(
            ReconnectReason.RuntimeGap,
            ((FakeEventSource)services.EventSource).LastReconnectReason);
        await viewModel.DisposeAsync();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RuntimeGapSuppressesOldWeatherButAllowsRecentWarningsAndNewReleases(bool runtimeRecovery)
    {
        var clock = new FakeClock();
        DateTimeOffset beforeStandby = clock.UtcNow;
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with { Obs = defaults.Obs with { RuntimeRecovery = runtimeRecovery } };
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock,
            suppliedSettings: settings, suppliedNormalizer: new JmaXmlEventNormalizer(new EventSignatureBuilder()));
        var store = new ObsSnapshotStore(settings.Display, clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);

        clock.Advance(TimeSpan.FromMinutes(105));
        await WaitUntilAsync(() => services.UiLogs.GetSnapshot().Any(entry => entry.EventName == "RuntimeGap"));

        EventIngestionResult oldWarning = await services.ReceptionService.ProcessAsync(
            CreateWeatherReport(beforeStandby.AddMinutes(3), "発表"));
        Assert.AreEqual(EventIngestionStatus.Accepted, oldWarning.Status);
        Assert.AreEqual("復帰前の古い気象電文（字幕・音声なし）", oldWarning.DisplaySuppressionReason);
        Assert.IsNull(oldWarning.Program);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
        Assert.IsFalse(store.Read(ObsViewChannel.Weather, clock.UtcNow).HasProgram);

        EventIngestionResult recentWarning = await services.ReceptionService.ProcessAsync(
            CreateWeatherReport(clock.UtcNow.AddSeconds(-30), "発表"));
        Assert.IsNotNull(recentWarning.Program);
        Assert.IsTrue(store.Read(ObsViewChannel.Weather, clock.UtcNow).HasProgram);

        clock.Advance(TimeSpan.FromSeconds(1));
        EventIngestionResult release = await services.ReceptionService.ProcessAsync(
            CreateWeatherReport(clock.UtcNow, "解除"));
        Assert.IsTrue(release.Event?.IsCancelled);
        Assert.IsNotNull(release.Program);

        RawProviderMessage CreateWeatherReport(DateTimeOffset issuedAt, string status) =>
            new("jma-xml", $"""
                <Report><Control><Title>気象警報・注意報（Ｒ０６）（大雨）</Title><Status>通常</Status><PublishingOffice>和歌山地方気象台</PublishingOffice></Control>
                <Head><ReportDateTime>{issuedAt:O}</ReportDateTime><InfoType>発表</InfoType></Head>
                <Body><Warning type="気象警報・注意報（市町村等）">
                <Item><Kind><Status>{status}</Status><Name>レベル３大雨警報</Name><Code>03</Code></Kind><Area><Name>和歌山市</Name><Code>3020100</Code></Area></Item>
                </Warning></Body></Report>
                """, SourceMode.Production, clock.UtcNow) { ContentFormat = RawProviderContentFormat.JmaXml };
    }

    [TestMethod]
    [DataRow("地震情報", "VXSE51", "32-35_01_01_100806_VXSE51.xml", EventKind.Quake)]
    [DataRow("地震情報", "VXSE62", "78_01_01_240613_VXSE62.xml", EventKind.Quake)]
    [DataRow("地震情報", "VYSE60", "80_01_01_260917_VYSE60.xml", EventKind.Quake)]
    [DataRow("火山情報", "VFVO50", "45_03_01_200731_VFVO50.xml", EventKind.Volcano)]
    [DataRow("火山情報", "VFVO56", "67_01_01_140927_VFVO56.xml", EventKind.Volcano)]
    [DataRow("津波情報", "VTSE51", "38_01_01_250710_VTSE51.xml", EventKind.Tsunami)]
    [DataRow("津波情報", "VTSE41", "32-39_11_02_250206_VTSE41.xml", EventKind.Tsunami)]
    [DataRow("緊急地震速報", "VXSE43", "37_01_01_240613_VXSE43.xml", EventKind.Eew)]
    public async Task RuntimeGapSuppressesOldProductionBulletins(string category, string code, string file, EventKind kind)
    {
        var clock = new FakeClock();
        DateTimeOffset issuedAt = clock.UtcNow.AddMinutes(5);
        string path = OperationalFeaturesTests.FindRepositoryFile("jmaxml_20261118_CDI-Telopper", category, code, file);
        var xml = XDocument.Load(path);
        xml.Descendants().First(element => element.Name.LocalName == "ReportDateTime").Value = issuedAt.ToString("O");
        XElement control = xml.Descendants().First(element => element.Name.LocalName == "Control");
        control.Elements().First(element => element.Name.LocalName == "Status").Value = "通常";
        control.Elements().First(element => element.Name.LocalName == "DateTime").Value = issuedAt.ToString("O");
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock,
            suppliedNormalizer: new JmaXmlEventNormalizer(new EventSignatureBuilder()));
        var store = new ObsSnapshotStore(services.InitialSettings.Display, clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);

        clock.Advance(TimeSpan.FromMinutes(105));
        await WaitUntilAsync(() => services.UiLogs.GetSnapshot().Any(entry => entry.EventName == "RuntimeGap"));
        EventIngestionResult result = await services.ReceptionService.ProcessAsync(
            new RawProviderMessage("jma-xml", xml.ToString(), SourceMode.Production, clock.UtcNow)
            { ContentFormat = RawProviderContentFormat.JmaXml });

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.AreEqual(kind, result.Event?.Kind);
        Assert.IsTrue(result.IsResumeCatchUp);
        Assert.IsNull(result.Program);
        Assert.IsFalse(viewModel.Overlay.HasProgram);
    }

    [TestMethod]
    public async Task RuntimeGapRestoresConfirmedTsunamiWithoutAudio()
    {
        var clock = new FakeClock();
        DateTimeOffset issuedAt = clock.UtcNow.AddMinutes(5);
        AppServices services = CreateServices(ProviderConnectionState.Connected, clock);
        var store = new ObsSnapshotStore(services.InitialSettings.Display, clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store,
            resumeTsunamiFetcher: _ => Task.FromResult(new TsunamiEvent(EventId.Create("confirmed-tsunami"),
                "jma-current-json", issuedAt, clock.UtcNow, "confirmed", SourceMode.Production,
                new IssueInfo("気象庁", issuedAt, "VTSE41", CorrectionType.None),
                [new TsunamiArea(TsunamiGrade.Warning, false, "岩手県", null, null)], false, null)));
        long audioSequence = store.Read(ObsViewChannel.Tsunami, clock.UtcNow).AudioSequence;

        clock.Advance(TimeSpan.FromMinutes(105));
        await WaitUntilAsync(() => store.Read(ObsViewChannel.Tsunami, clock.UtcNow).HasProgram);

        Assert.AreEqual(audioSequence, store.Read(ObsViewChannel.Tsunami, clock.UtcNow).AudioSequence);
    }

    [TestMethod]
    public async Task AxisTokenRefreshUpdatesEditorAndProtectedSettings()
    {
        const string previousToken = "previous-axis-token";
        const string refreshedToken = "refreshed-axis-token";
        AppSettings defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with
        {
            Provider = defaults.Provider with
            {
                ReceptionProvider = ReceptionProvider.Axis,
                AxisProtectedAccessToken = AxisCredentialProtector.Protect(previousToken),
            },
        };
        var refreshService = new FakeAxisTokenRefreshService(refreshedToken);
        AppServices services = CreateServices(
            ProviderConnectionState.Stopped,
            suppliedSettings: settings,
            axisTokenRefreshService: refreshService);
        var viewModel = new ControlWindowViewModel(
            services,
            settings,
            new FakeConfirmationService(),
            new ImmediateUiDispatcher());

        await WaitUntilAsync(() => viewModel.Settings.AxisAccessToken == refreshedToken);
        AppSettings saved = await services.SettingsStore.LoadAsync();

        Assert.AreEqual(1, refreshService.CallCount);
        Assert.AreEqual(refreshedToken, viewModel.Settings.AxisAccessToken);
        Assert.AreEqual(
            refreshedToken,
            AxisCredentialProtector.Unprotect(saved.Provider.AxisProtectedAccessToken));
        await viewModel.DisposeAsync();
    }

    private static AppServices CreateServices(
        ProviderConnectionState connectionState,
        FakeClock? suppliedClock = null,
        IHistoryRehearsalLoader? historyLoader = null,
        AppSettings? suppliedSettings = null,
        IEventNormalizer? suppliedNormalizer = null,
        ITestCaseLibrary? testCaseLibrary = null,
        IAxisTokenRefreshService? axisTokenRefreshService = null,
        IEventSource? suppliedEventSource = null,
        IAudioPolicy? audioPolicy = null,
        IDmdataOAuthService? dmdataOAuthService = null,
        IDmdataContractService? dmdataContractService = null,
        ISettingsProfileStore? profileStore = null)
    {
        AppSettings settings = suppliedSettings ?? AppSettings.CreateDefault();
        FakeClock clock = suppliedClock ?? new FakeClock();
        var logs = new UiLogBuffer();
        IEventSource source = suppliedEventSource ??
            new FakeEventSource(clock.UtcNow, connectionState);
        IEventNormalizer normalizer = suppliedNormalizer ?? new IgnoringNormalizer();
        var composer = new PageComposer();
        var coordinator = new PriorityCoordinator(clock, settings.Display);
        var pipeline = new EventIngestionPipeline(
            normalizer,
            new EventVersionCache(),
            composer,
            coordinator,
            settings.Display);
        return new AppServices(
            clock,
            settings,
            new FakeIdGenerator(),
            new InMemorySettingsStore(settings),
            logs,
            logs,
            ProviderOptions.Production,
            normalizer,
            composer,
            coordinator,
            source,
            pipeline,
            new EventReceptionService(source, pipeline),
            AudioPolicy: audioPolicy,
            HistoryRehearsalLoader: historyLoader,
            TestCaseLibrary: testCaseLibrary,
            AxisTokenRefreshService: axisTokenRefreshService,
            DmdataOAuthService: dmdataOAuthService,
            DmdataContractService: dmdataContractService,
            ProfileStore: profileStore);
    }

    private static DisplayProgram CreateSubtitleEditProgram(
        string id,
        EventKind kind,
        OverlayPriority priority,
        EndPolicy endPolicy,
        string text,
        DateTimeOffset now)
    {
        var block = new DisplayBlock(
            string.Empty,
            text,
            string.Empty,
            kind == EventKind.Eew ? DisplayStyleTokens.EewWarning : DisplayStyleTokens.Summary);
        var page = new DisplayPage(0, [block], text, null);
        return new DisplayProgram(
            id,
            EventId.Create(id),
            kind,
            SourceMode.Production,
            now,
            priority,
            [page],
            now,
            endPolicy,
            string.Empty);
    }

    private static QuakeEvent CreateHistoryQuake()
        => CreateQuake(SourceMode.HistoryRehearsal, "history-quake");

    private static string BuildExpectedReplayLabel(
        string mode,
        DateTimeOffset issuedAt,
        DateTimeOffset nowUtc)
    {
        DateTimeOffset localIssuedAt = issuedAt.ToLocalTime();
        DateTimeOffset localNow = nowUtc.ToLocalTime();
        string issuedAtText = localIssuedAt.Year == localNow.Year
            ? localIssuedAt.ToString("M月d日HH時mm分発表", CultureInfo.InvariantCulture)
            : localIssuedAt.ToString("yyyy年M月d日HH時mm分発表", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(mode)
            ? issuedAtText
            : $"{mode}｜{issuedAtText}";
    }

    private static QuakeEvent CreateQuake(
        SourceMode sourceMode, string eventId, QuakeIssueType issueType = QuakeIssueType.DetailScale, string? rawType = null)
    {
        QuakeEvent source = (QuakeEvent)TestScenarioCatalog.Create(
            new DateTimeOffset(2026, 8, 1, 3, 0, 0, TimeSpan.Zero))
            .Single(item => item.Id == (issueType == QuakeIssueType.ScalePrompt ? "scale-prompt" : "detail-scale"))
            .Event;
        return new QuakeEvent(
            EventId.Create(eventId),
            source.Provider,
            source.IssuedAt,
            source.ReceivedAt,
            source.Signature,
            sourceMode,
            rawType is null ? source.Issue : source.Issue with { RawType = rawType },
            issueType,
            source.Earthquake,
            source.Points,
            source.FreeFormComment);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (!condition() && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
    }

    private sealed class FakeConfirmationService : IConfirmationService
    {
        public bool DisconnectResult { get; set; } = true;

        public bool ResetAllSettingsResult { get; set; }

        public int ResetAllSettingsCallCount { get; private set; }

        public int DisconnectCallCount { get; private set; }

        public bool ConfirmDisconnect()
        {
            DisconnectCallCount++;
            return DisconnectResult;
        }

        public bool ConfirmResetAllSettings()
        {
            ResetAllSettingsCallCount++;
            return ResetAllSettingsResult;
        }
    }

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } =
            new(2026, 7, 31, 12, 0, 0, TimeSpan.Zero);

        private long Timestamp { get; set; }

        public long GetTimestamp() => Timestamp;

        public TimeSpan GetElapsedTime(long startingTimestamp) =>
            TimeSpan.FromSeconds(Timestamp - startingTimestamp);

        public void Advance(TimeSpan value)
        {
            UtcNow += value;
            Timestamp += (long)value.TotalSeconds;
        }
    }

    private sealed class FakeIdGenerator : IIdGenerator
    {
        private int _value;

        public string NewId() => (++_value).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class FakeAxisTokenRefreshService(string refreshedToken)
        : IAxisTokenRefreshService
    {
        public int CallCount { get; private set; }

        public ValueTask<AxisTokenRefreshResult> RefreshIfDueAsync(
            Uri apiBaseUri,
            string accessToken,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            return ValueTask.FromResult(new AxisTokenRefreshResult(
                AxisTokenRefreshOutcome.Refreshed,
                refreshedToken));
        }
    }

    private sealed class IgnoringNormalizer : IEventNormalizer
    {
        public NormalizeResult Normalize(RawProviderMessage raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            return NormalizeResult.Ignored();
        }
    }

    private sealed class StubNormalizer(DisasterEvent disasterEvent) : IEventNormalizer
    {
        public NormalizeResult Normalize(RawProviderMessage raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            return NormalizeResult.Success(disasterEvent);
        }
    }

    [TestMethod]
    public async Task ReplayOptionsKeepTheModeBannerAndAppendTheNoticeOnlyOnce()
    {
        QuakeEvent quake = CreateHistoryQuake();
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            historyLoader: new FakeHistoryRehearsalLoader([quake]));
        var store = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);
        viewModel.Settings.HideReplayInformationBadges = true;
        viewModel.Settings.AppendReplayIssuedAtPage = true;
        viewModel.LoadHistoryForReviewCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.ReceivedTelegrams.Count == 1 && !viewModel.IsTelegramHistoryLoading);
        Assert.IsFalse(store.Read().HasProgram);
        ReceivedTelegramViewModel source = viewModel.ReceivedTelegrams.Single();
        int originalCount = source.Program.Pages.Count;
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        ObsViewSnapshot replay = store.Read();
        Assert.AreEqual(SourceMode.HistoryRehearsal, replay.SourceMode);
        Assert.IsNotEmpty(replay.RehearsalLabel);
        Assert.IsTrue(replay.Blocks.All(static block => block.HideBadge));
        Assert.AreEqual(originalCount + 1, replay.PageCount);
        Assert.AreEqual(replay.RehearsalLabel, viewModel.Overlay.RehearsalLabel);
        Assert.IsTrue(viewModel.Overlay.Blocks.All(static block => !block.IsBadgeVisible));
        Assert.AreEqual(originalCount, source.Program.Pages.Count);
        Assert.IsNotEmpty(source.Program.RehearsalLabel);
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.AreEqual(originalCount + 1, store.Read().PageCount);
        viewModel.Settings.AppendReplayIssuedAtPage = false;
        viewModel.Settings.HideReplayInformationBadges = false;
        viewModel.RedisplayReceivedTelegramCommand.Execute(null);
        Assert.AreEqual(originalCount, store.Read().PageCount);
        Assert.IsNotEmpty(store.Read().RehearsalLabel);
        Assert.IsFalse(store.Read().Blocks.Any(static block => block.HideBadge));
    }

    [TestMethod]
    public async Task TrainingAndHistoryRehearsalUseSubtitlesWhileKeepingTheModeBanner()
    {
        AppServices services = CreateServices(ProviderConnectionState.Stopped,
            historyLoader: new FakeHistoryRehearsalLoader([CreateHistoryQuake()]));
        var store = new ObsSnapshotStore(services.InitialSettings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, services.InitialSettings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);
        viewModel.Settings.HideReplayInformationBadges = true;
        viewModel.SelectedScenario = viewModel.Scenarios.Single(static item => item.Id == "detail-scale");
        viewModel.RunTestCommand.Execute(null);
        Assert.AreEqual(SourceMode.ManualTest, store.Read().SourceMode);
        Assert.AreEqual("操作テスト／訓練", store.Read().RehearsalLabel);
        Assert.IsTrue(store.Read().Blocks.All(static block => block.HideBadge));
        viewModel.ClearDisplayCommand.Execute(null);
        viewModel.StartHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.HistoryItems.Count == 1 && store.Read().HasProgram);
        Assert.AreEqual(SourceMode.HistoryRehearsal, store.Read().SourceMode);
        Assert.AreEqual("履歴リハーサル／訓練", store.Read().RehearsalLabel);
        Assert.IsTrue(store.Read().Blocks.All(static block => block.HideBadge));
        viewModel.StopHistoryRehearsalCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsHistoryRehearsalRunning);
        Assert.IsNull(services.DisplayCoordinator.Evaluate().CurrentProgram);
        Assert.IsFalse(store.Read(ObsViewChannel.General, services.Clock.UtcNow).HasProgram);
    }

    [TestMethod]
    [DataRow(SourceMode.Production, "")]
    [DataRow(SourceMode.ManualTest, "操作テスト／訓練")]
    [DataRow(SourceMode.Sandbox, "サンドボックス／訓練")]
    public async Task ReceivedTrainingProgramsKeepTheModeBannerWithInformationAsSubtitles(
        SourceMode mode, string expectedLabel)
    {
        QuakeEvent quake = CreateQuake(mode, "received-badge-safety");
        var defaults = AppSettings.CreateDefault();
        AppSettings settings = defaults with { History = defaults.History with
            { HideInformationBadges = true, AppendIssuedAtPage = true } };
        AppServices services = CreateServices(ProviderConnectionState.Stopped, suppliedSettings: settings,
            suppliedNormalizer: new StubNormalizer(quake));
        var store = new ObsSnapshotStore(settings.Display, services.Clock.UtcNow);
        await using var viewModel = new ControlWindowViewModel(services, settings,
            new FakeConfirmationService(), new ImmediateUiDispatcher(), store);
        await services.ReceptionService.ProcessAsync(new RawProviderMessage("test", "{}", mode, services.Clock.UtcNow));
        ObsViewSnapshot output = store.Read();
        Assert.IsTrue(output.HasProgram);
        Assert.AreEqual(mode, output.SourceMode);
        Assert.AreEqual(mode != SourceMode.Production, output.Blocks.All(static block => block.HideBadge));
        Assert.AreEqual(services.PageComposer.Compose(quake, settings.Display).Pages.Count, output.PageCount);
        Assert.AreEqual(expectedLabel, output.RehearsalLabel);
    }

    private sealed class FakeHistoryRehearsalLoader(IReadOnlyList<DisasterEvent> events)
        : IHistoryRehearsalLoader
    {
        public int LoadCount { get; private set; }

        public Task<HistoryRehearsalLoadResult> LoadAsync(
            HistorySettings history,
            ProviderSettings provider,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadCount++;
            return Task.FromResult(new HistoryRehearsalLoadResult(events, 0, 0));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FailingHistoryRehearsalLoader : IHistoryRehearsalLoader
    {
        public Task<HistoryRehearsalLoadResult> LoadAsync(
            HistorySettings history,
            ProviderSettings provider,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new HttpRequestException("履歴テスト失敗: HTTP 400");
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeEventSource : IEventSource
    {
        private readonly Queue<RawProviderMessage> _messages = [];

        public FakeEventSource(
            DateTimeOffset timestamp,
            ProviderConnectionState connectionState)
        {
            Connection = new ProviderConnectionSnapshot(connectionState, timestamp);
        }

        public ProviderConnectionSnapshot Connection { get; private set; }

        public event EventHandler<ProviderConnectionSnapshot>? ConnectionChanged;

        public ReconnectReason? LastReconnectReason { get; private set; }

        public void Enqueue(RawProviderMessage message)
        {
            ArgumentNullException.ThrowIfNull(message);
            _messages.Enqueue(message);
        }

        public async IAsyncEnumerable<RawProviderMessage> ReadAllAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            while (_messages.TryDequeue(out RawProviderMessage? message))
            {
                yield return message;
            }
        }

        public ValueTask StopAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetConnectionState(ProviderConnectionState.Stopped);
            return ValueTask.CompletedTask;
        }

        public void SetConnectionState(ProviderConnectionState state)
        {
            Connection = Connection with { State = state };
            ConnectionChanged?.Invoke(this, Connection);
        }

        public void RequestReconnect(ReconnectReason reason)
        {
            LastReconnectReason = reason;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FaultedActiveConfigurableEventSource :
        IEventSource,
        IProviderConfigurableEventSource
    {
        private readonly object _gate = new();
        private CancellationTokenSource? _readerStop;
        private int _readerActive;

        public ProviderConnectionSnapshot Connection { get; private set; } = new(
            ProviderConnectionState.Stopped,
            DateTimeOffset.UtcNow);

        public event EventHandler<ProviderConnectionSnapshot>? ConnectionChanged;

        public int ReadCount { get; private set; }

        public int StopCount { get; private set; }

        public bool IsReaderActive => Volatile.Read(ref _readerActive) != 0;

        public void ConfigureProvider(ProviderSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (IsReaderActive)
            {
                throw new InvalidOperationException(
                    "Information providers cannot be changed while reception is active.");
            }
        }

        public async IAsyncEnumerable<RawProviderMessage> ReadAllAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _readerActive, 1) != 0)
            {
                throw new InvalidOperationException("Only one test reader is allowed.");
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_gate)
            {
                _readerStop = stop;
                ReadCount++;
            }

            Transition(ProviderConnectionState.Faulted);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_readerStop, stop))
                    {
                        _readerStop = null;
                    }
                }

                Volatile.Write(ref _readerActive, 0);
                Transition(ProviderConnectionState.Stopped);
            }

            yield break;
        }

        public ValueTask StopAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CancellationTokenSource? stop;
            lock (_gate)
            {
                StopCount++;
                stop = _readerStop;
            }

            try
            {
                stop?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            return ValueTask.CompletedTask;
        }

        public void RequestReconnect(ReconnectReason reason)
        {
        }

        public ValueTask DisposeAsync() => StopAsync();

        private void Transition(ProviderConnectionState state)
        {
            Connection = new ProviderConnectionSnapshot(state, DateTimeOffset.UtcNow);
            ConnectionChanged?.Invoke(this, Connection);
        }
    }

    private sealed class FakeObsServer : IObsLocalViewServer
    {
        public event Action<int>? ClientCountChanged;

        public bool IsRunning { get; private set; }

        public int Port { get; private set; }

        public int ClientCount { get; private set; }

        public Dictionary<ObsViewChannel, int>? AudioClients { get; set; }

        public int GetAudioClientCount(ObsViewChannel channel) =>
            AudioClients is null ? ClientCount : AudioClients.GetValueOrDefault(channel);

        public int SnapshotIntervalMilliseconds { get; private set; } =
            ObsSettings.DefaultSnapshotIntervalMilliseconds;

        public string LastAudioCue { get; set; } = string.Empty;

        public string LastAudioPlaybackResult { get; set; } = "None";

        public DateTimeOffset? LastAudioPlaybackAtUtc { get; set; }

        public string OverlayUrl => IsRunning
            ? $"http://127.0.0.1:{Port}/overlay/?token=TEST"
            : string.Empty;

        public string EewUrl => IsRunning
            ? $"http://127.0.0.1:{Port}/eew/?token=TEST"
            : string.Empty;

        public string TsunamiUrl => IsRunning
            ? $"http://127.0.0.1:{Port}/tsunami/?token=TEST"
            : string.Empty;

        public string WeatherUrl => IsRunning
            ? $"http://127.0.0.1:{Port}/weather/?token=TEST"
            : string.Empty;

        public bool ExternalApiEnabled { get; set; }

        public bool RehearsalApiEnabled { get; set; }

        public string ExternalApiUrl => IsRunning && ExternalApiEnabled
            ? $"http://127.0.0.1:{Port}/api/v1/status?token=TEST"
            : string.Empty;

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public void UpdateSnapshotInterval(int milliseconds)
        {
            SnapshotIntervalMilliseconds = milliseconds;
        }

        public Task StartAsync(int port, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IsRunning = true;
            Port = port == 0 ? 18432 : port;
            StartCount++;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsRunning)
            {
                StopCount++;
            }

            IsRunning = false;
            Port = 0;
            SetClientCount(0);
            return Task.CompletedTask;
        }

        public void SetClientCount(int count)
        {
            ClientCount = count;
            ClientCountChanged?.Invoke(count);
        }

        public async ValueTask DisposeAsync() => await StopAsync();
    }
}
