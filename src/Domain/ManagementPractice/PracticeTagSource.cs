namespace EdgIQ.MurimiOS.Domain.ManagementPractice;

/// <summary>How a crop-zone practice tag was set. Both are explicit user actions; nothing is tagged automatically.</summary>
public enum PracticeTagSource
{
    /// <summary>The user chose the practice.</summary>
    Explicit = 1,

    /// <summary>The user accepted a suggestion derived from recorded operations.</summary>
    AcceptedSuggestion = 2
}
