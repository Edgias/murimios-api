using EdgIQ.MurimiOS.Domain.ReferenceCatalogue;
using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.Domain.UnitTests;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class RotationRuleEvaluatorTests
{
    private static readonly Guid FieldId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-16T08:00:00Z");

    private static readonly CropFamilyLookup Families = new([
        new("Cabbage", "brassica"), new("Rape", "brassica"), new("Kale", "brassica"),
        new("Soybean", "legume"), new("Sunn hemp", "cover_crop"), new("Oats", "cover_crop")]);

    // Timeline notation, one token per season in order:
    //   "-" unrecorded, "R:Maize" recorded history, "P:Maize" planned, "P:" planned fallow, "+" joins several crops.
    private static FieldRotationTimeline Timeline(params string[] seasons) => new(FieldId, seasons.Select((token, index) =>
    {
        var season = new { Id = new Guid(index + 1, 0, 0, new byte[8]), Name = $"Season {index + 1}", StartsOn = new DateOnly(2020 + index, 10, 1) };
        if (token == "-") return RotationSlot.Unrecorded(season.Id, season.Name, season.StartsOn);
        RotationSlotState state = token.StartsWith("P:", StringComparison.Ordinal) ? RotationSlotState.Planned : RotationSlotState.Recorded;
        string[] crops = token[2..].Split('+', StringSplitOptions.RemoveEmptyEntries);
        return new RotationSlot(season.Id, season.Name, season.StartsOn, state, crops);
    }).ToArray());

    private static RotationRuleDefinition Rule(RotationRuleKind kind, RotationSubject subject, int? seasons = null,
        RotationSubject? following = null, RotationRuleSeverity severity = RotationRuleSeverity.Blocking) =>
        new RotationRule(Guid.NewGuid(), Guid.NewGuid(), 1, kind.ToString(), kind, severity, subject.Type, subject.Value,
            following?.Type, following?.Value, seasons, null, Now, "agronomist").ToDefinition();

    private static RotationSubject Crop(string value) => new(RotationSubjectType.Crop, value);

    private static RotationSubject Family(string value) => new(RotationSubjectType.Family, value);

    private static IReadOnlyList<RotationViolation> Evaluate(RotationRuleDefinition rule, FieldRotationTimeline timeline) =>
        RotationRuleEvaluator.Evaluate([rule], [timeline], Families).Violations;

    [Fact]
    public void Return_interval_exactly_met_passes_and_one_season_short_fails()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.MinimumReturnInterval, Family("brassica"), seasons: 4);

        Assert.Empty(Evaluate(rule, Timeline("R:Cabbage", "R:Maize", "R:Soybean", "P:Maize", "P:Rape")));
        RotationViolation violation = Assert.Single(Evaluate(rule, Timeline("R:Cabbage", "R:Maize", "P:Soybean", "P:Kale")));
        Assert.Equal(["Cabbage", "Kale"], violation.Seasons.Select(x => x.Crop));
        Assert.Equal([false, true], violation.Seasons.Select(x => x.Planned));
        Assert.Equal(FieldId, violation.FieldId);
        Assert.Contains("3 season(s)", violation.Message);
    }

    [Fact]
    public void Return_interval_counts_unrecorded_gaps_as_seasons_and_ignores_history_only_breaches()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.MinimumReturnInterval, Crop("maize"), seasons: 3);

        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "-", "-", "P:Maize")));
        Assert.Single(Evaluate(rule, Timeline("R:Maize", "-", "P:Maize")));
        // Maize twice in history is a past breach; only the planned season can still be changed.
        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "R:Maize", "-", "-", "P:Soybean")));
    }

    [Fact]
    public void Fields_with_no_history_are_checked_on_the_plan_alone()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.MinimumReturnInterval, Crop("Maize"), seasons: 2);

        Assert.Empty(Evaluate(rule, Timeline("-", "-", "P:Maize", "P:Soybean", "P:Maize")));
        Assert.Single(Evaluate(rule, Timeline("P:Maize", "P:Maize")));
        Assert.Empty(RotationRuleEvaluator.Evaluate([rule], [], Families).Violations);
    }

    [Fact]
    public void Forbidden_succession_applies_only_to_directly_following_seasons()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.ForbiddenSuccession, Crop("Maize"), following: Family("brassica"));

        RotationViolation violation = Assert.Single(Evaluate(rule, Timeline("R:Maize", "P:Cabbage")));
        Assert.Equal(["Maize", "Cabbage"], violation.Seasons.Select(x => x.Crop));
        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "-", "P:Cabbage")));
        Assert.Empty(Evaluate(rule, Timeline("R:Cabbage", "P:Maize")));
        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "R:Cabbage", "P:Soybean")));
    }

    [Fact]
    public void Forbidden_succession_checks_every_crop_grown_in_a_season()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.ForbiddenSuccession, Crop("Maize"), following: Crop("Maize"));

        Assert.Single(Evaluate(rule, Timeline("R:Soybean+Maize", "P:Maize")));
    }

    [Fact]
    public void Maximum_consecutive_seasons_allows_the_limit_and_reports_the_whole_run_beyond_it()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.MaximumConsecutiveSeasons, Crop("Maize"), seasons: 2);

        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "P:Maize", "P:Soybean", "P:Maize")));
        RotationViolation violation = Assert.Single(Evaluate(rule, Timeline("R:Soybean", "R:Maize", "R:Maize", "P:Maize")));
        Assert.Equal(3, violation.Seasons.Count);
        Assert.Contains("3 seasons in a row", violation.Message);
    }

    [Fact]
    public void Maximum_consecutive_seasons_run_is_broken_by_a_history_gap()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.MaximumConsecutiveSeasons, Crop("Maize"), seasons: 1);

        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "-", "P:Maize")));
        Assert.Empty(Evaluate(rule, Timeline("R:Maize", "R:Maize", "P:Soybean")));
    }

    [Fact]
    public void Required_break_needs_a_fallow_season_when_no_cover_crop_is_named()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.RequiredBreak, Crop("Tobacco"));

        Assert.Empty(Evaluate(rule, Timeline("R:Tobacco", "P:")));
        RotationViolation violation = Assert.Single(Evaluate(rule, Timeline("R:Tobacco", "P:Maize")));
        Assert.Contains("a fallow break", violation.Message);
    }

    [Fact]
    public void Required_break_with_a_cover_crop_family_and_unknown_next_seasons()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.RequiredBreak, Family("brassica"), following: Family("cover_crop"));

        Assert.Empty(Evaluate(rule, Timeline("R:Rape", "P:Sunn hemp")));
        Assert.Single(Evaluate(rule, Timeline("R:Rape", "P:")));
        Assert.Single(Evaluate(rule, Timeline("P:Cabbage", "P:Maize")));
        // The season after cannot be judged when it is unrecorded or beyond the timeline.
        Assert.Empty(Evaluate(rule, Timeline("P:Cabbage", "-")));
        Assert.Empty(Evaluate(rule, Timeline("P:Maize", "P:Cabbage")));
    }

    [Fact]
    public void Crops_without_a_catalogued_family_never_match_family_rules()
    {
        RotationRuleDefinition rule = Rule(RotationRuleKind.MinimumReturnInterval, Family("brassica"), seasons: 3);

        Assert.Empty(RotationRuleEvaluator.Evaluate([rule], [Timeline("R:Cabbage", "P:Cabbage")], CropFamilyLookup.Empty).Violations);
        Assert.Single(Evaluate(rule, Timeline("R:cabbage", "P:CABBAGE")));
    }

    [Fact]
    public void Severity_is_carried_and_blocking_is_reported_separately_from_warnings()
    {
        RotationRuleDefinition warning = Rule(RotationRuleKind.MaximumConsecutiveSeasons, Crop("Maize"), seasons: 1, severity: RotationRuleSeverity.Warning);
        RotationRuleDefinition blocking = Rule(RotationRuleKind.ForbiddenSuccession, Crop("Maize"), following: Family("brassica"));

        RotationEvaluation warningsOnly = RotationRuleEvaluator.Evaluate([warning, blocking], [Timeline("R:Maize", "P:Maize")], Families);
        Assert.False(warningsOnly.HasBlockingViolations);
        Assert.Equal(RotationRuleSeverity.Warning, Assert.Single(warningsOnly.Violations).Severity);

        RotationEvaluation both = RotationRuleEvaluator.Evaluate([warning, blocking], [Timeline("R:Maize", "P:Maize", "P:Kale")], Families);
        Assert.True(both.HasBlockingViolations);
        Assert.Equal(2, both.Violations.Count);
    }

    [Fact]
    public void Rules_validate_their_shape_and_normalise_family_names()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Rule(RotationRuleKind.MinimumReturnInterval, Crop("Maize"), seasons: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rule(RotationRuleKind.MaximumConsecutiveSeasons, Crop("Maize")));
        Assert.Throws<ArgumentException>(() => Rule(RotationRuleKind.ForbiddenSuccession, Crop("Maize")));
        Assert.Throws<ArgumentException>(() => Rule(RotationRuleKind.RequiredBreak, Crop("Maize"), seasons: 2));
        Assert.Throws<ArgumentException>(() => CropFamilies.Normalize("9 lives"));

        var rule = new RotationRule(Guid.NewGuid(), Guid.NewGuid(), 1, "No brassica", RotationRuleKind.MinimumReturnInterval,
            RotationRuleSeverity.Blocking, RotationSubjectType.Family, " Cole-Crops ", null, null, 4, null, Now, "agronomist");
        Assert.Equal("cole_crops", rule.Subject);
        Assert.Equal("brassica", CropFamilies.FromAttributes("""{"family":"Brassica"}"""));
        Assert.Null(CropFamilies.FromAttributes("{}"));
    }

    [Fact]
    public void Rule_versions_can_be_superseded_or_retired_once()
    {
        var rule = new RotationRule(Guid.NewGuid(), Guid.NewGuid(), 1, "Maize limit", RotationRuleKind.MaximumConsecutiveSeasons,
            RotationRuleSeverity.Warning, RotationSubjectType.Crop, "Maize", null, null, 2, null, Now, "agronomist");

        rule.Supersede(Now.AddDays(1), "manager");

        Assert.Equal(RotationRuleStatus.Superseded, rule.Status);
        Assert.Throws<InvalidOperationException>(() => rule.Retire(Now.AddDays(2), "manager"));
    }

    [Fact]
    public void Rotation_plan_needs_two_seasons_and_moves_from_draft_to_approved_to_superseded()
    {
        Guid planId = Guid.NewGuid(), field = Guid.NewGuid(), first = Guid.NewGuid(), second = Guid.NewGuid();
        var plan = new RotationPlan(planId, planId, Guid.NewGuid(), "Five-year rotation", 1, null, Now, "planner");

        Assert.Throws<ArgumentException>(() => RotationPlan.ValidateEntries([new RotationPlanEntry(Guid.NewGuid(), planId, field, first, "Maize", null)]));
        Assert.Throws<ArgumentException>(() => RotationPlan.ValidateEntries([
            new RotationPlanEntry(Guid.NewGuid(), planId, field, first, "Maize", null),
            new RotationPlanEntry(Guid.NewGuid(), planId, field, first, "Soybean", null)]));
        RotationPlan.ValidateEntries([
            new RotationPlanEntry(Guid.NewGuid(), planId, field, first, "Maize", null),
            new RotationPlanEntry(Guid.NewGuid(), planId, field, second, " ", null)]);

        Assert.Throws<InvalidOperationException>(() => plan.Supersede(Guid.NewGuid(), Now));
        plan.Approve(Now, "manager");
        Assert.Throws<InvalidOperationException>(() => plan.Rename("Changed"));
        plan.Supersede(Guid.NewGuid(), Now.AddDays(1));
        Assert.Equal(RotationPlanStatus.Superseded, plan.Status);
    }
}
