namespace EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204;

/// <summary>
/// Column names of the FSMA 204 electronic sortable spreadsheet produced by MurimiOS.
/// The names follow the FDA "downloadable, electronic, sortable spreadsheet" template
/// (https://www.fda.gov/media/179617/download), flattened into one sheet: the template's
/// per-event tabs become the <see cref="CriticalTrackingEvent"/> column, and the
/// event-specific location and date columns become the shared "Event Location" and
/// "Event Date" columns. docs/compliance/fsma-204-kde-mapping.md maps every column to
/// the template and to the rule.
/// </summary>
public static class Fsma204Columns
{
    public const string CriticalTrackingEvent = "Critical Tracking Event";
    public const string TraceabilityLotCode = "Traceability Lot Code";
    public const string TlcSourceBusinessName = "Traceability Lot Code Source - Business Name";
    public const string TlcSourcePhone = "Traceability Lot Code Source - Phone Number";
    public const string TlcSourceAddress = "Traceability Lot Code Source - Street Address or Geographic Coordinates";
    public const string TlcSourceCountry = "Traceability Lot Code Source - Country";
    public const string ProductName = "Product Description - Product Name";
    public const string Commodity = "Product Description - Commodity";
    public const string Variety = "Product Description - Variety (if applicable)";
    public const string PackagingSize = "Product Description - Packaging Size";
    public const string PackagingStyle = "Product Description - Packaging Style";
    public const string Quantity = "Quantity";
    public const string UnitOfMeasure = "Unit of Measure";
    public const string InputTraceabilityLotCode = "Input Traceability Lot Code";
    public const string InputProductDescription = "Input Product Description";
    public const string InputQuantity = "Input Quantity";
    public const string InputUnitOfMeasure = "Input Unit of Measure";
    public const string FarmBusinessName = "Farm where the Food was Harvested - Business Name";
    public const string FarmPhone = "Farm where the Food was Harvested - Phone Number";
    public const string FarmAddress = "Farm where the Food was Harvested - Street Address or Geographic Coordinates";
    public const string FarmCountry = "Farm where the Food was Harvested - Country";
    public const string FieldName = "Name of the Field or Other Growing Area";
    public const string HarvestDate = "Harvest Date (mm/dd/yyyy)";
    public const string CoolingBusinessName = "Location where the Food was Cooled - Business Name";
    public const string CoolingAddress = "Location where the Food was Cooled - Street Address or Geographic Coordinates";
    public const string CoolingDate = "Cooling Date (mm/dd/yyyy)";
    public const string EventLocationBusinessName = "Event Location - Business Name";
    public const string EventLocationPhone = "Event Location - Phone Number";
    public const string EventLocationAddress = "Event Location - Street Address or Geographic Coordinates";
    public const string EventLocationCountry = "Event Location - Country";
    public const string PreviousSourceBusinessName = "Immediate Previous Source - Business Name";
    public const string PreviousSourcePhone = "Immediate Previous Source - Phone Number";
    public const string PreviousSourceAddress = "Immediate Previous Source - Street Address or Geographic Coordinates";
    public const string RecipientBusinessName = "Immediate Subsequent Recipient - Business Name";
    public const string RecipientPhone = "Immediate Subsequent Recipient - Phone Number";
    public const string RecipientAddress = "Immediate Subsequent Recipient - Street Address or Geographic Coordinates";
    public const string EventDate = "Event Date (mm/dd/yyyy)";
    public const string ReferenceDocumentType = "Reference Document Type";
    public const string ReferenceDocumentNumber = "Reference Document Number";
    public const string ReferenceDocumentType2 = "Reference Document Type2";
    public const string ReferenceDocumentNumber2 = "Reference Document Number2";

    /// <summary>Spreadsheet columns in export order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        CriticalTrackingEvent, TraceabilityLotCode, TlcSourceBusinessName, TlcSourcePhone, TlcSourceAddress, TlcSourceCountry,
        ProductName, Commodity, Variety, PackagingSize, PackagingStyle, Quantity, UnitOfMeasure,
        InputTraceabilityLotCode, InputProductDescription, InputQuantity, InputUnitOfMeasure,
        FarmBusinessName, FarmPhone, FarmAddress, FarmCountry, FieldName, HarvestDate,
        CoolingBusinessName, CoolingAddress, CoolingDate,
        EventLocationBusinessName, EventLocationPhone, EventLocationAddress, EventLocationCountry,
        PreviousSourceBusinessName, PreviousSourcePhone, PreviousSourceAddress,
        RecipientBusinessName, RecipientPhone, RecipientAddress,
        EventDate, ReferenceDocumentType, ReferenceDocumentNumber, ReferenceDocumentType2, ReferenceDocumentNumber2
    ];
}
