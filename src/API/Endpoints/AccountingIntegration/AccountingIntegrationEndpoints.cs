namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration;

/// <summary>
/// External accounting ledgers (QuickBooks Online first): chart of accounts and mappings, and the
/// prepare, approve, push and reverse flow for production-cost journals. Connecting a ledger uses the
/// shared OAuth routes under /integrations/connections/{id}/oauth.
/// </summary>
public static class AccountingIntegrationEndpoints
{
    public static void MapAccountingIntegrationEndpoints(RouteGroupBuilder api)
    {
        RouteGroupBuilder ledger = api.MapGroup("/integrations/accounting/connections/{connectionId:guid}").WithTags("Accounting Integrations");
        ListLedgerAccounts.ListLedgerAccountsEndpoint.Map(ledger);
        ListAccountMappings.ListAccountMappingsEndpoint.Map(ledger);
        SaveAccountMapping.SaveAccountMappingEndpoint.Map(ledger);
        DeleteAccountMapping.DeleteAccountMappingEndpoint.Map(ledger);
        PrepareJournalPosting.PrepareJournalPostingEndpoint.Map(ledger);
        GetJournalPosting.GetJournalPostingEndpoint.Map(ledger);
        ApproveJournalPosting.ApproveJournalPostingEndpoint.Map(ledger);
        PushJournalPosting.PushJournalPostingEndpoint.Map(ledger);
        ReverseJournalPosting.ReverseJournalPostingEndpoint.Map(ledger);
    }
}
