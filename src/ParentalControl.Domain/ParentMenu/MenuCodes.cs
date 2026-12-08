using System.Globalization;

namespace ParentalControl.Domain.ParentMenu;

/// <summary>
/// The short option codes of the Parent Menu (change <c>telegram-menu</c>, design D1). Both bots use them: the server
/// bot as the option of a ticket (<c>m:&lt;ticket&gt;:&lt;code&gt;</c>), the PC bot in <see cref="MenuCallback"/>. A code
/// has 1 to 4 ASCII letters and digits and never contains a name.
/// </summary>
public static class MenuCodes
{
    // Functions: each opens a screen.
    public const string Home = "h";
    public const string Status = "st";
    public const string Time = "zt";
    public const string Bedtime = "sl";
    public const string Breaks = "pa";
    public const string Lock = "lk";
    public const string EndBreak = "br";

    // Actions.
    public const string Grant15 = "z15";
    public const string Grant30 = "z30";
    public const string Grant60 = "z60";
    public const string Bedtime30 = "s30";
    public const string Bedtime60 = "s60";
    public const string NoEnd = "sx";
    public const string NoEndConfirm = "sxok";
    public const string BreaksOff = "p1";
    public const string BreaksOn = "p0";
    public const string LockConfirm = "lkok";

    /// <summary>The choice "Alle" of the PC choice of the status (server only).</summary>
    public const string AllDevices = "da";

    /// <summary>The prefix of the choice of PC number n (server only): <c>d0</c>, <c>d1</c>, …</summary>
    public const char DevicePrefix = 'd';

    /// <summary>The prefix of the choice of child number n (server only): <c>c0</c>, <c>c1</c>, …</summary>
    public const char ChildPrefix = 'c';

    /// <summary>The most entries of one choice screen.</summary>
    public const int MaxChoices = 20;

    /// <summary>The functions that the main menu and the direct commands open.</summary>
    public static IReadOnlyList<string> Functions { get; } = [Status, Time, Bedtime, Breaks, Lock, EndBreak];

    /// <summary>The codes that run or confirm an action.</summary>
    public static IReadOnlyList<string> Actions { get; } =
        [Grant15, Grant30, Grant60, Bedtime30, Bedtime60, NoEnd, NoEndConfirm, BreaksOff, BreaksOn, LockConfirm];

    public static bool IsFunction(string? code) => code is not null && Functions.Contains(code);

    public static bool IsAction(string? code) => code is not null && Actions.Contains(code);

    /// <summary>True for <see cref="Home"/>, a function or an action (not a choice).</summary>
    public static bool IsKnown(string? code) => code == Home || IsFunction(code) || IsAction(code);

    /// <summary>The function of an action, for example <see cref="Time"/> for <see cref="Grant30"/>.</summary>
    public static string? FunctionOf(string code) => code switch
    {
        Grant15 or Grant30 or Grant60 => Time,
        Bedtime30 or Bedtime60 or NoEnd or NoEndConfirm => Bedtime,
        BreaksOff or BreaksOn => Breaks,
        LockConfirm => Lock,
        _ => IsFunction(code) ? code : null,
    };

    /// <summary>True for a function that acts on one child: time, bedtime, breaks and lock.</summary>
    public static bool NeedsChild(string function) => function is Time or Bedtime or Breaks or Lock;

    /// <summary>The minutes of a grant code, or null.</summary>
    public static int? GrantMinutes(string code) => code switch
    {
        Grant15 => 15,
        Grant30 => 30,
        Grant60 => 60,
        _ => null,
    };

    public static string Device(int index) => DevicePrefix + index.ToString(CultureInfo.InvariantCulture);

    public static string Child(int index) => ChildPrefix + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>The number of a choice code with <paramref name="prefix"/> (0 to <see cref="MaxChoices"/> − 1), or null.</summary>
    public static int? ChoiceIndex(string? code, char prefix)
    {
        if (code is not { Length: >= 2 and <= 3 } || code[0] != prefix)
            return null;
        return int.TryParse(code.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
               && index < MaxChoices && index.ToString(CultureInfo.InvariantCulture) == code[1..]
            ? index
            : null;
    }
}
