using Bonsai.Areas.Front.Logic;
using Bonsai.Areas.Front.ViewModels.Calendar;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Bonsai.Tests.Unit.Helpers;

namespace Bonsai.Tests.Unit.Front;

/// <summary>
/// Birthdays, death and wedding anniversaries and one-time events on the seeded family.
/// </summary>
public class CalendarPresenterServiceTests
{
    [Fact]
    public async Task January_shows_birthdays_with_age()
    {
        await using var ts = await TestServices.CreateAsync();

        var month = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(2025, 1);

        Assert.Equal("January, 2025", month.Title);
        Assert.Equal(
            ["1: Birthday (35) / " + SeedPages.Root, "2: Birthday (33) / " + SeedPages.Wife],
            Describe(AllEvents(month))
        );
        Assert.Empty(month.FuzzyEvents);
    }

    [Fact]
    public async Task Month_grid_starts_on_monday_and_covers_whole_weeks()
    {
        await using var ts = await TestServices.CreateAsync();

        var month = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(2025, 1);

        // 2025-01-01 is a Wednesday: the grid runs from Mon 2024-12-30 to Sun 2025-02-02
        Assert.Equal(5, month.Weeks.Count);
        Assert.All(month.Weeks, w => Assert.Equal(7, w.Count));
        Assert.Equal([30, 31, 1, 2, 3, 4, 5], month.Weeks[0].Select(x => x.Day));
        Assert.Equal([false, false, true, true, true, true, true], month.Weeks[0].Select(x => x.IsActive));
        Assert.Equal([27, 28, 29, 30, 31, 1, 2], month.Weeks[4].Select(x => x.Day));
        Assert.False(month.Weeks[4][5].IsActive);

        var jan1 = month.Weeks[0][2];
        Assert.Equal(SeedPages.Root, Assert.Single(jan1.Events).RelatedPage.Title);
        Assert.Null(month.Weeks[0][0].Events);
    }

    [Fact]
    public async Task Month_starting_on_monday_has_no_leading_days()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        // 2024-07-01 is a Monday, 2024-07-31 a Wednesday
        var month = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(2024, 7);

        Assert.Equal(1, month.Weeks[0][0].Day);
        Assert.Equal(4, month.Weeks[^1][^1].Day);
    }

    [Fact]
    public async Task Birth_year_shows_the_birth_itself()
    {
        await using var ts = await TestServices.CreateAsync();

        var month = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(1990, 1);

        Assert.Equal(["1: Birth / " + SeedPages.Root], Describe(AllEvents(month)));
    }

    [Fact]
    public async Task Dead_people_get_death_anniversaries_but_no_birthdays()
    {
        await using var ts = await TestServices.CreateAsync();
        var svc = ts.Get<CalendarPresenterService>();

        // the father (born 1960.02.03, died 2010.03.02): no birthday in February, only the son
        var feb = await svc.GetMonthEventsAsync(2025, 2);
        Assert.Equal(["3: Birthday (13) / " + SeedPages.Son], Describe(AllEvents(feb)));

        var march = await svc.GetMonthEventsAsync(2025, 3);
        Assert.Equal(
            ["2: 15 death anniversary / " + SeedPages.Father, "4: Birthday (60) / " + SeedPages.Mother],
            Describe(AllEvents(march))
        );

        var deathYear = await svc.GetMonthEventsAsync(2010, 3);
        Assert.Contains("2: Death / " + SeedPages.Father, Describe(AllEvents(deathYear)));
    }

    [Fact]
    public async Task Ongoing_marriage_gives_a_single_wedding_anniversary()
    {
        await using var ts = await TestServices.CreateAsync();

        var may = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(2025, 5);
        var events = AllEvents(may);

        Assert.Equal(
            [
                "5: 15 wedding anniversary / " + SeedPages.Wedding,
                "6: Birthday (11) / " + SeedPages.Cat,
                "6: Birthday (60) / " + SeedPages.FatherInLaw
            ],
            Describe(events)
        );

        var wedding = events.Single(x => x.Type == CalendarEventType.Wedding);
        Assert.Equal(
            new[] { SeedPages.Root, SeedPages.Wife }.Order(),
            wedding.OtherPages.Select(x => x.Title).Order()
        );
    }

    [Fact]
    public async Task Wedding_year_shows_the_wedding_itself()
    {
        await using var ts = await TestServices.CreateAsync();

        var may = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(2010, 5);

        Assert.Contains("5: Wedding / " + SeedPages.Wedding, Describe(AllEvents(may)));
    }

    [Theory]
    [InlineData(1995, true)]  // the marriage 1987-2000 still lasted
    [InlineData(2001, false)] // ended before this month
    public async Task Ended_marriages_have_no_anniversaries_after_the_end(int year, bool expected)
    {
        await using var ts = await TestServices.CreateAsync();

        var feb = await ts.Get<CalendarPresenterService>().GetMonthEventsAsync(year, 2);

        Assert.Equal(expected, AllEvents(feb).Any(x => x.Type == CalendarEventType.Wedding));
    }

    [Fact]
    public async Task Day_events()
    {
        await using var ts = await TestServices.CreateAsync();

        var day = await ts.Get<CalendarPresenterService>().GetDayEventsAsync(2025, 5, 6);

        Assert.True(day.IsActive);
        Assert.Equal("2025.05.06", day.Date.ToString());
        Assert.Equal([SeedPages.Cat, SeedPages.FatherInLaw], day.Events.Select(x => x.RelatedPage.Title).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Imprecise_dates_and_one_time_events()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        var person = data.Person("Fuzzy Person", isMale: false, birth: "1980.07.??");
        var unknownYear = data.Person("Ageless Person", isMale: true, birth: "????.07.10");
        var decade = data.Person("Decade Person", isMale: true, birth: "196?.07.20");
        var evt = data.Page(PageType.Event, "Concert", factsJson: """{ "Main.Date": { "Value": "2020.07.15" } }""");
        await data.SaveAsync();

        var svc = ts.Get<CalendarPresenterService>();
        var month = await svc.GetMonthEventsAsync(2020, 7);

        var fuzzy = Assert.Single(month.FuzzyEvents);
        Assert.Equal("Birthday (40)", fuzzy.Title);
        Assert.Equal(person.Title, fuzzy.RelatedPage.Title);

        Assert.Equal(
            [
                "10: Birthday / " + unknownYear.Title,
                "15: Event / " + evt.Title,
                "20: Birthday / " + decade.Title
            ],
            Describe(AllEvents(month).Where(x => x.Day != null))
        );

        var oneTime = AllEvents(month).Single(x => x.Type == CalendarEventType.Event);
        Assert.Equal(evt.Key, oneTime.RelatedPage.Key);

        // one-time events are shown only in their own year
        Assert.DoesNotContain((await svc.GetMonthEventsAsync(2021, 7)).Weeks.SelectMany(x => x).SelectMany(x => x.Events ?? []), x => x.Type == CalendarEventType.Event);

        var fuzzyDay = await svc.GetDayEventsAsync(2020, 7, null);
        Assert.Equal(person.Title, Assert.Single(fuzzyDay.Events).RelatedPage.Title);
    }

    #region Helpers

    private static List<CalendarEventVM> AllEvents(CalendarMonthVM month)
    {
        return month.Weeks
                    .SelectMany(x => x)
                    .Where(x => x.IsActive && x.Events != null)
                    .SelectMany(x => x.Events)
                    .Concat(month.FuzzyEvents)
                    .ToList();
    }

    /// <summary>
    /// "Day: Title / Page" lines, ordered by day and page title.
    /// </summary>
    private static List<string> Describe(IEnumerable<CalendarEventVM> events)
    {
        return events.OrderBy(x => x.Day)
                     .ThenBy(x => x.RelatedPage.Title, StringComparer.Ordinal)
                     .Select(x => $"{x.Day}: {x.Title} / {x.RelatedPage.Title}")
                     .ToList();
    }

    #endregion
}
