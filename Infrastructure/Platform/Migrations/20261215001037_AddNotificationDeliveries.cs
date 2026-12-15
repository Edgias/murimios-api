using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddNotificationDeliveries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "notification_deliveries",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                outbox_message_id = table.Column<Guid>(type: "uuid", nullable: false),
                channel = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                category = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                template_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                recipient_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                notification_id = table.Column<Guid>(type: "uuid", nullable: true),
                recipient_membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                subject_type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                status = table.Column<int>(type: "integer", nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                dead_lettered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notification_deliveries", x => x.id);
                table.UniqueConstraint("ak_notification_deliveries_tenant_id_id", x => new { x.tenant_id, x.id });
            });

        migrationBuilder.CreateTable(
            name: "notification_delivery_events",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                attempt = table.Column<int>(type: "integer", nullable: false),
                error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notification_delivery_events", x => x.id);
                table.ForeignKey(
                    name: "fk_notification_delivery_events_notification_deliveries_tenant",
                    columns: x => new { x.tenant_id, x.delivery_id },
                    principalSchema: "notifications",
                    principalTable: "notification_deliveries",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_notification_deliveries_outbox_message_id",
            schema: "notifications",
            table: "notification_deliveries",
            column: "outbox_message_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_notification_deliveries_tenant_id",
            schema: "notifications",
            table: "notification_deliveries",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_notification_deliveries_tenant_id_notification_id",
            schema: "notifications",
            table: "notification_deliveries",
            columns: new[] { "tenant_id", "notification_id" });

        migrationBuilder.CreateIndex(
            name: "ix_notification_deliveries_tenant_id_status_requested_at",
            schema: "notifications",
            table: "notification_deliveries",
            columns: new[] { "tenant_id", "status", "requested_at" });

        migrationBuilder.CreateIndex(
            name: "ix_notification_deliveries_tenant_id_subject_type_subject_id",
            schema: "notifications",
            table: "notification_deliveries",
            columns: new[] { "tenant_id", "subject_type", "subject_id" });

        migrationBuilder.CreateIndex(
            name: "ix_notification_delivery_events_tenant_id",
            schema: "notifications",
            table: "notification_delivery_events",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_notification_delivery_events_tenant_id_delivery_id_occurred",
            schema: "notifications",
            table: "notification_delivery_events",
            columns: new[] { "tenant_id", "delivery_id", "occurred_at" });

        migrationBuilder.Sql("""
            ALTER TABLE notifications.notification_deliveries
                ADD CONSTRAINT ck_notification_delivery_status CHECK (status BETWEEN 1 AND 4),
                ADD CONSTRAINT ck_notification_delivery_attempts CHECK (attempts >= 0),
                ADD CONSTRAINT ck_notification_delivery_recipient_hash CHECK (recipient_hash ~ '^[0-9a-f]{64}$'),
                ADD CONSTRAINT ck_notification_delivery_sent CHECK ((status = 2) = (sent_at IS NOT NULL)),
                ADD CONSTRAINT ck_notification_delivery_dead_letter CHECK ((status = 4) = (dead_lettered_at IS NOT NULL));
            ALTER TABLE notifications.notification_delivery_events
                ADD CONSTRAINT ck_notification_delivery_event_status CHECK (status BETWEEN 1 AND 4),
                ADD CONSTRAINT ck_notification_delivery_event_attempt CHECK (attempt >= 0);

            CREATE TRIGGER notification_delivery_events_immutable BEFORE UPDATE OR DELETE ON notifications.notification_delivery_events
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();

            DO $rls$
            DECLARE table_name text;
            BEGIN
                FOREACH table_name IN ARRAY ARRAY['notification_deliveries', 'notification_delivery_events'] LOOP
                    EXECUTE format('ALTER TABLE notifications.%I ENABLE ROW LEVEL SECURITY', table_name);
                    EXECUTE format('ALTER TABLE notifications.%I FORCE ROW LEVEL SECURITY', table_name);
                    EXECUTE format('CREATE POLICY tenant_isolation ON notifications.%I USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                END LOOP;
            END
            $rls$;

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    GRANT USAGE ON SCHEMA notifications TO murimios_app;
                    GRANT SELECT, INSERT, UPDATE, DELETE ON notifications.notification_deliveries, notifications.notification_delivery_events TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS notification_delivery_events_immutable ON notifications.notification_delivery_events;
            """);

        migrationBuilder.DropTable(
            name: "notification_delivery_events",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "notification_deliveries",
            schema: "notifications");
    }
}
