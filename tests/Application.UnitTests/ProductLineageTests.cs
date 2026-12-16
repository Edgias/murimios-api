using EdgIQ.MurimiOS.Application.PublicEnterprise.ResolveTransparency;

namespace EdgIQ.MurimiOS.Application.UnitTests;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;
using TraceRelationshipType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceRelationshipType;

public sealed class ProductLineageTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), Packed = Guid.NewGuid(), Shipped = Guid.NewGuid();

    [Fact]
    public void Two_blended_harvest_lots_carry_their_input_proportions_through_a_delivery()
    {
        Guid pack = Guid.NewGuid(), ship = Guid.NewGuid();
        ProductLineageResult result = ProductLineage.Compute(TraceObjectType.Delivery, Shipped,
        [
            Edge(pack, TraceObjectType.HarvestLot, A, TraceObjectType.StorageLot, Packed, 750, 950),
            Edge(pack, TraceObjectType.HarvestLot, B, TraceObjectType.StorageLot, Packed, 250, 950),
            Edge(ship, TraceObjectType.StorageLot, Packed, TraceObjectType.Delivery, Shipped, 400, null)
        ]);

        Assert.Equal(400m, result.ProductQuantity);
        Assert.Equal("kg", result.Unit);
        Assert.Equal([A, B], result.HarvestOrigins.Select(x => x.ObjectId).ToArray());
        Assert.Equal(0.75m, result.Shares[new(TraceObjectType.HarvestLot, A)]);
        Assert.Equal(0.25m, result.Shares[new(TraceObjectType.HarvestLot, B)]);
    }

    [Fact]
    public void A_lot_reached_by_two_paths_sums_its_shares()
    {
        Guid first = Guid.NewGuid(), second = Guid.NewGuid(), mix = Guid.NewGuid(), split = Guid.NewGuid();
        Guid other = Guid.NewGuid();
        ProductLineageResult result = ProductLineage.Compute(TraceObjectType.StorageLot, Packed,
        [
            // A splits into the intermediate lot "split"; the product mixes "split" with A again and with C.
            Edge(first, TraceObjectType.HarvestLot, A, TraceObjectType.StorageLot, split, 100, 100),
            Edge(mix, TraceObjectType.StorageLot, split, TraceObjectType.StorageLot, Packed, 50, 200),
            Edge(mix, TraceObjectType.HarvestLot, A, TraceObjectType.StorageLot, Packed, 50, 200),
            Edge(mix, TraceObjectType.HarvestLot, C, TraceObjectType.StorageLot, Packed, 100, 200),
            Edge(second, TraceObjectType.HarvestLot, B, TraceObjectType.StorageLot, other, 10, 10)
        ]);

        Assert.Equal(200m, result.ProductQuantity);
        Assert.Equal(0.5m, result.Shares[new(TraceObjectType.HarvestLot, A)]);
        Assert.Equal(0.5m, result.Shares[new(TraceObjectType.HarvestLot, C)]);
        Assert.DoesNotContain(result.HarvestOrigins, x => x.ObjectId == B);
    }

    [Fact]
    public void Missing_quantities_split_equally_instead_of_dropping_contributors()
    {
        Guid pack = Guid.NewGuid();
        ProductLineageResult result = ProductLineage.Compute(TraceObjectType.StorageLot, Packed,
        [
            Edge(pack, TraceObjectType.HarvestLot, A, TraceObjectType.StorageLot, Packed, null, null),
            Edge(pack, TraceObjectType.HarvestLot, B, TraceObjectType.StorageLot, Packed, 10, null)
        ]);

        Assert.Equal(10m, result.ProductQuantity);
        Assert.Equal(0.5m, result.Shares[new(TraceObjectType.HarvestLot, A)]);
        Assert.Equal(0.5m, result.Shares[new(TraceObjectType.HarvestLot, B)]);
    }

    [Fact]
    public void A_cycle_does_not_loop()
    {
        Guid e = Guid.NewGuid();
        ProductLineageResult result = ProductLineage.Compute(TraceObjectType.StorageLot, Packed,
        [
            Edge(e, TraceObjectType.StorageLot, Shipped, TraceObjectType.StorageLot, Packed, 1, 1),
            Edge(e, TraceObjectType.StorageLot, Packed, TraceObjectType.StorageLot, Shipped, 1, 1)
        ]);
        Assert.Equal(1m, result.Shares[new(TraceObjectType.StorageLot, Shipped)]);
    }

    private static ProductLineageEdge Edge(Guid eventId, TraceObjectType fromType, Guid fromId, TraceObjectType toType, Guid toId, decimal? from, decimal? to) =>
        new(eventId, fromType, fromId, toType, toId, TraceRelationshipType.TransformedInto, from, to, from is null && to is null ? null : "kg");
}
