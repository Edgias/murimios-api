using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.ManagementPractice;

/// <summary>A tenant's own practice code, added alongside the shared <see cref="PracticeTaxonomy"/> starter set.</summary>
public sealed class PracticeDefinition : TenantEntity
{
    private PracticeDefinition()
    {
    }

    public PracticeDefinition(
        Guid id,
        string category,
        string code,
        string name,
        string? description,
        string createdBy,
        DateTimeOffset createdAt) : base(id)
    {
        Category = PracticeTaxonomy.NormalizeCode(category, nameof(category));
        Code = PracticeTaxonomy.NormalizeCode(code, nameof(code));
        if (PracticeTaxonomy.IsStarter(Category, Code))
        {
            throw new ArgumentException($"{Category}/{Code} is already part of the starter taxonomy.", nameof(code));
        }

        Name = Text(name, nameof(name), 160);
        Description = OptionalText(description, nameof(description), 1_000);
        CreatedBy = Text(createdBy, nameof(createdBy), 240);
        CreatedAt = createdAt.ToUniversalTime();
    }

    public string Category { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    private static string Text(string value, string parameter, int maximumLength)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximumLength)
        {
            throw new ArgumentException($"{parameter} must contain between 1 and {maximumLength} characters.", parameter);
        }

        return result;
    }

    private static string? OptionalText(string? value, string parameter, int maximumLength)
    {
        string? result = value?.Trim();
        if (result?.Length > maximumLength)
        {
            throw new ArgumentException($"{parameter} cannot exceed {maximumLength} characters.", parameter);
        }

        return string.IsNullOrEmpty(result) ? null : result;
    }
}
