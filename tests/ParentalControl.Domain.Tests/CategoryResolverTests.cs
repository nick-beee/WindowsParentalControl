using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

public class CategoryResolverTests
{
    private static AppRule FileRule(long id, string name, AppCategory category) => new(id, RuleMatchType.File, name, category);
    private static AppRule FolderRule(long id, string folder, AppCategory category) => new(id, RuleMatchType.Folder, folder, category);
    private static AppRule PackageRule(long id, string family, AppCategory category, DailyLimit? limit = null) =>
        new(id, RuleMatchType.Package, family, category, limit);

    private const string Notepad = "Microsoft.WindowsNotepad_8wekyb3d8bbwe";
    private const string NotepadExe = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";

    // Requirement: App Rules map an exe to a category

    [Fact]
    public void Match_by_exe_file_name_ignores_letter_case()
    {
        var resolver = new CategoryResolver([FileRule(1, "RobloxPlayerBeta.exe", AppCategory.Games)], TestFolders.WindowsApps);
        var result = resolver.Resolve(@"C:\Users\Kid\AppData\Local\Roblox\Versions\v1\robloxplayerbeta.exe");
        Assert.Equal(AppCategory.Games, result.Category);
        Assert.Equal(1, result.Rule!.Id);
    }

    [Fact]
    public void Match_by_folder_prefix()
    {
        var resolver = new CategoryResolver([FolderRule(1, @"C:\Program Files (x86)\Steam\steamapps\common\", AppCategory.Games)], TestFolders.WindowsApps);
        var result = resolver.Resolve(@"C:\Program Files (x86)\Steam\steamapps\common\Portal 2\portal2.exe");
        Assert.Equal(AppCategory.Games, result.Category);
    }

    [Fact]
    public void Folder_match_ignores_letter_case()
    {
        var resolver = new CategoryResolver([FolderRule(1, @"C:\Games\", AppCategory.Games)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"c:\games\X.EXE").Category);
    }

    // Requirement: Rule precedence

    [Fact]
    public void File_name_wins_over_folder()
    {
        var resolver = new CategoryResolver([
            FolderRule(1, @"C:\Games\", AppCategory.Games),
            FileRule(2, "editor.exe", AppCategory.Creative),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Creative, resolver.Resolve(@"C:\Games\Tool\editor.exe").Category);
    }

    [Fact]
    public void Longest_folder_wins()
    {
        var resolver = new CategoryResolver([
            FolderRule(1, @"C:\Apps\", AppCategory.Study),
            FolderRule(2, @"C:\Apps\Fun\", AppCategory.Games),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"C:\Apps\Fun\x.exe").Category);
        Assert.Equal(AppCategory.Study, resolver.Resolve(@"C:\Apps\Work\x.exe").Category);
    }

    [Fact]
    public void Longest_folder_wins_in_any_rule_order()
    {
        var resolver = new CategoryResolver([
            FolderRule(1, @"C:\Apps\Fun\", AppCategory.Games),
            FolderRule(2, @"C:\Apps\", AppCategory.Study),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"C:\Apps\Fun\x.exe").Category);
    }

    [Fact]
    public void No_rule_gives_Unknown()
    {
        var resolver = new CategoryResolver([FolderRule(1, @"C:\Games\", AppCategory.Games)], TestFolders.WindowsApps);
        var result = resolver.Resolve(@"C:\Users\Kid\Downloads\new.exe");
        Assert.Equal(AppCategory.Unknown, result.Category);
        Assert.Null(result.Rule);
    }

    // Requirement: Folder match on whole folder names

    [Fact]
    public void Similar_folder_name_does_not_match()
    {
        var resolver = new CategoryResolver([FolderRule(1, @"C:\Games\", AppCategory.Games)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(@"C:\GamesBackup\x.exe").Category);
    }

    [Fact]
    public void Folder_pattern_without_trailing_separator_still_matches_on_the_boundary()
    {
        var resolver = new CategoryResolver([FolderRule(1, @"C:\Games", AppCategory.Games)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"C:\Games\x.exe").Category);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(@"C:\GamesBackup\x.exe").Category);
    }

    [Fact]
    public void Path_with_parent_references_does_not_match_the_folder_it_leaves()
    {
        var resolver = new CategoryResolver([FolderRule(1, @"C:\Windows\", AppCategory.System)], TestFolders.WindowsApps);
        var result = resolver.Resolve(@"C:\Windows\..\Users\Kid\x.exe");
        Assert.Equal(AppCategory.Unknown, result.Category);
        Assert.Equal(@"C:\Users\Kid\x.exe", result.CanonicalPath);
    }

    [Fact]
    public void Relative_path_uses_only_file_name_rules()
    {
        var resolver = new CategoryResolver([
            FolderRule(1, @"C:\Windows\", AppCategory.System),
            FileRule(2, "game.exe", AppCategory.Games),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(@"Windows\x.exe").Category);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"sub\game.exe").Category);
    }

    [Fact]
    public void Empty_path_is_Unknown()
    {
        var resolver = new CategoryResolver([], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(null).Category);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve("  ").Category);
    }

    [Fact]
    public void Old_agent_process_name_without_extension_matches_a_file_name_rule()
    {
        var resolver = new CategoryResolver([FileRule(1, "RobloxPlayerBeta.exe", AppCategory.Games)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Games, resolver.ResolveFileName("RobloxPlayerBeta").Category);
        Assert.Equal(AppCategory.Games, resolver.ResolveFileName("robloxplayerbeta.exe").Category);
        Assert.Equal(AppCategory.Unknown, resolver.ResolveFileName("notepad").Category);
    }

    [Fact]
    public void Duplicate_pattern_uses_the_lowest_rule_id()
    {
        var resolver = new CategoryResolver([
            FileRule(5, "x.exe", AppCategory.Video),
            FileRule(2, "X.EXE", AppCategory.Games),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"C:\a\x.exe").Category);
    }

    [Fact]
    public void Invalid_patterns_are_ignored()
    {
        var resolver = new CategoryResolver([
            FolderRule(1, @"relative\folder", AppCategory.Games),
            FileRule(2, @"C:\full\path.exe", AppCategory.Games),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(@"C:\full\path.exe").Category);
    }

    [Fact]
    public void Validate_refuses_App_Limit_on_System_and_out_of_range_minutes()
    {
        Assert.Null(AppRule.Validate(RuleMatchType.File, "game.exe", AppCategory.Games, new DailyLimit(60, 90)));
        Assert.NotNull(AppRule.Validate(RuleMatchType.File, "x.exe", AppCategory.System, new DailyLimit(60, null)));
        Assert.Null(AppRule.Validate(RuleMatchType.File, "x.exe", AppCategory.System, DailyLimit.None));
        Assert.NotNull(AppRule.Validate(RuleMatchType.File, "game.exe", AppCategory.Games, new DailyLimit(2000, null)));
        Assert.NotNull(AppRule.Validate(RuleMatchType.File, "game.exe", AppCategory.Games, new DailyLimit(-1, null)));
        Assert.NotNull(AppRule.Validate(RuleMatchType.Folder, "Games", AppCategory.Games, null));
        Assert.NotNull(AppRule.Validate(RuleMatchType.File, @"C:\x.exe", AppCategory.Games, null));
    }

    [Theory]
    [InlineData("Games", true, AppCategory.Games)]
    [InlineData("games", true, AppCategory.Games)]
    [InlineData("3", false, AppCategory.Unknown)]
    [InlineData("Toys", false, AppCategory.Unknown)]
    [InlineData(null, false, AppCategory.Unknown)]
    public void Category_names_parse(string? text, bool ok, AppCategory expected)
    {
        Assert.Equal(ok, AppCategories.TryParse(text, out var category));
        if (ok) Assert.Equal(expected, category);
    }

    // store-package-rules: Requirement "App Rules map an exe to a category" (Package Rule)

    [Fact]
    public void Match_by_Package_Family_Name()
    {
        var resolver = new CategoryResolver([PackageRule(1, Notepad, AppCategory.System)], TestFolders.WindowsApps);
        var result = resolver.Resolve(NotepadExe);
        Assert.Equal(AppCategory.System, result.Category);
        Assert.Equal(1, result.Rule!.Id);
    }

    [Fact]
    public void New_version_of_a_package_still_matches()
    {
        var resolver = new CategoryResolver([PackageRule(1, Notepad, AppCategory.System)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.System,
            resolver.Resolve(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2701.5.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe").Category);
    }

    // store-package-rules: Requirement "Rule precedence"

    [Fact]
    public void File_name_wins_over_a_Package_Rule()
    {
        var resolver = new CategoryResolver([
            PackageRule(1, "Microsoft.MinecraftUWP_8wekyb3d8bbwe", AppCategory.Study),
            FileRule(2, "Minecraft.Windows.exe", AppCategory.Games),
        ], TestFolders.WindowsApps);
        var result = resolver.Resolve(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.0.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe");
        Assert.Equal(AppCategory.Games, result.Category);
        Assert.Equal(2, result.Rule!.Id);
    }

    [Fact]
    public void Package_Rule_wins_over_each_folder_rule()
    {
        var resolver = new CategoryResolver([
            FolderRule(1, @"C:\Program Files\WindowsApps\", AppCategory.Games),
            FolderRule(2, @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\", AppCategory.Video),
            PackageRule(3, Notepad, AppCategory.System),
        ], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.System, resolver.Resolve(NotepadExe).Category);
    }

    [Fact]
    public void Store_exe_without_a_rule_is_in_Unknown()
    {
        var resolver = new CategoryResolver([PackageRule(1, Notepad, AppCategory.System)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown,
            resolver.Resolve(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.0.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe").Category);
    }

    // store-package-rules: Requirement "Package Family Name only from the WindowsApps folder"

    [Theory]
    [InlineData(@"C:\Users\Kid\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps.evil\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\..\..\..\Users\Kid\x.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Deleted\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_x64__8wekyb3d8bbwe\Notepad.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_1.0.0.0_x64__abcdefghjkmnp\Notepad.exe")]
    [InlineData(@"C:\Users\Kid\Downloads\Notepad.exe")]
    public void Package_Rule_does_not_match_other_paths(string path)
    {
        var resolver = new CategoryResolver([PackageRule(1, Notepad, AppCategory.System)], TestFolders.WindowsApps);
        var result = resolver.Resolve(path);
        Assert.Equal(AppCategory.Unknown, result.Category);
        Assert.Null(result.Rule);
    }

    [Fact]
    public void Package_Rule_is_never_a_folder_rule()
    {
        // A Package Rule whose pattern is not a family name is invalid and ignored; it never matches as a folder.
        var resolver = new CategoryResolver([new AppRule(1, RuleMatchType.Package, @"C:\Program Files\WindowsApps\", AppCategory.System)],
            TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(NotepadExe).Category);
    }

    [Fact]
    public void Duplicate_family_name_in_another_letter_case_gives_the_lowest_id()
    {
        var resolver = new CategoryResolver([
            PackageRule(5, "microsoft.windowsnotepad_8WEKYB3D8BBWE", AppCategory.Games),
            PackageRule(2, Notepad, AppCategory.System),
        ], TestFolders.WindowsApps);
        Assert.Equal(2, resolver.Resolve(NotepadExe).Rule!.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"relative\WindowsApps")]
    public void Without_a_WindowsApps_folder_no_Package_Rule_matches(string? folder)
    {
        var resolver = new CategoryResolver([PackageRule(1, Notepad, AppCategory.System)], folder);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(NotepadExe).Category);
    }

    [Fact]
    public void ResolveFileName_ignores_Package_Rules()
    {
        var resolver = new CategoryResolver([PackageRule(1, Notepad, AppCategory.System)], TestFolders.WindowsApps);
        Assert.Equal(AppCategory.Unknown, resolver.ResolveFileName("Notepad").Category);
    }

    [Fact]
    public void Validate_a_Package_Rule()
    {
        Assert.Null(AppRule.Validate(RuleMatchType.Package, Notepad, AppCategory.System, null));
        Assert.Null(AppRule.Validate(RuleMatchType.Package, "Microsoft.MinecraftUWP_8wekyb3d8bbwe", AppCategory.Games, new DailyLimit(60, 90)));
        Assert.NotNull(AppRule.Validate(RuleMatchType.Package, Notepad, AppCategory.System, new DailyLimit(60, null)));
        Assert.Equal("The Store app must be a package family name, for example Microsoft.WindowsNotepad_8wekyb3d8bbwe.",
            AppRule.Validate(RuleMatchType.Package, @"C:\Program Files\WindowsApps\" + Notepad, AppCategory.System, null));
        Assert.NotNull(AppRule.Validate(RuleMatchType.Package, "Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe", AppCategory.System, null));
        Assert.NotNull(AppRule.Validate(RuleMatchType.Package, "Notepad.exe", AppCategory.System, null));
        Assert.Equal(Notepad, AppRule.NormalizePattern(RuleMatchType.Package, " Microsoft.WindowsNotepad_8WEKYB3D8BBWE "));
    }

    [Fact]
    public void DisplayName_of_a_Package_Rule_is_the_package_name() =>
        Assert.Equal("Microsoft.MinecraftUWP", PackageRule(1, "Microsoft.MinecraftUWP_8wekyb3d8bbwe", AppCategory.Games).DisplayName);
}
