using Bonsai.Code.Utils;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Piecewise linear mapping of <see cref="Interpolator"/>.
/// </summary>
public class InterpolatorTests
{
    private static readonly IntervalMap[] Intervals =
    [
        new IntervalMap(0, 10, 0, 100),
        new IntervalMap(11, 20, 200, 300),
        new IntervalMap(21, 30, 50, 0) // descending destination
    ];

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 50)]
    [InlineData(10, 100)]
    [InlineData(11, 200)]
    [InlineData(20, 300)]
    [InlineData(21, 50)]
    [InlineData(30, 0)]
    [InlineData(23, 38)] // 50 - 50 * 2/9 = 38.9, truncated
    public void MapValue_uses_the_first_matching_interval(int value, int expected)
    {
        Assert.Equal(expected, Interpolator.MapValue(value, Intervals));
    }

    [Fact]
    public void MapValue_truncates_the_result()
    {
        // 1/3 of the way from 0 to 10 is 3.33
        Assert.Equal(3, Interpolator.MapValue(1, new IntervalMap(0, 3, 0, 10)));
    }

    [Fact]
    public void Overlapping_intervals_resolve_to_the_first_one()
    {
        var result = Interpolator.MapValue(5, new IntervalMap(0, 10, 0, 10), new IntervalMap(5, 15, 100, 200));
        Assert.Equal(5, result);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(31)]
    public void MapValue_throws_outside_all_intervals(int value)
    {
        Assert.Throws<ArgumentException>(() => Interpolator.MapValue(value, Intervals));
    }

    [Fact]
    public void IntervalMap_rejects_reversed_source()
    {
        Assert.Throws<ArgumentException>(() => new IntervalMap(10, 0, 0, 1));
    }

    [Fact]
    public void IntervalMap_includes_its_bounds()
    {
        var map = new IntervalMap(3, 7, 0, 1);

        Assert.False(map.Includes(2));
        Assert.True(map.Includes(3));
        Assert.True(map.Includes(7));
        Assert.False(map.Includes(8));
    }
}
