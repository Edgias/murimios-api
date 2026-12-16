using System.Text;

namespace EdgIQ.MurimiOS.Domain.ManagementPractice;

/// <summary>A recorded operation offered as evidence for a practice, such as a field operation or a work order.</summary>
public sealed record PracticeEvidenceSource(string SourceType, Guid SourceId, string Text);

/// <summary>One practice code that recorded operations point to, with the operations that matched.</summary>
public sealed record PracticeCandidate(string Code, IReadOnlyList<PracticeEvidenceSource> Evidence);

/// <summary>
/// The suggestion for one category. <see cref="SuggestedCode"/> is set only when every matching operation points
/// to the same code; when they disagree the category is ambiguous and nothing is suggested.
/// </summary>
public sealed record PracticeSuggestion(string Category, string? SuggestedCode, IReadOnlyList<PracticeCandidate> Candidates)
{
    public bool IsAmbiguous => SuggestedCode is null;
}

/// <summary>
/// Deterministic mapping from recorded operation text (field-operation type, work-order type) to starter practice
/// codes. It only suggests: a user must still tag the crop zone. Text is lower-cased and every run of
/// non-alphanumeric characters becomes one space, then each rule's phrases are matched as whole words. Within a
/// category the first matching rule wins for a given operation, so "no-till disc drill" is no-till, not
/// conventional tillage. Practices that leave no trace in operations, such as rain-fed, are never suggested.
/// See docs/practice-analytics.md for the published table.
/// </summary>
public static class PracticeDerivation
{
    public sealed record Rule(string Category, string Code, IReadOnlyList<string> Phrases);

    public static IReadOnlyList<Rule> Rules { get; } =
    [
        new(PracticeTaxonomy.Tillage, "no_till", ["no till", "notill", "zero till", "direct drill", "direct drilling"]),
        new(PracticeTaxonomy.Tillage, "strip_till", ["strip till", "strip tillage"]),
        new(PracticeTaxonomy.Tillage, "reduced", ["minimum till", "minimum tillage", "min till", "reduced till", "reduced tillage", "conservation tillage"]),
        new(PracticeTaxonomy.Tillage, "conventional", ["plough", "ploughing", "plow", "plowing", "mouldboard", "moldboard", "disc harrow", "disking", "discing"]),
        new(PracticeTaxonomy.Irrigation, "centre_pivot", ["centre pivot", "center pivot", "pivot irrigation"]),
        new(PracticeTaxonomy.Irrigation, "drip", ["drip", "drip irrigation", "trickle irrigation"]),
        new(PracticeTaxonomy.Irrigation, "sprinkler", ["sprinkler", "sprinkler irrigation", "overhead irrigation"]),
        new(PracticeTaxonomy.Irrigation, "furrow", ["furrow irrigation"]),
        new(PracticeTaxonomy.Irrigation, "flood", ["flood irrigation", "basin irrigation"]),
        new(PracticeTaxonomy.Establishment, "transplanted", ["transplant", "transplanting", "transplanted"]),
        new(PracticeTaxonomy.Establishment, "precision_planted", ["precision planting", "precision planter", "precision planted"]),
        new(PracticeTaxonomy.Establishment, "direct_drilled", ["direct drill", "direct drilling", "seed drill", "drilling"]),
        new(PracticeTaxonomy.Establishment, "broadcast", ["broadcast seeding", "broadcast sowing", "broadcasting seed"]),
        new(PracticeTaxonomy.CropProtection, "biological", ["biological control", "biocontrol", "beneficial insects", "biopesticide"]),
        new(PracticeTaxonomy.CropProtection, "integrated_pest_management", ["ipm", "integrated pest management"]),
        new(PracticeTaxonomy.CropProtection, "organic", ["organic spray", "organic programme", "organic program"]),
        new(PracticeTaxonomy.CropProtection, "calendar_spray", ["calendar spray", "scheduled spray", "preventive spray programme"])
    ];

    public static IReadOnlyList<PracticeSuggestion> Suggest(IEnumerable<PracticeEvidenceSource> sources)
    {
        var matches = new List<(string Category, string Code, PracticeEvidenceSource Source)>();
        foreach (PracticeEvidenceSource source in sources.OrderBy(x => x.SourceType, StringComparer.Ordinal).ThenBy(x => x.SourceId))
        {
            string text = Normalize(source.Text);
            foreach (IGrouping<string, Rule> category in Rules.GroupBy(x => x.Category))
            {
                Rule? rule = category.FirstOrDefault(x => x.Phrases.Any(phrase => text.Contains(Normalize(phrase), StringComparison.Ordinal)));
                if (rule is not null)
                {
                    matches.Add((rule.Category, rule.Code, source));
                }
            }
        }

        return matches
            .GroupBy(x => x.Category)
            .OrderBy(x => PracticeTaxonomy.StarterCategories.ToList().IndexOf(x.Key))
            .Select(category =>
            {
                PracticeCandidate[] candidates = category
                    .GroupBy(x => x.Code)
                    .OrderBy(x => x.Key, StringComparer.Ordinal)
                    .Select(code => new PracticeCandidate(code.Key, code.Select(x => x.Source).ToArray()))
                    .ToArray();
                return new PracticeSuggestion(category.Key, candidates.Length == 1 ? candidates[0].Code : null, candidates);
            })
            .ToArray();
    }

    /// <summary>Lower-cases text, turns each run of other characters into one space and pads both ends with a space.</summary>
    public static string Normalize(string? text)
    {
        var builder = new StringBuilder(" ");
        bool space = true;
        foreach (char character in text ?? string.Empty)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
                space = false;
            }
            else if (!space)
            {
                builder.Append(' ');
                space = true;
            }
        }

        if (!space)
        {
            builder.Append(' ');
        }

        return builder.ToString();
    }
}
