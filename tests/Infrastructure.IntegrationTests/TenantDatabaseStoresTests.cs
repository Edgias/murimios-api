using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;

public sealed class TenantDatabaseStoresTests
{
    private const string Control = "Host=localhost;Database=control";

    [Fact]
    public async Task One_configured_database_yields_one_cached_control_store()
    {
        var created = new List<string>();
        await using var stores = new TenantDatabaseStores<FakeStore>(Registry(), connection =>
        {
            created.Add(connection);
            return new FakeStore(connection);
        });

        Assert.Equal(["primary"], stores.DatabaseKeys);
        Assert.Empty(created);
        Assert.Same(stores.GetControlStore(), stores.Get("PRIMARY"));
        Assert.Single(created);

        var visited = new List<string>();
        TenantDatabaseCycleResult result = await stores.ForEachDatabaseAsync("outbox", (key, store, _) =>
        {
            visited.Add(key);
            return Task.FromResult(3);
        }, TimeSpan.FromSeconds(1), NullLogger.Instance, default);

        Assert.Equal(["primary"], visited);
        Assert.Equal(3, result.Processed);
        Assert.Empty(result.FailedDatabaseKeys);
        Assert.Single(created);
    }

    [Fact]
    public async Task Several_databases_are_visited_control_first_each_with_its_own_store()
    {
        await using var stores = new TenantDatabaseStores<FakeStore>(
            Registry(("zeta", "Host=localhost;Database=zeta"), ("acme", "Host=localhost;Database=acme")),
            connection => new FakeStore(connection));

        var visited = new List<(string Key, string Database)>();
        TenantDatabaseCycleResult result = await stores.ForEachDatabaseAsync("webhook", (key, store, _) =>
        {
            visited.Add((key, store.Database));
            return Task.FromResult(1);
        }, TimeSpan.FromSeconds(1), NullLogger.Instance, default);

        Assert.Equal([("primary", "control"), ("acme", "acme"), ("zeta", "zeta")], visited);
        Assert.Equal(3, result.Processed);
        Assert.NotSame(stores.Get("acme"), stores.Get("zeta"));
    }

    [Fact]
    public async Task A_failing_database_does_not_stop_the_others_and_backs_off_alone()
    {
        var clock = new ManualClock(DateTimeOffset.Parse("2026-12-14T00:00:00Z"));
        await using var stores = new TenantDatabaseStores<FakeStore>(
            Registry(("acme", "Host=localhost;Database=acme"), ("broken", "Host=localhost;Database=broken")),
            connection => new FakeStore(connection), clock);
        var visited = new List<string>();
        Func<string, FakeStore, CancellationToken, Task<int>> work = (key, store, _) =>
        {
            visited.Add(key);
            return store.Database == "broken" ? throw new InvalidOperationException("database unreachable") : Task.FromResult(2);
        };

        TenantDatabaseCycleResult first = await stores.ForEachDatabaseAsync("outbox", work, TimeSpan.FromSeconds(1), NullLogger.Instance, default);
        Assert.Equal(["primary", "acme", "broken"], visited);
        Assert.Equal(4, first.Processed);
        Assert.Equal(["broken"], first.FailedDatabaseKeys);

        visited.Clear();
        TenantDatabaseCycleResult backingOff = await stores.ForEachDatabaseAsync("outbox", work, TimeSpan.FromSeconds(1), NullLogger.Instance, default);
        Assert.Equal(["primary", "acme"], visited);
        Assert.Empty(backingOff.FailedDatabaseKeys);

        clock.Advance(TimeSpan.FromSeconds(1));
        visited.Clear();
        await stores.ForEachDatabaseAsync("outbox", work, TimeSpan.FromSeconds(1), NullLogger.Instance, default);
        Assert.Equal(["primary", "acme", "broken"], visited);
    }

    [Fact]
    public async Task Unknown_database_keys_fail_closed_and_cancellation_is_not_swallowed()
    {
        await using var stores = new TenantDatabaseStores<FakeStore>(Registry(), connection => new FakeStore(connection));
        Assert.Throws<InvalidOperationException>(() => stores.Get("unconfigured"));

        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stores.ForEachDatabaseAsync("outbox", (_, _, ct) =>
        {
            cancellation.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(0);
        }, TimeSpan.FromSeconds(1), NullLogger.Instance, cancellation.Token));
    }

    [Fact]
    public async Task Disposing_the_set_disposes_every_created_store()
    {
        var stores = new TenantDatabaseStores<FakeStore>(Registry(("acme", "Host=localhost;Database=acme")), connection => new FakeStore(connection));
        FakeStore control = stores.GetControlStore();
        FakeStore acme = stores.Get("acme");
        await stores.DisposeAsync();
        Assert.True(control.Disposed);
        Assert.True(acme.Disposed);
    }

    private static TenantDatabaseRegistry Registry(params (string Key, string Connection)[] others)
    {
        var options = new TenantDatabaseOptions { ControlDatabaseKey = "primary" };
        foreach ((string key, string connection) in others) options.Connections[key] = connection;
        return new TenantDatabaseRegistry(Options.Create(options), new ConfigurationBuilder().Build(), Control);
    }

    private sealed class FakeStore(string connectionString) : IAsyncDisposable
    {
        public string Database { get; } = new Npgsql.NpgsqlConnectionStringBuilder(connectionString).Database!;
        public bool Disposed { get; private set; }
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan by) => current = current.Add(by);
    }
}
