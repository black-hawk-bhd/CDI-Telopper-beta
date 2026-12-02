using System.Globalization;
using EEWTelop.Application.Configuration;
using EEWTelop.Application.Display;
using EEWTelop.Application.Formatting;

namespace EEWTelop.Application.History;

/// <summary>Presentation only: never reclassifies an event or erases its original label/badges.</summary>
public static class ReplayPresentation
{
    public static DisplayProgram Apply(
        DisplayProgram program,
        HistorySettings settings,
        DateTimeOffset issuedAt,
        bool isReplay,
        bool use12HourTime = false)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(settings);
        program = program with
        {
            HideInformationBadges = settings.HideInformationBadges,
            IsReplayPresentation = isReplay,
        };
        if (!isReplay || !settings.AppendIssuedAtPage || program.Pages.Count == 0)
            return program;

        // Always use the telegram's announcement time in JST, not its receipt or replay time.
        DateTimeOffset localTime = SubtitleTimeFormatter.ToJapanTime(issuedAt);
        string text = "これは" + localTime.ToString("M月d日", CultureInfo.InvariantCulture) +
            SubtitleTimeFormatter.Format(localTime, use12HourTime) + "発表の情報です";
        DisplayPage notice = new(0,
            [new DisplayBlock(string.Empty, text, string.Empty, DisplayStyleTokens.Comment)], text, null);
        DisplayPage[] pages = program.Pages.Append(notice).ToArray();
        for (int index = 0; index < pages.Length; index++)
        {
            pages[index] = pages[index] with { Index = index + 1 };
        }
        return program with { Pages = pages };
    }
}
