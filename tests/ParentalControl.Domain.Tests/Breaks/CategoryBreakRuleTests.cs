using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests.Breaks;

public class CategoryBreakRuleTests
{
    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(240, true)]
    [InlineData(241, false)]
    public void Use_minutes_range(int minutes, bool valid)
    {
        Assert.Equal(valid, CategoryBreakRule.IsValidUseMinutes(minutes));
        Assert.Equal(valid, new CategoryBreakRule(true, minutes, 15).IsValid);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    public void Break_minutes_range(int minutes, bool valid)
    {
        Assert.Equal(valid, CategoryBreakRule.IsValidBreakMinutes(minutes));
        Assert.Equal(valid, new CategoryBreakRule(false, 60, minutes).IsValid);
    }

    [Fact]
    public void System_has_no_Category_Break_Rule()
    {
        // Spec scenario "Rule for System refused".
        Assert.False(CategoryBreakRule.IsAllowedCategory(AppCategory.System));
        Assert.Equal("System cannot have a Category Break Rule.", CategoryBreakRule.Error(AppCategory.System, 60, 15));
        Assert.DoesNotContain(AppCategory.System, CategoryBreakRule.AllowedCategories);
    }

    [Fact]
    public void Each_other_category_can_have_a_rule()
    {
        Assert.Equal(
            [AppCategory.Games, AppCategory.Video, AppCategory.Social, AppCategory.Study, AppCategory.Creative, AppCategory.Unknown, AppCategory.Browser],
            CategoryBreakRule.AllowedCategories);
        Assert.Null(CategoryBreakRule.Error(AppCategory.Games, 60, 15));
    }

    [Fact]
    public void Unknown_category_number_is_refused()
    {
        Assert.False(CategoryBreakRule.IsAllowedCategory((AppCategory)99));
        Assert.Equal("The App Category is not known.", CategoryBreakRule.Error((AppCategory)99, 60, 15));
    }

    [Fact]
    public void Range_error_names_the_ranges()
    {
        Assert.Equal("A Category Break Rule must have 10 to 240 minutes of play and 5 to 120 minutes of break.",
            CategoryBreakRule.Error(AppCategory.Games, 60, 3));
    }

    [Fact]
    public void Form_default_is_off_45_and_10()
    {
        Assert.Equal(new CategoryBreakRule(false, 45, 10), CategoryBreakRule.FormDefault);
    }

    [Fact]
    public void Ranges_equal_the_session_Break_Rule()
    {
        Assert.Equal((BreakRule.MinUseMinutes, BreakRule.MaxUseMinutes, BreakRule.MinBreakMinutes, BreakRule.MaxBreakMinutes),
            (CategoryBreakRule.MinUseMinutes, CategoryBreakRule.MaxUseMinutes, CategoryBreakRule.MinBreakMinutes, CategoryBreakRule.MaxBreakMinutes));
    }
}
