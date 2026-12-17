using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.AuditEvent;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using EdgIQ.MurimiOS.Domain.SyncClient;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.DeliverTaskFile;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;
using MachineryTaskFile = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskFile;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using ProviderEntityLink = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.ProviderEntityLink;
using SyncChange = global::EdgIQ.MurimiOS.Domain.SyncClient.SyncChange;

/// <summary>
/// Sends an exported ISOXML task file (an approved work order with its boundary and rates, from ExportTaskData) to a
/// machinery provider, then marks the task file delivered. Idempotent per connection and task file: a second call
/// returns the first delivery. Never automatic: it runs only on this explicit request.
/// </summary>
public sealed class DeliverTaskFileHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IEnumerable<IMachineryTaskFileTransfer> transfers,
    IProviderAccessTokenSource tokens, IMediaStorage storage, ITenantContext tenant, IRequestActorContext actor, TimeProvider clock)
    : IRequestHandler<DeliverTaskFileCommand, UseCaseResult>
{
    public const string DeliveryResource = "task_file_delivery";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<UseCaseResult> Handle(DeliverTaskFileCommand message, CancellationToken cancellationToken)
    {
        IntegrationConnection? connection = await db.IntegrationConnections.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.connectionId, cancellationToken);
        MachineryTaskFile? file = await db.MachineryTaskFiles.SingleOrDefaultAsync(x => x.Id == message.taskFileId, cancellationToken);
        if (connection is null || file is null || !await scope.CanAccessFarmAsync(file.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        IMachineryTaskFileTransfer? transfer = transfers.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase));
        if (transfer is null) return Conflict("task_file_delivery_not_supported", $"Provider '{connection.ProviderCode}' cannot receive task files.");
        if (file.Direction != MachineryTaskDirection.Export || file.Format != MachineryTaskFormat.IsoXml)
            return Conflict("task_file_not_exportable", "Only exported ISOXML task files can be sent to a provider.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true)
        {
            string lockKey = $"machinery-task-file:{file.Id:N}";
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", cancellationToken);
        }
        ProviderEntityLink? existing = await db.ProviderEntityLinks.AsNoTracking().FirstOrDefaultAsync(x => x.ConnectionId == connection.Id
            && x.ResourceType == DeliveryResource && x.LocalEntityType == nameof(MachineryTaskFile) && x.LocalEntityId == file.Id, cancellationToken);
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return UseCaseResults.Ok(new TaskFileDeliveryResponse(file.Id, connection.Id, connection.ProviderCode, existing.ExternalId,
                existing.FirstSyncedAt, true, file.Status));
        }
        if (connection.Status != IntegrationConnectionStatus.Active)
            return Conflict("integration_connection_inactive", "The connection must be active to send task files.");
        if (file.Status != ExchangeStatus.Validated)
            return Conflict("task_file_not_deliverable", $"A {file.Status} task file cannot be sent; export the work order again.");

        byte[] content;
        try { content = await ReadAsync(file, cancellationToken); }
        catch (InvalidDataException exception) { return Conflict("task_file_integrity_mismatch", exception.Message); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        { return Conflict("task_file_object_unavailable", "The stored task file could not be read."); }

        ProviderFileDelivery delivery;
        try { delivery = await transfer.SendAsync(await tokens.GetAccessAsync(connection.Id, cancellationToken), file.FileName, content, cancellationToken); }
        catch (ProviderAdapterException exception) when (exception.Code == IProviderAccessTokenSource.ReconnectRequiredCode || !exception.Retriable && exception.HttpStatusCode is null)
        { return Conflict(exception.Code, exception.Message); }
        catch (ProviderAdapterException exception)
        {
            return UseCaseResults.Problem(detail: exception.Message, statusCode: 502, title: "Provider unavailable",
                extensions: new Dictionary<string, object?> { ["code"] = exception.Code, ["retriable"] = exception.Retriable });
        }

        DateTimeOffset now = clock.GetUtcNow();
        db.ProviderEntityLinks.Add(new ProviderEntityLink(Guid.NewGuid(), connection.Id, DeliveryResource, delivery.ExternalFileId,
            nameof(MachineryTaskFile), file.Id, file.Sha256, now));
        file.Complete(now);
        string json = JsonSerializer.Serialize(new
        {
            file.Id, file.FarmId, file.WorkOrderId, file.EquipmentId, file.Status, ConnectionId = connection.Id, connection.ProviderCode,
            ExternalFileId = delivery.ExternalFileId
        }, JsonOptions);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId, "TaskFileDeliveredToProvider",
            typeof(MachineryTaskFile).FullName!, file.Id, file.FarmId, actor.ScopeOrganisationNodeId, json, Activity.Current?.TraceId.ToString()));
        db.SyncChanges.Add(new SyncChange(tenant.TenantId, file.FarmId, nameof(MachineryTaskFile), file.Id, "Delivered", json, now));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "MachineryTaskFile.Delivered", json, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return UseCaseResults.Created($"/api/v1/integrations/connections/{connection.Id}/task-files/{file.Id}/deliveries",
            new TaskFileDeliveryResponse(file.Id, connection.Id, connection.ProviderCode, delivery.ExternalFileId, now, false, file.Status));
    }

    private async Task<byte[]> ReadAsync(MachineryTaskFile file, CancellationToken cancellationToken)
    {
        if (file.ByteSize > 52_428_800) throw new InvalidDataException("The task file exceeds 50 MiB.");
        await using Stream source = await storage.OpenReadAsync(file.ObjectKey, cancellationToken);
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, cancellationToken);
        byte[] content = buffer.ToArray();
        if (content.LongLength != file.ByteSize || !Convert.ToHexStringLower(SHA256.HashData(content)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The stored object does not match the registered size and SHA-256.");
        return content;
    }

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
