using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Tests.AdminAccess;

namespace ParentalControl.Domain.Tests.Usage;

// app-identity task 2.3 (design D4): spec app-usage "The App Name lookup is safe": no read of the same unchanged exe for
// each sample, and a failed read only loses the App Name.
public class AppNameCacheTests
{
    private const string Game = @"C:\Games\Foo\Game_x64.exe";

    private sealed class Fake
    {
        public readonly ManualTime Time = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        public readonly Dictionary<string, FileStamp> Stamps = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Reports = [];
        public int Lookups;
        public Exception? Throw;
        public AppNameCache Cache;

        public Fake()
        {
            Stamps[Game] = new FileStamp(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), 1000);
            Names[Game] = "Foo Racing";
            Cache = new AppNameCache(
                p => Stamps.TryGetValue(p, out var s) ? s : null,
                p =>
                {
                    Lookups++;
                    if (Throw is not null) throw Throw;
                    return new AppNameLookupResult(Names.GetValueOrDefault(p, ""), null);
                },
                (p, _) => Reports.Add(p),
                Time);
        }
    }

    [Fact]
    public void The_same_unchanged_exe_is_read_one_time()
    {
        var f = new Fake();
        for (var i = 0; i < 100; i++)
        {
            Assert.Equal("Foo Racing", f.Cache.Get(Game));
            f.Time.Advance(TimeSpan.FromSeconds(10));
        }
        // 1000 seconds: the stamp is checked again after 10 minutes, but the exe is not read again.
        Assert.Equal(1, f.Lookups);
    }

    [Fact]
    public void The_key_ignores_case_and_uses_the_canonical_path()
    {
        var f = new Fake();
        f.Cache.Get(Game);
        Assert.Equal("Foo Racing", f.Cache.Get(@"c:\games\FOO\.\Game_x64.EXE"));
        Assert.Equal(1, f.Lookups);
    }

    [Fact]
    public void A_changed_exe_is_read_again_after_the_recheck_interval()
    {
        var f = new Fake();
        f.Cache.Get(Game);
        f.Names[Game] = "Foo Racing 2";
        f.Stamps[Game] = new FileStamp(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 1200);

        f.Time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal("Foo Racing", f.Cache.Get(Game));
        f.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("Foo Racing 2", f.Cache.Get(Game));
        Assert.Equal(2, f.Lookups);
    }

    [Fact]
    public void An_error_gives_no_App_Name_for_10_minutes_and_one_report()
    {
        var f = new Fake { Throw = new UnauthorizedAccessException("denied") };
        Assert.Equal("", f.Cache.Get(Game));
        f.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("", f.Cache.Get(Game));
        Assert.Equal(1, f.Lookups);

        f.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("", f.Cache.Get(Game)); // read again, still fails
        Assert.Equal(2, f.Lookups);
        Assert.Equal([Game], f.Reports); // one report for the path

        f.Throw = null;
        f.Time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal("Foo Racing", f.Cache.Get(Game)); // a failed entry is read again even if the stamp is the same
    }

    [Fact]
    public void An_error_result_of_the_lookup_is_reported_and_keeps_its_name()
    {
        var f = new Fake();
        var cache = new AppNameCache(_ => null, _ => new AppNameLookupResult("Minecraft", new IOException("manifest")),
            (p, _) => f.Reports.Add(p), f.Time);
        Assert.Equal("Minecraft", cache.Get(Game));
        Assert.Single(f.Reports);
    }

    [Fact]
    public void A_stat_or_a_report_that_throws_does_not_throw()
    {
        var f = new Fake();
        var cache = new AppNameCache(_ => throw new IOException("stat"), _ => new AppNameLookupResult("X", null),
            (_, _) => throw new InvalidOperationException("log"), f.Time);
        Assert.Equal("X", cache.Get(Game));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Game_x64.exe")]
    public void A_null_or_relative_path_gives_no_App_Name_and_no_read(string? path)
    {
        var f = new Fake();
        Assert.Equal("", f.Cache.Get(path));
        Assert.Equal(0, f.Lookups);
    }

    [Fact]
    public void The_cache_holds_at_most_512_entries_and_drops_the_oldest()
    {
        var f = new Fake();
        for (var i = 0; i < AppNameCache.Capacity + 1; i++)
            f.Cache.Get($@"C:\Games\G{i}\g.exe");
        Assert.Equal(AppNameCache.Capacity, f.Cache.Count);
        var lookups = f.Lookups;

        f.Cache.Get(@"C:\Games\G1\g.exe"); // still cached
        Assert.Equal(lookups, f.Lookups);
        f.Cache.Get(@"C:\Games\G0\g.exe"); // the oldest entry was dropped
        Assert.Equal(lookups + 1, f.Lookups);
    }
}
