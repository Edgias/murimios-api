using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;

public sealed class TenantPlacementSnapshotTests
{
    private static readonly Guid Placed = Guid.NewGuid();
    private static readonly Guid OtherPlaced = Guid.NewGuid();
    private static readonly Guid Unplaced = Guid.NewGuid();

    private static TenantPlacementSnapshot Snapshot() => new("primary",
    [
        new KeyValuePair<Guid, string>(Placed, "eu-dedicated"),
        new KeyValuePair<Guid, string>(OtherPlaced, "us-dedicated"),
    ]);

    [Fact]
    public void Control_database_processes_every_tenant_except_those_placed_elsewhere()
    {
        WorkerTenantScope scope = Snapshot().ScopeFor("PRIMARY");

        Assert.True(scope.Allows(Unplaced));
        Assert.False(scope.Allows(Placed));
        Assert.False(scope.Allows(OtherPlaced));
        Assert.Null(scope.OnlyTenants);
        Assert.Equal(new[] { Placed, OtherPlaced }.Order(), scope.ExceptTenants!.Order());
    }

    [Fact]
    public void Dedicated_database_processes_only_the_tenants_placed_in_it()
    {
        WorkerTenantScope scope = Snapshot().ScopeFor("EU-Dedicated");

        Assert.True(scope.Allows(Placed));
        Assert.False(scope.Allows(OtherPlaced));
        Assert.False(scope.Allows(Unplaced));
        Assert.Equal([Placed], scope.OnlyTenants!);
        Assert.Null(scope.ExceptTenants);
    }

    [Fact]
    public void A_database_with_no_placed_tenants_processes_nothing()
    {
        WorkerTenantScope scope = Snapshot().ScopeFor("empty-dedicated");

        Assert.Empty(scope.OnlyTenants!);
        Assert.False(scope.Allows(Placed));
        Assert.False(scope.Allows(Unplaced));
    }

    [Fact]
    public void A_placement_that_names_the_control_key_keeps_the_tenant_in_the_control_database()
    {
        var snapshot = new TenantPlacementSnapshot("primary", [new KeyValuePair<Guid, string>(Placed, "Primary")]);

        Assert.True(snapshot.ScopeFor("primary").Allows(Placed));
        Assert.Empty(snapshot.ScopeFor("primary").ExceptTenants!);
    }

    [Fact]
    public void Unrestricted_scope_allows_every_tenant()
    {
        WorkerTenantScope scope = WorkerTenantScope.Unrestricted("primary");

        Assert.True(scope.Allows(Placed));
        Assert.Null(scope.OnlyTenants);
        Assert.Null(scope.ExceptTenants);
    }
}
