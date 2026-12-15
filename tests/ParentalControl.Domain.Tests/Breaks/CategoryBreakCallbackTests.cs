using System.Text;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests.Breaks;

public class CategoryBreakCallbackTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Round_trip()
    {
        var data = CategoryBreakCallback.Format(3, AppCategory.Video, Start);
        Assert.Equal($"cbk_end:3:1:{BreakPlanner.ToUnixSeconds(Start)}", data);
        Assert.True(CategoryBreakCallback.TryParse(data, out var user, out var category, out var start));
        Assert.Equal((3, AppCategory.Video, BreakPlanner.ToUnixSeconds(Start)), (user, category, start));
    }

    [Fact]
    public void Browser_has_the_number_7()
    {
        // category-allow-deny, design D11: the buttons of /break offer Browser.
        var data = CategoryBreakCallback.Format(3, AppCategory.Browser, Start);
        Assert.Equal($"cbk_end:3:7:{BreakPlanner.ToUnixSeconds(Start)}", data);
        Assert.True(CategoryBreakCallback.TryParse(data, out _, out var category, out _));
        Assert.Equal(AppCategory.Browser, category);
    }

    [Fact]
    public void Largest_data_fits_the_Telegram_limit()
    {
        var data = CategoryBreakCallback.Format(int.MaxValue, AppCategory.Unknown, DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));
        Assert.True(Encoding.UTF8.GetByteCount(data) <= 40, data);
        Assert.True(Encoding.UTF8.GetByteCount(data) <= CategoryBreakCallback.MaxBytes);
    }

    [Fact]
    public void Category_numbers_are_fixed()
    {
        // The button carries the number of the category; a new order of the enum would make an old button end another
        // category. Add a new category at the end only.
        Assert.Equal(0, (int)AppCategory.Games);
        Assert.Equal(1, (int)AppCategory.Video);
        Assert.Equal(2, (int)AppCategory.Social);
        Assert.Equal(3, (int)AppCategory.Study);
        Assert.Equal(4, (int)AppCategory.Creative);
        Assert.Equal(5, (int)AppCategory.System);
        Assert.Equal(6, (int)AppCategory.Unknown);
        Assert.Equal(7, (int)AppCategory.Browser);
        Assert.Equal(8, AppCategories.All.Count);
    }

    [Theory]
    [InlineData("cbk_end:3:5:1764597600")] // System
    [InlineData("cbk_end:3:8:1764597600")] // no such category
    [InlineData("cbk_end:3:-1:1764597600")]
    [InlineData("cbk_end:3:0")]
    [InlineData("cbk_end:3:0:1764597600:9")]
    [InlineData("brk_end:3:1764597600")]
    [InlineData("cbk_end:x:0:1764597600")]
    [InlineData("cbk_end:3:0:-5")]
    [InlineData("")]
    [InlineData(null)]
    public void Bad_data_is_refused(string? data)
    {
        Assert.False(CategoryBreakCallback.TryParse(data, out var user, out _, out var start));
        Assert.Equal(0, user);
        Assert.Equal(0, start);
    }

    [Fact]
    public void System_cannot_be_formatted()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CategoryBreakCallback.Format(3, AppCategory.System, Start));
    }
}
