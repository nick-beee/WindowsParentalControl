using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests.Usage;

// app-identity task 1.1: spec app-usage "The App Name comes from the exe path" and "The App Name lookup is safe".
public class AppNameResolverTests
{
    private static readonly AppFolders Folders = AppFolders.Defaults;

    private const string SteamBeachBuggy = @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe";
    private const string Minecraft =
        @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.4401.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe";

    private static string Resolve(string? path, string? display = null, ExeVersionNames? names = null) =>
        AppNameResolver.Resolve(path, Folders, (_, _) => display, _ => names);

    private static string Throws(string path, ExeVersionNames? names = null) =>
        AppNameResolver.Resolve(path, Folders, (_, _) => throw new IOException("manifest"), _ => names);

    // Scenario "Steam game with a generic exe name".
    [Fact]
    public void Steam_game_with_a_generic_exe_name_gets_the_game_folder() =>
        Assert.Equal("Beach Buggy Racing 2", Resolve(SteamBeachBuggy, names: new ExeVersionNames("Unity Player", null)));

    [Fact]
    public void Steam_library_on_another_drive_gets_the_game_folder() =>
        Assert.Equal("Beach Buggy Racing 2", Resolve(@"D:\SteamLibrary\steamapps\common\Beach Buggy Racing 2\bin\Game_x64.exe"));

    [Theory]
    [InlineData(@"C:\Program Files\Epic Games\OtherGame\Game_x64.exe", "OtherGame")]
    [InlineData(@"C:\Program Files (x86)\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient.exe", "Fortnite")]
    [InlineData(@"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", "VALORANT")]
    [InlineData(@"E:\XboxGames\Forza Horizon 5\Content\ForzaHorizon5.exe", "Forza Horizon 5")]
    public void Other_game_libraries_give_the_game_folder(string path, string expected) =>
        Assert.Equal(expected, Resolve(path));

    [Fact]
    public void A_game_folder_equal_to_the_exe_name_is_skipped() =>
        Assert.Equal("Riot Shooter", Resolve(@"C:\Riot Games\VALORANT\VALORANT.exe", names: new ExeVersionNames("Riot Shooter", null)));

    [Fact]
    public void An_exe_directly_in_the_library_folder_has_no_game_folder() =>
        Assert.Equal("Foo Racing", Resolve(@"C:\Program Files (x86)\Steam\steamapps\common\Game_x64.exe", names: new ExeVersionNames("Foo Racing", null)));

    // Scenario "Store app".
    [Fact]
    public void Store_app_gets_the_display_name_of_its_package()
    {
        string? folder = null;
        string? family = null;
        var name = AppNameResolver.Resolve(Minecraft, Folders, (f, n) => { folder = f; family = n; return "Minecraft"; },
            _ => new ExeVersionNames("Minecraft.Windows", null));
        Assert.Equal("Minecraft", name);
        Assert.Equal(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.4401.0_x64__8wekyb3d8bbwe\", folder);
        Assert.Equal("Microsoft.MinecraftUWP_8wekyb3d8bbwe", family);
    }

    [Fact]
    public void A_package_below_another_folder_is_no_Store_app() =>
        Assert.Equal("", Resolve(@"C:\Users\Kid\WindowsApps\Microsoft.MinecraftUWP_1.21.4401.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe", display: "Fake"));

    // Scenario "Exe with version information".
    [Fact]
    public void Exe_with_version_information_gets_the_ProductName() =>
        Assert.Equal("Foo Racing", Resolve(@"C:\Games\Foo\Game_x64.exe", names: new ExeVersionNames("Foo Racing", "Other")));

    // Scenario "Exe without a name".
    [Fact]
    public void Exe_without_a_name_has_no_App_Name()
    {
        Assert.Equal("", Resolve(@"C:\Games\Foo\Game_x64.exe", names: new ExeVersionNames(null, null)));
        Assert.Equal("", Resolve(@"C:\Games\Foo\Game_x64.exe"));
    }

    // Scenario "Generic ProductName".
    [Fact]
    public void Generic_ProductName_is_skipped_for_the_FileDescription() =>
        Assert.Equal("Foo Racing", Resolve(@"C:\Games\Foo\Game_x64.exe", names: new ExeVersionNames("game_X64", "Foo Racing")));

    [Fact]
    public void White_space_and_control_characters_only_are_skipped() =>
        Assert.Equal("Foo Racing", Resolve(@"C:\Games\Foo\Game_x64.exe", names: new ExeVersionNames(" \t\u202E\u0007 ", "Foo Racing")));

    // Scenario "Exe that cannot be read", and a failed manifest read only skips its source.
    [Fact]
    public void A_callback_that_throws_goes_on_with_the_next_source()
    {
        Assert.Equal("Minecraft for Windows", Throws(Minecraft, new ExeVersionNames("Minecraft for Windows", null)));
        Assert.Equal("", AppNameResolver.Resolve(@"C:\Games\Foo\Game_x64.exe", Folders, (_, _) => "x",
            _ => throw new UnauthorizedAccessException()));
    }

    [Fact]
    public void A_package_without_a_display_name_goes_on_with_the_version_information() =>
        Assert.Equal("Minecraft for Windows", Resolve(Minecraft, display: "  ", names: new ExeVersionNames("Minecraft for Windows", null)));

    [Fact]
    public void A_value_of_300_characters_is_cut_to_128()
    {
        var name = Resolve(@"C:\Games\Foo\Game_x64.exe", names: new ExeVersionNames(new string('a', 300), null));
        Assert.Equal(new string('a', AppNameResolver.MaxLength), name);
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        var name = Resolve(@"C:\Games\Foo\Game_x64.exe", names: new ExeVersionNames(new string('a', 127) + "😀" + "b", null));
        Assert.Equal(new string('a', 127), name);
    }

    [Fact]
    public void Control_and_bidi_characters_are_removed_and_the_value_is_trimmed() =>
        Assert.Equal("Mathe Übungen", Resolve(@"C:\Users\Kid\Downloads\x.exe",
            names: new ExeVersionNames("  Mathe\u202E \u2066Übungen\u0000\r\n ", null)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"Game_x64.exe")]
    [InlineData(@"Games\Game_x64.exe")]
    public void A_null_or_relative_path_has_no_App_Name(string? path) =>
        Assert.Equal("", Resolve(path, names: new ExeVersionNames("Foo", null)));
}
