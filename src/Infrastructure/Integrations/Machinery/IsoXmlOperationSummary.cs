using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Machinery;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Machinery;

/// <summary>Worked area and product totals read from a vendor's completed ISOXML TASKDATA file.</summary>
public sealed record IsoXmlOperationTotals(decimal? AreaHectares, IReadOnlyList<ProviderOperationProduct> Products, IReadOnlyList<string> Warnings);

/// <summary>
/// Summarises a completed ISOXML TASKDATA archive that a vendor cloud recorded for one field operation, using the
/// task 13 reader and the same total rules as the task 13 import preview: effective time records only, the latest
/// cumulative value per device element, totals on the allocation's device element or the allocation's own
/// quantity, and for a single-product task the largest logged total. Units come out canonical (L, kg or each, ha).
/// Binary time logs are not read, so a file whose totals only exist there yields area and products without totals.
/// </summary>
public static class IsoXmlOperationSummary
{
    public static IsoXmlOperationTotals Summarise(ReadOnlyMemory<byte> content, bool productsAreOutputs)
    {
        IsoXmlTaskData data = IsoXmlTaskDataReader.Read(content);
        var warnings = new List<string>();
        Dictionary<string, string> names = data.Products.ToDictionary(x => x.Id, x => x.Designator, StringComparer.Ordinal);
        decimal? area = null;
        var totals = new Dictionary<(string Name, string? Unit), decimal?>();
        foreach (IsoXmlTask task in data.Tasks)
        {
            IsoXmlTimeRecord[] effective = task.Times.Where(time => time.Type == 4).ToArray();
            // Vendor files carry UTC or an explicit offset; when they do not, the order of records is all that matters here.
            Dictionary<(int Ddi, string? Element), long> logged = IsoXmlTaskDataPlanner.Totals(effective, TimeZoneInfo.Utc);
            if (logged.Where(x => x.Key.Ddi == IsoXmlDdi.TotalArea).Select(x => (long?)x.Value).Max() is { } squareMetres)
                area = (area ?? 0) + Math.Round(squareMetres / 10_000m, 4);
            string[] productIds = task.Allocations.Select(x => x.ProductId)
                .Concat(task.Allocations.Count == 0 ? task.TreatmentZones.SelectMany(x => x.Values).Select(x => x.ProductId).OfType<string>() : [])
                .Distinct(StringComparer.Ordinal).ToArray();
            foreach (string productId in productIds)
            {
                string name = names.GetValueOrDefault(productId) ?? productId;
                (decimal Quantity, string Unit)? total = IsoXmlTaskDataPlanner.Quantity(task, productId, productIds.Length, logged, null);
                if (total is null) warnings.Add($"No total could be read for product '{name}' from the provider's ISOXML file.");
                var key = (name, total?.Unit);
                totals[key] = total is { } value ? (totals.GetValueOrDefault(key) ?? 0) + value.Quantity : totals.GetValueOrDefault(key);
            }
        }
        if (data.SkippedBinaryFiles.Count > 0 && totals.Values.All(x => x is null))
            warnings.Add("The provider's ISOXML file keeps its totals in binary time logs, which are not read.");
        ProviderOperationProduct[] products = totals.Select(x => new ProviderOperationProduct(x.Key.Name, x.Value,
            x.Value is { } quantity && area is > 0 ? Math.Round(quantity / area.Value, 6) : null, x.Key.Unit, productsAreOutputs)).ToArray();
        return new IsoXmlOperationTotals(area, products, warnings);
    }
}
