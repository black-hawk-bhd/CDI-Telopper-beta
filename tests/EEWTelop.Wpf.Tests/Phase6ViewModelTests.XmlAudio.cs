using EEWTelop.Application.Audio;
using EEWTelop.Application.Configuration;
using EEWTelop.Application.Events;
using EEWTelop.Domain.Events;
using EEWTelop.Infrastructure.Dmdata.Normalization;
using EEWTelop.Infrastructure.Operations;
using EEWTelop.Wpf.Bootstrap;
using EEWTelop.Wpf.Obs;
using EEWTelop.Wpf.Services;
using EEWTelop.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EEWTelop.Wpf.Tests;

public sealed partial class Phase6ViewModelTests
{
    [TestMethod]
    [DataRow("warning", true)]
    [DataRow("release", false)]
    [DataRow("unset", false)]
    [DataRow("disabled", false)]
    [DataRow("muted", false)]
    public async Task TsunamiXmlTestUsesOnlyEligibleConfiguredAudio(string condition, bool shouldPlay)
    {
        string directory = Directory.CreateTempSubdirectory("cdi-xml-audio-").FullName;
        try
        {
            string warning = OperationalFeaturesTests.FindRepositoryFile(
                "jmaxml_20261118_CDI-Telopper", "津波情報", "VTSE41", "32-39_11_02_250206_VTSE41.xml");
            string release = OperationalFeaturesTests.FindRepositoryFile(
                "jmaxml_20261118_CDI-Telopper", "津波情報", "VTSE41", "32-39_11_13_250206_VTSE41.xml");
            var library = new FileTestCaseLibrary(Path.Combine(directory, "library"));
            await library.ImportFilesAsync("津波警報の訓練", condition == "release" ? [warning, release] : [warning]);
            string sound = Path.Combine(directory, "configured.wav");
            await File.WriteAllBytesAsync(sound, [0]);
            AppSettings settings = AppSettings.CreateDefault() with
            {
                Audio = AudioSettings.Disabled with
                {
                    TestUsesProductionSound = condition != "disabled",
                    Muted = condition == "muted",
                    TsunamiAnnouncementMode = condition == "warning"
                        ? AudioAnnouncementMode.FirstAnnouncementOnly : AudioAnnouncementMode.Legacy,
                    TsunamiGradeCues = new Dictionary<TsunamiGrade, AudioCueSetting>
                    {
                        [TsunamiGrade.MajorWarning] = new(true, condition == "unset" ? string.Empty : sound),
                        [TsunamiGrade.Forecast] = new(true, sound),
                    },
                },
            };
            var normalizer = new JmaXmlEventNormalizer(new EventSignatureBuilder());
            AppServices services = CreateServices(ProviderConnectionState.Stopped,
                suppliedSettings: settings, suppliedNormalizer: normalizer,
                testCaseLibrary: library, audioPolicy: new AudioPolicy());
            DateTimeOffset now = services.Clock.UtcNow;
            var store = new ObsSnapshotStore(settings.Display, now);
            var server = new FakeObsServer();
            await using var vm = new ControlWindowViewModel(services, settings,
                new FakeConfirmationService(), new ImmediateUiDispatcher(), store, server);
            await WaitUntilAsync(() => server.StartCount == 1);
            server.SetClientCount(1);
            vm.SelectedLibraryCase = vm.TestLibraryCases.Single();

            for (int run = 0; run < (shouldPlay ? 2 : 1); run++)
            {
                long previousAudio = store.Read(ObsViewChannel.Tsunami, now).AudioSequence;
                vm.RunLibraryCaseCommand.Execute(null);
                await WaitUntilAsync(() => shouldPlay
                    ? store.Read(ObsViewChannel.Tsunami, now).AudioSequence > previousAudio
                    : vm.Logs.Any(entry => entry.Message.StartsWith(
                        "XMLテストの音声を送信しませんでした", StringComparison.Ordinal)));

                ObsViewSnapshot snapshot = store.Read(ObsViewChannel.Tsunami, now);
                Assert.IsTrue(snapshot.HasProgram);
                Assert.AreEqual(SourceMode.HistoryRehearsal, snapshot.SourceMode);
                Assert.AreEqual("テストライブラリ／訓練", snapshot.RehearsalLabel);
                if (condition == "release")
                {
                    Assert.IsTrue(snapshot.Blocks.Any(block =>
                        block.PrimaryText.Contains("解除されました", StringComparison.Ordinal)));
                }
                if (shouldPlay)
                {
                    Assert.IsGreaterThan(previousAudio, snapshot.AudioSequence);
                    Assert.AreEqual(nameof(AudioCueId.TsunamiMajorWarning), snapshot.AudioCue);
                    Assert.IsTrue(store.TryReadAudio(snapshot.AudioSequence, now, out ObsAudioPayload? payload));
                    Assert.AreEqual(sound, payload?.FilePath);
                    Assert.IsTrue(store.TryReportAudioPlayback(snapshot.AudioSequence, "Completed", now, out _));
                }
                else
                {
                    Assert.AreEqual(previousAudio, snapshot.AudioSequence);
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
