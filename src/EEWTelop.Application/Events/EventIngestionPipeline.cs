using EEWTelop.Application.Configuration;
using EEWTelop.Application.Coordination;
using EEWTelop.Application.Display;
using EEWTelop.Domain.Events;
using System.Diagnostics;

namespace EEWTelop.Application.Events;

public sealed class EventIngestionPipeline
{
    public const string ScalePromptSuppressionReason = "同じ地震の津波注意報・警報発表中のため震度速報を非表示";

    private readonly IEventNormalizer _normalizer;
    private readonly IEventVersionCache _versionCache;
    private readonly IPageComposer _pageComposer;
    private readonly IDisplayCoordinator _displayCoordinator;
    private readonly ConcurrentEewProgramComposer _concurrentEewComposer = new();
    private readonly TsunamiEventStateAccumulator _tsunamiStateAccumulator = new();
    private readonly object _weatherDisplayStateGate = new();
    private readonly Dictionary<string, string> _weatherDisplayStates = new(StringComparer.Ordinal);
    private DisplaySettings _settings;
    private FilterSettings _filter;
    private long _weatherDisplayCutoffUtcTicks;
    private int _holdBeforeDisplay;
    private int _blockTestMessages;

    public bool HoldBeforeDisplay
    {
        get => Volatile.Read(ref _holdBeforeDisplay) != 0;
        set => Volatile.Write(ref _holdBeforeDisplay, value ? 1 : 0);
    }

    public bool BlockTestMessages
    {
        get => Volatile.Read(ref _blockTestMessages) != 0;
        set => Volatile.Write(ref _blockTestMessages, value ? 1 : 0);
    }

    public EventIngestionPipeline(
        IEventNormalizer normalizer,
        IEventVersionCache versionCache,
        IPageComposer pageComposer,
        IDisplayCoordinator displayCoordinator,
        DisplaySettings settings,
        FilterSettings? filter = null)
    {
        ArgumentNullException.ThrowIfNull(normalizer);
        ArgumentNullException.ThrowIfNull(versionCache);
        ArgumentNullException.ThrowIfNull(pageComposer);
        ArgumentNullException.ThrowIfNull(displayCoordinator);
        ArgumentNullException.ThrowIfNull(settings);
        _normalizer = normalizer;
        _versionCache = versionCache;
        _pageComposer = pageComposer;
        _displayCoordinator = displayCoordinator;
        _settings = settings;
        _filter = filter ?? new FilterSettings(true, true, true);
        if (_displayCoordinator is PriorityCoordinator coordinator)
            coordinator.SetSpecialQuakeFilters(_filter);
    }

    public void SetWeatherDisplayCutoff(DateTimeOffset earliestIssueTime) =>
        Volatile.Write(ref _weatherDisplayCutoffUtcTicks, earliestIssueTime.UtcTicks);

    public EventIngestionResult Process(RawProviderMessage raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        string traceId = Guid.NewGuid().ToString("N");
        DateTimeOffset startedAtUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        EventIngestionResult result = ProcessCore(raw, out TimeSpan normalizationElapsed);
        stopwatch.Stop();
        return result with
        {
            TraceId = traceId,
            ProcessingStartedAtUtc = startedAtUtc,
            NormalizationCompletedAtUtc = startedAtUtc + normalizationElapsed,
            ProcessingCompletedAtUtc = DateTimeOffset.UtcNow,
            ProcessingMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            RequiresReview = result.Issues.Any(issue => issue.Path == "eew.ordering.reviewRequired"),
            PreserveRawForReview = result.Issues.Any(issue => issue.Path.StartsWith("eew.ordering.", StringComparison.Ordinal)),
        };
    }

    private EventIngestionResult ProcessCore(RawProviderMessage raw, out TimeSpan normalizationElapsed)
    {
        var normalizationStopwatch = Stopwatch.StartNew();
        NormalizeResult normalized = _normalizer.Normalize(raw);
        normalizationStopwatch.Stop();
        normalizationElapsed = normalizationStopwatch.Elapsed;
        if (!normalized.IsSuccess || normalized.Event is null)
        {
            EventIngestionStatus status = normalized.Status == NormalizeStatus.Invalid
                ? EventIngestionStatus.Invalid
                : EventIngestionStatus.Ignored;
            return CreateResult(
                raw,
                status,
                null,
                null,
                null,
                normalized.Issues);
        }

        DisasterEvent receivedEvent = normalized.Event;
        if (BlockTestMessages &&
            (receivedEvent.SourceMode != SourceMode.Production || receivedEvent is EewEvent { IsTest: true }))
        {
            return CreateResult(raw, EventIngestionStatus.Ignored, receivedEvent, null, null,
                normalized.Issues, "本番接続中のためテスト電文を除外");
        }

        if (normalized.PreviewOnly && receivedEvent.SourceMode == SourceMode.Production)
        {
            return CreateResult(raw, EventIngestionStatus.Ignored, null, null, null, normalized.Issues,
                "確認専用電文に本番区分が設定されているため除外");
        }
        if (IsLegacyAxisWeatherTelegram(receivedEvent))
        {
            return CreateResult(
                raw,
                EventIngestionStatus.Ignored,
                receivedEvent,
                null,
                null,
                normalized.Issues,
                "AXIS旧形式気象電文");
        }

        // State-only sync must also seed a fresh API session when a signature was
        // restored from disk. It can never replay output; live duplicates still stop here.
        EventVersionDecision version = _versionCache.CheckAndAccept(receivedEvent);
        bool completeTsunami = receivedEvent is TsunamiEvent { SnapshotObservations: not null };
        bool revalidatedTsunami = completeTsunami && version.Disposition == EventVersionDisposition.Duplicate;
        if (version.Issue is not null)
            normalized = normalized with { Issues = [.. normalized.Issues, version.Issue] };
        if (!version.Accepted && !revalidatedTsunami &&
            !(raw.IsStateSnapshot && version.Disposition == EventVersionDisposition.Duplicate))
        {
            return CreateResult(
                raw,
                version.RequiresReview ? EventIngestionStatus.Ignored : EventIngestionStatus.Duplicate,
                receivedEvent,
                null,
                null,
                normalized.Issues,
                version.RequiresReview ? "要確認：緊急地震速報電文の更新順序を確定できません" : null);
        }

        if (normalized.PreviewOnly)
        {
            return CreateResult(raw, EventIngestionStatus.Accepted, receivedEvent, null, null,
                normalized.Issues, "テスト電文（確認のみ）") with
            {
                ReviewProgram = _pageComposer.Compose(receivedEvent, _settings),
            };
        }

        DisasterEvent disasterEvent = receivedEvent;
        if (receivedEvent is TsunamiEvent tsunami)
        {
            tsunami = _tsunamiStateAccumulator.ObserveWarningReport(tsunami);
            if (_settings.SuppressScalePromptWhenTsunamiWarningActive && _filter.Tsunami &&
                _displayCoordinator is PriorityCoordinator coordinator)
                coordinator.RemoveQuakePrograms(program => IsScalePromptSuppressed(program, raw.ReceivedAt));
            disasterEvent = completeTsunami ? tsunami : _tsunamiStateAccumulator.Merge(tsunami);
        }

        FilterSettings filter = _filter;
        DisasterEvent? displayEvent = EventDisplayFilter.Apply(filter, disasterEvent);
        if (disasterEvent is TsunamiEvent { SnapshotObservations: not null } snapshotTsunami &&
            (snapshotTsunami.IsExpired || snapshotTsunami.ExpireAt <= raw.ReceivedAt ||
             snapshotTsunami.Areas.Count == 0 && !snapshotTsunami.IsCancelled ||
             raw.IsStateSnapshot && snapshotTsunami.IsCancelled))
            return ClearTsunamiSnapshot(raw, snapshotTsunami, normalized.Issues);

        bool weatherFromBeforeResume = raw.SourceMode == SourceMode.Production &&
            disasterEvent is WeatherWarningEvent { SourceMode: SourceMode.Production } weatherReport &&
            weatherReport.IssuedAt.UtcTicks < Volatile.Read(ref _weatherDisplayCutoffUtcTicks);
        bool stateOnly = raw.IsStateSnapshot || weatherFromBeforeResume;
        // A stored telegram is rehearsed as it was issued. Its original validity window has not changed.
        DateTimeOffset expiryReferenceTime = raw.SourceMode == SourceMode.HistoryRehearsal &&
            disasterEvent.SourceMode == SourceMode.HistoryRehearsal ? disasterEvent.IssuedAt : raw.ReceivedAt;
        if (stateOnly || disasterEvent.IsExpired ||
            disasterEvent is TsunamiEvent { ExpireAt: { } expiry } && expiry <= expiryReferenceTime)
        {
            return CreateResult(raw, EventIngestionStatus.Accepted, disasterEvent,
                null, null, normalized.Issues, weatherFromBeforeResume
                    ? "復帰前の古い気象電文（字幕・音声なし）" : stateOnly
                    ? "外部連携：初期状態同期（字幕・音声なし）" : "情報の有効期限切れ（字幕・音声なし）") with
            {
                ReviewProgram = raw.IsStateSnapshot && displayEvent is QuakeEvent
                    ? _pageComposer.Compose(displayEvent, _settings) : ComposeSuppressedSpecialQuake(disasterEvent),
            };
        }
        if (displayEvent is null)
        {
            return CreateResult(
                raw,
                EventIngestionStatus.Accepted,
                disasterEvent,
                null,
                null,
                normalized.Issues,
                EventDisplayFilter.DescribeSuppression(filter, disasterEvent)) with
            {
                IsHiddenByDisplayFilter = true,
                ReviewProgram = disasterEvent.SourceMode == SourceMode.Production
                    ? _pageComposer.Compose(disasterEvent, _settings)
                    : ComposeSuppressedSpecialQuake(disasterEvent),
            };
        }

        DisplaySettings settings = _settings;
        bool linkedTsunamiWarningActive =
            (settings.SuppressScalePromptWhenTsunamiWarningActive || settings.OmitScalePromptCautionWhenTsunamiWarningActive) &&
            _filter.Tsunami && displayEvent is QuakeEvent { IssueType: QuakeIssueType.ScalePrompt } quake &&
            _tsunamiStateAccumulator.HasActiveWarningFor(quake.SourceMode, quake.JmaEarthquakeId, raw.ReceivedAt);
        if (linkedTsunamiWarningActive && settings.SuppressScalePromptWhenTsunamiWarningActive)
        {
            return CreateResult(raw, EventIngestionStatus.Accepted, disasterEvent, null, null,
                normalized.Issues, ScalePromptSuppressionReason) with
            {
                ReviewProgram = _pageComposer.Compose(displayEvent, settings),
            };
        }

        DisplayProgram program = _pageComposer.Compose(displayEvent, settings,
            linkedTsunamiWarningActive && settings.OmitScalePromptCautionWhenTsunamiWarningActive);
        if (completeTsunami && program.Pages.Count == 0)
            return ClearTsunamiSnapshot(raw, (TsunamiEvent)disasterEvent, normalized.Issues);
        if (revalidatedTsunami)
        {
            bool refreshDisplay = !HoldBeforeDisplay && !disasterEvent.IsCancelled;
            return CreateResult(raw, EventIngestionStatus.Accepted, disasterEvent,
                refreshDisplay ? program : null, refreshDisplay ? _displayCoordinator.Apply(program) : null,
                normalized.Issues, "津波情報の状態を確認しました") with { IsTsunamiStateRefresh = true };
        }
        if (displayEvent is EewEvent eew)
        {
            program = _concurrentEewComposer.Compose(eew, program, _settings);
        }
        if (!HoldBeforeDisplay &&
            displayEvent is WeatherWarningEvent
            {
                SourceMode: SourceMode.Production,
                InformationType: WeatherInformationType.WarningAndAdvisory,
            } weather &&
            IsUnchangedWeatherDisplay(weather, program))
        {
            return CreateResult(
                raw,
                EventIngestionStatus.Accepted,
                disasterEvent,
                null,
                null,
                normalized.Issues,
                "表示対象の変更なし") with
            {
                ReviewProgram = program,
            };
        }
        if (HoldBeforeDisplay)
        {
            return CreateResult(
                raw,
                EventIngestionStatus.Accepted,
                disasterEvent,
                program,
                null,
                normalized.Issues,
                null,
                CountItems(displayEvent)) with
            {
                AwaitingPreDisplayEdit = true,
            };
        }
        CoordinatorSnapshot snapshot = _displayCoordinator.Apply(program);
        if (snapshot.Decision.Kind == CoordinatorDecisionKind.IgnoredFilteredProgram)
        {
            return CreateResult(raw, EventIngestionStatus.Accepted, disasterEvent, null, null,
                normalized.Issues, snapshot.Decision.Message) with
            {
                IsHiddenByDisplayFilter = true,
                ReviewProgram = program,
            };
        }
        return CreateResult(
            raw,
            EventIngestionStatus.Accepted,
            disasterEvent,
            program,
            snapshot,
            normalized.Issues,
            null,
            CountItems(displayEvent));
    }

    private DisplayProgram? ComposeSuppressedSpecialQuake(DisasterEvent disasterEvent) =>
        EventDisplayFilter.GetSpecialQuakeSuppressionReason(_filter, disasterEvent) is not null
            ? _pageComposer.Compose(disasterEvent, _settings) : null;

    public bool IsScalePromptSuppressed(DisplayProgram program, DateTimeOffset now) =>
        _settings.SuppressScalePromptWhenTsunamiWarningActive && _filter.Tsunami &&
        _tsunamiStateAccumulator.HasActiveWarningFor(program.SourceMode, program.ScalePromptEarthquakeId, now);

    private EventIngestionResult ClearTsunamiSnapshot(RawProviderMessage raw, TsunamiEvent tsunami,
        IReadOnlyList<ValidationIssue> issues)
    {
        bool live = tsunami.SourceMode == SourceMode.Production;
        var snapshot = live ? _displayCoordinator.Clear(EventKind.Tsunami) : null;
        return CreateResult(raw, EventIngestionStatus.Accepted, tsunami, null, snapshot, issues,
            "表示できる有効な津波情報なし") with { ClearTsunamiDisplay = live };
    }

    private EventIngestionResult CreateResult(
        RawProviderMessage raw,
        EventIngestionStatus status,
        DisasterEvent? disasterEvent,
        DisplayProgram? program,
        CoordinatorSnapshot? snapshot,
        IReadOnlyList<ValidationIssue> issues) =>
        CreateResult(
            raw,
            status,
            disasterEvent,
            program,
            snapshot,
            issues,
            null,
            program is null ? 0 : CountItems(disasterEvent));

    private EventIngestionResult CreateResult(
        RawProviderMessage raw,
        EventIngestionStatus status,
        DisasterEvent? disasterEvent,
        DisplayProgram? program,
        CoordinatorSnapshot? snapshot,
        IReadOnlyList<ValidationIssue> issues,
        string? displaySuppressionReason,
        int displayedItemCount = 0) =>
        new(status, disasterEvent, program, snapshot, issues)
        {
            DisplaySuppressionReason = displaySuppressionReason,
            NormalizedItemCount = CountItems(disasterEvent),
            DisplayedItemCount = displayedItemCount,
            UnknownWeatherItemCount = disasterEvent is WeatherWarningEvent weather
                ? weather.Items.Count(static item =>
                    item.Level == WeatherWarningLevel.Unknown)
                : 0,
            ReceptionSummary = ReceptionLogSummary.Create(
                raw,
                disasterEvent,
                status,
                program is not null,
                displaySuppressionReason,
                CountItems(disasterEvent),
                displayedItemCount,
                disasterEvent is WeatherWarningEvent warning
                    ? warning.Items.Count(static item =>
                        item.Level == WeatherWarningLevel.Unknown)
                    : 0,
                _filter),
        };

    private static int CountItems(DisasterEvent? disasterEvent) => disasterEvent switch
    {
        WeatherWarningEvent weather => weather.Items.Count,
        TsunamiEvent tsunami => tsunami.Areas.Count,
        QuakeEvent quake => quake.Points.Count,
        EewEvent eew => eew.Areas.Count,
        VolcanoEvent volcano => volcano.TargetAreas.Count,
        null => 0,
        _ => 1,
    };

    private static bool IsLegacyAxisWeatherTelegram(DisasterEvent disasterEvent) =>
        disasterEvent is WeatherWarningEvent weather &&
        weather.Provider.Equals("axis", StringComparison.OrdinalIgnoreCase) &&
        (weather.Issue.RawType.Trim().Equals("VPWW53", StringComparison.OrdinalIgnoreCase) ||
            weather.Issue.RawType.Trim().Equals("VPWW54", StringComparison.OrdinalIgnoreCase));

    public void UpdateSettings(DisplaySettings settings, FilterSettings? filter = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        if (filter is not null)
        {
            if (_displayCoordinator is PriorityCoordinator coordinator)
                coordinator.SetSpecialQuakeFilters(filter);
            _filter = filter;
            ClearWeatherDisplayStates();
        }
        _displayCoordinator.UpdateSettings(settings);
    }

    public void ClearTransientState()
    {
        _concurrentEewComposer.Clear();
        _tsunamiStateAccumulator.Clear();
        ClearWeatherDisplayStates();
    }

    public void ClearTransientState(EventKind kind)
    {
        if (kind == EventKind.Eew)
        {
            _concurrentEewComposer.Clear();
        }

        if (kind == EventKind.Tsunami)
        {
            _tsunamiStateAccumulator.Clear();
        }

        if (kind == EventKind.WeatherWarning)
        {
            ClearWeatherDisplayStates();
        }
    }

    private bool IsUnchangedWeatherDisplay(
        WeatherWarningEvent weather,
        DisplayProgram program)
    {
        string stateKey = string.Join(
            '\u001f',
            weather.Provider,
            weather.Id.Value,
            weather.Issue.RawType);
        string displayState = string.Join(
            '\u001e',
            program.Pages.SelectMany(static page =>
                page.Blocks.Select(block => string.Join(
                    '\u001f',
                    page.Index,
                    block.Badge,
                    block.WeatherHeading,
                    block.PrimaryText,
                    block.SecondaryText,
                    block.StyleToken))));

        lock (_weatherDisplayStateGate)
        {
            if (_weatherDisplayStates.TryGetValue(stateKey, out string? previous) &&
                string.Equals(previous, displayState, StringComparison.Ordinal))
            {
                return true;
            }

            _weatherDisplayStates[stateKey] = displayState;
            return false;
        }
    }

    private void ClearWeatherDisplayStates()
    {
        lock (_weatherDisplayStateGate)
        {
            _weatherDisplayStates.Clear();
        }
    }
}

public enum EventIngestionStatus
{
    Accepted = 0,
    Duplicate,
    Ignored,
    Invalid,
}

public sealed record EventIngestionResult(
    EventIngestionStatus Status,
    DisasterEvent? Event,
    DisplayProgram? Program,
    CoordinatorSnapshot? Snapshot,
    IReadOnlyList<ValidationIssue> Issues)
{
    public ReceptionLogSummary? ReceptionSummary { get; init; }

    public string? DisplaySuppressionReason { get; init; }

    public bool IsHiddenByDisplayFilter { get; init; }

    public DisplayProgram? ReviewProgram { get; init; }

    public int NormalizedItemCount { get; init; }

    public int DisplayedItemCount { get; init; }

    public int UnknownWeatherItemCount { get; init; }

    public bool AwaitingPreDisplayEdit { get; init; }
    public bool IsTsunamiStateRefresh { get; init; }
    public bool ClearTsunamiDisplay { get; init; }

    public bool RequiresReview { get; init; }

    public bool PreserveRawForReview { get; init; }

    public string TraceId { get; init; } = string.Empty;

    public DateTimeOffset ProcessingStartedAtUtc { get; init; }

    public DateTimeOffset NormalizationCompletedAtUtc { get; init; }

    public DateTimeOffset ProcessingCompletedAtUtc { get; init; }

    public double ProcessingMilliseconds { get; init; }
}
