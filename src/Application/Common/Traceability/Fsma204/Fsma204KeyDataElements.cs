using static EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204.Fsma204Columns;

namespace EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204;

/// <summary>Critical Tracking Events of 21 CFR part 1 subpart S that apply to farms and packers.</summary>
public enum Fsma204CriticalTrackingEvent
{
    Harvesting = 1,
    Cooling = 2,
    InitialPacking = 3,
    Shipping = 4,
    Receiving = 5,
    Transformation = 6
}

/// <summary>
/// Key Data Elements per Critical Tracking Event, split into the elements MurimiOS
/// supplies from its own records (checked by the automated evaluators) and the elements
/// that have no home in MurimiOS yet and must be kept off-system.
/// </summary>
public static class Fsma204KeyDataElements
{
    public const string RuleVersion = "21 CFR part 1 subpart S (87 FR 70910, 21 November 2022)";
    public const string ComplianceDate = "2028-07-20";

    public static string Label(Fsma204CriticalTrackingEvent cte) => cte switch
    {
        Fsma204CriticalTrackingEvent.Harvesting => "Harvesting",
        Fsma204CriticalTrackingEvent.Cooling => "Cooling",
        Fsma204CriticalTrackingEvent.InitialPacking => "Initial Packing",
        Fsma204CriticalTrackingEvent.Shipping => "Shipping",
        Fsma204CriticalTrackingEvent.Receiving => "Receiving",
        Fsma204CriticalTrackingEvent.Transformation => "Transformation",
        _ => throw new ArgumentOutOfRangeException(nameof(cte))
    };

    /// <summary>Elements MurimiOS supplies and the evaluators require on every event row.</summary>
    public static IReadOnlyList<string> Required(Fsma204CriticalTrackingEvent cte) => cte switch
    {
        // 21 CFR 1.1325(a). Recipient and reference document are added by the record builder
        // once the lot has left the harvest location.
        Fsma204CriticalTrackingEvent.Harvesting =>
            [Commodity, Quantity, UnitOfMeasure, FarmBusinessName, FarmAddress, FarmCountry, FieldName, HarvestDate, EventDate],
        // 21 CFR 1.1325(b). MurimiOS records no cooling events.
        Fsma204CriticalTrackingEvent.Cooling => [],
        // 21 CFR 1.1330(a).
        Fsma204CriticalTrackingEvent.InitialPacking =>
            [TraceabilityLotCode, TlcSourceBusinessName, TlcSourceAddress, ProductName, Commodity, Quantity, UnitOfMeasure,
             InputProductDescription, InputQuantity, InputUnitOfMeasure, FarmBusinessName, FarmAddress, FarmCountry, FieldName,
             HarvestDate, EventLocationBusinessName, EventLocationAddress, EventDate, ReferenceDocumentType, ReferenceDocumentNumber],
        // 21 CFR 1.1340(a).
        Fsma204CriticalTrackingEvent.Shipping =>
            [TraceabilityLotCode, Quantity, UnitOfMeasure, ProductName, RecipientBusinessName, RecipientAddress,
             EventLocationBusinessName, EventLocationAddress, EventDate, TlcSourceBusinessName, TlcSourceAddress,
             ReferenceDocumentType, ReferenceDocumentNumber],
        // 21 CFR 1.1345(a).
        Fsma204CriticalTrackingEvent.Receiving =>
            [TraceabilityLotCode, Quantity, UnitOfMeasure, ProductName, PreviousSourceBusinessName, PreviousSourceAddress,
             EventLocationBusinessName, EventLocationAddress, EventDate, TlcSourceBusinessName, TlcSourceAddress,
             ReferenceDocumentType, ReferenceDocumentNumber],
        // 21 CFR 1.1350(a).
        Fsma204CriticalTrackingEvent.Transformation =>
            [InputTraceabilityLotCode, InputProductDescription, InputQuantity, InputUnitOfMeasure, TraceabilityLotCode,
             TlcSourceBusinessName, TlcSourceAddress, ProductName, Quantity, UnitOfMeasure, EventLocationBusinessName,
             EventLocationAddress, EventDate, ReferenceDocumentType, ReferenceDocumentNumber],
        _ => throw new ArgumentOutOfRangeException(nameof(cte))
    };

    /// <summary>Elements the rule requires that MurimiOS cannot hold yet; they must be kept off-system.</summary>
    public static IReadOnlyList<string> OffSystem(Fsma204CriticalTrackingEvent cte) => cte switch
    {
        Fsma204CriticalTrackingEvent.Harvesting => [FarmPhone, RecipientPhone],
        Fsma204CriticalTrackingEvent.Cooling =>
            [Commodity, Quantity, UnitOfMeasure, CoolingBusinessName, CoolingAddress, CoolingDate, FarmBusinessName,
             FarmAddress, RecipientBusinessName, RecipientAddress, ReferenceDocumentType, ReferenceDocumentNumber],
        Fsma204CriticalTrackingEvent.InitialPacking =>
            [PackagingSize, PackagingStyle, FarmPhone, EventLocationPhone, TlcSourcePhone, CoolingBusinessName, CoolingAddress, CoolingDate],
        Fsma204CriticalTrackingEvent.Shipping => [PackagingSize, PackagingStyle, RecipientPhone, EventLocationPhone, TlcSourcePhone],
        Fsma204CriticalTrackingEvent.Receiving => [PackagingSize, PackagingStyle, PreviousSourcePhone, EventLocationPhone, TlcSourcePhone],
        Fsma204CriticalTrackingEvent.Transformation => [PackagingSize, PackagingStyle, EventLocationPhone, TlcSourcePhone],
        _ => throw new ArgumentOutOfRangeException(nameof(cte))
    };
}
