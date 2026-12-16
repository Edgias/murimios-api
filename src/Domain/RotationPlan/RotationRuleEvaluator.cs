namespace EdgIQ.MurimiOS.Domain.RotationPlan;

/// <summary>The parts of one rotation rule version that evaluation needs.</summary>
public sealed record RotationRuleDefinition(Guid RuleId, int Version, string Name, RotationRuleKind Kind,
    RotationRuleSeverity Severity, RotationSubject Subject, RotationSubject? Following, int? Seasons);

public enum RotationSlotState
{
    /// <summary>A past or current season with no approved plan allocation or crop zone for the field.</summary>
    Unrecorded = 1,

    /// <summary>History: crops from approved crop plans and recorded crop zones.</summary>
    Recorded = 2,

    /// <summary>The plan being checked. No crops means planned fallow.</summary>
    Planned = 3
}

/// <summary>One season of a field's timeline.</summary>
public sealed record RotationSlot(Guid SeasonId, string SeasonName, DateOnly StartsOn, RotationSlotState State,
    IReadOnlyList<string> Crops)
{
    public static RotationSlot Unrecorded(Guid seasonId, string seasonName, DateOnly startsOn) =>
        new(seasonId, seasonName, startsOn, RotationSlotState.Unrecorded, []);
}

/// <summary>Every season of the farm, in order, for one field.</summary>
public sealed record FieldRotationTimeline(Guid FieldId, IReadOnlyList<RotationSlot> Slots);

/// <summary>Maps a crop name or catalogue code to its family, ignoring case.</summary>
public sealed class CropFamilyLookup
{
    private readonly Dictionary<string, string> families;

    public CropFamilyLookup(IEnumerable<KeyValuePair<string, string>> cropFamilies)
    {
        families = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string crop, string family) in cropFamilies)
        {
            string key = crop.Trim();
            if (key.Length > 0) families.TryAdd(key, family);
        }
    }

    public static CropFamilyLookup Empty { get; } = new([]);

    public string? FamilyOf(string crop) => families.GetValueOrDefault(crop.Trim());

    public bool Matches(string crop, RotationSubject subject) => subject.Type == RotationSubjectType.Crop
        ? string.Equals(crop.Trim(), subject.Value, StringComparison.OrdinalIgnoreCase)
        : string.Equals(FamilyOf(crop), subject.Value, StringComparison.Ordinal);
}

public sealed record RotationViolationSeason(Guid SeasonId, string SeasonName, DateOnly StartsOn, bool Planned, string? Crop);

public sealed record RotationViolation(Guid RuleId, int RuleVersion, string RuleName, RotationRuleKind Kind,
    RotationRuleSeverity Severity, Guid FieldId, IReadOnlyList<RotationViolationSeason> Seasons, string Message);

public sealed record RotationEvaluation(IReadOnlyList<RotationViolation> Violations)
{
    public bool HasBlockingViolations => Violations.Any(x => x.Severity == RotationRuleSeverity.Blocking);
}

/// <summary>
/// Checks field timelines against rotation rules. Pure: no database, clock or I/O.
/// Seasons are counted by their position in the farm's season list, so two seasons in one year count as two.
/// Only violations that involve at least one planned season are reported: history alone cannot be changed.
/// An unrecorded season holds no crop, so it breaks a run of consecutive seasons and a direct succession;
/// a required break cannot be judged when the following season is unrecorded or beyond the timeline.
/// </summary>
public static class RotationRuleEvaluator
{
    public static RotationEvaluation Evaluate(IEnumerable<RotationRuleDefinition> rules,
        IEnumerable<FieldRotationTimeline> timelines, CropFamilyLookup families)
    {
        ArgumentNullException.ThrowIfNull(families);
        RotationRuleDefinition[] ruleList = rules.ToArray();
        var violations = new List<RotationViolation>();
        foreach (FieldRotationTimeline timeline in timelines)
        {
            RotationSlot[] slots = timeline.Slots.OrderBy(x => x.StartsOn).ThenBy(x => x.SeasonId).ToArray();
            foreach (RotationRuleDefinition rule in ruleList)
            {
                switch (rule.Kind)
                {
                    case RotationRuleKind.MinimumReturnInterval: ReturnInterval(rule, timeline.FieldId, slots, families, violations); break;
                    case RotationRuleKind.ForbiddenSuccession: Succession(rule, timeline.FieldId, slots, families, violations); break;
                    case RotationRuleKind.MaximumConsecutiveSeasons: Consecutive(rule, timeline.FieldId, slots, families, violations); break;
                    case RotationRuleKind.RequiredBreak: Break(rule, timeline.FieldId, slots, families, violations); break;
                    default: throw new ArgumentOutOfRangeException(nameof(rules), $"Unknown rotation rule kind {rule.Kind}.");
                }
            }
        }

        return new RotationEvaluation(violations
            .OrderBy(x => x.FieldId)
            .ThenBy(x => x.Seasons[0].StartsOn)
            .ThenByDescending(x => x.Severity)
            .ThenBy(x => x.RuleName, StringComparer.Ordinal)
            .ToArray());
    }

    private static void ReturnInterval(RotationRuleDefinition rule, Guid fieldId, RotationSlot[] slots,
        CropFamilyLookup families, List<RotationViolation> violations)
    {
        int interval = rule.Seasons ?? throw new InvalidOperationException("A return interval rule needs a season count.");
        int? previous = null;
        for (int index = 0; index < slots.Length; index++)
        {
            if (Match(slots[index], rule.Subject, families) is null) continue;
            if (previous is { } last && index - last < interval && Involves(slots[last], slots[index]))
            {
                violations.Add(Violation(rule, fieldId, [Season(slots[last], rule.Subject, families), Season(slots[index], rule.Subject, families)],
                    $"{rule.Subject} returns after {index - last} season(s); the rule requires at least {interval}."));
            }

            previous = index;
        }
    }

    private static void Succession(RotationRuleDefinition rule, Guid fieldId, RotationSlot[] slots,
        CropFamilyLookup families, List<RotationViolation> violations)
    {
        RotationSubject following = rule.Following ?? throw new InvalidOperationException("A succession rule needs a following subject.");
        for (int index = 1; index < slots.Length; index++)
        {
            RotationSlot before = slots[index - 1], after = slots[index];
            if (!Involves(before, after)) continue;
            string? first = Match(before, rule.Subject, families);
            string? second = first is null ? null : Match(after, following, families);
            if (first is null || second is null) continue;
            violations.Add(Violation(rule, fieldId,
                [Season(before, first), Season(after, second)],
                $"{second} may not follow {first} ({following} after {rule.Subject})."));
        }
    }

    private static void Consecutive(RotationRuleDefinition rule, Guid fieldId, RotationSlot[] slots,
        CropFamilyLookup families, List<RotationViolation> violations)
    {
        int maximum = rule.Seasons ?? throw new InvalidOperationException("A consecutive-season rule needs a season count.");
        int start = 0;
        while (start < slots.Length)
        {
            if (Match(slots[start], rule.Subject, families) is null) { start++; continue; }
            int end = start;
            while (end + 1 < slots.Length && Match(slots[end + 1], rule.Subject, families) is not null) end++;
            int length = end - start + 1;
            RotationSlot[] run = slots[start..(end + 1)];
            if (length > maximum && run.Any(x => x.State == RotationSlotState.Planned))
            {
                violations.Add(Violation(rule, fieldId, run.Select(x => Season(x, rule.Subject, families)).ToArray(),
                    $"{rule.Subject} is grown {length} seasons in a row; the rule allows at most {maximum}."));
            }

            start = end + 1;
        }
    }

    private static void Break(RotationRuleDefinition rule, Guid fieldId, RotationSlot[] slots,
        CropFamilyLookup families, List<RotationViolation> violations)
    {
        for (int index = 0; index + 1 < slots.Length; index++)
        {
            RotationSlot before = slots[index], after = slots[index + 1];
            string? crop = Match(before, rule.Subject, families);
            if (crop is null || after.State == RotationSlotState.Unrecorded || !Involves(before, after)) continue;
            bool satisfied = rule.Following is { } following
                ? Match(after, following, families) is not null
                : after.Crops.Count == 0;
            if (satisfied) continue;
            string expected = rule.Following is { } required ? required.ToString() : "a fallow break";
            violations.Add(Violation(rule, fieldId, [Season(before, crop), Season(after, after.Crops.FirstOrDefault())],
                $"The season after {crop} must be {expected}, but {(after.Crops.Count == 0 ? "it is fallow" : string.Join(", ", after.Crops) + " is planned")}."));
        }
    }

    private static string? Match(RotationSlot slot, RotationSubject subject, CropFamilyLookup families) =>
        slot.Crops.FirstOrDefault(crop => families.Matches(crop, subject));

    private static bool Involves(RotationSlot first, RotationSlot second) =>
        first.State == RotationSlotState.Planned || second.State == RotationSlotState.Planned;

    private static RotationViolationSeason Season(RotationSlot slot, RotationSubject subject, CropFamilyLookup families) =>
        Season(slot, Match(slot, subject, families));

    private static RotationViolationSeason Season(RotationSlot slot, string? crop) =>
        new(slot.SeasonId, slot.SeasonName, slot.StartsOn, slot.State == RotationSlotState.Planned, crop);

    private static RotationViolation Violation(RotationRuleDefinition rule, Guid fieldId,
        IReadOnlyList<RotationViolationSeason> seasons, string message) =>
        new(rule.RuleId, rule.Version, rule.Name, rule.Kind, rule.Severity, fieldId, seasons, message);
}
