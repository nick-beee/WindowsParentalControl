using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

// store-package-rules, design D1: the Package Family Name only from a package folder below the real WindowsApps folder.
public class StorePackageTests
{
    private const string Apps = TestFolders.WindowsApps;

    private static string? Family(string path) =>
        StorePackage.TryGetFamilyName(path, Apps, out var family) ? family : null;

    // The three paths of VM 103 (issue #75).
    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe",
        "Microsoft.WindowsNotepad_8wekyb3d8bbwe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.24.11911.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe",
        "Microsoft.WindowsTerminal_8wekyb3d8bbwe")]
    [InlineData(@"C:\Program Files\WindowsApps\MicrosoftWindows.Client.WebExperience_526.28801.60.0_x64__cw5n1h2txyewy\WidgetBoard.exe",
        "MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy")]
    public void Inbox_app_paths_of_VM_103_give_the_family_name(string path, string expected) =>
        Assert.Equal(expected, Family(path));

    [Theory]
    [InlineData(@"c:\program files\windowsapps\Microsoft.WindowsNotepad_11.2609.11.0_X64__8WEKYB3D8BBWE\Notepad\Notepad.exe")]
    [InlineData(@"\\?\C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe")]
    [InlineData(@"C:/Program Files/WindowsApps/Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe/Notepad/Notepad.exe")]
    [InlineData("\"C:\\Program Files\\WindowsApps\\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\\Notepad.exe\"")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\a\..\Notepad.exe")]
    public void Path_forms_and_letter_case_give_the_family_name_with_a_lower_case_PublisherId(string path) =>
        Assert.Equal("Microsoft.WindowsNotepad_8wekyb3d8bbwe", Family(path));

    [Theory]
    [InlineData("x86")]
    [InlineData("x64")]
    [InlineData("arm")]
    [InlineData("arm64")]
    [InlineData("neutral")]
    [InlineData("ARM64")]
    public void Each_architecture_of_the_set_matches(string arch) =>
        Assert.Equal("Microsoft.Paint_8wekyb3d8bbwe", Family($@"{Apps}\Microsoft.Paint_11.2410.28.0_{arch}__8wekyb3d8bbwe\PaintApp\mspaint.exe"));

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2410.0.0_neutral_split.scale-100_8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2410.0.0_neutral_~_8wekyb3d8bbwe\x.exe")]
    public void Resource_and_bundle_folders_match(string path) =>
        Assert.Equal("Microsoft.WindowsCalculator_8wekyb3d8bbwe", Family(path));

    [Theory]
    // Folders that only look like WindowsApps.
    [InlineData(@"C:\Users\Kid\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps.evil\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files (x86)\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"D:\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\..\..\..\Users\Kid\x.exe")]
    [InlineData(@"C:\PROGRA~1\WINDOW~1\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"\\localhost\C$\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData("Notepad.exe")]
    [InlineData("")]
    [InlineData(null)]
    // An exe directly in WindowsApps, or no segment below the package folder.
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\")]
    [InlineData(@"C:\Program Files\WindowsApps")]
    // Folders of WindowsApps that are not package folders.
    [InlineData(@"C:\Program Files\WindowsApps\Deleted\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\DeletedAllUserPackages\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\MovedPackages\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\MutableBackup\x.exe")]
    // Wrong number of parts.
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64_8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64___8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_8wekyb3d8bbwe\Notepad.exe")]
    // Invalid parts.
    [InlineData(@"C:\Program Files\WindowsApps\ab_1.0.0.0_x64__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft Notepad_1.0.0.0_x64__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11_x64__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0.1_x64__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.65536.11.0_x64__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.a.11.0_x64__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_mips__8wekyb3d8bbwe\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbw\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwee\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bb!e\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64_res!_8wekyb3d8bbwe\x.exe")]
    public void Other_paths_give_no_family_name(string? path) => Assert.Null(Family(path!));

    [Fact]
    public void Name_length_is_3_to_50()
    {
        var name50 = new string('a', 50);
        var name51 = new string('a', 51);
        Assert.Equal("abc_8wekyb3d8bbwe", Family($@"{Apps}\abc_1.0.0.0_x64__8wekyb3d8bbwe\x.exe"));
        Assert.Equal(name50 + "_8wekyb3d8bbwe", Family($@"{Apps}\{name50}_1.0.0.0_x64__8wekyb3d8bbwe\x.exe"));
        Assert.Null(Family($@"{Apps}\{name51}_1.0.0.0_x64__8wekyb3d8bbwe\x.exe"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("WindowsApps")]
    public void Without_a_valid_WindowsApps_folder_nothing_matches(string? folder) =>
        Assert.False(StorePackage.TryGetFamilyName(
            @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe", folder, out _));

    [Theory]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe", "Microsoft.WindowsNotepad_8wekyb3d8bbwe")]
    [InlineData("  Microsoft.WindowsNotepad_8WEKYB3D8BBWE ", "Microsoft.WindowsNotepad_8wekyb3d8bbwe")]
    [InlineData("MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy", "MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy")]
    [InlineData("My-App.1_abcdefghjkmnp", "My-App.1_abcdefghjkmnp")]
    public void NormalizeFamilyName_gives_the_stored_form(string input, string expected) =>
        Assert.Equal(expected, StorePackage.NormalizeFamilyName(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsNotepad")]
    [InlineData("Microsoft.WindowsNotepad_")]
    [InlineData("_8wekyb3d8bbwe")]
    [InlineData("ab_8wekyb3d8bbwe")]
    [InlineData("Microsoft WindowsNotepad_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbw")]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwee")]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bb-e")]
    [InlineData("Microsoft.Windows_Notepad_8wekyb3d8bbwe")]
    [InlineData("Microsoft.Windows*Notepad_8wekyb3d8bbwe")]
    public void NormalizeFamilyName_refuses_other_values(string? input) =>
        Assert.Null(StorePackage.NormalizeFamilyName(input));

    [Fact]
    public void NormalizeFamilyName_refuses_a_name_of_51_characters() =>
        Assert.Null(StorePackage.NormalizeFamilyName(new string('a', 51) + "_8wekyb3d8bbwe"));

    [Fact]
    public void NameOf_gives_the_part_before_the_PublisherId() =>
        Assert.Equal("Microsoft.MinecraftUWP", StorePackage.NameOf("Microsoft.MinecraftUWP_8wekyb3d8bbwe"));
}
