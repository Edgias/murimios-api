using System.Net;
using System.Security.Claims;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Notification.Deliver;
using EdgIQ.MurimiOS.Domain.NotificationDelivery;
using EdgIQ.MurimiOS.Domain.TenantMembership;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging;
using EdgIQ.MurimiOS.Infrastructure.Notifications;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;
using TenantMembership = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantMembership;
using NotificationPreference = global::EdgIQ.MurimiOS.Domain.NotificationPreference.NotificationPreference;
using NotificationSeverity = global::EdgIQ.MurimiOS.Domain.NotificationRecord.NotificationSeverity;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using CreateNotificationCommand = global::EdgIQ.MurimiOS.Application.Notification.Create.CreateCommand;
using CreateNotificationHandler = global::EdgIQ.MurimiOS.Application.Notification.Create.CreateHandler;
using CreateNotificationRequest = global::EdgIQ.MurimiOS.Application.Notification.Create.CreateNotificationRequest;
using CreateInvitationCommand = global::EdgIQ.MurimiOS.Application.SupplierWorkflow.CreateInvitation.CreateInvitationCommand;
using CreateInvitationHandler = global::EdgIQ.MurimiOS.Application.SupplierWorkflow.CreateInvitation.CreateInvitationHandler;
using CreateSupplierInvitationRequest = global::EdgIQ.MurimiOS.Application.SupplierWorkflow.CreateInvitation.CreateSupplierInvitationRequest;

public sealed class NotificationDeliveryTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-14T10:00:00Z");
    private static readonly NotificationLinkOptions Links = new() { BaseUrl = "https://app.example.test" };

    [Fact]
    public async Task Email_is_not_queued_when_the_recipient_opted_out_of_the_category()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var protector = new Protector();
        TenantMembership member = await AddMemberAsync(db);
        db.NotificationPreferences.Add(new NotificationPreference(Guid.NewGuid(), member.Id, "crop.alerts", true, false, false));
        await db.SaveChangesAsync();

        UseCaseResult optedOut = await NotificationHandler(db, tenantId, protector).Handle(new CreateNotificationCommand(
            Request(member.Id, "crop.alerts")), CancellationToken.None);
        UseCaseResult allowed = await NotificationHandler(db, tenantId, protector).Handle(new CreateNotificationCommand(
            Request(member.Id, "livestock.alerts")), CancellationToken.None);

        Assert.Equal(201, Status(optedOut));
        Assert.Equal(201, Status(allowed));
        Assert.Equal(2, await db.Notifications.CountAsync());
        NotificationDelivery delivery = Assert.Single(await db.NotificationDeliveries.ToArrayAsync());
        Assert.Equal("livestock.alerts", delivery.Category);
        Assert.Equal(member.Id, delivery.RecipientMembershipId);
        Assert.Equal(NotificationDeliveryRequests.HashRecipient("grower@example.test"), delivery.RecipientHash);
        Assert.Single(await db.OutboxMessages.Where(x => x.Type == NotificationDeliveryRequests.OutboxType).ToArrayAsync());
        Assert.DoesNotContain("grower@example.test", (await db.OutboxMessages.SingleAsync(x => x.Type == NotificationDeliveryRequests.OutboxType)).Payload);
    }

    [Fact]
    public async Task Email_is_not_queued_unless_the_caller_asks_for_it()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        TenantMembership member = await AddMemberAsync(db);

        UseCaseResult result = await NotificationHandler(db, tenantId, new Protector()).Handle(new CreateNotificationCommand(
            Request(member.Id, "crop.alerts") with { SendEmail = null }), CancellationToken.None);

        Assert.Equal(201, Status(result));
        Assert.Empty(await db.NotificationDeliveries.ToArrayAsync());
    }

    [Fact]
    public async Task Failed_attempt_is_recorded_and_retried_then_succeeds()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var protector = new Protector();
        string payload = await QueueAsync(db, tenantId, protector);
        var channel = new FakeChannel(failures: 1);
        var handler = new DeliverHandler(db, [channel], protector, new FixedClock(Now));

        await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            handler.Handle(new DeliverCommand(payload, 1, 3, Now.AddSeconds(5)), CancellationToken.None));
        NotificationDelivery afterFailure = await db.NotificationDeliveries.SingleAsync();
        Assert.Equal(NotificationDeliveryStatus.RetryScheduled, afterFailure.Status);
        Assert.Equal(Now.AddSeconds(5), afterFailure.NextAttemptAt);
        Assert.Contains("SMTP server unavailable", afterFailure.LastError);

        DeliverResult result = await handler.Handle(new DeliverCommand(payload, 2, 3, Now.AddSeconds(10)), CancellationToken.None);

        Assert.Equal(DeliverOutcome.Sent, result.Outcome);
        NotificationDelivery sent = await db.NotificationDeliveries.SingleAsync();
        Assert.Equal(NotificationDeliveryStatus.Sent, sent.Status);
        Assert.Equal(2, sent.Attempts);
        Assert.Null(sent.LastError);
        Assert.Equal(2, channel.Attempts);
        Assert.Equal([NotificationDeliveryStatus.Pending, NotificationDeliveryStatus.RetryScheduled, NotificationDeliveryStatus.Sent],
            await db.NotificationDeliveryEvents.OrderBy(x => x.Attempt).Select(x => x.Status).ToArrayAsync());

        DeliverResult redelivered = await handler.Handle(new DeliverCommand(payload, 3, 3, Now.AddSeconds(20)), CancellationToken.None);
        Assert.Equal(DeliverOutcome.AlreadyFinal, redelivered.Outcome);
        Assert.Equal(2, channel.Attempts);
    }

    [Fact]
    public async Task Delivery_is_dead_lettered_after_the_maximum_attempts()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var protector = new Protector();
        string payload = await QueueAsync(db, tenantId, protector);
        var handler = new DeliverHandler(db, [new FakeChannel(failures: int.MaxValue)], protector, new FixedClock(Now));

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            int current = attempt;
            await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
                handler.Handle(new DeliverCommand(payload, current, 2, Now.AddMinutes(current)), CancellationToken.None));
        }

        NotificationDelivery delivery = await db.NotificationDeliveries.SingleAsync();
        Assert.Equal(NotificationDeliveryStatus.DeadLettered, delivery.Status);
        Assert.Equal(Now, delivery.DeadLetteredAt);
        Assert.Null(delivery.NextAttemptAt);
        Assert.Equal(3, await db.NotificationDeliveryEvents.CountAsync());

        var list = new global::EdgIQ.MurimiOS.Application.Notification.ListDeliveries.ListDeliveriesHandler(db);
        UseCaseResult listed = await list.Handle(new(NotificationDeliveryStatus.DeadLettered, null), CancellationToken.None);
        var rows = Assert.IsType<ValueResult<global::EdgIQ.MurimiOS.Application.Notification.ListDeliveries.NotificationDeliveryResponse[]>>(listed).Value!;
        Assert.Equal(delivery.Id, Assert.Single(rows).Id);
    }

    [Fact]
    public async Task Delivery_history_is_append_only()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        await QueueAsync(db, tenantId, new Protector());
        NotificationDeliveryEvent history = await db.NotificationDeliveryEvents.SingleAsync();

        db.NotificationDeliveryEvents.Remove(history);

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Supplier_invitation_link_is_delivered_without_writing_the_raw_token()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var protector = new Protector();
        var handler = new CreateInvitationHandler(db, new Tenant(tenantId), new Actor(), new UseCaseContext(new User(), new Metadata()),
            protector, Microsoft.Extensions.Options.Options.Create(Links));

        UseCaseResult result = await handler.Handle(new CreateInvitationCommand(new CreateSupplierInvitationRequest(
            null, "Green Valley Co-op", "Supply@GreenValley.example", DateTimeOffset.UtcNow.AddDays(3), SendEmail: true)), CancellationToken.None);

        Assert.Equal(201, Status(result));
        string token = TokenFrom(result);
        Assert.Matches("^[0-9a-f]{64}$", token);
        NotificationDelivery delivery = await db.NotificationDeliveries.SingleAsync();
        Assert.Equal(NotificationTemplateKeys.SupplierInvitation, delivery.TemplateKey);
        Assert.Equal("SupplierInvitation", delivery.SubjectType);
        foreach (string stored in (await db.OutboxMessages.Select(x => x.Payload).ToArrayAsync())
            .Concat(await db.AuditEvents.Select(x => x.Changes).ToArrayAsync()))
            Assert.DoesNotContain(token, stored);
        Assert.DoesNotContain(token, delivery.RecipientHash + delivery.LastError);

        var logger = new RecordingLogger<LoggingNotificationChannel>();
        var channel = new LoggingNotificationChannel(new NotificationTemplateRenderer(), logger);
        OutboxMessage outbox = await db.OutboxMessages.SingleAsync(x => x.Type == NotificationDeliveryRequests.OutboxType);
        DeliverResult delivered = await new DeliverHandler(db, [channel], protector, new FixedClock(Now))
            .Handle(new DeliverCommand(outbox.Payload, 1, 10, Now.AddSeconds(5)), CancellationToken.None);

        Assert.Equal(DeliverOutcome.Sent, delivered.Outcome);
        Assert.Equal(NotificationDeliveryStatus.Sent, (await db.NotificationDeliveries.SingleAsync()).Status);
        string logged = Assert.Single(logger.Messages);
        Assert.Contains("Green Valley Co-op", logged);
        Assert.Contains(NotificationMessage.Redacted, logged);
        Assert.DoesNotContain(token, logged);
        Assert.DoesNotContain("supply@greenvalley.example", logged, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Supplier_invitation_response_shape_is_unchanged_and_nothing_is_queued_by_default()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var handler = new CreateInvitationHandler(db, new Tenant(tenantId), new Actor(), new UseCaseContext(new User(), new Metadata()),
            new Protector(), Microsoft.Extensions.Options.Options.Create(new NotificationLinkOptions()));

        UseCaseResult result = await handler.Handle(new CreateInvitationCommand(new CreateSupplierInvitationRequest(
            null, "Green Valley Co-op", "supply@greenvalley.example", DateTimeOffset.UtcNow.AddDays(3))), CancellationToken.None);

        Assert.Equal(201, Status(result));
        Assert.False(string.IsNullOrEmpty(TokenFrom(result)));
        Assert.Empty(await db.NotificationDeliveries.ToArrayAsync());

        UseCaseResult unconfigured = await handler.Handle(new CreateInvitationCommand(new CreateSupplierInvitationRequest(
            null, "Green Valley Co-op", "supply@greenvalley.example", DateTimeOffset.UtcNow.AddDays(3), true)), CancellationToken.None);
        Assert.Equal(409, Status(unconfigured));
    }

    [Fact]
    public async Task Failure_messages_are_redacted_before_they_are_recorded()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var protector = new Protector();
        const string secretLink = "https://app.example.test/supplier-portal/actions#token=mro_supplier_secret";
        NotificationDeliveryRequests.Enqueue(db, protector, tenantId, new NotificationDeliveryRequest(
            NotificationChannels.Email, NotificationCategories.SupplierSelfService, NotificationTemplateKeys.SupplierSelfServiceClaim,
            "contact@supplier.example", new Dictionary<string, string> { ["actionUrl"] = secretLink, ["supplierName"] = "S", ["contactName"] = "C", ["expiresAt"] = "soon" },
            ["actionUrl"]), Now);
        await db.SaveChangesAsync();
        string payload = (await db.OutboxMessages.SingleAsync()).Payload;
        var channel = new FakeChannel(failures: 1, failureMessage: $"Rejected {secretLink} for contact@supplier.example");

        var failure = await Assert.ThrowsAsync<NotificationDeliveryFailedException>(() =>
            new DeliverHandler(db, [channel], protector, new FixedClock(Now)).Handle(new DeliverCommand(payload, 1, 5, Now), CancellationToken.None));

        string recorded = (await db.NotificationDeliveries.SingleAsync()).LastError!;
        Assert.DoesNotContain("mro_supplier_secret", recorded);
        Assert.DoesNotContain("contact@supplier.example", recorded);
        Assert.DoesNotContain("mro_supplier_secret", failure.Message);
        Assert.DoesNotContain("mro_supplier_secret", payload);
        Assert.Contains(NotificationMessage.Redacted, recorded);
    }

    [Fact]
    public async Task Outbox_dispatcher_hands_delivery_messages_to_their_handler_instead_of_the_broker()
    {
        var delivery = new OutboxEnvelope(Guid.NewGuid(), Guid.NewGuid(), NotificationDeliveryRequests.OutboxType, "{}", Now, 2, Guid.NewGuid());
        var integration = new OutboxEnvelope(Guid.NewGuid(), Guid.NewGuid(), "crop.harvested", "{}", Now, 1, Guid.NewGuid());
        var store = new Store([delivery, integration]);
        var publisher = new Publisher();
        var handler = new Handler();
        var dispatcher = new OutboxDispatcher(store, publisher, new OutboxDispatcherOptions { InitialRetrySeconds = 5, MaximumAttempts = 7 },
            new FixedClock(Now), NullLogger<OutboxDispatcher>.Instance, [handler]);

        await dispatcher.DispatchBatchAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(integration.Id, Assert.Single(publisher.Published).Id);
        (OutboxEnvelope handled, OutboxHandlingContext context) = Assert.Single(handler.Handled);
        Assert.Equal(delivery.Id, handled.Id);
        Assert.Equal(7, context.MaximumAttempts);
        Assert.Equal(Now.AddSeconds(10), context.RetryAt);
        Assert.Equal(2, store.Completed.Count);
    }

    [Fact]
    public void Smtp_message_is_built_from_templates_with_encoded_html()
    {
        var options = new SmtpNotificationOptions { Host = "smtp.example.test", FromAddress = "no-reply@example.test", FromName = "MurimiOS" };
        var channel = new SmtpNotificationChannel(new NotificationTemplateRenderer(), options, new RecordingTransport());

        MimeMessage message = channel.BuildMessage(new NotificationMessage("grower@example.test", NotificationTemplateKeys.Notification, "en-ZW",
            new Dictionary<string, string> { ["title"] = "Frost <warning>", ["body"] = "Cover seedlings & check pumps.", ["actionUrl"] = "https://app.example.test/alerts/1" }, []));

        Assert.Equal("Frost <warning>", message.Subject);
        Assert.Equal("no-reply@example.test", Assert.IsType<MailboxAddress>(Assert.Single(message.From)).Address);
        Assert.Equal("grower@example.test", Assert.IsType<MailboxAddress>(Assert.Single(message.To)).Address);
        Assert.Contains("Cover seedlings & check pumps.", message.TextBody);
        Assert.Contains("Frost &lt;warning&gt;", message.HtmlBody);
        Assert.Contains("Cover seedlings &amp; check pumps.", message.HtmlBody);
        Assert.Contains("href=\"https://app.example.test/alerts/1\"", message.HtmlBody);
        Assert.Equal("auto-generated", message.Headers["Auto-Submitted"]);
    }

    [Fact]
    public async Task Smtp_channel_sends_through_the_transport_without_a_network_call()
    {
        var options = new SmtpNotificationOptions { Host = "smtp.example.test", FromAddress = "no-reply@example.test" };
        var transport = new RecordingTransport();
        var channel = new SmtpNotificationChannel(new NotificationTemplateRenderer(), options, transport);

        await channel.SendAsync(new NotificationMessage("grower@example.test", NotificationTemplateKeys.Notification, "en",
            new Dictionary<string, string> { ["title"] = "T", ["body"] = "B", ["actionUrl"] = "" }, []), CancellationToken.None);

        MimeMessage sent = Assert.Single(transport.Sent);
        Assert.DoesNotContain("Open in MurimiOS", sent.HtmlBody);
    }

    [Fact]
    public void Smtp_requires_tls_outside_development()
    {
        var options = new SmtpNotificationOptions { Host = "smtp.example.test", FromAddress = "no-reply@example.test", Security = SmtpSecurity.None };
        Assert.Throws<InvalidOperationException>(() => options.Validate(isDevelopment: false));
        options.Validate(isDevelopment: true);
        options.Security = SmtpSecurity.StartTls;
        options.Validate(isDevelopment: false);
        options.UserName = "user";
        Assert.Throws<InvalidOperationException>(() => options.Validate(isDevelopment: false));
    }

    [Fact]
    public void Every_template_has_subject_text_and_html_in_english()
    {
        var renderer = new NotificationTemplateRenderer();
        foreach (string key in new[] { NotificationTemplateKeys.Notification, NotificationTemplateKeys.SupplierInvitation,
            NotificationTemplateKeys.SupplierSelfServiceClaim, NotificationTemplateKeys.SupplierSelfServiceDetach })
        {
            var values = new Dictionary<string, string> { ["title"] = "t", ["body"] = "b", ["actionUrl"] = "https://x.test/a", ["supplierName"] = "s", ["contactName"] = "c", ["expiresAt"] = "e" };
            RenderedNotification rendered = renderer.Render(new NotificationMessage("a@b.test", key, "fr-FR", values, []));
            Assert.Equal("en", rendered.Culture);
            Assert.False(string.IsNullOrWhiteSpace(rendered.Subject));
            Assert.Contains("https://x.test/a", rendered.TextBody);
            Assert.Contains("https://x.test/a", rendered.HtmlBody);
        }
    }

    private static CreateNotificationHandler NotificationHandler(PlatformDbContext db, Guid tenantId, INotificationPayloadProtector protector)
        => new(db, new Tenant(tenantId), new FixedClock(Now), protector, Microsoft.Extensions.Options.Options.Create(Links));

    private static CreateNotificationRequest Request(Guid membershipId, string category) => new(
        membershipId, category, "Frost expected", "Cover seedlings tonight.", NotificationSeverity.Warning, null, null, "/alerts/frost", SendEmail: true);

    private static async Task<TenantMembership> AddMemberAsync(PlatformDbContext db)
    {
        var member = new TenantMembership(Guid.NewGuid(), "subject-1", "Grower", "grower@example.test", TenantRole.FarmManager, MembershipStatus.Active);
        db.TenantMemberships.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<string> QueueAsync(PlatformDbContext db, Guid tenantId, INotificationPayloadProtector protector)
    {
        NotificationDeliveryRequests.Enqueue(db, protector, tenantId, new NotificationDeliveryRequest(
            NotificationChannels.Email, "crop.alerts", NotificationTemplateKeys.Notification, "grower@example.test",
            new Dictionary<string, string> { ["title"] = "T", ["body"] = "B", ["actionUrl"] = "" }, []), Now);
        await db.SaveChangesAsync();
        return (await db.OutboxMessages.SingleAsync()).Payload;
    }

    private static int? Status(UseCaseResult result) => result.Accept(new StatusVisitor());

    private static string TokenFrom(UseCaseResult result)
    {
        object value = result.Accept(new ValueVisitor())!;
        return (string)value.GetType().GetProperty("token")!.GetValue(value)!;
    }

    private static PlatformDbContext Database(Guid tenantId) => new(
        new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        new Tenant(tenantId));

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class Actor : IRequestActorContext
    {
        public bool IsResolved => true;
        public string Subject => "manager-1";
        public Guid? MembershipId => Guid.NewGuid();
        public Guid? ScopeOrganisationNodeId => null;
        public TenantRole Role => TenantRole.Owner;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public bool HasPermission(string permission) => true;
    }

    private sealed class User : ICurrentUser
    {
        public ClaimsPrincipal Principal { get; } = new();
        public string CorrelationId => "test";
        public IPAddress? RemoteAddress => null;
        public string Method => "POST";
        public string Path => "/";
        public string Header(string name) => string.Empty;
        public IReadOnlyList<string> HeaderValues(string name) => [];
    }

    private sealed class Metadata : IResponseMetadata
    {
        private readonly Dictionary<string, string?> values = [];
        public string? this[string name] { get => values.GetValueOrDefault(name); set => values[name] = value; }
    }

    private sealed class Protector : INotificationPayloadProtector
    {
        private readonly IDataProtector inner = new EphemeralDataProtectionProvider().CreateProtector("tests");
        public string Protect(string plaintext) => inner.Protect(plaintext);
        public string Unprotect(string protectedPayload) => inner.Unprotect(protectedPayload);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeChannel(int failures, string failureMessage = "SMTP server unavailable") : INotificationChannel
    {
        public int Attempts { get; private set; }
        public string Name => NotificationChannels.Email;
        public Task SendAsync(NotificationMessage message, CancellationToken cancellationToken)
        {
            Attempts++;
            return Attempts <= failures ? throw new IOException(failureMessage) : Task.CompletedTask;
        }
    }

    private sealed class RecordingTransport : ISmtpTransport
    {
        public List<MimeMessage> Sent { get; } = [];
        public Task SendAsync(MimeMessage message, SmtpNotificationOptions options, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class StatusVisitor : IUseCaseResultVisitor<int?>
    {
        public int? Visit<T>(ValueResult<T> result) => result.Status ?? Code(result.Kind);
        public int? Visit(ContentResult result) => result.Status ?? Code(result.Kind);
        private static int? Code(string kind) => kind switch { "Created" => 201, "Ok" => 200, "Conflict" => 409, "BadRequest" => 400, _ => null };
    }

    private sealed class ValueVisitor : IUseCaseResultVisitor<object?>
    {
        public object? Visit<T>(ValueResult<T> result) => result.Value;
        public object? Visit(ContentResult result) => result.Content;
    }

    private sealed class Store(IReadOnlyList<OutboxEnvelope> messages) : IOutboxStore
    {
        public List<Guid> Completed { get; } = [];
        public Task<IReadOnlyList<OutboxEnvelope>> ClaimAsync(Guid workerId, int batchSize, TimeSpan lockDuration, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(messages);
        public Task<bool> MarkProcessedAsync(Guid messageId, Guid lockId, DateTimeOffset processedAt, CancellationToken cancellationToken) { Completed.Add(messageId); return Task.FromResult(true); }
        public Task<bool> MarkFailedAsync(Guid messageId, Guid lockId, string error, DateTimeOffset failedAt, DateTimeOffset retryAt, int maximumAttempts, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class Publisher : IIntegrationEventPublisher
    {
        public List<OutboxEnvelope> Published { get; } = [];
        public Task PublishAsync(OutboxEnvelope message, CancellationToken cancellationToken) { Published.Add(message); return Task.CompletedTask; }
    }

    private sealed class Handler : IOutboxMessageHandler
    {
        public List<(OutboxEnvelope, OutboxHandlingContext)> Handled { get; } = [];
        public bool CanHandle(string messageType) => messageType == NotificationDeliveryRequests.OutboxType;
        public Task HandleAsync(OutboxEnvelope message, OutboxHandlingContext context, CancellationToken cancellationToken) { Handled.Add((message, context)); return Task.CompletedTask; }
    }
}
