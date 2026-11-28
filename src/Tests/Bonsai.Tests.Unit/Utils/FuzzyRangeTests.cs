using Bonsai.Code.Utils.Date;
using Newtonsoft.Json;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Parsing, formatting and range arithmetic of <see cref="FuzzyRange"/>.
/// </summary>
public class FuzzyRangeTests
{
    // U+2014 (em dash) used by the en-US range format; built from its code to keep the source ASCII
    private static readonly string EmDash = ((char) 0x2014).ToString();

    [Theory]
    [InlineData("2000.01.01-2010.12.31", "2000.01.01", "2010.12.31")]
    [InlineData("2000.01.01-", "2000.01.01", null)]
    [InlineData("-2010.12.31", null, "2010.12.31")]
    [InlineData("199?-2005", "199?.??.??", "2005.??.??")]
    public void Parse_reads_open_and_closed_ranges(string raw, string start, string end)
    {
        var range = FuzzyRange.Parse(raw);

        Assert.Equal(start, range.RangeStart?.ToString());
        Assert.Equal(end, range.RangeEnd?.ToString());
    }

    [Theory]
    [InlineData("2010.01.01-2000.01.01")] // end before start
    [InlineData("2000.01.01")]            // no separator
    [InlineData("-")]                     // no dates at all
    [InlineData("2000.01.01-2001-2002")]  // too many parts
    [InlineData("2000.13.01-")]           // invalid date
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_returns_null_for_invalid_input(string raw)
    {
        Assert.Null(FuzzyRange.TryParse(raw));
    }

    [Fact]
    public void Parse_throws_for_invalid_input()
    {
        Assert.Throws<ArgumentNullException>(() => FuzzyRange.Parse(null));
        Assert.Throws<ArgumentException>(() => FuzzyRange.Parse("2000.01.01"));
        Assert.Throws<ArgumentException>(() => FuzzyRange.Parse("2010-2000"));
        Assert.Throws<ArgumentNullException>(() => FuzzyRange.Parse("-"));
    }

    [Theory]
    [InlineData("2000.01.01-2010.12.31")]
    [InlineData("2000.01.01-")]
    [InlineData("-2010.12.31")]
    public void ToString_round_trips(string raw)
    {
        Assert.Equal(raw, FuzzyRange.Parse(raw).ToString());
    }

    [Theory]
    [InlineData("2000.01.01-2010.12.31", "since 2000 until 2010")]
    [InlineData("2000.01.01-2000.05.05", "in 2000")]
    [InlineData("2000.01.01-", "since 2000")]
    [InlineData("-2010.12.31", "until 2010")]
    [InlineData("199?-", "since 1990-s")]
    [InlineData("199?-2005", "since 1990-s until 2005")]
    [InlineData("1985-199?", "since 1985 until 1990-s")]
    public void ShortReadableRange(string raw, string expected)
    {
        Assert.Equal(expected, FuzzyRange.Parse(raw).ShortReadableRange);
    }

    [Theory]
    [InlineData("2000.01.01-", "since January 1, 2000")]
    [InlineData("-2010.05", "until May, 2010")]
    [InlineData("2000.01.01-2010.05", "January 1, 2000 {dash} May, 2010")]
    public void ReadableRange(string raw, string expected)
    {
        Assert.Equal(expected.Replace("{dash}", EmDash), FuzzyRange.Parse(raw).ReadableRange);
    }

    [Fact]
    public void Constructor_from_DateTime_values()
    {
        var range = new FuzzyRange(new DateTime(2000, 1, 2), (DateTime?) null);

        Assert.Equal("2000.01.02-", range.ToString());
        Assert.Throws<ArgumentNullException>(() => new FuzzyRange((DateTime?) null, (DateTime?) null));
        Assert.Throws<ArgumentException>(() => new FuzzyRange(new DateTime(2001, 1, 1), new DateTime(2000, 1, 1)));
    }

    [Theory]
    [InlineData("2000.01.01-2010.12.31", "2000.01.01", true)]
    [InlineData("2000.01.01-2010.12.31", "2010.12.31", true)]
    [InlineData("2000.01.01-2010.12.31", "2005.06.07", true)]
    [InlineData("2000.01.01-2010.12.31", "1999.12.31", false)]
    [InlineData("2000.01.01-2010.12.31", "2011.01.01", false)]
    [InlineData("2000.01.01-", "2005.06.07", false)] // open ranges never contain anything
    [InlineData("-2010.12.31", "2005.06.07", false)]
    public void Contains_date(string range, string date, bool expected)
    {
        Assert.Equal(expected, FuzzyRange.Parse(range).Contains(FuzzyDate.Parse(date)));
    }

    [Fact]
    public void Contains_null_date_is_false()
    {
        Assert.False(FuzzyRange.Parse("2000.01.01-2010.12.31").Contains((FuzzyDate?) null));
    }

    [Fact]
    public void Contains_and_overlaps_ranges()
    {
        var outer = FuzzyRange.Parse("2000.01.01-2010.12.31");
        var inner = FuzzyRange.Parse("2002.01.01-2003.01.01");
        var crossing = FuzzyRange.Parse("2009.01.01-2012.01.01");
        var disjoint = FuzzyRange.Parse("2011.01.01-2012.01.01");

        Assert.True(outer.Contains(inner));
        Assert.False(outer.Contains(crossing));
        Assert.True(outer.Overlaps(crossing));
        Assert.True(outer.Overlaps(inner));
        Assert.False(outer.Overlaps(disjoint));
    }

    [Fact]
    public void Equality()
    {
        var a = FuzzyRange.Parse("2000.01.01-2010");
        var b = new FuzzyRange(FuzzyDate.Parse("2000.01.01"), FuzzyDate.Parse("2010.??.??"));
        var c = FuzzyRange.Parse("2000.01.01-");

        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a != c);
        Assert.False(a.Equals(null));
    }

    [Fact]
    public void CompareTo_orders_by_end_then_by_start()
    {
        var early = FuzzyRange.Parse("1990.01.01-2000.01.01");
        var lateEnd = FuzzyRange.Parse("1980.01.01-2005.01.01");
        var sameEndLaterStart = FuzzyRange.Parse("1995.01.01-2000.01.01");

        Assert.True(early.CompareTo(lateEnd) < 0);
        Assert.True(lateEnd.CompareTo(early) > 0);
        Assert.True(early.CompareTo(sameEndLaterStart) < 0);
        Assert.Equal(0, early.CompareTo(FuzzyRange.Parse("1990.01.01-2000.01.01")));
    }

    [Fact]
    public void CompareTo_puts_open_ended_ranges_before_closed_ones()
    {
        var open = FuzzyRange.Parse("2010.01.01-");
        var closed = FuzzyRange.Parse("1990.01.01-2000.01.01");

        Assert.True(open.CompareTo(closed) < 0);
        Assert.True(closed.CompareTo(open) > 0);
    }

    [Theory]
    [InlineData("2000.01.01-2010.12.31", "2000.01.01", "2010.12.31")]
    [InlineData("2000.01.01-", "2000.01.01", "")]
    [InlineData("-2010", "", "2010")]
    [InlineData("2000", "2000", "")]
    [InlineData("", "", "")]
    [InlineData(null, "", "")]
    public void TrySplit(string raw, string from, string to)
    {
        Assert.Equal([from, to], FuzzyRange.TrySplit(raw));
    }

    [Theory]
    [InlineData("2000", "2010", "2000-2010")]
    [InlineData("2000", null, "2000-")]
    [InlineData(null, "2010", "-2010")]
    [InlineData(null, null, "")]
    [InlineData("", "", "")]
    public void TryCombine(string from, string to, string expected)
    {
        Assert.Equal(expected, FuzzyRange.TryCombine(from, to));
    }

    [Fact]
    public void Json_converter_round_trips_ranges()
    {
        var holder = new Holder { Range = FuzzyRange.Parse("2000.01.01-") };

        var json = JsonConvert.SerializeObject(holder);
        Assert.Contains("\"2000.01.01-\"", json);

        var back = JsonConvert.DeserializeObject<Holder>(json);
        Assert.Equal(holder.Range, back.Range);
    }

    private class Holder
    {
        public FuzzyRange? Range { get; set; }
    }
}
