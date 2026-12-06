using EEWTelop.Domain.Events;

namespace EEWTelop.Application.Events;

/// <summary>
/// Keeps the complementary VTSE41, VTSE51, and VTSE52 sections together
/// without allowing a detail telegram to erase the active warning forecast.
/// </summary>
public sealed class TsunamiEventStateAccumulator
{
    private const int MaximumStates = 32;
    private readonly object _gate = new();
    private readonly IEventSignatureBuilder _signatureBuilder;
    private readonly Dictionary<string, StateEntry> _states = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _recentKeys = [];
    private readonly Dictionary<SourceMode, TsunamiEvent> _latestWarningReports = [];

    public TsunamiEventStateAccumulator(IEventSignatureBuilder? signatureBuilder = null)
    {
        _signatureBuilder = signatureBuilder ?? new EventSignatureBuilder();
    }

    internal TsunamiEvent ObserveWarningReport(TsunamiEvent tsunami)
    {
        // Observation reports can carry the current grade, but cannot replace or release a warning.
        if (tsunami.Issue.RawType is "VTSE51" or "VTSE52") return tsunami;

        lock (_gate)
        {
            _latestWarningReports.TryGetValue(tsunami.SourceMode, out TsunamiEvent? previous);
            if (tsunami.SnapshotObservations is null &&
                previous is not null &&
                string.Equals(previous.Provider, tsunami.Provider, StringComparison.OrdinalIgnoreCase) &&
                tsunami.IssuedAt < previous.IssuedAt)
            {
                return tsunami;
            }

            // A forecast downgrade, release, or cleared snapshot replaces the prior state as well.
            _latestWarningReports[tsunami.SourceMode] = tsunami;
            return WithPreviousWarningGrades(tsunami, previous);
        }
    }

    public static TsunamiEvent WithPreviousWarningGrades(TsunamiEvent incoming, TsunamiEvent? previous)
    {
        if (previous is null || previous.Id != incoming.Id || previous.SourceMode != incoming.SourceMode ||
            !string.Equals(previous.Provider, incoming.Provider, StringComparison.OrdinalIgnoreCase) ||
            previous.IssuedAt > incoming.IssuedAt || incoming.IsCancelled || incoming.IsExpired ||
            previous.Issue.RawType is "VTSE51" or "VTSE52" || incoming.Issue.RawType is "VTSE51" or "VTSE52" ||
            !HasActiveWarning(previous, incoming.IssuedAt))
        {
            return incoming;
        }

        TsunamiArea[]? updatedAreas = null;
        for (int index = 0; index < incoming.Areas.Count; index++)
        {
            TsunamiArea area = incoming.Areas[index];
            if (area.Role != TsunamiInformationRole.ForecastArea || area.PreviousGrade is not null ||
                area.Grade is not (TsunamiGrade.Warning or TsunamiGrade.Watch))
            {
                continue;
            }

            TsunamiArea? earlierArea = previous.Areas.FirstOrDefault(candidate =>
                candidate.Role == TsunamiInformationRole.ForecastArea &&
                (area.Code.Length > 0 && candidate.Code.Length > 0 ? candidate.Code == area.Code : candidate.Name == area.Name));
            TsunamiArea withPreviousGrade = area with { PreviousGrade = earlierArea?.Grade };
            if (withPreviousGrade.IsWarningDowngrade)
            {
                updatedAreas ??= incoming.Areas.ToArray();
                updatedAreas[index] = withPreviousGrade;
            }
        }

        return updatedAreas is null ? incoming : incoming with { Areas = updatedAreas };
    }

    internal bool HasActiveWarningFor(SourceMode sourceMode, EventId? earthquakeId, DateTimeOffset now)
    {
        if (earthquakeId is not { } id) return false;

        lock (_gate)
        {
            return _latestWarningReports.TryGetValue(sourceMode, out TsunamiEvent? warning) &&
                warning.JmaEarthquakeIds.Contains(id) && HasActiveWarning(warning, now);
        }
    }

    internal TsunamiEvent? LatestWarning(SourceMode sourceMode)
    {
        lock (_gate) return _latestWarningReports.GetValueOrDefault(sourceMode);
    }

    internal void EndWarning(TsunamiEvent report)
    {
        lock (_gate)
        {
            if (report.IsCancelled && report.Provider == "p2pquake" &&
                _latestWarningReports.TryGetValue(report.SourceMode, out TsunamiEvent? previous) &&
                previous.Provider == report.Provider)
                Remove(BuildKey(previous));
            _latestWarningReports[report.SourceMode] = report;
            Remove(BuildKey(report));
        }
    }

    public static bool HasActiveWarning(TsunamiEvent warning, DateTimeOffset referenceTime) =>
        !warning.IsCancelled && !warning.IsExpired &&
        (warning.ExpireAt is null || warning.ExpireAt > referenceTime) && warning.Areas.Any(static area =>
            area.Role == TsunamiInformationRole.ForecastArea &&
            area.Grade is TsunamiGrade.Watch or TsunamiGrade.Warning or TsunamiGrade.MajorWarning);

    public TsunamiEvent Merge(TsunamiEvent incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        string key = BuildKey(incoming);
        lock (_gate)
        {
            if (incoming.IsCancelled)
            {
                if (incoming.Issue.RawType is "VTSE51" or "VTSE52")
                {
                    if (_states.TryGetValue(key, out var existing))
                    {
                        if (incoming.Issue.RawType == "VTSE51")
                        {
                            RemoveRole(existing.Areas, TsunamiInformationRole.CoastalObservation);
                            RemoveRole(existing.Areas, TsunamiInformationRole.StationForecast);
                        }
                        else RemoveRole(existing.Areas, TsunamiInformationRole.OffshoreObservation);
                    }
                }
                else Remove(key);
                return incoming;
            }

            if (!_states.TryGetValue(key, out StateEntry? entry))
            {
                entry = new StateEntry(_recentKeys.AddLast(key));
                _states.Add(key, entry);
                TrimStates();
            }
            else
            {
                _recentKeys.Remove(entry.KeyNode);
                _recentKeys.AddLast(entry.KeyNode);
            }

            ApplyIncoming(entry.Areas, incoming);

            TsunamiArea[] mergedAreas = entry.Areas.Values
                .OrderBy(static area => area.Role)
                .ToArray();
            var merged = new TsunamiEvent(
                incoming.Id,
                incoming.Provider,
                incoming.IssuedAt,
                incoming.ReceivedAt,
                signature: string.Empty,
                incoming.SourceMode,
                incoming.Issue,
                mergedAreas,
                isCancelled: false,
                incoming.ExpireAt,
                incoming.ObservationAsOf,
                incoming.Headline,
                incoming.Comment)
            {
                // This is a property of the telegram currently being rendered.
                // Do not retain it for later VTSE51/VTSE52 observation updates.
                WarningStateChanged = incoming.WarningStateChanged,
                IsExpired = incoming.IsExpired,
                JmaEarthquakeIds = incoming.JmaEarthquakeIds,
            };
            return merged with { Signature = _signatureBuilder.Build(merged) };
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _states.Clear();
            _recentKeys.Clear();
            _latestWarningReports.Clear();
        }
    }

    private static void ApplyIncoming(
        Dictionary<string, TsunamiArea> target,
        TsunamiEvent incoming)
    {
        TsunamiArea[] areas = incoming.Areas.ToArray();
        switch (incoming.Issue.RawType)
        {
            case "VTSE41":
                ReplaceRole(target, areas, TsunamiInformationRole.ForecastArea);
                break;
            case "VTSE51":
                AddMissingRole(target, areas, TsunamiInformationRole.ForecastArea);
                ReplaceRoleWhenPresent(target, areas, TsunamiInformationRole.StationForecast);
                ReplaceRoleWhenPresent(target, areas, TsunamiInformationRole.CoastalObservation);
                break;
            case "VTSE52":
                ReplaceRoleWhenPresent(target, areas, TsunamiInformationRole.OffshoreObservation);
                break;
            default:
                target.Clear();
                foreach (TsunamiArea area in areas)
                {
                    target[BuildAreaKey(area)] = area;
                }

                break;
        }
    }

    private static void ReplaceRole(
        Dictionary<string, TsunamiArea> target,
        IEnumerable<TsunamiArea> source,
        TsunamiInformationRole role)
    {
        RemoveRole(target, role);
        UpsertRole(target, source, role);
    }

    private static void ReplaceRoleWhenPresent(
        Dictionary<string, TsunamiArea> target,
        IReadOnlyCollection<TsunamiArea> source,
        TsunamiInformationRole role)
    {
        if (source.Any(area => area.Role == role))
        {
            ReplaceRole(target, source, role);
        }
    }

    private static void UpsertRole(
        Dictionary<string, TsunamiArea> target,
        IEnumerable<TsunamiArea> source,
        TsunamiInformationRole role)
    {
        foreach (TsunamiArea area in source.Where(area => area.Role == role))
        {
            target[BuildAreaKey(area)] = area;
        }
    }

    private static void AddMissingRole(
        Dictionary<string, TsunamiArea> target,
        IEnumerable<TsunamiArea> source,
        TsunamiInformationRole role)
    {
        foreach (TsunamiArea area in source.Where(area => area.Role == role))
        {
            target.TryAdd(BuildAreaKey(area), area);
        }
    }

    private static void RemoveRole(
        Dictionary<string, TsunamiArea> target,
        TsunamiInformationRole role)
    {
        foreach (string key in target
                     .Where(pair => pair.Value.Role == role)
                     .Select(static pair => pair.Key)
                     .ToArray())
        {
            target.Remove(key);
        }
    }

    private static string BuildAreaKey(TsunamiArea area) => string.Join(
        '\u001f',
        ((int)area.Role).ToString(System.Globalization.CultureInfo.InvariantCulture),
        area.ParentAreaName,
        area.Name);

    private static string BuildKey(TsunamiEvent tsunami) => string.Join(
        '\u001f',
        tsunami.Provider,
        ((int)tsunami.SourceMode).ToString(System.Globalization.CultureInfo.InvariantCulture),
        tsunami.Id.Value);

    private void Remove(string key)
    {
        if (_states.Remove(key, out StateEntry? entry))
        {
            _recentKeys.Remove(entry.KeyNode);
        }
    }

    private void TrimStates()
    {
        while (_states.Count > MaximumStates && _recentKeys.First is { } oldest)
        {
            _recentKeys.RemoveFirst();
            _states.Remove(oldest.Value);
        }
    }

    private sealed class StateEntry(LinkedListNode<string> keyNode)
    {
        public LinkedListNode<string> KeyNode { get; } = keyNode;

        public Dictionary<string, TsunamiArea> Areas { get; } = new(StringComparer.Ordinal);
    }
}
