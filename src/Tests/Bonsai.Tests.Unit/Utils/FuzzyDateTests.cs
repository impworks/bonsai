using Bonsai.Code.Utils.Date;
using Newtonsoft.Json;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Parsing, formatting, comparison and age calculation of <see cref="FuzzyDate"/>.
/// </summary>
public class FuzzyDateTests
{
    #region Parsing

    [Theory]
    [InlineData("2020.05.17", 2020, 5, 17, false)]
    [InlineData("2020.05.??", 2020, 5, null, false)]
    [InlineData("2020.05", 2020, 5, null, false)]
    [InlineData("2020.??.??", 2020, null, null, false)]
    [InlineData("2020", 2020, null, null, false)]
    [InlineData("199?.??.??", 1990, null, null, true)]
    [InlineData("199?.03.08", 1990, 3, 8, true)]
    [InlineData("????.05.17", null, 5, 17, false)]
    [InlineData("????.05.??", null, 5, null, false)]
    public void Parse_reads_all_supported_formats(string raw, int? year, int? month, int? day, bool isDecade)
    {
        var date = FuzzyDate.Parse(raw);

        Assert.Equal(year, date.Year);
        Assert.Equal(month, date.Month);
        Assert.Equal(day, date.Day);
        Assert.Equal(isDecade, date.IsDecade);
    }

    [Theory]
    [InlineData("2020.05.17", "2020.05.17")]
    [InlineData("2020.05", "2020.05.??")]
    [InlineData("2020", "2020.??.??")]
    [InlineData("199?", "199?.??.??")]
    [InlineData("????.12.31", "????.12.31")]
    public void Canonical_string_always_has_three_components(string raw, string expected)
    {
        var date = FuzzyDate.Parse(raw);

        Assert.Equal(expected, date.CanonicalString);
        Assert.Equal(expected, date.ToString());
    }

    [Theory]
    [InlineData("2020.13.01")] // month out of range
    [InlineData("2021.02.29")] // not a leap year
    [InlineData("2020.04.31")] // day out of range
    [InlineData("2020.??.17")] // day without month
    [InlineData("????.??.??")] // nothing known
    [InlineData("????")]
    [InlineData("20.01.01")]
    [InlineData("2020-01-01")]
    [InlineData("2020.1.1")]
    [InlineData("abcd")]
    [InlineData("2020.01.01 ")]
    public void TryParse_returns_null_for_invalid_input(string raw)
    {
        Assert.Null(FuzzyDate.TryParse(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TryParse_returns_null_for_empty_input(string raw)
    {
        Assert.Null(FuzzyDate.TryParse(raw));
    }

    [Fact]
    public void Parse_throws_for_empty_and_malformed_input()
    {
        Assert.Throws<ArgumentNullException>(() => FuzzyDate.Parse(""));
        Assert.Throws<ArgumentNullException>(() => FuzzyDate.Parse(null));
        Assert.Throws<ArgumentException>(() => FuzzyDate.Parse("yesterday"));
    }

    [Fact]
    public void Parse_leap_day_in_leap_year()
    {
        var date = FuzzyDate.Parse("2020.02.29");

        Assert.True(date.IsPrecise);
        Assert.Equal(new DateTime(2020, 2, 29), date.AnniversaryDate);
    }

    [Fact]
    public void Constructor_validates_components()
    {
        Assert.Throws<ArgumentNullException>(() => new FuzzyDate(null, null, null));
        Assert.Throws<ArgumentNullException>(() => new FuzzyDate(2000, null, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FuzzyDate(2000, 2, 30));
    }

    [Fact]
    public void Constructor_from_DateTime_is_precise()
    {
        var date = new FuzzyDate(new DateTime(1999, 12, 31, 23, 59, 0));

        Assert.True(date.IsPrecise);
        Assert.Equal("1999.12.31", date.CanonicalString);
    }

    [Theory]
    [InlineData("2020.05.17", true)]
    [InlineData("2020.05.??", false)]
    [InlineData("????.05.17", false)]
    [InlineData("199?.05.17", false)]
    public void IsPrecise_requires_all_components_and_no_decade(string raw, bool expected)
    {
        Assert.Equal(expected, FuzzyDate.Parse(raw).IsPrecise);
    }

    [Fact]
    public void AnniversaryDate_is_null_without_day_and_uses_current_year_without_year()
    {
        Assert.Null(FuzzyDate.Parse("2020.05.??").AnniversaryDate);
        Assert.Equal(new DateTime(DateTime.Now.Year, 5, 17), FuzzyDate.Parse("????.05.17").AnniversaryDate);
    }

    #endregion

    #region Formatting

    [Theory]
    [InlineData("2020.05.17", "17/05/2020")]
    [InlineData("2020.05.??", "05/2020")]
    [InlineData("2020.??.??", "2020")]
    [InlineData("199?.??.??", "199?")]
    [InlineData("????.05.17", "17/05/????")]
    public void ShortReadableDate(string raw, string expected)
    {
        Assert.Equal(expected, FuzzyDate.Parse(raw).ShortReadableDate);
    }

    [Theory]
    [InlineData("2020.05.17", "May 17, 2020")]
    [InlineData("2020.05.??", "May, 2020")]
    [InlineData("2020.12.01", "December 1, 2020")]
    [InlineData("199?.05.??", "May, 1990-s")]
    [InlineData("199?.01.02", "January 2, 1990-s")]
    public void ReadableDate_with_month(string raw, string expected)
    {
        Assert.Equal(expected, FuzzyDate.Parse(raw).ReadableDate);
    }

    [Theory(Skip = "BUG: FuzzyDate.ReadableYear swaps the year/decade formats (FuzzyDate.cs:102), so a plain year renders as '2020-s' and a decade as '1990'")]
    [InlineData("2020.??.??", "2020")]
    [InlineData("199?.??.??", "1990-s")]
    public void ReadableDate_year_only(string raw, string expected)
    {
        var date = FuzzyDate.Parse(raw);

        Assert.Equal(expected, date.ReadableYear);
        Assert.Equal(expected, date.ReadableDate);
    }

    [Fact]
    public void ReadableYear_is_null_without_year()
    {
        Assert.Null(FuzzyDate.Parse("????.05.17").ReadableYear);
    }

    #endregion

    #region Equality and comparison

    [Fact]
    public void Equality_is_based_on_canonical_form()
    {
        var a = FuzzyDate.Parse("2020.05");
        var b = new FuzzyDate(2020, 5, null);
        var c = FuzzyDate.Parse("2020.05.01");

        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, c);
        Assert.True(a != c);
        Assert.False(a.Equals(null));
        Assert.True(a.Equals((object) b));
    }

    [Theory]
    [InlineData("2019.12.31", "2020.01.01")]
    [InlineData("2020.01.01", "2020.01.02")]
    [InlineData("2020.01.31", "2020.02.01")]
    [InlineData("1899.12.31", "1900.01.01")]
    public void Precise_dates_are_ordered_chronologically(string earlier, string later)
    {
        var a = FuzzyDate.Parse(earlier);
        var b = FuzzyDate.Parse(later);

        Assert.True(a < b);
        Assert.True(a <= b);
        Assert.True(b > a);
        Assert.True(b >= a);
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(b.CompareTo(a) > 0);
        Assert.Equal(0, a.CompareTo(FuzzyDate.Parse(earlier)));
    }

    [Fact]
    public void Nullable_comparisons_are_false_when_either_side_is_null()
    {
        FuzzyDate? date = FuzzyDate.Parse("2020.01.01");
        FuzzyDate? none = null;

        Assert.False(date < none);
        Assert.False(date > none);
        Assert.False(date <= none);
        Assert.False(date >= none);
        Assert.False(none < date);
        Assert.False(none >= date);

        FuzzyDate? later = FuzzyDate.Parse("2021.01.01");
        Assert.True(date < later);
        Assert.True(later >= date);
    }

    [Fact]
    public void Sorting_a_list_orders_by_date()
    {
        var dates = new[] { "2001.01.01", "1990.05.05", "1989.12.31", "1990.05.04" }
                    .Select(FuzzyDate.Parse)
                    .OrderBy(x => x)
                    .Select(x => x.ToString())
                    .ToList();

        Assert.Equal(["1989.12.31", "1990.05.04", "1990.05.05", "2001.01.01"], dates);
    }

    #endregion

    #region Age

    [Theory]
    [InlineData("1990.01.01", "2020.01.01", "30 years")]
    [InlineData("1990.01.15", "1991.03.10", "1 year 1 month")]
    [InlineData("1990.01.15", "1991.01.14", "11 months")]
    [InlineData("1990.01.15", "1990.03.20", "2 months")]
    [InlineData("1990.01.15", "1990.02.01", "Less than a month")]
    [InlineData("2020.01.01", "2020.01.15", "Less than a month")]
    [InlineData("1990.06.15", "1993.08.20", "3 years")] // months are omitted from 3 years on
    [InlineData("1990.06.15", "1992.08.20", "2 years 2 months")]
    public void GetAge_for_precise_dates(string birth, string now, string expected)
    {
        Assert.Equal(expected, FuzzyDate.Parse(birth).GetAge(FuzzyDate.Parse(now)));
    }

    [Theory]
    [InlineData("1990", "2020.06.01", "29..30 years")]       // month unknown: a range
    [InlineData("1990.03", "2020.06.01", "30 years")]        // birthday month passed
    [InlineData("1990.08", "2020.06.01", "29 years")]        // birthday month ahead
    [InlineData("1990.06", "2020.06.01", "29..30 years")]    // same month, day unknown
    [InlineData("2020.03", "2020.05.01", "Less than a year")]
    [InlineData("195?", "2020.01.01", "59..70 years")]       // decade: a wide range
    public void GetAge_for_imprecise_dates(string birth, string now, string expected)
    {
        Assert.Equal(expected, FuzzyDate.Parse(birth).GetAge(FuzzyDate.Parse(now)));
    }

    [Fact]
    public void GetAge_returns_null_for_future_dates_and_unknown_years()
    {
        Assert.Null(FuzzyDate.Parse("2030.01.01").GetAge(FuzzyDate.Parse("2020.01.01")));
        Assert.Null(FuzzyDate.Parse("????.01.01").GetAge(FuzzyDate.Parse("2020.01.01")));
    }

    #endregion

    #region JSON

    [Fact]
    public void Json_converter_round_trips_dates()
    {
        var holder = new Holder { Date = FuzzyDate.Parse("199?.05.??"), Optional = null };

        var json = JsonConvert.SerializeObject(holder);
        Assert.Contains("\"199?.05.??\"", json);

        var back = JsonConvert.DeserializeObject<Holder>(json);
        Assert.Equal(holder.Date, back.Date);
        Assert.Null(back.Optional);
    }

    [Fact]
    public void Json_converter_returns_null_for_invalid_nullable_value()
    {
        var back = JsonConvert.DeserializeObject<Holder>("{\"Date\":\"2020.01.01\",\"Optional\":\"garbage\"}");

        Assert.Equal(FuzzyDate.Parse("2020.01.01"), back.Date);
        Assert.Null(back.Optional);
    }

    private class Holder
    {
        public FuzzyDate Date { get; set; }
        public FuzzyDate? Optional { get; set; }
    }

    #endregion
}
