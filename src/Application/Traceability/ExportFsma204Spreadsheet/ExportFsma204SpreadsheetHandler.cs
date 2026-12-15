using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Traceability.ExportFsma204Spreadsheet;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

public sealed class ExportFsma204SpreadsheetHandler(IPlatformDbContext db, IOrganisationScopeAccess scopeAccess, ITenantContext tenant,
    IRequestActorContext actor, UseCaseContext context, TimeProvider timeProvider) : IRequestHandler<ExportFsma204SpreadsheetQuery, UseCaseResult>
{
    /// <summary>Records are kept for two years (21 CFR 1.1460(c)); a request cannot span more.</summary>
    public const int MaximumRangeDays = 731;

    public async Task<UseCaseResult> Handle(ExportFsma204SpreadsheetQuery message, CancellationToken ct)
    {
        string product = message.product?.Trim() ?? string.Empty;
        if (product.Length is 0 or > 240) return Bad("product_required", "Name the product or commodity to export, up to 240 characters.");
        if (message.from is not { } from || message.to is not { } to) return Bad("date_range_required", "Supply from and to dates (yyyy-MM-dd).");
        if (to < from) return Bad("date_range_invalid", "The to date must not be before the from date.");
        if (to.DayNumber - from.DayNumber >= MaximumRangeDays) return Bad("date_range_too_long", $"A request may span at most {MaximumRangeDays} days.");

        Guid[] farmIds;
        if (message.farmId is { } farmId)
        {
            if (!await scopeAccess.CanAccessFarmAsync(farmId, ct)) return UseCaseResults.NotFound();
            farmIds = [farmId];
        }
        else
        {
            ResolvedOrganisationScope scope = await scopeAccess.ResolveAsync(ct);
            IQueryable<Guid> farms = db.Farms.AsNoTracking().Select(x => x.Id);
            farmIds = scope.IsUnrestricted ? await farms.ToArrayAsync(ct) : await farms.Where(x => scope.FarmIds!.Contains(x)).ToArrayAsync(ct);
        }

        IReadOnlyList<Fsma204Record> records = (await new Fsma204RecordBuilder(db).BuildAsync(farmIds, from, to, ct))
            .Where(x => Matches(x, product)).ToArray();
        byte[] csv = Encoding.UTF8.GetBytes(Fsma204SortableSpreadsheet.Write(records));
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(csv));

        Guid exportId = Guid.NewGuid();
        DateTimeOffset now = timeProvider.GetUtcNow();
        string payload = JsonSerializer.Serialize(new
        {
            exportId, product, from, to, farmId = message.farmId, rows = records.Count, format = "csv",
            version = Fsma204SortableSpreadsheet.Version, sha256, generatedAt = now
        });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId, "Exported",
            "Fsma204SortableSpreadsheet", exportId, message.farmId, actor.ScopeOrganisationNodeId, payload,
            Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "Traceability.Fsma204SpreadsheetExported", payload, now));
        await db.SaveChangesAsync(ct);

        return UseCaseResults.File(csv, "text/csv; charset=utf-8", $"fsma204-{Slug(product)}-{from:yyyyMMdd}-{to:yyyyMMdd}.csv");
    }

    private static bool Matches(Fsma204Record record, string product) =>
        string.Equals(record[Fsma204Columns.Commodity], product, StringComparison.OrdinalIgnoreCase)
        || string.Equals(record[Fsma204Columns.ProductName], product, StringComparison.OrdinalIgnoreCase);

    private static string Slug(string value)
    {
        string slug = new(value.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        slug = string.Join('-', slug.Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length == 0 ? "product" : slug[..Math.Min(slug.Length, 60)];
    }

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });
}
