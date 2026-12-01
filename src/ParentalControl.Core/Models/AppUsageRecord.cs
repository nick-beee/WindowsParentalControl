namespace ParentalControl.Core.Models;

/// <summary>
/// A row of the App Usage: one exe name and App Name of one Restricted User (app-identity, design D1). The App Name,
/// the exe path and the window title are untrusted text; show them only as text.
/// </summary>
public sealed class AppUsageRecord
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public DateOnly Date { get; set; }
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>The App Name, or "" if the row has none.</summary>
    public string AppName { get; set; } = string.Empty;

    /// <summary>The last full exe path of the row, or "" if it has none (a row from before app-identity).</summary>
    public string ExePath { get; set; } = string.Empty;

    public string WindowTitle { get; set; } = string.Empty;
    public int Minutes { get; set; }
}
