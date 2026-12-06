using EEWTelop.Application.Configuration;
using EEWTelop.Application.Coordination;
using EEWTelop.Application.Display;
using EEWTelop.Application.Events;
using EEWTelop.Domain.Events;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EEWTelop.Application.Tests;

[TestClass]
public sealed class EventIngestionPipelineTests
{
    private const string LinkedQuakeId = "20260731205810";
    private const string ProvisionalTsunamiCaution = "念のため津波に注意してください。";

    [TestMethod]
    [DataRow(SourceMode.Production, 1, false, false, false)]
    [DataRow(SourceMode.Sandbox, 1, false, false, false)]
    [DataRow(SourceMode.HistoryRehearsal, 1, false, false, true)]
    [DataRow(SourceMode.HistoryRehearsal, 0, false, false, false)]
    [DataRow(SourceMode.HistoryRehearsal, 1, true, false, false)]
    [DataRow(SourceMode.HistoryRehearsal, 1, false, true, false)]
    public void HistoricalTsunamiRehearsalChecksValidityAtIssueTimeOnlyForDisplayableReports(
        SourceMode mode, int validityMinutes, bool explicitlyExpired, bool stateSnapshot, bool displays)
    {
        var clock = new FakeClock();
        DateTimeOffset issuedAt = clock.UtcNow.AddDays(-1);
        DateTimeOffset expiry = issuedAt.AddMinutes(validityMinutes);
        TsunamiEvent tsunami = CreateTsunamiReport(issuedAt, TsunamiGrade.Watch, mode, expireAt: expiry) with
        {
            IsExpired = explicitlyExpired,
        };
        var settings = DisplayEventFactory.Settings;
        var pipeline = new EventIngestionPipeline(new StubNormalizer(tsunami), new EventVersionCache(),
            new PageComposer(), new PriorityCoordinator(clock, settings), settings);
        pipeline.SetResumeDisplayCutoff(clock.UtcNow.AddMinutes(-1));
        var raw = new RawProviderMessage(tsunami.Provider, "test", mode, clock.UtcNow) { IsStateSnapshot = stateSnapshot };

        EventIngestionResult result = pipeline.Process(raw);

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.AreEqual(expiry, Assert.IsInstanceOfType<TsunamiEvent>(result.Event).ExpireAt);
        Assert.AreEqual(displays, result.Program is { Pages.Count: > 0 });
        Assert.AreEqual(displays, result.Snapshot?.CurrentProgram?.Kind == EventKind.Tsunami);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ResumeConfirmationReconcilesActiveAndReleasedTsunamiState(bool active)
    {
        var clock = new FakeClock();
        var settings = DisplayEventFactory.Settings;
        var coordinator = new PriorityCoordinator(clock, settings);
        DateTimeOffset issuedAt = clock.UtcNow;
        TsunamiEvent previous = CreateTsunamiReport(issuedAt, TsunamiGrade.Warning, SourceMode.Production);
        TsunamiEvent backlog = CreateTsunamiReport(issuedAt.AddMinutes(5), TsunamiGrade.MajorWarning, SourceMode.Production);
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(previous, backlog), new EventVersionCache(),
            new PageComposer(), coordinator, settings);
        Assert.IsNotNull(pipeline.Process(CreateRaw(clock, "initial")).Program);

        clock.Advance(TimeSpan.FromMinutes(105));
        DateTimeOffset cutoff = clock.UtcNow.AddMinutes(-1);
        pipeline.SetResumeDisplayCutoff(cutoff);
        Assert.IsNull(pipeline.Process(CreateRaw(clock, "old update")).Program);
        Assert.AreEqual(OverlayPriority.TsunamiWarning, coordinator.Evaluate().PersistentTsunami?.Priority);

        TsunamiEvent confirmed = new(backlog.Id, "jma-current-json", backlog.IssuedAt, clock.UtcNow,
            backlog.Signature, SourceMode.Production, backlog.Issue, active ? backlog.Areas : [], !active, null);
        EventIngestionResult? result = pipeline.ApplyConfirmedTsunamiAfterResume(confirmed, cutoff);

        Assert.IsNotNull(result);
        Assert.IsTrue(result.IsResumeCatchUp);
        Assert.AreEqual(active, result.IsTsunamiStateRefresh);
        Assert.AreEqual(!active, result.ClearTsunamiDisplay);
        Assert.AreEqual(active ? OverlayPriority.TsunamiWarning : (OverlayPriority?)null,
            coordinator.Evaluate().PersistentTsunami?.Priority);
        if (active) Assert.Contains("大津波警報", GetCaptions(result));
    }

    [TestMethod]
    [DataRow(true, "dmdata.jp", true)]
    [DataRow(false, "dmdata.jp", false)]
    [DataRow(false, "p2pquake", true)]
    public void ResumeBacklogClearsOnlyTheMatchingTsunamiOnRelease(bool sameEvent, string provider, bool clears)
    {
        var clock = new FakeClock();
        var settings = DisplayEventFactory.Settings;
        var coordinator = new PriorityCoordinator(clock, settings);
        TsunamiEvent active = CreateTsunamiReport(clock.UtcNow, TsunamiGrade.Warning, SourceMode.Production, provider: provider);
        TsunamiEvent release = CreateTsunamiReport(clock.UtcNow.AddMinutes(5), TsunamiGrade.Unknown,
            SourceMode.Production, cancelled: true, id: sameEvent ? active.Id : EventId.Create("other-tsunami"), provider: provider);
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(active, release), new EventVersionCache(),
            new PageComposer(), coordinator, settings);
        Assert.IsNotNull(pipeline.Process(CreateRaw(clock, "warning")).Program);
        clock.Advance(TimeSpan.FromMinutes(105));
        pipeline.SetResumeDisplayCutoff(clock.UtcNow.AddMinutes(-1));

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "old release"));

        Assert.IsNull(result.Program);
        Assert.AreEqual(clears, result.ClearTsunamiDisplay);
        Assert.AreEqual(!clears, coordinator.Evaluate().PersistentTsunami is not null);
    }

    [TestMethod]
    public void ReleasedCurrentTsunamiSnapshotIsAppliedSilentlyAfterResume()
    {
        var clock = new FakeClock();
        var settings = DisplayEventFactory.Settings;
        var coordinator = new PriorityCoordinator(clock, settings);
        TsunamiEvent active = CreateTsunamiReport(clock.UtcNow, TsunamiGrade.Warning, SourceMode.Production);
        TsunamiEvent release = CreateTsunamiReport(clock.UtcNow.AddMinutes(5), TsunamiGrade.Unknown,
            SourceMode.Production, cancelled: true) with { Areas = [], SnapshotObservations = [] };
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(active, release), new EventVersionCache(),
            new PageComposer(), coordinator, settings);
        Assert.IsNotNull(pipeline.Process(CreateRaw(clock, "warning")).Program);
        clock.Advance(TimeSpan.FromMinutes(105));
        pipeline.SetResumeDisplayCutoff(clock.UtcNow.AddMinutes(-1));

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "current state"));

        Assert.IsTrue(result.ClearTsunamiDisplay);
        Assert.IsTrue(result.IsResumeCatchUp);
        Assert.IsNull(result.Program);
        Assert.IsNull(coordinator.Evaluate().PersistentTsunami);
    }

    [TestMethod]
    public void ResumeConfirmationDoesNotReplaceAWarningReceivedAfterResume()
    {
        var clock = new FakeClock();
        var settings = DisplayEventFactory.Settings;
        var coordinator = new PriorityCoordinator(clock, settings);
        TsunamiEvent fresh = CreateTsunamiReport(clock.UtcNow, TsunamiGrade.Warning, SourceMode.Production);
        var pipeline = new EventIngestionPipeline(new StubNormalizer(fresh), new EventVersionCache(),
            new PageComposer(), coordinator, settings);
        DateTimeOffset cutoff = clock.UtcNow.AddMinutes(-1);
        pipeline.SetResumeDisplayCutoff(cutoff);
        Assert.IsNotNull(pipeline.Process(CreateRaw(clock, "fresh warning")).Program);
        TsunamiEvent staleClear = CreateTsunamiReport(fresh.IssuedAt.AddMinutes(-30), TsunamiGrade.Unknown,
            SourceMode.Production, cancelled: true);

        Assert.IsNull(pipeline.ApplyConfirmedTsunamiAfterResume(staleClear, cutoff));
        Assert.AreEqual(fresh.Id, coordinator.Evaluate().PersistentTsunami?.EventId);
    }

    [TestMethod]
    [DataRow(true, true, LinkedQuakeId, SourceMode.Production, TsunamiGrade.Watch, false, QuakeIssueType.ScalePrompt, true)]
    [DataRow(true, true, LinkedQuakeId, SourceMode.Production, TsunamiGrade.MajorWarning, false, QuakeIssueType.ScalePrompt, true)]
    [DataRow(false, true, LinkedQuakeId, SourceMode.Production, TsunamiGrade.Watch, false, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, false, LinkedQuakeId, SourceMode.Production, TsunamiGrade.Watch, false, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, true, "20260731205811", SourceMode.Production, TsunamiGrade.Watch, false, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, true, null, SourceMode.Production, TsunamiGrade.Watch, false, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, true, LinkedQuakeId, SourceMode.Sandbox, TsunamiGrade.Watch, false, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, true, LinkedQuakeId, SourceMode.Production, TsunamiGrade.Forecast, false, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, true, LinkedQuakeId, SourceMode.Production, TsunamiGrade.Warning, true, QuakeIssueType.ScalePrompt, false)]
    [DataRow(true, true, LinkedQuakeId, SourceMode.Production, TsunamiGrade.Warning, false, QuakeIssueType.DetailScale, false)]
    public void ScalePromptIsSuppressedOnlyForALinkedActiveTsunamiWarning(
        bool enabled, bool showTsunami, string? quakeId, SourceMode warningMode, TsunamiGrade grade,
        bool expired, QuakeIssueType issueType, bool suppressed)
    {
        var clock = new FakeClock();
        TsunamiEvent warning = CreateTsunamiReport(clock.UtcNow, grade, warningMode,
            expireAt: clock.UtcNow.AddSeconds(expired ? 1 : 60));
        QuakeEvent quake = DisplayEventFactory.CreateQuake(issueType,
            [DisplayEventFactory.Point(1, JmaScale.Four)], DomesticTsunami.Checking) with
        {
            JmaEarthquakeId = EventId.FromJmaEarthquakeId(quakeId),
        };
        var settings = DisplayEventFactory.Settings with
        {
            SuppressScalePromptWhenTsunamiWarningActive = enabled,
            OmitScalePromptCautionWhenTsunamiWarningActive = true,
        };
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(warning, quake), new EventVersionCache(),
            new PageComposer(), new PriorityCoordinator(clock, settings), settings, new FilterSettings(true, true, showTsunami));
        pipeline.Process(CreateRaw(clock, "warning"));
        clock.Advance(TimeSpan.FromSeconds(2));

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "quake"));

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.AreSame(quake, result.Event);
        Assert.AreEqual(suppressed, result.Program is null);
        if (suppressed)
        {
            Assert.IsNull(result.Snapshot);
            Assert.AreEqual(EventIngestionPipeline.ScalePromptSuppressionReason, result.DisplaySuppressionReason);
            Assert.IsNotNull(result.ReviewProgram);
            Assert.IsTrue(result.ReviewProgram.Pages.Any(page => page.AccessibleText.Contains(ProvisionalTsunamiCaution, StringComparison.Ordinal)));
        }
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public void LaterTsunamiWarningRemovesOnlyTheMatchingActiveOrQueuedScalePrompt(bool queued, bool matchingId)
    {
        var clock = new FakeClock();
        QuakeEvent quake = DisplayEventFactory.CreateQuake(QuakeIssueType.ScalePrompt) with
        {
            JmaEarthquakeId = EventId.Create(matchingId ? LinkedQuakeId : "20260731205811"),
        };
        TsunamiEvent warning = CreateTsunamiReport(clock.UtcNow, TsunamiGrade.Warning, SourceMode.Production);
        TsunamiEvent release = CreateTsunamiReport(clock.UtcNow.AddSeconds(1), TsunamiGrade.Forecast,
            SourceMode.Production, cancelled: true);
        var settings = DisplayEventFactory.Settings with { SuppressScalePromptWhenTsunamiWarningActive = true };
        var coordinator = new PriorityCoordinator(clock, settings);
        if (queued)
        {
            coordinator.Apply(CoordinatorTestSupport.Program("eew", EventKind.Eew, OverlayPriority.Eew));
        }
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(quake, warning, release,
            quake with { Signature = "new-scale-prompt" }), new EventVersionCache(), new PageComposer(), coordinator, settings);

        var first = pipeline.Process(CreateRaw(clock, "quake"));
        Assert.IsNotNull(first.Snapshot);
        Assert.AreEqual(queued, first.Snapshot.PendingPrograms.Any(program => program.Kind == EventKind.Quake));
        pipeline.Process(CreateRaw(clock, "warning"));

        CoordinatorSnapshot snapshot = coordinator.Evaluate();
        Assert.AreEqual(EventKind.Tsunami, snapshot.CurrentProgram?.Kind);
        Assert.AreEqual(!matchingId, snapshot.PendingPrograms.Any(program => program.Kind == EventKind.Quake));

        clock.Advance(TimeSpan.FromSeconds(1));
        pipeline.Process(CreateRaw(clock, "release"));
        Assert.IsNotNull(pipeline.Process(CreateRaw(clock, "new-quake")).Program);
    }

    [TestMethod]
    [DataRow(true, true, true, false, SourceMode.Production, TsunamiGrade.Watch, true)]
    [DataRow(true, true, true, false, SourceMode.Production, TsunamiGrade.Warning, true)]
    [DataRow(true, true, true, false, SourceMode.Production, TsunamiGrade.MajorWarning, true)]
    [DataRow(false, true, true, false, SourceMode.Production, TsunamiGrade.Watch, false)]
    [DataRow(true, false, true, false, SourceMode.Production, TsunamiGrade.Watch, false)]
    [DataRow(true, true, false, false, SourceMode.Production, TsunamiGrade.Watch, false)]
    [DataRow(true, true, true, true, SourceMode.Production, TsunamiGrade.Watch, false)]
    [DataRow(true, true, true, false, SourceMode.Sandbox, TsunamiGrade.Watch, false)]
    [DataRow(true, true, true, false, SourceMode.Production, TsunamiGrade.Forecast, false)]
    public void ScalePromptOmitsOnlyProvisionalCautionWhenLinkedWarningIsActive(
        bool enabled, bool showTsunami, bool matchingId, bool expires, SourceMode warningMode, TsunamiGrade grade, bool omitted)
    {
        var clock = new FakeClock();
        TsunamiEvent warning = CreateTsunamiReport(clock.UtcNow, grade, warningMode,
            expireAt: expires ? clock.UtcNow.AddSeconds(1) : null);
        const string otherComment = "今後の地震情報に注意してください。";
        QuakeEvent quake = DisplayEventFactory.CreateQuake(QuakeIssueType.ScalePrompt,
            [DisplayEventFactory.Point(1, JmaScale.Four)], DomesticTsunami.Checking,
            comment: ProvisionalTsunamiCaution + otherComment) with
        {
            JmaEarthquakeId = EventId.Create(matchingId ? LinkedQuakeId : "20260731205811"),
        };
        var settings = DisplayEventFactory.Settings with { OmitScalePromptCautionWhenTsunamiWarningActive = enabled };
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(warning, quake), new EventVersionCache(),
            new PageComposer(), new PriorityCoordinator(clock, settings), settings, new FilterSettings(true, true, showTsunami));

        pipeline.Process(CreateRaw(clock, "tsunami"));
        clock.Advance(TimeSpan.FromSeconds(1));
        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "quake"));

        Assert.AreSame(quake, result.Event);
        string captions = GetCaptions(result);
        Assert.AreEqual(!omitted, captions.Contains(ProvisionalTsunamiCaution, StringComparison.Ordinal));
        Assert.Contains("震度4", captions);
        Assert.Contains(otherComment, captions);
    }

    [TestMethod]
    [DataRow("VTSE41", TsunamiGrade.Watch, true, false)]
    [DataRow("VTSE41", TsunamiGrade.Forecast, false, false)]
    [DataRow("VTSE51", TsunamiGrade.Watch, true, true)]
    public void WarningReleaseAndDowngradeRestoreCautionButObservationCancellationDoesNot(
        string rawType, TsunamiGrade grade, bool cancelled, bool omit)
    {
        var clock = new FakeClock();
        TsunamiEvent warning = CreateTsunamiReport(clock.UtcNow, TsunamiGrade.Watch, SourceMode.Production);
        var update = CreateTsunamiReport(clock.UtcNow.AddSeconds(1), grade, SourceMode.Production, rawType, cancelled);
        QuakeEvent quake = DisplayEventFactory.CreateQuake(QuakeIssueType.ScalePrompt,
            [DisplayEventFactory.Point(1, JmaScale.Four)], DomesticTsunami.Unknown) with
        {
            JmaEarthquakeId = EventId.Create(LinkedQuakeId),
        };
        var settings = DisplayEventFactory.Settings with { OmitScalePromptCautionWhenTsunamiWarningActive = true };
        var pipeline = new EventIngestionPipeline(new QueueNormalizer(warning, update, quake), new EventVersionCache(),
            new PageComposer(), new PriorityCoordinator(clock, settings), settings);

        pipeline.Process(CreateRaw(clock, "warning"));
        clock.Advance(TimeSpan.FromSeconds(1));
        pipeline.Process(CreateRaw(clock, "update"));
        clock.Advance(TimeSpan.FromSeconds(1));

        string captions = GetCaptions(pipeline.Process(CreateRaw(clock, "quake")));
        Assert.AreEqual(!omit, captions.Contains(ProvisionalTsunamiCaution, StringComparison.Ordinal));
    }

    private static TsunamiEvent CreateTsunamiReport(DateTimeOffset time, TsunamiGrade grade, SourceMode mode,
        string rawType = "VTSE41", bool cancelled = false, DateTimeOffset? expireAt = null, EventId? id = null, string provider = "dmdata.jp") =>
        new(id ?? EventId.Create("tsunami-report"), provider, time, time, $"{rawType}:{time:O}", mode,
            new IssueInfo("気象庁", time, rawType, CorrectionType.None),
            [DisplayEventFactory.TsunamiArea(1, grade)], cancelled, expireAt)
        {
            JmaEarthquakeIds = [EventId.Create("20260731205000"), EventId.Create(LinkedQuakeId)],
        };

    private static string GetCaptions(EventIngestionResult result)
    {
        Assert.IsNotNull(result.Program);
        return string.Join('\n', result.Program.Pages.Select(static page => page.AccessibleText));
    }

    [TestMethod]
    [DataRow(false, false, true, false)]
    [DataRow(false, true, true, false)]
    [DataRow(true, false, true, true)]
    [DataRow(false, false, false, true)]
    public void RoutineCommentaryFilterPreservesReviewAndOtherEarthquakeInformation(
        bool enabled, bool stateSnapshot, bool routine, bool displays)
    {
        QuakeEvent quake = DisplayEventFactory.CreateQuake(QuakeIssueType.NankaiTroughCommentary,
            rawType: routine ? "VYSE52" : "VYSE51") with { IsRoutineNankaiCommentary = routine };
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        FilterSettings filter = AppSettings.CreateDefault().Filter;
        if (enabled) filter = filter with { ShowRoutineNankaiCommentary = true };
        var pipeline = new EventIngestionPipeline(new StubNormalizer(quake), new EventVersionCache(),
            new PageComposer(), coordinator, DisplayEventFactory.Settings, filter);

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "special") with { IsStateSnapshot = stateSnapshot });
        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.AreSame(quake, result.Event);
        Assert.AreEqual(displays, result.Program is not null);
        Assert.AreEqual(displays, coordinator.Evaluate().CurrentProgram is not null);
        if (!displays)
            Assert.IsTrue(result.ReviewProgram is { IsRoutineNankaiCommentary: true });
    }

    [TestMethod]
    [DataRow(QuakeIssueType.NankaiTroughTemporaryInformation, false, true, false)]
    [DataRow(QuakeIssueType.NankaiTroughCommentary, false, true, false)]
    [DataRow(QuakeIssueType.SubsequentEarthquakeAdvisory, false, true, true)]
    [DataRow(QuakeIssueType.NankaiTroughTemporaryInformation, true, false, true)]
    [DataRow(QuakeIssueType.SubsequentEarthquakeAdvisory, true, false, false)]
    [DataRow(QuakeIssueType.DetailScale, false, false, true)]
    public void SpecialQuakeFiltersIndependentlySuppressOutputAndPreserveReceivedBulletins(
        QuakeIssueType issueType, bool showNankai, bool showSubsequent, bool displays)
    {
        QuakeEvent quake = DisplayEventFactory.CreateQuake(issueType);
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        FilterSettings filter = AppSettings.CreateDefault().Filter with
        {
            ShowNankaiTroughInformation = showNankai,
            ShowSubsequentEarthquakeAdvisory = showSubsequent,
        };
        var pipeline = new EventIngestionPipeline(new StubNormalizer(quake), new EventVersionCache(),
            new PageComposer(), coordinator, DisplayEventFactory.Settings, filter);

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "special"));

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.AreSame(quake, result.Event);
        Assert.AreEqual(displays, result.Program is not null);
        Assert.AreEqual(displays, coordinator.Evaluate().CurrentProgram is not null);
        Assert.AreEqual(issueType, (result.Program ?? result.ReviewProgram)?.QuakeIssueType);
        Assert.AreEqual(displays, result.DisplaySuppressionReason is null);
    }

    [TestMethod]
    public void ProductionBlockDoesNotDisplayOrConsumeATestTelegram()
    {
        QuakeEvent earthquake = DisplayEventFactory.CreateQuake(QuakeIssueType.DetailScale,
            sourceMode: SourceMode.Sandbox);
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        var pipeline = new EventIngestionPipeline(new StubNormalizer(earthquake), new EventVersionCache(),
            new PageComposer(), coordinator, DisplayEventFactory.Settings) { BlockTestMessages = true };
        var raw = new RawProviderMessage("p2pquake", "{}", SourceMode.Production, clock.UtcNow);

        EventIngestionResult blocked = pipeline.Process(raw);

        Assert.AreEqual(EventIngestionStatus.Ignored, blocked.Status);
        Assert.IsNull(blocked.Program);
        Assert.IsNull(blocked.ReviewProgram);
        Assert.IsNull(coordinator.Evaluate().CurrentProgram);

        pipeline.BlockTestMessages = false;
        Assert.AreEqual(EventIngestionStatus.Accepted, pipeline.Process(raw).Status);
        Assert.AreEqual(SourceMode.Sandbox, coordinator.Evaluate().CurrentProgram?.SourceMode);
    }

    [TestMethod]
    public void QuakeRegionFilterOnlyChangesDisplayAndRetainsOriginalEventForApi()
    {
        QuakeEvent quake = DisplayEventFactory.CreateQuake(QuakeIssueType.DetailScale,
            [DisplayEventFactory.Point(1, JmaScale.Three, "東京都"),
             DisplayEventFactory.Point(2, JmaScale.SixUpper, "宮城県")], sourceMode: SourceMode.Sandbox);
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(new StubNormalizer(quake), new EventVersionCache(),
            new PageComposer(), new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings, new FilterSettings(true, true, true)
            { QuakePrefectureCodes = ["13"] });
        EventIngestionResult result = pipeline.Process(new RawProviderMessage("p2pquake", "{}", SourceMode.Sandbox, clock.UtcNow));
        Assert.AreSame(quake, result.Event);
        Assert.HasCount(2, ((QuakeEvent)result.Event!).Points);
        Assert.AreEqual(SourceMode.Sandbox, result.Program!.SourceMode);
        string text = string.Join("\n", result.Program.Pages.Select(page => page.AccessibleText));
        Assert.Contains("東京都固定市1", text);
        Assert.DoesNotContain("宮城県固定市2", text);
        Assert.AreEqual(JmaScale.SixUpper, ((QuakeEvent)result.Event).Earthquake.MaximumScale);
    }

    [TestMethod]
    public void LegacyAxisWeatherTelegramIsIgnoredBeforeVersioningAndDisplay()
    {
        DateTimeOffset issuedAt = new(2026, 8, 12, 8, 4, 9, TimeSpan.Zero);
        var legacy = new WeatherWarningEvent(
            EventId.Create("weather-VPWW54-test"),
            "axis",
            issuedAt,
            issuedAt,
            "legacy-signature",
            SourceMode.Production,
            new IssueInfo("JMA", issuedAt, "VPWW54", CorrectionType.None),
            "legacy warning",
            [WeatherItem("Test City", "0000000", "legacy warning", WeatherWarningLevel.Warning)],
            isCancelled: false);
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        var pipeline = new EventIngestionPipeline(
            new StubNormalizer(legacy),
            new EventVersionCache(),
            new PageComposer(),
            coordinator,
            DisplayEventFactory.Settings);
        var raw = new RawProviderMessage(
            "axis",
            "<Report />",
            SourceMode.Production,
            clock.UtcNow)
        {
            ContentFormat = RawProviderContentFormat.JmaXml,
        };

        EventIngestionResult result = pipeline.Process(raw);

        Assert.AreEqual(EventIngestionStatus.Ignored, result.Status);
        Assert.IsNull(result.Program);
        Assert.IsNull(result.Snapshot);
        Assert.IsNull(coordinator.Evaluate().CurrentProgram);
        Assert.AreEqual("AXIS旧形式気象電文", result.DisplaySuppressionReason);
    }

    [TestMethod]
    public void NormalizedEventIsComposedOnceAndDuplicateIsSuppressed()
    {
        QuakeEvent disasterEvent = DisplayEventFactory.CreateQuake(QuakeIssueType.DetailScale);
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new StubNormalizer(disasterEvent),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);
        var raw = new RawProviderMessage(
            "p2pquake",
            "{}",
            SourceMode.Production,
            clock.UtcNow);

        EventIngestionResult accepted = pipeline.Process(raw);
        EventIngestionResult duplicate = pipeline.Process(raw);

        Assert.AreEqual(EventIngestionStatus.Accepted, accepted.Status);
        Assert.IsNotNull(accepted.Program);
        Assert.IsNotNull(accepted.Snapshot);
        Assert.IsNotNull(accepted.ReceptionSummary);
        Assert.AreEqual(raw.ReceivedAt, accepted.ReceptionSummary.ReceivedAt);
        Assert.AreEqual(disasterEvent.ProviderCode, accepted.ReceptionSummary.ProviderCode);
        Assert.AreEqual(disasterEvent.Id.Value, accepted.ReceptionSummary.EventId);
        Assert.AreEqual("地震情報", accepted.ReceptionSummary.EventType);
        Assert.AreEqual("採用・表示", accepted.ReceptionSummary.ProcessingResult);
        Assert.AreEqual(EventIngestionStatus.Duplicate, duplicate.Status);
        Assert.IsNull(duplicate.Program);
        Assert.AreEqual("重複", duplicate.ReceptionSummary?.ProcessingResult);
    }

    [TestMethod]
    public void TrainingEventCannotSuppressMatchingProductionEvent()
    {
        QuakeEvent training = DisplayEventFactory.CreateQuake(
            QuakeIssueType.DetailScale, sourceMode: SourceMode.Sandbox);
        QuakeEvent production = DisplayEventFactory.CreateQuake(QuakeIssueType.DetailScale);
        var signatureBuilder = new EventSignatureBuilder();
        training = training with { Signature = signatureBuilder.Build(training) };
        production = production with { Signature = signatureBuilder.Build(production) };
        Assert.AreEqual(training.Signature, production.Signature);
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(training, production, production),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);

        EventIngestionResult trainingResult = pipeline.Process(CreateRaw(clock, "training"));
        EventIngestionResult productionResult = pipeline.Process(CreateRaw(clock, "production"));
        EventIngestionResult duplicate = pipeline.Process(CreateRaw(clock, "duplicate"));

        Assert.AreEqual(EventIngestionStatus.Accepted, trainingResult.Status);
        Assert.AreEqual(EventIngestionStatus.Accepted, productionResult.Status);
        Assert.IsNotNull(productionResult.Program);
        Assert.AreEqual(SourceMode.Production, productionResult.Program.SourceMode);
        Assert.AreEqual(EventIngestionStatus.Duplicate, duplicate.Status);
    }

    [TestMethod]
    public void PreDisplayEditingHoldsComposedProgramOutsideCoordinator()
    {
        QuakeEvent disasterEvent = DisplayEventFactory.CreateQuake(QuakeIssueType.DetailScale);
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        var pipeline = new EventIngestionPipeline(
            new StubNormalizer(disasterEvent),
            new EventVersionCache(),
            new PageComposer(),
            coordinator,
            DisplayEventFactory.Settings)
        {
            HoldBeforeDisplay = true,
        };

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "pre-display"));

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.IsTrue(result.AwaitingPreDisplayEdit);
        Assert.IsNotNull(result.Program);
        Assert.IsNull(result.Snapshot);
        Assert.IsNull(coordinator.Evaluate().CurrentProgram);
    }

    [TestMethod]
    public void IgnoredMessageRecordsOnlySafeEnvelopeFields()
    {
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new IgnoringNormalizer(),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);
        const string confidentialPayload = "本文はログへ出さない";
        var raw = new RawProviderMessage(
            "p2pquake",
            $$"""
              {
                "code": 554,
                "id": "event\n554",
                "issue": { "serial": "12" },
                "body": "{{confidentialPayload}}"
              }
              """,
            SourceMode.Sandbox,
            clock.UtcNow);

        EventIngestionResult result = pipeline.Process(raw);

        Assert.AreEqual(EventIngestionStatus.Ignored, result.Status);
        Assert.IsNotNull(result.ReceptionSummary);
        Assert.AreEqual(554, result.ReceptionSummary.ProviderCode);
        Assert.AreEqual("event 554", result.ReceptionSummary.EventId);
        Assert.AreEqual("不明", result.ReceptionSummary.EventType);
        Assert.AreEqual("対象外", result.ReceptionSummary.ProcessingResult);
        Assert.AreEqual("12", result.ReceptionSummary.ReportNumber);
        Assert.DoesNotContain(confidentialPayload, result.ReceptionSummary.ToLogMessage());
    }

    [TestMethod]
    public void MaximumIntensity2IsAcceptedButNotAddedToTheDisplayCoordinatorWhenFiltered()
    {
        QuakeEvent disasterEvent = DisplayEventFactory.CreateQuake(
            QuakeIssueType.DetailScale,
            [DisplayEventFactory.Point(1, JmaScale.Two)]);
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        var pipeline = new EventIngestionPipeline(
            new StubNormalizer(disasterEvent),
            new EventVersionCache(),
            new PageComposer(),
            coordinator,
            DisplayEventFactory.Settings,
            new FilterSettings(true, true, true, HideQuakeBelowIntensity3: true));
        var raw = new RawProviderMessage(
            "p2pquake",
            "{}",
            SourceMode.Production,
            clock.UtcNow);

        EventIngestionResult result = pipeline.Process(raw);

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.IsNotNull(result.Event);
        Assert.IsNull(result.Program);
        Assert.IsNull(result.Snapshot);
        Assert.IsNull(coordinator.Evaluate().CurrentProgram);
        Assert.AreEqual("最大震度フィルター", result.DisplaySuppressionReason);
        Assert.IsTrue(result.IsHiddenByDisplayFilter);
        Assert.IsNotNull(result.ReviewProgram);
        Assert.IsNotEmpty(result.ReviewProgram.Pages);
        Assert.IsNotNull(result.ReceptionSummary);
        Assert.Contains("採用・非表示", result.ReceptionSummary.ProcessingResult);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LowIntensityEewExplanationIsDisplayedOnlyWithExceptionEnabled(bool enabled)
    {
        const string comment = "この地震で緊急地震速報を発表しましたが、強い揺れは観測されませんでした。";
        QuakeEvent quake = DisplayEventFactory.CreateQuake(QuakeIssueType.DetailScale,
            [DisplayEventFactory.Point(1, JmaScale.One, "北海道")], comment: comment);
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        var pipeline = new EventIngestionPipeline(new StubNormalizer(quake), new EventVersionCache(),
            new PageComposer(), coordinator, DisplayEventFactory.Settings,
            new FilterSettings(true, true, true, HideQuakeBelowIntensity3: true)
            { ShowQuakeWithEewNoStrongShakingComment = enabled });

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "{}"));

        Assert.AreEqual(EventIngestionStatus.Accepted, result.Status);
        Assert.IsNotNull(result.Event);
        Assert.AreSame(quake, result.Event);
        Assert.IsFalse(result.Event.IsCancelled);
        if (enabled)
        {
            Assert.IsNotNull(result.Program);
            Assert.IsNotNull(coordinator.Evaluate().CurrentProgram);
            Assert.IsNull(result.DisplaySuppressionReason);
            Assert.IsTrue(result.Program.Pages.SelectMany(page => page.Blocks).Any(block =>
                block.PrimaryText.Contains("強い揺れは観測されませんでした", StringComparison.Ordinal)));
        }
        else
        {
            Assert.IsNull(result.Program);
            Assert.IsNull(coordinator.Evaluate().CurrentProgram);
            Assert.AreEqual("最大震度フィルター", result.DisplaySuppressionReason);
        }
    }

    [TestMethod]
    public void IntensityFilterShowsThreeAndKeepsUnknownMaximumForSafety()
    {
        var filter = new FilterSettings(true, true, true, HideQuakeBelowIntensity3: true);
        QuakeEvent intensityThree = DisplayEventFactory.CreateQuake(
            QuakeIssueType.DetailScale,
            [DisplayEventFactory.Point(1, JmaScale.Three)]);
        QuakeEvent unknown = DisplayEventFactory.CreateQuake(QuakeIssueType.Foreign);

        Assert.IsTrue(EventDisplayFilter.IsEnabled(filter, intensityThree));
        Assert.IsTrue(EventDisplayFilter.IsEnabled(filter, unknown));
    }

    [TestMethod]
    public void DefaultWeatherFilterKeepsWarningsAndTornadoButDropsOtherAdvisories()
    {
        WeatherWarningEvent weather = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem("熊本市", "4310000", "大雨特別警報", WeatherWarningLevel.SpecialWarning),
                WeatherItem("八代市", "4320200", "暴風警報", WeatherWarningLevel.Warning),
                WeatherItem("天草市", "4321500", "雷注意報", WeatherWarningLevel.Advisory),
                WeatherItem("宇城市", "4321300", "竜巻注意情報", WeatherWarningLevel.Advisory),
            ]);

        WeatherWarningEvent filtered = Assert.IsInstanceOfType<WeatherWarningEvent>(
            EventDisplayFilter.Apply(AppSettings.CreateDefault().Filter, weather));

        Assert.HasCount(3, filtered.Items);
        Assert.IsFalse(filtered.Items.Any(static item => item.KindName == "雷注意報"));
        Assert.IsTrue(filtered.Items.Any(static item => item.KindName == "竜巻注意情報"));
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void RegularAndDangerWarningsCanBeFilteredIndependently(bool warnings, bool dangerWarnings)
    {
        const string warning = "レベル３大雨警報";
        const string danger = "レベル４土砂災害危険警報";
        const string releasedDanger = "高潮危険警報";
        const string special = "レベル５大雨特別警報";
        WeatherWarningEvent weather = CreateWeatherInformation(WeatherInformationType.WarningAndAdvisory,
        [
            WeatherItem("倉敷市", "3320200", warning, WeatherWarningLevel.Warning),
            WeatherItem("岡山市", "3310000", danger, WeatherWarningLevel.Warning),
            WeatherItem("玉野市", "3320400", releasedDanger, WeatherWarningLevel.Warning, "解除") with { IsActive = false },
            WeatherItem("津山市", "3320300", special, WeatherWarningLevel.SpecialWarning),
        ]);
        var filter = AppSettings.CreateDefault().Filter with
        {
            WeatherWarnings = warnings,
            WeatherDangerWarnings = dangerWarnings,
        };
        var clock = new FakeClock();
        var settings = DisplayEventFactory.Settings;
        var pipeline = new EventIngestionPipeline(new StubNormalizer(weather), new EventVersionCache(), new PageComposer(),
            new PriorityCoordinator(clock, settings), settings, filter);

        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "weather"));

        Assert.AreSame(weather, result.Event);
        string captions = GetCaptions(result);
        Assert.AreEqual(warnings, captions.Contains(warning, StringComparison.Ordinal));
        Assert.AreEqual(dangerWarnings, captions.Contains(danger, StringComparison.Ordinal));
        Assert.AreEqual(dangerWarnings, captions.Contains(releasedDanger, StringComparison.Ordinal));
        Assert.Contains(special, captions);
        Assert.IsNotNull(result.ReceptionSummary);
        Assert.Contains(dangerWarnings ? "危険警報=0,警報=1" : "危険警報=2,警報=0",
            result.ReceptionSummary.WeatherDiagnostics);
    }

    [TestMethod]
    public void ContinuationOnlyWeatherCanBeHiddenAfterOtherDisplayFilters()
    {
        WeatherWarningEvent weather = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem(
                    "倉敷市",
                    "3320200",
                    "大雨警報",
                    WeatherWarningLevel.Warning,
                    "継続"),
                WeatherItem(
                    "岡山市",
                    "3310000",
                    "雷注意報",
                    WeatherWarningLevel.Advisory,
                    "発表"),
            ]);
        FilterSettings defaults = AppSettings.CreateDefault().Filter;

        Assert.IsNull(EventDisplayFilter.Apply(defaults, weather));
        Assert.AreEqual(
            "継続情報のみ",
            EventDisplayFilter.DescribeSuppression(defaults, weather));

        WeatherWarningEvent shown = Assert.IsInstanceOfType<WeatherWarningEvent>(
            EventDisplayFilter.Apply(
                defaults with { HideWeatherContinuationOnly = false },
                weather));
        Assert.HasCount(1, shown.Items);
        Assert.AreEqual("継続", shown.Items[0].Status);
    }

    [TestMethod]
    public void ContinuationFilterNeverHidesNewAnnouncementsOrReleases()
    {
        WeatherWarningEvent mixed = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem(
                    "倉敷市",
                    "3320200",
                    "大雨警報",
                    WeatherWarningLevel.Warning,
                    "継続"),
                WeatherItem(
                    "岡山市",
                    "3310000",
                    "洪水警報",
                    WeatherWarningLevel.Warning,
                    "発表"),
            ]);
        WeatherWarningEvent release = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [WeatherItem(
                "倉敷市",
                "3320200",
                "大雨警報",
                WeatherWarningLevel.Warning,
                "解除")]);

        Assert.IsNotNull(EventDisplayFilter.Apply(AppSettings.CreateDefault().Filter, mixed));
        Assert.IsNotNull(EventDisplayFilter.Apply(AppSettings.CreateDefault().Filter, release));
    }

    [TestMethod]
    public void WeatherPrefectureFilterUsesJmaAreaCodePrefix()
    {
        WeatherWarningEvent weather = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem("熊本市", "4310000", "大雨警報", WeatherWarningLevel.Warning),
                WeatherItem("札幌市", "0110000", "暴風警報", WeatherWarningLevel.Warning),
            ]);
        FilterSettings filter = AppSettings.CreateDefault().Filter with
        {
            WeatherPrefectureCode = "43",
        };

        WeatherWarningEvent filtered = Assert.IsInstanceOfType<WeatherWarningEvent>(
            EventDisplayFilter.Apply(filter, weather));

        Assert.HasCount(1, filtered.Items);
        Assert.AreEqual("熊本市", filtered.Items[0].AreaName);
    }

    [TestMethod]
    public void WeatherPrefectureFilterAcceptsMultipleSelectedPrefectures()
    {
        WeatherWarningEvent weather = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem("札幌市", "0110000", "暴風警報", WeatherWarningLevel.Warning),
                WeatherItem("東京都千代田区", "1310100", "大雨警報", WeatherWarningLevel.Warning),
                WeatherItem("熊本市", "4310000", "大雨警報", WeatherWarningLevel.Warning),
            ]);
        FilterSettings filter = AppSettings.CreateDefault().Filter with
        {
            WeatherPrefectureCodes = ["01", "43"],
        };

        WeatherWarningEvent filtered = Assert.IsInstanceOfType<WeatherWarningEvent>(
            EventDisplayFilter.Apply(filter, weather));

        Assert.HasCount(2, filtered.Items);
        Assert.IsTrue(filtered.Items.Any(static item => item.AreaName == "札幌市"));
        Assert.IsTrue(filtered.Items.Any(static item => item.AreaName == "熊本市"));
        Assert.IsFalse(filtered.Items.Any(static item => item.AreaName == "東京都千代田区"));
    }

    [TestMethod]
    public void WeatherBulletinTypesHaveIndependentFilters()
    {
        FilterSettings filter = AppSettings.CreateDefault().Filter with
        {
            WeatherRecordShortRain = false,
            WeatherDisasterPreventionBulletins = true,
        };
        WeatherWarningEvent recordRain = CreateWeatherInformation(
            WeatherInformationType.RecordShortDurationHeavyRain,
            [WeatherItem("熊本県", "430000", "記録的短時間大雨情報", WeatherWarningLevel.Warning)]);
        WeatherWarningEvent bulletin = CreateWeatherInformation(
            WeatherInformationType.DisasterPreventionBulletin,
            [WeatherItem("熊本県", "430000", "気象防災速報", WeatherWarningLevel.Warning)]);

        Assert.IsNull(EventDisplayFilter.Apply(filter, recordRain));
        Assert.IsNotNull(EventDisplayFilter.Apply(filter, bulletin));
    }

    [TestMethod]
    public void UnknownActiveWeatherKindFailsSafeAsWarningInsteadOfDisappearing()
    {
        WeatherWarningEvent weather = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [WeatherItem("検証市", "9990000", "将来追加された警報", WeatherWarningLevel.Unknown)]);
        FilterSettings filter = AppSettings.CreateDefault().Filter with
        {
            WeatherWarnings = true,
            WeatherAdvisories = false,
        };

        WeatherWarningEvent filtered = Assert.IsInstanceOfType<WeatherWarningEvent>(
            EventDisplayFilter.Apply(filter, weather));

        Assert.HasCount(1, filtered.Items);
        Assert.AreEqual(WeatherWarningLevel.Unknown, filtered.Items[0].Level);
    }

    [TestMethod]
    public void UnchangedFilteredWeatherDisplayIsKeptForReviewButNotDisplayedAgain()
    {
        WeatherWarningEvent first = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem(
                    "倉敷市",
                    "3320200",
                    "レベル３大雨警報",
                    WeatherWarningLevel.Warning,
                    "継続"),
                WeatherItem(
                    "岡山市",
                    "3310000",
                    "雷注意報",
                    WeatherWarningLevel.Advisory,
                    "継続"),
            ]) with
        {
            Signature = "weather-revision-1",
        };
        WeatherWarningEvent advisoryChanged = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [
                WeatherItem(
                    "倉敷市",
                    "3320200",
                    "レベル３大雨警報",
                    WeatherWarningLevel.Warning,
                    "継続"),
                WeatherItem(
                    "岡山市",
                    "3310000",
                    "雷注意報",
                    WeatherWarningLevel.Advisory,
                    "解除"),
            ]) with
        {
            Signature = "weather-revision-2",
        };
        FilterSettings filter = AppSettings.CreateDefault().Filter with
        {
            WeatherWarnings = true,
            WeatherAdvisories = false,
            HideWeatherContinuationOnly = false,
        };
        var clock = new FakeClock();
        var coordinator = new PriorityCoordinator(clock, DisplayEventFactory.Settings);
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, advisoryChanged),
            new EventVersionCache(),
            new PageComposer(),
            coordinator,
            DisplayEventFactory.Settings,
            filter);

        EventIngestionResult displayed = pipeline.Process(CreateRaw(clock, "first"));
        EventIngestionResult unchanged = pipeline.Process(CreateRaw(clock, "advisory-changed"));

        Assert.IsNotNull(displayed.Program);
        Assert.IsNotNull(displayed.Snapshot);
        Assert.IsNull(unchanged.Program);
        Assert.IsNull(unchanged.Snapshot);
        Assert.IsNotNull(unchanged.ReviewProgram);
        Assert.AreEqual("表示対象の変更なし", unchanged.DisplaySuppressionReason);
        Assert.IsFalse(unchanged.IsHiddenByDisplayFilter);
        Assert.AreEqual(0, unchanged.DisplayedItemCount);
        Assert.IsNotNull(unchanged.ReceptionSummary);
        Assert.Contains(
            "採用・非表示(表示対象の変更なし)",
            unchanged.ReceptionSummary.ProcessingResult);
        Assert.AreEqual(
            displayed.Program.ProgramId,
            coordinator.Evaluate().CurrentProgram?.ProgramId);
    }

    [TestMethod]
    public void ChangedFilteredWeatherDisplayIsDisplayedNormally()
    {
        WeatherWarningEvent first = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [WeatherItem(
                "倉敷市",
                "3320200",
                "レベル３大雨警報",
                WeatherWarningLevel.Warning,
                "継続")]) with
        {
            Signature = "weather-visible-revision-1",
        };
        WeatherWarningEvent warningChanged = CreateWeatherInformation(
            WeatherInformationType.WarningAndAdvisory,
            [WeatherItem(
                "岡山市",
                "3310000",
                "レベル３大雨警報",
                WeatherWarningLevel.Warning,
                "継続")]) with
        {
            Signature = "weather-visible-revision-2",
        };
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, warningChanged),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings,
            AppSettings.CreateDefault().Filter with
            {
                HideWeatherContinuationOnly = false,
            });

        pipeline.Process(CreateRaw(clock, "first"));
        EventIngestionResult changed = pipeline.Process(CreateRaw(clock, "warning-changed"));

        Assert.IsNotNull(changed.Program);
        Assert.IsNotNull(changed.Snapshot);
        Assert.IsNull(changed.ReviewProgram);
        Assert.IsNull(changed.DisplaySuppressionReason);
        Assert.IsTrue(changed.Program.Pages.Any(static page =>
            page.AccessibleText.Contains("岡山市", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void TwoIndependentEewWarningsAreComposedIntoOneStackedProgram()
    {
        DateTimeOffset firstTime = new(2026, 8, 9, 12, 0, 0, TimeSpan.FromHours(9));
        EewEvent first = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-a",
            hypocenterName: "山梨県東部",
            issuedAt: firstTime,
            signature: "EEW-A-1");
        EewEvent second = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-b",
            hypocenterName: "東京湾",
            issuedAt: firstTime.AddSeconds(1),
            signature: "EEW-B-1");
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, second),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);

        pipeline.Process(CreateRaw(clock, "first"));
        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "second"));

        Assert.IsNotNull(result.Program);
        Assert.StartsWith("concurrent-eew:", result.Program.ProgramId);
        Assert.HasCount(1, result.Program.Pages);
        DisplayPage page = result.Program.Pages[0];
        Assert.AreEqual(2, page.Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeader));
        Assert.IsTrue(page.Blocks.Any(static block => block.PrimaryText.Contains("山梨県東部")));
        Assert.IsTrue(page.Blocks.Any(static block => block.PrimaryText.Contains("東京湾")));
        Assert.DoesNotContain("P2P", page.AccessibleText);
        Assert.IsFalse(page.AccessibleText.Contains("dmdata", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void ContinuedReportUpdatesItsExistingEewSlotWithoutDuplicatingIt()
    {
        DateTimeOffset firstTime = new(2026, 8, 9, 12, 0, 0, TimeSpan.FromHours(9));
        EewEvent first = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-a",
            hypocenterName: "山梨県東部",
            issuedAt: firstTime,
            signature: "EEW-A-1");
        EewEvent continued = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-a",
            hypocenterName: "山梨県東部（更新）",
            issuedAt: firstTime.AddSeconds(1),
            signature: "EEW-A-2");
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, continued),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);

        pipeline.Process(CreateRaw(clock, "first"));
        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "continued"));

        Assert.IsNotNull(result.Program);
        DisplayPage page = result.Program.Pages[0];
        Assert.AreEqual(1, page.Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeader));
        Assert.IsTrue(page.Blocks.Any(static block => block.PrimaryText.Contains("山梨県東部（更新）")));
    }

    [TestMethod]
    public void ClearingDisplayAlsoClearsRememberedConcurrentEewSlots()
    {
        DateTimeOffset firstTime = new(2026, 8, 9, 12, 0, 0, TimeSpan.FromHours(9));
        EewEvent first = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-a",
            issuedAt: firstTime,
            signature: "EEW-A-1");
        EewEvent second = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-b",
            issuedAt: firstTime.AddSeconds(1),
            signature: "EEW-B-1");
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, second),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);

        pipeline.Process(CreateRaw(clock, "first"));
        pipeline.ClearTransientState();
        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "second"));

        Assert.IsNotNull(result.Program);
        Assert.AreEqual(1, result.Program.Pages[0].Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeader));
        Assert.IsFalse(result.Program.ProgramId.StartsWith("concurrent-eew:", StringComparison.Ordinal));
    }

    [TestMethod]
    public void CancellingOneConcurrentEewReplacesOnlyThatSlotWithCancellation()
    {
        DateTimeOffset firstTime = new(2026, 8, 9, 12, 0, 0, TimeSpan.FromHours(9));
        EewEvent first = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-a",
            hypocenterName: "山梨県東部",
            issuedAt: firstTime,
            signature: "EEW-A-1");
        EewEvent second = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-b",
            hypocenterName: "東京湾",
            issuedAt: firstTime.AddSeconds(1),
            signature: "EEW-B-1");
        EewEvent cancellation = DisplayEventFactory.CreateEew(
            cancelled: true,
            eventId: "eew-warning-a",
            issuedAt: firstTime.AddSeconds(2),
            signature: "EEW-A-CANCEL");
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, second, cancellation),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);

        pipeline.Process(CreateRaw(clock, "first"));
        pipeline.Process(CreateRaw(clock, "second"));
        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "cancel"));

        Assert.IsNotNull(result.Program);
        Assert.AreEqual(1, result.Program.Pages[0].Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeader));
        Assert.AreEqual(1, result.Program.Pages[0].Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeaderCancel));
        Assert.IsTrue(result.Program.Pages[0].Blocks.Any(static block =>
            block.PrimaryText.Contains("東京湾")));
        Assert.IsTrue(result.Program.Pages[0].Blocks.Any(static block =>
            block.PrimaryText.Contains("先ほどの、緊急地震速報を取り消します")));
    }

    [TestMethod]
    public void CancellingBothConcurrentEewsShowsTwoCancellationCards()
    {
        DateTimeOffset firstTime = new(2026, 8, 9, 12, 0, 0, TimeSpan.FromHours(9));
        EewEvent first = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-a",
            issuedAt: firstTime,
            signature: "EEW-A-1");
        EewEvent second = DisplayEventFactory.CreateEew(
            eventId: "eew-warning-b",
            issuedAt: firstTime.AddSeconds(1),
            signature: "EEW-B-1");
        EewEvent cancelFirst = DisplayEventFactory.CreateEew(
            cancelled: true,
            eventId: "eew-warning-a",
            issuedAt: firstTime.AddSeconds(2),
            signature: "EEW-A-CANCEL");
        EewEvent cancelSecond = DisplayEventFactory.CreateEew(
            cancelled: true,
            eventId: "eew-warning-b",
            issuedAt: firstTime.AddSeconds(3),
            signature: "EEW-B-CANCEL");
        var clock = new FakeClock();
        var pipeline = new EventIngestionPipeline(
            new QueueNormalizer(first, second, cancelFirst, cancelSecond),
            new EventVersionCache(),
            new PageComposer(),
            new PriorityCoordinator(clock, DisplayEventFactory.Settings),
            DisplayEventFactory.Settings);

        pipeline.Process(CreateRaw(clock, "first"));
        pipeline.Process(CreateRaw(clock, "second"));
        pipeline.Process(CreateRaw(clock, "cancel-first"));
        EventIngestionResult result = pipeline.Process(CreateRaw(clock, "cancel-second"));

        Assert.IsNotNull(result.Program);
        Assert.AreEqual(2, result.Program.Pages[0].Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeaderCancel));
        Assert.AreEqual(0, result.Program.Pages[0].Blocks.Count(static block =>
            block.StyleToken == DisplayStyleTokens.EewHeader));
    }

    [TestMethod]
    public void ReceptionDiagnosticsCountReleasedAdvisoriesWithoutChangingFilter()
    {
        var weather = CreateWeatherInformation(WeatherInformationType.WarningAndAdvisory,
        [
            WeatherItem("熊本市", "43100", "大雨警報", WeatherWarningLevel.Warning),
            WeatherItem("熊本市", "43100", "暴風警報", WeatherWarningLevel.Warning, "継続"),
            WeatherItem("熊本市", "43100", "雷注意報", WeatherWarningLevel.Advisory, "解除") with { IsActive = false },
        ]);
        var summary = ReceptionLogSummary.Create(
            new RawProviderMessage("axis", "{}", SourceMode.Production, weather.ReceivedAt),
            weather, EventIngestionStatus.Accepted,
            filter: new FilterSettings(true, true, true) { WeatherWarnings = true, WeatherAdvisories = false });
        Assert.Contains("発表・切替=1,継続=1,解除・なし=1,その他=0", summary.ToLogMessage());
        Assert.Contains("特別警報=0,危険警報=0,警報=0,注意報=1,不明=0", summary.ToLogMessage());
    }

    private static RawProviderMessage CreateRaw(FakeClock clock, string payload) => new(
        "p2pquake",
        payload,
        SourceMode.Production,
        clock.UtcNow);

    private static WeatherWarningEvent CreateWeatherInformation(
        WeatherInformationType informationType,
        IReadOnlyList<WeatherWarningItem> items)
    {
        DateTimeOffset issuedAt = new(2026, 8, 10, 12, 0, 0, TimeSpan.FromHours(9));
        return new WeatherWarningEvent(
            EventId.Create($"weather-{informationType}"),
            "axis",
            issuedAt,
            issuedAt,
            $"signature-{informationType}",
            SourceMode.Production,
            new IssueInfo("気象庁", issuedAt, informationType.ToString(), CorrectionType.None),
            "熊本県に関する気象情報",
            items,
            isCancelled: false,
            informationType);
    }

    private static WeatherWarningItem WeatherItem(
        string areaName,
        string areaCode,
        string kindName,
        WeatherWarningLevel level,
        string status = "発表") => new(
        areaName,
        areaCode,
        kindName,
        string.Empty,
        level,
        status,
        IsActive: true);

    private sealed class StubNormalizer(DisasterEvent disasterEvent) : IEventNormalizer
    {
        public NormalizeResult Normalize(RawProviderMessage raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            return NormalizeResult.Success(disasterEvent);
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

    private sealed class QueueNormalizer(params DisasterEvent[] events) : IEventNormalizer
    {
        private readonly Queue<DisasterEvent> _events = new(events);

        public NormalizeResult Normalize(RawProviderMessage raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            return NormalizeResult.Success(_events.Dequeue());
        }
    }
}
