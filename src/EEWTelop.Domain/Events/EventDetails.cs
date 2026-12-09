using System.Text.Json.Serialization;

namespace EEWTelop.Domain.Events;

public sealed record IssueInfo(
    string Source,
    DateTimeOffset IssuedAt,
    string RawType,
    CorrectionType Correction,
    string? Serial = null,
    string InformationType = "");

public sealed record HypocenterInfo(
    string Name,
    string ReducedName,
    double? Latitude,
    double? Longitude,
    int? DepthKilometers,
    double? Magnitude,
    string Condition,
    string MagnitudeDescription = "")
{
    public const string ProvisionalCondition = "仮定震源要素";
}

public sealed record EarthquakeInfo(
    DateTimeOffset OriginTime,
    DateTimeOffset? ArrivalTime,
    HypocenterInfo? Hypocenter,
    JmaScale MaximumScale,
    DomesticTsunami DomesticTsunami,
    ForeignTsunami ForeignTsunami)
{
    public bool OriginTimeIsKnown { get; init; } = true;
}

public sealed record QuakePoint(
    string Prefecture,
    string Address,
    bool IsArea,
    JmaScale Scale,
    string DisplayName)
{
    public string SeismicAreaCode { get; init; } = string.Empty;
    public string SeismicAreaName { get; init; } = string.Empty;
    public JmaScale SeismicAreaMaximumScale { get; init; } = JmaScale.Unknown;
    public string MunicipalityCode { get; init; } = string.Empty;
    public string MunicipalityName { get; init; } = string.Empty;
    public JmaScale MunicipalityMaximumScale { get; init; } = JmaScale.Unknown;
    public string StationCode { get; init; } = string.Empty;
    public bool IsNonJmaIntensityStation { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
}

public sealed record LongPeriodIntensityArea(
    string Prefecture,
    string Area,
    int Class);

public sealed record LongPeriodIntensityInfo(
    int MaximumClass,
    IReadOnlyList<LongPeriodIntensityArea> Areas);

public sealed record EewArea(
    string Prefecture,
    string Name,
    JmaScale ScaleFrom,
    int ScaleTo,
    EewWarningKind WarningKind,
    DateTimeOffset? ArrivalTime)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsForecastOnly { get; init; }
}

public sealed record EewIntensityRange(JmaScale From, JmaScale To, bool IsOpenEnded)
{
    public static EewIntensityRange? Create(JmaScale? from, JmaScale? to, bool isOpenEnded)
    {
        if (IsInvalidBound(from) || IsInvalidBound(to) || (from is null && to is null) ||
            from > to || (isOpenEnded && (from is null || to is not null)))
        {
            return null;
        }

        return new EewIntensityRange(from ?? JmaScale.Unknown, to ?? JmaScale.Unknown, isOpenEnded);
    }

    private static bool IsInvalidBound(JmaScale? bound) => bound is { } scale &&
        (scale is JmaScale.Unknown or JmaScale.FiveLowerOrMore || !Enum.IsDefined(scale));
}

public sealed record TsunamiFirstHeight(
    DateTimeOffset? ArrivalTime,
    string Condition);

public sealed record TsunamiMaximumHeight(
    string Description,
    double? ValueMeters,
    DateTimeOffset? ObservedAt = null,
    string Condition = "");

public sealed record TsunamiArea(
    TsunamiGrade Grade,
    bool Immediate,
    string Name,
    TsunamiFirstHeight? FirstHeight,
    TsunamiMaximumHeight? MaximumHeight)
{
    public TsunamiInformationRole Role { get; init; } = TsunamiInformationRole.ForecastArea;
    public TsunamiGrade? PreviousGrade { get; init; }
    public bool IsWarningDowngrade => (PreviousGrade, Grade) is
        (TsunamiGrade.MajorWarning, TsunamiGrade.Warning or TsunamiGrade.Watch) or
        (TsunamiGrade.Warning, TsunamiGrade.Watch);

    /// <summary>JMA forecast-area or observation-station code when supplied by the source.</summary>
    public string Code { get; init; } = string.Empty;

    public string ParentAreaName { get; init; } = string.Empty;

    /// <summary>JMA forecast-area code for station forecast/observation entries.</summary>
    public string ParentAreaCode { get; init; } = string.Empty;

    public DateTimeOffset? HighTideAt { get; init; }
}

public enum TsunamiInformationRole
{
    ForecastArea = 0,
    StationForecast,
    CoastalObservation,
    OffshoreObservation,
}

public enum WeatherWarningLevel
{
    Unknown = 0,
    Advisory = 1,
    Warning = 2,
    SpecialWarning = 3,
}

public enum WeatherInformationType
{
    WarningAndAdvisory = 0,
    RecordShortDurationHeavyRain,
    DisasterPreventionBulletin,
    TornadoAdvisory,
    RiverFlood,
}

public sealed record RiverFloodDistrict(string Station, string Prefecture, string PrefectureCode,
    string City, string CityCode, string SubCities);

public sealed record RiverFloodInfo(string RiverName, string Badge, int AlertLevel,
    IReadOnlyList<RiverFloodDistrict> Districts, IReadOnlyList<string> MainTexts);

public sealed record WeatherWarningItem(
    string AreaName,
    string AreaCode,
    string KindName,
    string KindCode,
    WeatherWarningLevel Level,
    string Status,
    bool IsActive)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDangerWarning => Level == WeatherWarningLevel.Warning &&
        (KindName.Contains("レベル４", StringComparison.Ordinal) ||
         KindName.Contains("レベル4", StringComparison.Ordinal) ||
         KindName.Contains("危険警報", StringComparison.Ordinal));
}

public enum VolcanoInformationType
{
    WarningForecast = 0,
    EruptionFlash,
}

public enum VolcanoAlertLevel
{
    Unknown = 0,
    Level1 = 1,
    Level2 = 2,
    Level3 = 3,
    Level4 = 4,
    Level5 = 5,
}

public sealed record VolcanoTargetArea(
    string Name,
    string Code,
    string KindName,
    string KindCode,
    string Status,
    string PreviousKindName = "",
    string PreviousKindCode = "");
