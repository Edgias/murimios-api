namespace EdgIQ.MurimiOS.API.Endpoints.GeospatialImport.Apply;

/// <summary>Optional mapping from source attribute columns, as listed by the preview, to field properties.</summary>
public sealed record GeospatialAttributeMapping(string? FieldName = null, string? ExternalReference = null);
