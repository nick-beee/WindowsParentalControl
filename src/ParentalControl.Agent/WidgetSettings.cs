using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParentalControl.Agent;

public enum CornerPreset
{
    TopRight,
    TopLeft,
    BottomRight,
    BottomLeft
}

public sealed class WidgetSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CornerPreset CornerDock { get; set; } = CornerPreset.TopRight;
    public int TargetMonitorIndex { get; set; } = 1;
    public double FullscreenOpacity { get; set; } = 0.6;
    public bool AutoCollapseSingleScreen { get; set; } = true;
    public double LastUserX { get; set; } = -1;
    public double LastUserY { get; set; } = -1;
    /// <summary>
    /// True once the child dragged the widget. A position at the top or left edge, or on a monitor left of or above
    /// the primary monitor, is negative, so -1 cannot mark "no position". An older file without this key has a
    /// position if both values are 0 or more.
    /// </summary>
    public bool? HasUserPosition { get; set; }

    [JsonIgnore]
    public bool HasPosition => HasUserPosition ?? (LastUserX >= 0 && LastUserY >= 0);

    public void SetUserPosition(double x, double y)
    {
        LastUserX = x;
        LastUserY = y;
        HasUserPosition = true;
    }
    /// <summary>The last form that the child chose: the Compact Counter (true, the default) or the big form
    /// (widget-break-countdown, design D5).</summary>
    public bool UserCollapsed { get; set; } = true;

    public static string SettingsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ParentalControl",
        "widget.json");

    public static WidgetSettings Load()
    {
        try
        {
            var path = SettingsFilePath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize<WidgetSettings>(json);
                if (settings != null) return settings;
            }
        }
        catch { }
        return new WidgetSettings();
    }

    public void Save()
    {
        try
        {
            var path = SettingsFilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch { }
    }
}
