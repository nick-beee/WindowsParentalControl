using System.Security.Cryptography;
using System.Text;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>ADR 0017 and change category-breaks, design D10: the guard key and the features of the PC.</summary>
public class PolicyFeaturesTests
{
    private readonly ECDsa _server = NewP256Key();
    private byte[] ServerKey => _server.ExportSubjectPublicKeyInfo();

    private static readonly IReadOnlySet<string> WithCategoryBreaks = new HashSet<string> { PolicyFeatures.CategoryBreaks };

    private (byte[] Document, byte[] Signature) Signed(PolicyRevisionDocument revision)
    {
        var bytes = PolicyJson.Serialize(revision);
        return (bytes, Sign(_server, bytes));
    }

    private static PolicyRevisionDocument WithRequires(string value) =>
        Revision(8, settings: new Dictionary<string, string> { ["language_preset"] = "de", [PolicySettings.RequiresKey] = value });

    private static PolicyContent PolicyWithRule(bool enabled)
    {
        var policy = Revision(8).Policy;
        var kid = policy.Users[0] with { CategoryBreakRules = [new PolicyCategoryBreakRule("Games", enabled, 60, 15)] };
        return policy with { Users = [kid, .. policy.Users.Skip(1)] };
    }

    [Fact]
    public void Known_feature_passes_the_check()
    {
        var (document, signature) = Signed(WithRequires("category_breaks"));
        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7, WithCategoryBreaks);
        Assert.True(result.IsValid, result.Detail);
    }

    [Fact]
    public void Unknown_feature_refuses_the_whole_revision()
    {
        // Spec scenario "Unknown feature": the PC knows only category_breaks.
        var (document, signature) = Signed(WithRequires("category_breaks,later_feature"));
        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7, WithCategoryBreaks);
        Assert.Equal(PolicyRevisionRefusal.UnknownFeature, result.Refusal);
        Assert.Null(result.Document);
        Assert.Contains("newer version", result.Detail);
        Assert.Contains("later_feature", result.Detail);
        Assert.DoesNotContain("category_breaks", result.Detail!.Split(':').Last());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("category_breaks,")]
    [InlineData("Category_Breaks")]
    [InlineData("category-breaks")]
    public void Invalid_guard_value_refuses_the_revision(string value)
    {
        var (document, signature) = Signed(WithRequires(value));
        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7, WithCategoryBreaks);
        Assert.Equal(PolicyRevisionRefusal.UnknownFeature, result.Refusal);
    }

    [Fact]
    public void This_PC_knows_category_breaks()
    {
        // The PC applies (PolicyRevisionStore) and enforces (CategoryBreakEnforcer) the rules, so it knows the feature.
        Assert.Equal(["breaks_off_today", "category_breaks", "category_modes"], PolicyFeatures.Known.Order(StringComparer.Ordinal));
        var (document, signature) = Signed(WithRequires("category_breaks"));
        Assert.True(PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7).IsValid);
    }

    [Fact]
    public void Guard_key_is_never_a_stored_setting()
    {
        // The key is not in the allowlist: the server settings table, the server settings route and the apply of the PC
        // never take it.
        Assert.False(PolicySettings.IsAllowed(PolicySettings.RequiresKey));
        Assert.DoesNotContain(PolicySettings.RequiresKey, PolicySettings.AllowedKeys);
    }

    [Fact]
    public void Rule_on_adds_the_guard_key()
    {
        // Spec scenario "Rule on".
        var guarded = PolicyFeatures.WithGuard(PolicyWithRule(enabled: true));
        Assert.Equal("category_breaks", guarded.Settings[PolicySettings.RequiresKey]);
        Assert.Equal("15,5,1", guarded.Settings["alert_intervals"]);
    }

    [Fact]
    public void Category_modes_go_into_the_guard_key_on_request()
    {
        // ADR 0020, decision 3: only a revision in the full shape for a PC without the feature needs it.
        Assert.Equal("category_modes", PolicyFeatures.WithGuard(Revision(8).Policy, requireCategoryModes: true).Settings[PolicySettings.RequiresKey]);
        var both = PolicyFeatures.WithGuard(PolicyWithRule(enabled: true), requireCategoryModes: true);
        Assert.Equal("category_breaks,category_modes", both.Settings[PolicySettings.RequiresKey]);
        var (document, signature) = Signed(Revision(8) with { Policy = both });
        Assert.Equal(PolicyRevisionRefusal.UnknownFeature,
            PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7, WithCategoryBreaks).Refusal);
    }

    [Fact]
    public void All_rules_off_give_no_guard_key()
    {
        // Spec scenario "All rules off": also a stale key of the input goes away.
        var policy = PolicyWithRule(enabled: false);
        policy = policy with { Settings = new Dictionary<string, string>(policy.Settings) { [PolicySettings.RequiresKey] = "category_breaks" } };
        Assert.DoesNotContain(PolicySettings.RequiresKey, PolicyFeatures.WithGuard(policy).Settings.Keys);
        Assert.DoesNotContain(PolicySettings.RequiresKey, PolicyFeatures.WithGuard(Revision(8).Policy).Settings.Keys);
    }

    [Fact]
    public void Rule_of_a_removed_user_needs_no_feature()
    {
        var policy = PolicyWithRule(enabled: true);
        policy = policy with { Users = [policy.Users[0] with { Removed = true }, .. policy.Users.Skip(1)] };
        Assert.Empty(PolicyFeatures.Required(policy));
    }

    /// <summary>The allowlist of PolicySettings at commit e2e1df7, the last main before category-breaks.</summary>
    private static readonly HashSet<string> AllowlistBeforeCategoryBreaks = new(
        [
            "alert_intervals", "max_daily_requests", "language_preset", "notify_blocked_telegram", "telegram_notify_sign_in",
            "telegram_notify_sign_out", "telegram_notify_admin_logon", "telegram_notify_break", "probe_locks_enforced",
            .. ChildMessageKeys.All,
        ], StringComparer.Ordinal);

    [Fact]
    public void Older_PC_refuses_a_revision_with_a_rule_that_is_on()
    {
        // Task 3.3, spec scenario "Older PC and a Category Break Rule": the check of the release before refuses each
        // settings key outside its allowlist. This test fails if the guard path stops adding the key.
        var guarded = PolicyFeatures.WithGuard(PolicyWithRule(enabled: true));
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(Revision(8) with { Policy = guarded }));
        var older = PolicyJson.Deserialize<PolicyRevisionDocument>(Encoding.UTF8.GetBytes(json));
        Assert.Contains(older.Policy.Settings.Keys, key => !AllowlistBeforeCategoryBreaks.Contains(key));
        Assert.DoesNotContain(PolicySettings.RequiresKey, AllowlistBeforeCategoryBreaks);
    }

    [Fact]
    public void Null_Category_Break_Rule_is_malformed()
    {
        var policy = Revision(8).Policy;
        var kid = policy.Users[0] with { CategoryBreakRules = [null!] };
        var (document, signature) = Signed(Revision(8) with { Policy = policy with { Users = [kid] } });
        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7, WithCategoryBreaks);
        Assert.Equal(PolicyRevisionRefusal.Malformed, result.Refusal);
        Assert.Null(PolicyContentComparer.FirstDifference(policy with { Users = [kid] }, policy with { Users = [kid] }));
    }

    [Fact]
    public void Poll_query_value_lists_the_known_features()
    {
        Assert.Equal(string.Join(',', PolicyFeatures.Known.Order(StringComparer.Ordinal)), PolicyFeatures.PollQueryValue);
    }

    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("", new string[0])]
    [InlineData("category_breaks", new[] { "category_breaks" })]
    [InlineData("later,category_breaks,later", new[] { "category_breaks", "later" })]
    [InlineData("category_breaks,Bad Name,x-y", new[] { "category_breaks" })]
    public void Reported_features_are_parsed_and_cleaned(string? value, string[] expected)
    {
        Assert.Equal(expected, PolicyFeatures.ParseReported(value));
    }
}
