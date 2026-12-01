using System.Globalization;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Breaks;

/// <summary>
/// The callback data of the Telegram button of the bot of the PC (Local Mode) that ends a Category Break:
/// <c>cbk_end:&lt;userId&gt;:&lt;categoryIndex&gt;:&lt;breakStartUnixSeconds&gt;</c> (change <c>category-breaks</c>,
/// design D8). The category index is the number of <see cref="AppCategory"/>; a test pins the numbers. The start time
/// binds the button to one Category Break, so that an old button does not end a later Category Break.
/// </summary>
public static class CategoryBreakCallback
{
    public const string Action = "cbk_end";

    /// <summary>The limit of Telegram for <c>callback_data</c>, in bytes.</summary>
    public const int MaxBytes = BreakCallback.MaxBytes;

    public static string Format(int userId, AppCategory category, DateTime breakStartUtc)
    {
        if (!CategoryBreakRule.IsAllowedCategory(category))
            throw new ArgumentOutOfRangeException(nameof(category), category, "System has no Category Break.");
        return string.Create(CultureInfo.InvariantCulture,
            $"{Action}:{userId}:{(int)category}:{BreakPlanner.ToUnixSeconds(breakStartUtc)}");
    }

    /// <summary>Parses the data of a button. It refuses System, an unknown category index and each other form.</summary>
    public static bool TryParse(string? data, out int userId, out AppCategory category, out long breakStartUnixSeconds)
    {
        userId = 0;
        category = AppCategory.Unknown;
        breakStartUnixSeconds = 0;
        if (string.IsNullOrEmpty(data)) return false;

        var parts = data.Split(':');
        if (parts.Length != 4
            || parts[0] != Action
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out userId)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || !long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out breakStartUnixSeconds))
        {
            userId = 0;
            breakStartUnixSeconds = 0;
            return false;
        }

        category = (AppCategory)index;
        if (!CategoryBreakRule.IsAllowedCategory(category))
        {
            category = AppCategory.Unknown;
            userId = 0;
            breakStartUnixSeconds = 0;
            return false;
        }
        return true;
    }
}
