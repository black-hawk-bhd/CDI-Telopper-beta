using EEWTelop.Application.Configuration;
using EEWTelop.Application.Display;
using EEWTelop.Application.History;
using EEWTelop.Domain.Events;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EEWTelop.Application.Tests;

[TestClass]
public sealed class ReplayPresentationTests
{
    [TestMethod]
    public void DefaultsLeavePagesLabelsAndBadgesUntouched()
    {
        var settings = AppSettings.CreateDefault();
        DisplayProgram source = CreateProgram();
        DisplayProgram result = ReplayPresentation.Apply(source, settings.History, source.IssuedAt, true);
        Assert.AreSame(source.Pages, result.Pages);
        Assert.AreEqual(source.RehearsalLabel, result.RehearsalLabel);
        Assert.IsFalse(result.HideInformationBadges);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InformationBadgeOptionRetainsSourceMetadata(bool badges)
    {
        DisplayProgram source = CreateProgram();
        var options = AppSettings.CreateDefault().History with { HideInformationBadges = badges };
        DisplayProgram result = ReplayPresentation.Apply(source, options, source.IssuedAt, false);
        Assert.AreEqual(badges, result.HideInformationBadges);
        Assert.AreEqual(SourceMode.HistoryRehearsal, result.SourceMode);
        Assert.AreEqual("過去情報／訓練", result.RehearsalLabel);
        Assert.AreEqual("大雨警報", result.Pages[0].Blocks[0].Badge);
        Assert.AreEqual(source.Pages[0].AccessibleText, result.Pages[0].AccessibleText);
        Assert.IsFalse(source.HideInformationBadges);
    }

    [TestMethod]
    [DataRow(false, "01時02分")]
    [DataRow(true, "午前1時02分")]
    public void ReplayNoticeIsSeparateFinalPageWithJstAnnouncementTime(bool use12HourTime, string time)
    {
        DisplayProgram source = CreateProgram();
        var options = AppSettings.CreateDefault().History with { AppendIssuedAtPage = true };
        DateTimeOffset announced = new(2026, 10, 20, 16, 2, 0, TimeSpan.Zero);
        DisplayProgram result = ReplayPresentation.Apply(source, options, announced, isReplay: true, use12HourTime);
        Assert.HasCount(2, result.Pages);
        Assert.AreEqual($"これは10月21日{time}発表の情報です", result.Pages[^1].AccessibleText);
        Assert.AreEqual(2, result.Pages[^1].Index);
        Assert.AreSame(source.Pages[0].Blocks, result.Pages[0].Blocks);
        Assert.HasCount(1, result.Pages[1].Blocks);
        Assert.HasCount(1, source.Pages);
        Assert.AreEqual(source.IssuedAt, result.IssuedAt);
        Assert.AreEqual(source.EventId, result.EventId);
        Assert.AreEqual(source.SourceMode, result.SourceMode);
        Assert.AreEqual(TimeSpan.FromSeconds(8), HistoryReplayTiming.GetItemDuration(result,
            AppSettings.CreateDefault().Display with { PageDurationSeconds = 4 }, 1));
    }

    [TestMethod]
    public void NoticeIsNotAddedToOrdinaryTraining()
    {
        DisplayProgram source = CreateProgram();
        var options = AppSettings.CreateDefault().History with { AppendIssuedAtPage = true };
        Assert.AreSame(source.Pages, ReplayPresentation.Apply(source, options, source.IssuedAt, false).Pages);
    }

    private static DisplayProgram CreateProgram() => new("history", EventId.Create("test-history"),
        EventKind.WeatherWarning, SourceMode.HistoryRehearsal, DateTimeOffset.UnixEpoch,
        OverlayPriority.WeatherWarning,
        [new DisplayPage(1, [new DisplayBlock("大雨警報", "東京都｜継続中", "渋谷区", DisplayStyleTokens.WeatherWarning)],
            "大雨警報。東京都｜継続中。渋谷区", null)], DateTimeOffset.UnixEpoch, EndPolicy.AutoHide, "過去情報／訓練");
}
