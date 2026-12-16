namespace EdgIQ.MurimiOS.Application.PublicEnterprise.ResolveTransparency;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;
using TraceRelationshipType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceRelationshipType;

/// <summary>
/// One trace link walked backwards from a product, with the canonical quantity the source contributed
/// to the link's event (input role) and the quantity the event produced of the target (output role).
/// </summary>
public sealed record ProductLineageEdge(Guid EventId, TraceObjectType FromType, Guid FromId, TraceObjectType ToType,
    Guid ToId, TraceRelationshipType Relationship, decimal? FromQuantity, decimal? ToQuantity, string? Unit);

public sealed record ProductLineageNode(TraceObjectType ObjectType, Guid ObjectId);

public sealed record ProductLineageResult(decimal? ProductQuantity, string? Unit,
    IReadOnlyDictionary<ProductLineageNode, decimal> Shares, IReadOnlyList<ProductLineageNode> HarvestOrigins);

/// <summary>
/// Mass-share arithmetic for a product's backward lineage. A node's share of the product is the sum, over
/// each link it feeds, of the target's share multiplied by the fraction of that event's inputs it supplied.
/// When several events produced the same target, each event is weighted by the quantity it produced.
/// Missing quantities fall back to an equal split so that no contributor is silently dropped.
/// </summary>
public static class ProductLineage
{
    public const int MaximumDepth = 25;
    public const int MaximumNodes = 500;

    public static ProductLineageResult Compute(TraceObjectType rootType, Guid rootId, IReadOnlyCollection<ProductLineageEdge> edges)
    {
        var root = new ProductLineageNode(rootType, rootId);
        ProductLineageEdge[] distinct = edges
            .GroupBy(x => (x.EventId, x.FromType, x.FromId, x.ToType, x.ToId)).Select(x => x.First())
            .Where(x => !(x.FromType == rootType && x.FromId == rootId)).ToArray();
        ILookup<ProductLineageNode, ProductLineageEdge> producedBy = distinct.ToLookup(x => new ProductLineageNode(x.ToType, x.ToId));
        Dictionary<ProductLineageNode, int> pending = distinct
            .GroupBy(x => new ProductLineageNode(x.FromType, x.FromId)).ToDictionary(x => x.Key, x => x.Count());
        var shares = new Dictionary<ProductLineageNode, decimal> { [root] = 1m };
        var queue = new Queue<ProductLineageNode>([root]);
        while (queue.Count > 0)
        {
            ProductLineageNode target = queue.Dequeue();
            decimal targetShare = shares.GetValueOrDefault(target);
            IGrouping<Guid, ProductLineageEdge>[] events = producedBy[target].GroupBy(x => x.EventId).ToArray();
            decimal[] produced = events.Select(x => x.Select(e => e.ToQuantity).FirstOrDefault(q => q > 0) ?? x.Sum(e => e.FromQuantity ?? 0)).ToArray();
            decimal producedTotal = produced.Sum();
            for (int i = 0; i < events.Length; i++)
            {
                decimal eventWeight = producedTotal > 0 && produced.All(x => x > 0) ? produced[i] / producedTotal : 1m / events.Length;
                ProductLineageEdge[] inputs = events[i].ToArray();
                decimal inputTotal = inputs.Sum(x => x.FromQuantity ?? 0);
                bool measured = inputTotal > 0 && inputs.All(x => x.FromQuantity > 0);
                foreach (ProductLineageEdge edge in inputs)
                {
                    var source = new ProductLineageNode(edge.FromType, edge.FromId);
                    decimal fraction = measured ? edge.FromQuantity!.Value / inputTotal : 1m / inputs.Length;
                    shares[source] = shares.GetValueOrDefault(source) + targetShare * eventWeight * fraction;
                    if (--pending[source] == 0) queue.Enqueue(source);
                }
            }
        }

        IGrouping<Guid, ProductLineageEdge>[] rootEvents = producedBy[root].GroupBy(x => x.EventId).ToArray();
        decimal? productQuantity = rootEvents.Length == 0 ? null
            : rootEvents.Sum(x => x.Select(e => e.ToQuantity).FirstOrDefault(q => q > 0) ?? x.Sum(e => e.FromQuantity ?? 0));
        string? unit = producedBy[root].Select(x => x.Unit).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        ProductLineageNode[] origins = shares.Keys.Where(x => x.ObjectType == TraceObjectType.HarvestLot)
            .OrderByDescending(x => shares[x]).ThenBy(x => x.ObjectId).ToArray();
        return new(productQuantity is > 0 ? productQuantity : null, unit, shares, origins);
    }
}
