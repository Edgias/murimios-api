using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EdgIQ.MurimiOS.Application.AccountingIntegration.ApproveJournalPosting;
using EdgIQ.MurimiOS.Application.AccountingIntegration.ListAccountMappings;
using EdgIQ.MurimiOS.Application.AccountingIntegration.ListLedgerAccounts;
using EdgIQ.MurimiOS.Application.AccountingIntegration.PrepareJournalPosting;
using EdgIQ.MurimiOS.Application.AccountingIntegration.PushJournalPosting;
using EdgIQ.MurimiOS.Application.AccountingIntegration.ReverseJournalPosting;
using EdgIQ.MurimiOS.Application.AccountingIntegration.SaveAccountMapping;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Finance.ReconcileAccounting;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Identity;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingImportBatch = global::EdgIQ.MurimiOS.Domain.AccountingImportBatch.AccountingImportBatch;
using AccountingImportStatus = global::EdgIQ.MurimiOS.Domain.AccountingImportBatch.AccountingImportStatus;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;
using AccountingJournalPostingStatus = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingStatus;
using AccountingJournalSide = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalSide;
using AccountingMappingKind = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingMappingKind;
using AccountingMatchStatus = global::EdgIQ.MurimiOS.Domain.AccountingReconciliation.AccountingMatchStatus;
using AccountingStatementLine = global::EdgIQ.MurimiOS.Domain.AccountingImportBatch.AccountingStatementLine;
using CostAllocation = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.CostAllocation;
using CostAllocationMethod = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.CostAllocationMethod;
using CostCentre = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentre;
using CostCentreType = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentreType;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;
using IntegrationCategory = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCategory;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;
using IntegrationCredential = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredential;
using IntegrationCredentialStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredentialStatus;
using IntegrationFeedType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationFeedType;
using IntegrationTargetType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationTargetType;
using MembershipStatus = global::EdgIQ.MurimiOS.Domain.TenantMembership.MembershipStatus;
using TenantMembership = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantMembership;
using TenantRole = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantRole;

/// <summary>
/// Task 19: the QuickBooks Online connector against recorded Intuit responses served by a fake HTTP handler.
/// Nothing here calls Intuit.
/// </summary>
public sealed class QuickBooksConnectorTests
{
    private const string Realm = "9130357766118340";
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Initial_pull_pages_through_queries_and_maps_documents_into_one_batch_per_currency()
    {
        await using Fixture fixture = await Fixture.CreateAsync(pageSize: 1);

        ProviderIngestionResult result = await fixture.PullAsync(checkpoint: null);

        Assert.Equal(["USD", "ZAR"], result.Records.Select(x => ((AccountingBatchValue)x.Normalized!).Currency));
        var usd = (AccountingBatchValue)result.Records[0].Normalized!;
        Assert.Equal($"qbo:{Realm}:{fixture.JobId:N}:USD", usd.ExternalBatchId);
        Assert.Equal(new DateOnly(2026, 11, 5), usd.StatementStart);
        Assert.Equal(new DateOnly(2026, 11, 28), usd.StatementEnd);
        AccountingLineValue bill = Assert.Single(usd.Lines, x => x.ExternalLineId == "Bill:101:0");
        Assert.Equal((FinanceEntryType.Expense, 1250m, "7", "INV-889"), (bill.EntryType, bill.Amount, bill.AccountCode, bill.Reference));
        Assert.Contains(usd.Lines, x => x.ExternalLineId == "Purchase:201:0" && x.Amount == 300.5m && x.AccountCode == "8");
        Assert.Contains(usd.Lines, x => x.ExternalLineId == "Invoice:301:1" && x.EntryType == FinanceEntryType.Revenue && x.Amount == 4000m);
        // Only the expense debit of the manual journal becomes a line; the MurimiOS-posted journal is never pulled back.
        AccountingLineValue journal = Assert.Single(usd.Lines, x => x.ExternalLineId.StartsWith("JournalEntry:", StringComparison.Ordinal));
        Assert.Equal(("JournalEntry:401:0:0", 150m, "7"), (journal.ExternalLineId, journal.Amount, journal.AccountCode));
        AccountingLineValue zar = Assert.Single(((AccountingBatchValue)result.Records[1].Normalized!).Lines);
        Assert.Equal(("Bill:102:2", 5400m), (zar.ExternalLineId, zar.Amount));

        // Two bills with a page size of one: pages at 1, 2 and an empty page at 3.
        string[] billQueries = fixture.Intuit.Queries("Bill");
        Assert.Equal(3, billQueries.Length);
        Assert.Contains("startposition 2 maxresults 1", billQueries[1]);
        Assert.All(billQueries, x => Assert.Contains("TxnDate >= '2026-09-17'", x));
        Assert.All(fixture.Intuit.Requests.Where(x => x.Host == "quickbooks.api.intuit.com"), x => Assert.Contains("minorversion=75", x.Query));
        using JsonDocument checkpoint = JsonDocument.Parse(result.CheckpointJson!);
        Assert.Equal(Now.AddMinutes(-2), checkpoint.RootElement.GetProperty("changedSince").GetDateTimeOffset());
    }

    [Fact]
    public async Task Incremental_pull_uses_change_data_capture_skips_deleted_objects_and_falls_back_when_stale()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        string recent = JsonSerializer.Serialize(new { changedSince = Now.AddDays(-1) });

        ProviderIngestionResult result = await fixture.PullAsync(recent);

        HttpCall cdc = Assert.Single(fixture.Intuit.Requests, x => x.Path.EndsWith("/cdc", StringComparison.Ordinal));
        Assert.Contains("changedSince=2026-12-15T12%3A00%3A00Z", cdc.Query);
        Assert.Empty(fixture.Intuit.Queries("Bill"));
        AccountingLineValue line = Assert.Single(((AccountingBatchValue)Assert.Single(result.Records).Normalized!).Lines);
        Assert.Equal(("Bill:101:1", 1260m), (line.ExternalLineId, line.Amount));

        fixture.Intuit.Requests.Clear();
        await fixture.PullAsync(JsonSerializer.Serialize(new { changedSince = Now.AddDays(-45) }));
        Assert.DoesNotContain(fixture.Intuit.Requests, x => x.Path.EndsWith("/cdc", StringComparison.Ordinal));
        Assert.Contains("MetaData.LastUpdatedTime >= '2026-11-01T12:00:00Z'", Assert.Single(fixture.Intuit.Queries("Bill")));
    }

    [Fact]
    public async Task Throttled_calls_back_off_and_retry_then_fail_as_retriable_when_retries_run_out()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        fixture.Intuit.Injected.Enqueue(Fixture.Throttled());
        fixture.Intuit.Injected.Enqueue(Fixture.Throttled());

        ProviderIngestionResult result = await fixture.PullAsync(null);

        Assert.Equal(2, result.Records.Count);
        Assert.Equal(3, fixture.Intuit.Requests.Count(x => x.Path.EndsWith("/preferences", StringComparison.Ordinal)
            || x.Path.Contains("/companyinfo/", StringComparison.Ordinal)) - 1);
        Assert.Contains(fixture.Logs, x => x.Contains("retrying", StringComparison.Ordinal) && x.Contains(Realm, StringComparison.Ordinal));

        await using Fixture exhausted = await Fixture.CreateAsync(maximumRetries: 1);
        exhausted.Intuit.Injected.Enqueue(Fixture.Throttled());
        exhausted.Intuit.Injected.Enqueue(Fixture.Throttled());
        var failure = await Assert.ThrowsAsync<ProviderAdapterException>(() => exhausted.PullAsync(null));
        Assert.Equal(("quickbooks_rate_limited", true, 429), (failure.Code, failure.Retriable, failure.HttpStatusCode));
    }

    [Fact]
    public async Task Rejected_access_token_is_refreshed_once_the_rotated_refresh_token_persisted_and_no_token_logged()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        fixture.Intuit.Injected.Enqueue(Fixture.Response(HttpStatusCode.Unauthorized, Fixture.Read("fault-unauthorized.json")));

        ProviderIngestionResult result = await fixture.PullAsync(null);

        Assert.Equal(2, result.Records.Count);
        Assert.Equal(2, fixture.Intuit.TokenCalls);
        HttpCall[] token = fixture.Intuit.Requests.Where(x => x.Host == "oauth.platform.intuit.com").ToArray();
        Assert.Contains("refresh_token=refresh-1", token[0].Body);
        Assert.Contains("refresh_token=AB11rotated-refresh-token", token[1].Body);
        Assert.StartsWith("Basic ", token[0].Authorization);
        HttpCall[] api = fixture.Intuit.Requests.Where(x => x.Host == "quickbooks.api.intuit.com").ToArray();
        Assert.Equal("Bearer access-1", api[0].Authorization);
        Assert.All(api.Skip(1), x => Assert.Equal("Bearer access-2", x.Authorization));

        fixture.Db.ChangeTracker.Clear();
        IntegrationCredential[] credentials = await fixture.Db.IntegrationCredentials.OrderBy(x => x.CredentialVersion).ToArrayAsync();
        Assert.Equal([IntegrationCredentialStatus.Superseded, IntegrationCredentialStatus.Active], credentials.Select(x => x.Status));
        Assert.Equal("AB11rotated-refresh-token", OAuthCredentialSecret.TryParse(fixture.Protector.Unprotect(credentials[1].ProtectedReference))!.RefreshToken);
        Assert.NotEmpty(fixture.Logs);
        Assert.DoesNotContain(fixture.Logs, x => x.Contains("access-", StringComparison.Ordinal) || x.Contains("AB11", StringComparison.Ordinal)
            || x.Contains("refresh-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Revoked_refresh_token_moves_the_connection_to_needs_reconnect_and_blocks_ledger_use()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        fixture.Intuit.GrantRevoked = true;

        var failure = await Assert.ThrowsAsync<ProviderAdapterException>(() => fixture.PullAsync(null));

        Assert.Equal((IProviderAccessTokenSource.ReconnectRequiredCode, false), (failure.Code, failure.Retriable));
        Assert.DoesNotContain(fixture.Intuit.Requests, x => x.Host == "quickbooks.api.intuit.com");
        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(IntegrationConnectionStatus.NeedsReconnect, (await fixture.Db.IntegrationConnections.SingleAsync()).Status);
        Assert.Equal(fixture.ManagerId, Assert.Single(await fixture.Db.Notifications.ToArrayAsync()).RecipientMembershipId);

        Outcome accounts = await fixture.Handle(new ListLedgerAccountsHandler(fixture.Db, [fixture.Client], fixture.Tokens),
            new ListLedgerAccountsQuery(fixture.ConnectionId));
        Assert.Equal(("Conflict", "accounting_reconnect_required"), (accounts.Kind, accounts.Code));
    }

    [Fact]
    public void Journal_builder_routes_allocations_categories_and_reversals_and_reports_gaps()
    {
        Guid farm = Guid.NewGuid(), connection = Guid.NewGuid();
        var maize = new CostCentre(Guid.NewGuid(), farm, "MAIZE-1", "Maize block 1", CostCentreType.CropZone, Guid.NewGuid(), "USD");
        var wheat = new CostCentre(Guid.NewGuid(), farm, "WHEAT-1", "Wheat block 1", CostCentreType.CropZone, Guid.NewGuid(), "USD");
        FinanceTransaction seed = Transaction(farm, "Seed", 1000m, new DateTimeOffset(2026, 11, 3, 0, 0, 0, TimeSpan.Zero));
        FinanceTransaction fuel = Transaction(farm, "Fuel", 200m, new DateTimeOffset(2026, 11, 4, 0, 0, 0, TimeSpan.Zero));
        var fuelReversal = new FinanceTransaction(Guid.NewGuid(), farm, FinanceEntryType.Expense, "Fuel", 50m, "USD", fuel.OccurredAt.AddDays(1),
            FinanceSourceType.Reversal, fuel.Id, "REV-1", null, null, Now, "accountant", fuel.Id);
        CostAllocation[] allocations =
        [
            new(Guid.NewGuid(), seed.Id, maize.Id, 600m, 60m, CostAllocationMethod.Direct, null),
            new(Guid.NewGuid(), seed.Id, wheat.Id, 400m, 40m, CostAllocationMethod.Direct, null)
        ];
        var centres = new Dictionary<Guid, CostCentre> { [maize.Id] = maize, [wheat.Id] = wheat };
        AccountingAccountMapping Map(AccountingMappingKind kind, Guid? centre, string? category, string account) =>
            new(Guid.NewGuid(), connection, kind, centre, category, account, $"Account {account}", "Expense", Now, "accountant");

        JournalPlan gaps = JournalBuilder.Build([seed, fuel, fuelReversal], allocations, [Map(AccountingMappingKind.CostCentre, maize.Id, null, "7")], centres, "Nov");
        Assert.False(gaps.IsComplete);
        Assert.Equal(["FUEL", "SEED"], gaps.UnmappedCategories);
        Assert.Equal("WHEAT-1", Assert.Single(gaps.UnmappedCostCentres).Code);
        Assert.True(gaps.ClearingAccountMissing);
        Assert.Empty(gaps.Lines);

        JournalPlan plan = JournalBuilder.Build([seed, fuel, fuelReversal], allocations,
        [
            Map(AccountingMappingKind.CostCentre, maize.Id, null, "7"), Map(AccountingMappingKind.Category, null, "seed", "71"),
            Map(AccountingMappingKind.Category, null, "FUEL", "8"), Map(AccountingMappingKind.Clearing, null, null, "33")
        ], centres, "Nov");
        Assert.True(plan.IsComplete);
        Assert.Contains(plan.Lines, x => x is { AccountId: "7", Side: AccountingJournalSide.Debit, Amount: 600m, Source: AccountingMappingKind.CostCentre });
        // The unmapped wheat allocation falls back to the seed category account.
        Assert.Contains(plan.Lines, x => x is { AccountId: "71", Side: AccountingJournalSide.Debit, Amount: 400m });
        Assert.Contains(plan.Lines, x => x is { AccountId: "8", Side: AccountingJournalSide.Debit, Amount: 150m });
        Assert.Contains(plan.Lines, x => x is { AccountId: "33", Side: AccountingJournalSide.Credit, Amount: 1150m, Source: AccountingMappingKind.Clearing });
        Assert.Equal(1150m, plan.TotalDebit);
        Assert.Equal(plan.Lines.Where(x => x.Side == AccountingJournalSide.Debit).Sum(x => x.Amount),
            plan.Lines.Where(x => x.Side == AccountingJournalSide.Credit).Sum(x => x.Amount));
    }

    [Fact]
    public async Task Pull_reconcile_map_approve_push_twice_and_reverse_end_to_end()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        var maize = new CostCentre(Guid.NewGuid(), fixture.FarmId, "MAIZE-1", "Maize block 1", CostCentreType.CropZone, Guid.NewGuid(), "USD");
        FinanceTransaction seed = Transaction(fixture.FarmId, "Seed", 1250m, new DateTimeOffset(2026, 11, 5, 9, 0, 0, TimeSpan.Zero), "INV-889");
        FinanceTransaction fuel = Transaction(fixture.FarmId, "Fuel", 300.5m, new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.Zero));
        fixture.Db.CostCentres.Add(maize);
        fixture.Db.FinanceTransactions.AddRange(seed, fuel);
        fixture.Db.CostAllocations.Add(new CostAllocation(Guid.NewGuid(), seed.Id, maize.Id, 1000m, 80m, CostAllocationMethod.Direct, null));
        await fixture.Db.SaveChangesAsync();

        // Pull, store the batch as the ingestion worker does, and reconcile it with the unchanged use case.
        ProviderIngestionResult pulled = await fixture.PullAsync(null);
        Guid batchId = await fixture.ImportAsync((AccountingBatchValue)pulled.Records[0].Normalized!);
        Outcome reconciled = await fixture.Handle(new ReconcileAccountingHandler(fixture.Db, fixture.Scope, fixture.Actor, fixture.Tenant, fixture.Clock, fixture.Context),
            new ReconcileAccountingCommand(batchId, new ReconcileAccountingRequest(0.01m, 2)));
        Assert.Equal("Ok", reconciled.Kind);
        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(AccountingImportStatus.Exceptions, (await fixture.Db.AccountingImportBatches.SingleAsync()).Status);
        var matches = await fixture.Db.AccountingReconciliations.Where(x => x.Status == AccountingMatchStatus.Matched).ToArrayAsync();
        Assert.Equal(new[] { fuel.Id, seed.Id }.Order(), matches.Select(x => x.TransactionId!.Value).Order());

        // Mapping report, then map a cost centre, two categories and the clearing account.
        Outcome report = await fixture.Handle(new ListAccountMappingsHandler(fixture.Db, [fixture.Client], fixture.Scope),
            new ListAccountMappingsQuery(fixture.ConnectionId, fixture.FarmId));
        Assert.Equal("MAIZE-1", report.Body.GetProperty("unmappedCostCentres")[0].GetProperty("code").GetString());
        Assert.Equal(["FUEL", "SEED"], report.Body.GetProperty("unmappedCategories").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["7", "8", "accounts-receivable"], report.Body.GetProperty("unmappedImportedAccounts").EnumerateArray().Select(x => x.GetString()));
        Assert.False(report.Body.GetProperty("clearingAccountMapped").GetBoolean());
        Outcome inactive = await fixture.SaveMappingAsync(AccountingMappingKind.Category, null, "Seed", "999");
        Assert.Equal(("UnprocessableEntity", "account_mapping_account_invalid"), (inactive.Kind, inactive.Code));
        Assert.Equal("Created", (await fixture.SaveMappingAsync(AccountingMappingKind.CostCentre, maize.Id, null, "7")).Kind);
        Assert.Equal("Created", (await fixture.SaveMappingAsync(AccountingMappingKind.Category, null, "Seed", "8")).Kind);
        Assert.Equal("Ok", (await fixture.SaveMappingAsync(AccountingMappingKind.Category, null, "SEED", "7")).Kind);
        Assert.Equal("Created", (await fixture.SaveMappingAsync(AccountingMappingKind.Category, null, "fuel", "8")).Kind);
        Outcome missingClearing = await fixture.PrepareAsync("USD");
        Assert.Equal(("UnprocessableEntity", "journal_mapping_incomplete"), (missingClearing.Kind, missingClearing.Code));
        Assert.True(missingClearing.Body.GetProperty("clearingAccountMissing").GetBoolean());
        Assert.Equal("Created", (await fixture.SaveMappingAsync(AccountingMappingKind.Clearing, null, null, "33")).Kind);

        // Prepare, refuse to push without approval, approve, push.
        Outcome prepared = await fixture.PrepareAsync("USD");
        Assert.Equal("Created", prepared.Kind);
        Guid postingId = prepared.Body.GetProperty("id").GetGuid();
        Assert.Equal(1550.5m, prepared.Body.GetProperty("totalDebit").GetDecimal());
        Assert.Equal(4, prepared.Body.GetProperty("lines").GetArrayLength());
        Outcome early = await fixture.PushAsync(postingId);
        Assert.Equal(("Conflict", "journal_posting_not_approved"), (early.Kind, early.Code));
        Assert.Empty(fixture.Intuit.CreatedJournals);
        Assert.Equal("Ok", (await fixture.Handle(new ApproveJournalPostingHandler(fixture.Db, fixture.Scope, fixture.Tenant, fixture.Actor, fixture.Clock, fixture.Context),
            new ApproveJournalPostingCommand(fixture.ConnectionId, postingId))).Kind);
        Outcome pushed = await fixture.PushAsync(postingId);
        Assert.Equal("Ok", pushed.Kind);
        Assert.Equal("9001", pushed.Body.GetProperty("externalJournalId").GetString());
        JsonObject created = Assert.Single(fixture.Intuit.CreatedJournals);
        string number = pushed.Body.GetProperty("journalNumber").GetString()!;
        Assert.Equal(number, created["DocNumber"]!.GetValue<string>());
        Assert.True(number.Length <= 21 && number.StartsWith("MOS-", StringComparison.Ordinal));
        Assert.Null(created["CurrencyRef"]);
        var sent = created["Line"]!.AsArray().Select(x => (Account: x!["JournalEntryLineDetail"]!["AccountRef"]!["value"]!.GetValue<string>(),
            Side: x["JournalEntryLineDetail"]!["PostingType"]!.GetValue<string>(), Amount: x["Amount"]!.GetValue<decimal>())).ToArray();
        Assert.Contains(("7", "Debit", 1000m), sent);
        Assert.Contains(("7", "Debit", 250m), sent);
        Assert.Contains(("8", "Debit", 300.5m), sent);
        Assert.Contains(("33", "Credit", 1550.5m), sent);
        Assert.Contains(fixture.Intuit.Requests, x => x.Method == HttpMethod.Post && x.Query.Contains($"requestid=murimios-{number.ToLowerInvariant()}", StringComparison.Ordinal));

        // A repeated push changes nothing and creates nothing.
        Outcome again = await fixture.PushAsync(postingId);
        Assert.Equal(("Ok", "9001"), (again.Kind, again.Body.GetProperty("externalJournalId").GetString()));
        Assert.Single(fixture.Intuit.CreatedJournals);

        // Reverse with an opposite journal; the transactions become available again.
        Outcome reversed = await fixture.Handle(new ReverseJournalPostingHandler(fixture.Db, [fixture.Client], fixture.Tokens, fixture.Scope,
            fixture.Tenant, fixture.Actor, fixture.Clock, fixture.Context),
            new ReverseJournalPostingCommand(fixture.ConnectionId, postingId, new ReverseJournalPostingRequest("Seed invoice was disputed")));
        Assert.Equal("Ok", reversed.Kind);
        Assert.Equal((int)AccountingJournalPostingStatus.Reversed, reversed.Body.GetProperty("status").GetInt32());
        JsonObject reversal = fixture.Intuit.CreatedJournals[1];
        Assert.StartsWith("MOR-", reversal["DocNumber"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(reversal["Line"]!.AsArray(), x => x!["JournalEntryLineDetail"]!["AccountRef"]!["value"]!.GetValue<string>() == "33"
            && x["JournalEntryLineDetail"]!["PostingType"]!.GetValue<string>() == "Debit");
        fixture.Db.ChangeTracker.Clear();
        Assert.All(await fixture.Db.AccountingJournalPostingTransactions.ToArrayAsync(), x => Assert.NotNull(x.ReleasedAt));

        // If the ledger already holds a journal's number (the push crashed after Intuit accepted it), nothing is created.
        Outcome second = await fixture.PrepareAsync("USD");
        Guid secondId = second.Body.GetProperty("id").GetGuid();
        await fixture.Handle(new ApproveJournalPostingHandler(fixture.Db, fixture.Scope, fixture.Tenant, fixture.Actor, fixture.Clock, fixture.Context),
            new ApproveJournalPostingCommand(fixture.ConnectionId, secondId));
        fixture.Intuit.ExistingJournals.Add(new JsonObject { ["Id"] = "7777", ["DocNumber"] = second.Body.GetProperty("journalNumber").GetString(), ["TotalAmt"] = 1550.5m });
        Outcome recovered = await fixture.PushAsync(secondId);
        Assert.Equal(("Ok", "7777"), (recovered.Kind, recovered.Body.GetProperty("externalJournalId").GetString()));
        Assert.Equal(2, fixture.Intuit.CreatedJournals.Count);
    }

    [Fact]
    public async Task Foreign_currency_journal_is_refused_for_a_single_currency_company_with_a_display_only_rate()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        fixture.Db.FinanceTransactions.Add(new FinanceTransaction(Guid.NewGuid(), fixture.FarmId, FinanceEntryType.Expense, "Fuel", 5400m, "ZAR",
            new DateTimeOffset(2026, 11, 12, 0, 0, 0, TimeSpan.Zero), FinanceSourceType.Manual, null, "ZA-4410", null, null, Now, "accountant"));
        fixture.Db.ExchangeRates.Add(new ExchangeRate(Guid.NewGuid(), "ZAR", "USD", 0.055m, new DateOnly(2026, 11, 1), "Reserve Bank fixing", Now, "controller"));
        await fixture.Db.SaveChangesAsync();
        await fixture.SaveMappingAsync(AccountingMappingKind.Category, null, "Fuel", "8");
        await fixture.SaveMappingAsync(AccountingMappingKind.Clearing, null, null, "33");

        Outcome refused = await fixture.PrepareAsync("ZAR");

        Assert.Equal(("UnprocessableEntity", "journal_currency_unsupported"), (refused.Kind, refused.Code));
        Assert.Equal("USD", refused.Body.GetProperty("homeCurrency").GetString());
        Assert.Equal(297m, refused.Body.GetProperty("displayOnly").GetProperty("totalInHomeCurrency").GetDecimal());
        Assert.Empty(await fixture.Db.AccountingJournalPostings.ToArrayAsync());

        fixture.Intuit.MultiCurrency = true;
        Outcome allowed = await fixture.PrepareAsync("ZAR");
        Assert.Equal("Created", allowed.Kind);
    }

    private static FinanceTransaction Transaction(Guid farm, string category, decimal amount, DateTimeOffset at, string? reference = null) =>
        new(Guid.NewGuid(), farm, FinanceEntryType.Expense, category, amount, "USD", at, FinanceSourceType.Manual, null,
            reference ?? $"REF-{Guid.NewGuid():N}"[..20], null, null, Now, "accountant");

    private sealed record Outcome(string Kind, int? Status, JsonElement Body)
    {
        public string? Code => Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("code", out JsonElement code) ? code.GetString() : null;
    }

    private sealed record HttpCall(HttpMethod Method, string Host, string Path, string Query, string Authorization, string Body);

    private sealed class Fixture : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        public required PlatformDbContext Db { get; init; }
        public required FakeIntuit Intuit { get; init; }
        public required QuickBooksApiClient Client { get; init; }
        public required QuickBooksAccountingAdapter Adapter { get; init; }
        public required OAuthAccessTokenService Tokens { get; init; }
        public required IntegrationCredentialProtector Protector { get; init; }
        public required List<string> Logs { get; init; }
        public Guid ConnectionId { get; init; }
        public Guid FarmId { get; init; }
        public Guid ManagerId { get; init; }
        public Guid JobId { get; } = Guid.NewGuid();
        public Tenant Tenant { get; init; } = null!;
        public FixedClock Clock { get; } = new(Now);
        public AllowAll Scope { get; } = new();
        public Actor Actor { get; } = new();
        public UseCaseContext Context { get; } = new(new User(), new Metadata());

        public static async Task<Fixture> CreateAsync(int pageSize = 1000, int maximumRetries = 4)
        {
            var tenant = new Tenant(Guid.NewGuid());
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
            var db = new PlatformDbContext(options, tenant);
            var protector = new IntegrationCredentialProtector(new EphemeralDataProtectionProvider());
            var connection = new IntegrationConnection(Guid.NewGuid(), QuickBooksOptions.ProviderCode, "Farm books", IntegrationCategory.Accounting,
                JsonSerializer.Serialize(new { realmId = Realm, environment = "production" }), Now, "owner");
            connection.Activate(Now);
            (string reference, string fingerprint) = protector.Protect(OAuthCredentialSecret.Create("refresh-1", "com.intuit.quickbooks.accounting", Now).Serialize());
            db.IntegrationConnections.Add(connection);
            db.IntegrationCredentials.Add(new IntegrationCredential(Guid.NewGuid(), connection.Id, 1, OAuthCredentialSecret.SecretProvider,
                reference, fingerprint, Now.AddDays(-1), null, Now.AddDays(-1), "owner"));
            var manager = new TenantMembership(Guid.NewGuid(), "sub-owner", "Owner", null, TenantRole.Owner, MembershipStatus.Active);
            db.TenantMemberships.Add(manager);
            await db.SaveChangesAsync();

            var settings = new QuickBooksOptions
            {
                MaximumRetries = maximumRetries, RetryBaseDelay = TimeSpan.Zero, MaximumRetryDelay = TimeSpan.Zero, PageSize = pageSize,
                OAuth = new OAuthClientSettings
                {
                    ClientId = "intuit-client", ClientSecret = "intuit-secret", RedirectUri = "https://app.example/integrations/oauth/callback",
                    AuthorizationEndpoint = "https://appcenter.intuit.com/connect/oauth2",
                    TokenEndpoint = "https://oauth.platform.intuit.com/oauth2/v1/tokens/bearer", Scopes = "com.intuit.quickbooks.accounting"
                }
            };
            settings.Validate();
            var intuit = new FakeIntuit();
            var clock = new FixedClock(Now);
            var logs = new List<string>();
            var profile = new QuickBooksOAuthProfile(new OAuthTokenEndpointClient(new HttpClient(intuit), clock), Options.Create(settings));
            var tokens = new OAuthAccessTokenService(db, [profile], protector, new OAuthAccessTokenCache(), tenant, clock,
                new ListLogger<OAuthAccessTokenService>(logs));
            var client = new QuickBooksApiClient(new HttpClient(intuit), Options.Create(settings), clock, new ListLogger<QuickBooksApiClient>(logs));
            return new Fixture
            {
                Db = db, Intuit = intuit, Client = client, Tokens = tokens, Protector = protector, Logs = logs, Tenant = tenant,
                Adapter = new QuickBooksAccountingAdapter(client, tokens, db, Options.Create(settings)),
                ConnectionId = connection.Id, FarmId = Guid.NewGuid(), ManagerId = manager.Id
            };
        }

        public Task<ProviderIngestionResult> PullAsync(string? checkpoint) => Adapter.IngestAsync(new ProviderIngestionContext(Tenant.TenantId, JobId,
            Guid.NewGuid(), FarmId, IntegrationFeedType.Accounting, IntegrationTargetType.Farm, null, Realm, "{}", "{}", checkpoint, null,
            null, null, Now, null, ConnectionId), CancellationToken.None);

        /// <summary>The same rows the ingestion worker writes for an accounting batch.</summary>
        public async Task<Guid> ImportAsync(AccountingBatchValue value)
        {
            var batch = new AccountingImportBatch(Guid.NewGuid(), FarmId, QuickBooksOptions.ProviderCode, value.ExternalBatchId,
                value.StatementStart, value.StatementEnd, value.Currency, Now, "provider-ingestion-worker");
            Db.AccountingImportBatches.Add(batch);
            Db.AccountingStatementLines.AddRange(value.Lines.Select(line => new AccountingStatementLine(Guid.NewGuid(), batch.Id,
                line.ExternalLineId, line.OccurredAt, line.EntryType, line.Amount, value.Currency, line.AccountCode, line.Reference, line.Description)));
            await Db.SaveChangesAsync();
            return batch.Id;
        }

        public Task<Outcome> SaveMappingAsync(AccountingMappingKind kind, Guid? centre, string? category, string account) =>
            Handle(new SaveAccountMappingHandler(Db, [Client], Tokens, Scope, Tenant, Actor, Clock, Context),
                new SaveAccountMappingCommand(ConnectionId, new SaveAccountMappingRequest(kind, centre, category, account)));

        public Task<Outcome> PrepareAsync(string currency) =>
            Handle(new PrepareJournalPostingHandler(Db, [Client], Tokens, Scope, Tenant, Actor, Clock, Context),
                new PrepareJournalPostingCommand(ConnectionId, new PrepareJournalPostingRequest(FarmId, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), currency)));

        public Task<Outcome> PushAsync(Guid postingId) =>
            Handle(new PushJournalPostingHandler(Db, [Client], Tokens, Scope, Tenant, Actor, Clock, Context, NullLogger<PushJournalPostingHandler>.Instance),
                new PushJournalPostingCommand(ConnectionId, postingId));

        public async Task<Outcome> Handle<TRequest>(EdgIQ.Dispatcher.IRequestHandler<TRequest, UseCaseResult> handler, TRequest request)
            where TRequest : EdgIQ.Dispatcher.IRequest<UseCaseResult>
        {
            UseCaseResult result = await handler.Handle(request, CancellationToken.None);
            Db.ChangeTracker.Clear();
            return result.Accept(new OutcomeVisitor());
        }

        public static HttpResponseMessage Throttled()
        {
            HttpResponseMessage response = Response(HttpStatusCode.TooManyRequests, Read("fault-throttled.json"));
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
            return response;
        }

        public static HttpResponseMessage Response(HttpStatusCode status, string body)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            response.Headers.TryAddWithoutValidation("intuit_tid", $"1-{Guid.NewGuid():N}");
            return response;
        }

        public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "QuickBooks", name));

        public ValueTask DisposeAsync() => Db.DisposeAsync();

        private sealed class OutcomeVisitor : IUseCaseResultVisitor<Outcome>
        {
            public Outcome Visit<T>(ValueResult<T> result) => new(result.Kind, result.Status,
                JsonSerializer.SerializeToElement(result.Value, Web));
            public Outcome Visit(ContentResult result) => new(result.Kind, result.Status, default);
        }
    }

    /// <summary>Serves recorded QuickBooks Online and Intuit OAuth responses and records every request.</summary>
    private sealed class FakeIntuit : HttpMessageHandler
    {
        private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
        {
            ["Account"] = "accounts.json", ["Bill"] = "bills.json", ["Purchase"] = "purchases.json",
            ["Invoice"] = "invoices.json", ["JournalEntry"] = "journalentries.json"
        };

        public List<HttpCall> Requests { get; } = [];
        public Queue<HttpResponseMessage> Injected { get; } = new();
        public List<JsonObject> CreatedJournals { get; } = [];
        public List<JsonObject> ExistingJournals { get; } = [];
        public bool GrantRevoked { get; set; }
        public bool MultiCurrency { get; set; }
        public int TokenCalls { get; private set; }

        public string[] Queries(string entity) => Requests.Where(x => x.Path.EndsWith("/query", StringComparison.Ordinal))
            .Select(x => Uri.UnescapeDataString(x.Query)).Where(x => x.Contains($"from {entity} ", StringComparison.Ordinal)
                || x.EndsWith($"from {entity}", StringComparison.Ordinal)).ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Uri uri = request.RequestUri!;
            Requests.Add(new HttpCall(request.Method, uri.Host, uri.AbsolutePath, uri.Query, request.Headers.Authorization?.ToString() ?? string.Empty, body));
            if (uri.Host == "oauth.platform.intuit.com")
            {
                TokenCalls++;
                if (GrantRevoked) return Fixture.Response(HttpStatusCode.BadRequest, Fixture.Read("token-invalid-grant.json"));
                JsonObject token = JsonNode.Parse(Fixture.Read("token-refreshed.json"))!.AsObject();
                token["access_token"] = $"access-{TokenCalls}";
                return Fixture.Response(HttpStatusCode.OK, token.ToJsonString());
            }
            if (Injected.Count > 0) return Injected.Dequeue();
            string prefix = $"/v3/company/{Realm}/";
            Assert.StartsWith(prefix, uri.AbsolutePath, StringComparison.Ordinal);
            string resource = uri.AbsolutePath[prefix.Length..];
            if (resource == $"companyinfo/{Realm}") return Fixture.Response(HttpStatusCode.OK, Fixture.Read("companyinfo.json"));
            if (resource == "preferences")
                return Fixture.Response(HttpStatusCode.OK, Fixture.Read("preferences.json")
                    .Replace("\"MultiCurrencyEnabled\":false", $"\"MultiCurrencyEnabled\":{(MultiCurrency ? "true" : "false")}", StringComparison.Ordinal));
            if (resource == "cdc") return Fixture.Response(HttpStatusCode.OK, Fixture.Read("cdc.json"));
            if (resource == "journalentry" && request.Method == HttpMethod.Post)
            {
                JsonObject journal = JsonNode.Parse(body)!.AsObject();
                journal["Id"] = (9001 + CreatedJournals.Count).ToString(System.Globalization.CultureInfo.InvariantCulture);
                journal["TotalAmt"] = journal["Line"]!.AsArray().Where(x => x!["JournalEntryLineDetail"]!["PostingType"]!.GetValue<string>() == "Debit")
                    .Sum(x => x!["Amount"]!.GetValue<decimal>());
                CreatedJournals.Add(journal);
                return Fixture.Response(HttpStatusCode.OK, new JsonObject { ["JournalEntry"] = journal.DeepClone() }.ToJsonString());
            }
            if (resource == "query") return Fixture.Response(HttpStatusCode.OK, Query(Uri.UnescapeDataString(uri.Query)));
            return Fixture.Response(HttpStatusCode.NotFound, "{}");
        }

        private string Query(string query)
        {
            string entity = Regex.Match(query, @"from (\w+)").Groups[1].Value;
            int start = int.Parse(Regex.Match(query, @"startposition (\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            int max = int.Parse(Regex.Match(query, @"maxresults (\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            List<JsonNode> items = Files.TryGetValue(entity, out string? file)
                ? JsonNode.Parse(Fixture.Read(file))!["QueryResponse"]![entity]!.AsArray().Select(x => x!.DeepClone()).ToList() : [];
            Match docNumber = Regex.Match(query, @"DocNumber = '([^']+)'");
            if (docNumber.Success)
                items = items.Concat(CreatedJournals).Concat(ExistingJournals).Select(x => x.DeepClone())
                    .Where(x => x["DocNumber"]?.GetValue<string>() == docNumber.Groups[1].Value).ToList();
            JsonNode[] page = items.Skip(start - 1).Take(max).ToArray();
            var response = new JsonObject();
            if (page.Length > 0) response[entity] = new JsonArray(page);
            if (page.Length > 0) { response["startPosition"] = start; response["maxResults"] = page.Length; }
            return new JsonObject { ["QueryResponse"] = response, ["time"] = "2026-12-16T04:00:00.000-08:00" }.ToJsonString();
        }
    }

    private sealed class ListLogger<T>(List<string> lines) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Add(formatter(state, exception) + (exception is null ? string.Empty : " " + exception.Message));
    }

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class AllowAll : IOrganisationScopeAccess
    {
        public Task<ResolvedOrganisationScope> ResolveAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ResolvedOrganisationScope(null, null, null, null));
        public Task<bool> CanAccessFarmAsync(Guid farmId, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class Actor : IRequestActorContext
    {
        public bool IsResolved => true;
        public string Subject => "accountant@example.test";
        public Guid? MembershipId => null;
        public Guid? ScopeOrganisationNodeId => null;
        public TenantRole Role => TenantRole.Owner;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public bool HasPermission(string permission) => true;
    }

    private sealed class User : ICurrentUser
    {
        public ClaimsPrincipal Principal { get; } = new(new ClaimsIdentity());
        public string CorrelationId => "test";
        public IPAddress? RemoteAddress => null;
        public string Method => "POST";
        public string Path => "/api/v1/integrations/accounting";
        public string Header(string name) => string.Empty;
        public IReadOnlyList<string> HeaderValues(string name) => [];
    }

    private sealed class Metadata : IResponseMetadata
    {
        private readonly Dictionary<string, string?> values = [];
        public string? this[string name] { get => values.GetValueOrDefault(name); set => values[name] = value; }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
