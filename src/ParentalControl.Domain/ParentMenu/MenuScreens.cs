namespace ParentalControl.Domain.ParentMenu;

/// <summary>One button of the Parent Menu: its German label and its option code (<see cref="MenuCodes"/>).</summary>
public sealed record MenuButton(string Label, string Code);

/// <summary>
/// The buttons of each screen of the Parent Menu, row by row (change <c>telegram-menu</c>, design D1). Each screen
/// except the main menu ends with "Zurück", which always shows the main menu (design D9).
/// </summary>
public static class MenuScreens
{
    /// <summary>The countdown of the lock of the menu in seconds, the default of the lock of the parent.</summary>
    public const int LockSeconds = 15;

    private static readonly MenuButton Back = new(MenuTexts.BackButton, MenuCodes.Home);

    public static IReadOnlyList<IReadOnlyList<MenuButton>> Home(bool breakRunning)
    {
        var rows = new List<IReadOnlyList<MenuButton>>
        {
            new[] { new MenuButton(MenuTexts.StatusButton, MenuCodes.Status), new MenuButton(MenuTexts.TimeButton, MenuCodes.Time) },
            new[] { new MenuButton(MenuTexts.BedtimeButton, MenuCodes.Bedtime), new MenuButton(MenuTexts.BreaksButton, MenuCodes.Breaks) },
            new[] { new MenuButton(MenuTexts.LockButton, MenuCodes.Lock) },
        };
        if (breakRunning)
            rows.Add([new MenuButton(MenuTexts.EndBreakButton, MenuCodes.EndBreak)]);
        return rows;
    }

    public static IReadOnlyList<IReadOnlyList<MenuButton>> Time() =>
    [
        [
            new MenuButton(MenuTexts.GrantButton(15), MenuCodes.Grant15),
            new MenuButton(MenuTexts.GrantButton(30), MenuCodes.Grant30),
            new MenuButton(MenuTexts.GrantButton(60), MenuCodes.Grant60),
        ],
        [Back],
    ];

    public static IReadOnlyList<IReadOnlyList<MenuButton>> Bedtime() =>
    [
        [new MenuButton(MenuTexts.Plus30Button, MenuCodes.Bedtime30), new MenuButton(MenuTexts.Plus60Button, MenuCodes.Bedtime60)],
        [new MenuButton(MenuTexts.NoEndButton, MenuCodes.NoEnd)],
        [Back],
    ];

    public static IReadOnlyList<IReadOnlyList<MenuButton>> NoEndConfirm() =>
        [[new MenuButton(MenuTexts.NoEndConfirmButton, MenuCodes.NoEndConfirm)], [Back]];

    /// <param name="breaksOff">True if Breaks Off Today is on today.</param>
    /// <param name="feature">False for a PC without the Policy Feature <c>breaks_off_today</c>: no button.</param>
    public static IReadOnlyList<IReadOnlyList<MenuButton>> Breaks(bool breaksOff, bool feature)
    {
        if (!feature)
            return [[Back]];
        return
        [
            [breaksOff ? new MenuButton(MenuTexts.BreaksOnButton, MenuCodes.BreaksOn) : new MenuButton(MenuTexts.BreaksOffButton, MenuCodes.BreaksOff)],
            [Back],
        ];
    }

    public static IReadOnlyList<IReadOnlyList<MenuButton>> LockConfirm() =>
        [[new MenuButton(MenuTexts.LockConfirmButton, MenuCodes.LockConfirm)], [Back]];

    /// <summary>Only "Zurück": the status, a result, a screen without an action.</summary>
    public static IReadOnlyList<IReadOnlyList<MenuButton>> BackOnly() => [[Back]];

    /// <summary>
    /// A choice screen: one row for each label with the code <paramref name="prefix"/> + number, at most
    /// <see cref="MenuCodes.MaxChoices"/>, then "Alle" if <paramref name="withAll"/>, then "Zurück".
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<MenuButton>> Choice(IReadOnlyList<string> labels, char prefix, bool withAll = false)
    {
        var rows = labels.Take(MenuCodes.MaxChoices)
            .Select((label, i) => (IReadOnlyList<MenuButton>)[new MenuButton(label, prefix + i.ToString(System.Globalization.CultureInfo.InvariantCulture))])
            .ToList();
        if (withAll)
            rows.Add([new MenuButton(MenuTexts.AllButton, MenuCodes.AllDevices)]);
        rows.Add([Back]);
        return rows;
    }

    /// <summary>The codes of the buttons of a screen.</summary>
    public static List<string> Codes(IEnumerable<IEnumerable<MenuButton>> rows) => rows.SelectMany(r => r).Select(b => b.Code).Distinct().ToList();
}
