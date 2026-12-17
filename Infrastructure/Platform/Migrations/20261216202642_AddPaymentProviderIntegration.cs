using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddPaymentProviderIntegration : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "provider_state_at",
            schema: "saas",
            table: "subscriptions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_invoices_tenant_id_id",
            schema: "saas",
            table: "invoices",
            columns: new[] { "tenant_id", "id" });

        migrationBuilder.CreateTable(
            name: "billing_reconciliation_runs",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                run_date = table.Column<DateOnly>(type: "date", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                subscriptions_checked = table.Column<int>(type: "integer", nullable: false),
                invoices_checked = table.Column<int>(type: "integer", nullable: false),
                discrepancy_count = table.Column<int>(type: "integer", nullable: false),
                error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_billing_reconciliation_runs", x => x.id);
                table.UniqueConstraint("ak_saas_billing_reconciliation_runs_tenant_id_id", x => new { x.tenant_id, x.id });
            });

        migrationBuilder.CreateTable(
            name: "dunning_cases",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                subscription_id = table.Column<Guid>(type: "uuid", nullable: true),
                billing_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                grace_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reminder_offset_hours = table.Column<int[]>(type: "integer[]", nullable: false),
                reminders_sent = table.Column<int>(type: "integer", nullable: false),
                failed_attempts = table.Column<int>(type: "integer", nullable: false),
                next_action_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                closed_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_dunning_cases", x => x.id);
                table.UniqueConstraint("ak_saas_dunning_cases_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "fk_dunning_cases_billing_accounts_tenant_id_billing_account_id",
                    columns: x => new { x.tenant_id, x.billing_account_id },
                    principalSchema: "saas",
                    principalTable: "billing_accounts",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_dunning_cases_invoices_tenant_id_invoice_id",
                    columns: x => new { x.tenant_id, x.invoice_id },
                    principalSchema: "saas",
                    principalTable: "invoices",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_dunning_cases_subscriptions_tenant_id_subscription_id",
                    columns: x => new { x.tenant_id, x.subscription_id },
                    principalSchema: "saas",
                    principalTable: "subscriptions",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "payment_webhook_events",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                provider_event_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                event_type = table.Column<int>(type: "integer", nullable: false),
                provider_event_type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                payload_json = table.Column<string>(type: "jsonb", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                outcome = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payment_webhook_events", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "billing_discrepancies",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<int>(type: "integer", nullable: false),
                local_id = table.Column<Guid>(type: "uuid", nullable: true),
                provider_reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                local_value = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                provider_value = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                detected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_billing_discrepancies", x => x.id);
                table.ForeignKey(
                    name: "fk_billing_discrepancies_billing_reconciliation_runs_tenant_id",
                    columns: x => new { x.tenant_id, x.run_id },
                    principalSchema: "saas",
                    principalTable: "billing_reconciliation_runs",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "dunning_steps",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                case_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<int>(type: "integer", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                notification_delivery_id = table.Column<Guid>(type: "uuid", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_dunning_steps", x => x.id);
                table.ForeignKey(
                    name: "fk_dunning_steps_dunning_cases_tenant_id_case_id",
                    columns: x => new { x.tenant_id, x.case_id },
                    principalSchema: "saas",
                    principalTable: "dunning_cases",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_billing_discrepancies_tenant_id",
            schema: "saas",
            table: "billing_discrepancies",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_billing_discrepancies_tenant_id_run_id",
            schema: "saas",
            table: "billing_discrepancies",
            columns: new[] { "tenant_id", "run_id" });

        migrationBuilder.CreateIndex(
            name: "ix_billing_reconciliation_runs_tenant_id",
            schema: "saas",
            table: "billing_reconciliation_runs",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_billing_reconciliation_runs_tenant_id_provider_run_date",
            schema: "saas",
            table: "billing_reconciliation_runs",
            columns: new[] { "tenant_id", "provider", "run_date" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_dunning_cases_status_next_action_at",
            schema: "saas",
            table: "dunning_cases",
            columns: new[] { "status", "next_action_at" });

        migrationBuilder.CreateIndex(
            name: "ix_dunning_cases_tenant_id",
            schema: "saas",
            table: "dunning_cases",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_dunning_cases_tenant_id_billing_account_id",
            schema: "saas",
            table: "dunning_cases",
            columns: new[] { "tenant_id", "billing_account_id" });

        migrationBuilder.CreateIndex(
            name: "ix_dunning_cases_tenant_id_invoice_id",
            schema: "saas",
            table: "dunning_cases",
            columns: new[] { "tenant_id", "invoice_id" },
            unique: true,
            filter: "status = 1");

        migrationBuilder.CreateIndex(
            name: "ix_dunning_cases_tenant_id_subscription_id",
            schema: "saas",
            table: "dunning_cases",
            columns: new[] { "tenant_id", "subscription_id" });

        migrationBuilder.CreateIndex(
            name: "ix_dunning_steps_tenant_id",
            schema: "saas",
            table: "dunning_steps",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_dunning_steps_tenant_id_case_id_occurred_at",
            schema: "saas",
            table: "dunning_steps",
            columns: new[] { "tenant_id", "case_id", "occurred_at" });

        migrationBuilder.CreateIndex(
            name: "ix_payment_webhook_events_provider_provider_event_id",
            schema: "saas",
            table: "payment_webhook_events",
            columns: new[] { "provider", "provider_event_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payment_webhook_events_tenant_id",
            schema: "saas",
            table: "payment_webhook_events",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_payment_webhook_events_tenant_id_status_received_at",
            schema: "saas",
            table: "payment_webhook_events",
            columns: new[] { "tenant_id", "status", "received_at" });

        migrationBuilder.Sql("""
            ALTER TABLE saas.payment_webhook_events
                ADD CONSTRAINT ck_payment_webhook_event_type CHECK (event_type BETWEEN 1 AND 6),
                ADD CONSTRAINT ck_payment_webhook_event_status CHECK (status BETWEEN 1 AND 4),
                ADD CONSTRAINT ck_payment_webhook_event_processed CHECK ((status IN (2, 3)) = (processed_at IS NOT NULL));
            ALTER TABLE saas.dunning_cases
                ADD CONSTRAINT ck_dunning_case_status CHECK (status BETWEEN 1 AND 4),
                ADD CONSTRAINT ck_dunning_case_counts CHECK (reminders_sent >= 0 AND failed_attempts >= 1 AND reminders_sent <= cardinality(reminder_offset_hours)),
                ADD CONSTRAINT ck_dunning_case_grace CHECK (grace_ends_at > opened_at),
                ADD CONSTRAINT ck_dunning_case_open CHECK ((status = 1) = (closed_at IS NULL) AND (status = 1) = (next_action_at IS NOT NULL));
            ALTER TABLE saas.dunning_steps
                ADD CONSTRAINT ck_dunning_step_kind CHECK (kind BETWEEN 1 AND 6);
            ALTER TABLE saas.billing_reconciliation_runs
                ADD CONSTRAINT ck_billing_reconciliation_status CHECK (status BETWEEN 1 AND 3),
                ADD CONSTRAINT ck_billing_reconciliation_counts CHECK (subscriptions_checked >= 0 AND invoices_checked >= 0 AND discrepancy_count >= 0),
                ADD CONSTRAINT ck_billing_reconciliation_finished CHECK ((status = 1) = (completed_at IS NULL));
            ALTER TABLE saas.billing_discrepancies
                ADD CONSTRAINT ck_billing_discrepancy_kind CHECK (kind BETWEEN 1 AND 7),
                ADD CONSTRAINT ck_billing_discrepancy_subject CHECK (local_id IS NOT NULL OR provider_reference IS NOT NULL);

            CREATE TRIGGER dunning_steps_immutable BEFORE UPDATE OR DELETE ON saas.dunning_steps
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();
            CREATE TRIGGER billing_discrepancies_immutable BEFORE UPDATE OR DELETE ON saas.billing_discrepancies
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();

            DO $rls$
            DECLARE table_name text;
            BEGIN
                FOREACH table_name IN ARRAY ARRAY['payment_webhook_events', 'dunning_cases', 'dunning_steps', 'billing_reconciliation_runs', 'billing_discrepancies'] LOOP
                    EXECUTE format('ALTER TABLE saas.%I ENABLE ROW LEVEL SECURITY', table_name);
                    EXECUTE format('ALTER TABLE saas.%I FORCE ROW LEVEL SECURITY', table_name);
                    EXECUTE format('CREATE POLICY tenant_isolation ON saas.%I USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                END LOOP;
            END
            $rls$;

            -- Cross-tenant lookups for payments. Each returns only tenant ids or a flag, never billing data.
            CREATE FUNCTION saas.payment_event_exists(p_provider text, p_event_id text)
            RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, saas AS $fn$
                SELECT EXISTS (SELECT 1 FROM saas.payment_webhook_events WHERE provider = p_provider AND provider_event_id = p_event_id)
            $fn$;

            CREATE FUNCTION saas.resolve_payment_tenant(p_provider text, p_customer_reference text, p_subscription_reference text)
            RETURNS uuid LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, saas AS $fn$
                WITH candidates AS (
                    SELECT a.tenant_id FROM saas.billing_accounts a
                    WHERE p_customer_reference IS NOT NULL AND a.provider = p_provider
                      AND a.provider_customer_reference = p_customer_reference AND a.status <> 3
                    UNION
                    SELECT s.tenant_id FROM saas.subscriptions s
                    WHERE p_subscription_reference IS NOT NULL AND s.provider_subscription_reference = p_subscription_reference
                      AND EXISTS (SELECT 1 FROM saas.billing_accounts a WHERE a.tenant_id = s.tenant_id AND a.provider = p_provider AND a.status <> 3)
                )
                SELECT CASE WHEN count(*) = 1 THEN min(tenant_id::text)::uuid END FROM candidates
            $fn$;

            CREATE FUNCTION saas.due_dunning_tenants(p_now timestamptz)
            RETURNS TABLE(tenant_id uuid) LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, saas AS $fn$
                SELECT DISTINCT d.tenant_id FROM saas.dunning_cases d WHERE d.status = 1 AND d.next_action_at <= p_now
            $fn$;

            CREATE FUNCTION saas.payment_provider_tenants(p_provider text)
            RETURNS TABLE(tenant_id uuid) LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, saas AS $fn$
                SELECT DISTINCT a.tenant_id FROM saas.billing_accounts a WHERE a.provider = p_provider AND a.status <> 3
            $fn$;

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    GRANT SELECT, INSERT, UPDATE ON saas.payment_webhook_events, saas.dunning_cases, saas.billing_reconciliation_runs TO murimios_app;
                    GRANT SELECT, INSERT ON saas.dunning_steps, saas.billing_discrepancies TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS saas.payment_provider_tenants(text);
            DROP FUNCTION IF EXISTS saas.due_dunning_tenants(timestamptz);
            DROP FUNCTION IF EXISTS saas.resolve_payment_tenant(text, text, text);
            DROP FUNCTION IF EXISTS saas.payment_event_exists(text, text);
            DROP TRIGGER IF EXISTS billing_discrepancies_immutable ON saas.billing_discrepancies;
            DROP TRIGGER IF EXISTS dunning_steps_immutable ON saas.dunning_steps;
            """);

        migrationBuilder.DropTable(
            name: "billing_discrepancies",
            schema: "saas");

        migrationBuilder.DropTable(
            name: "dunning_steps",
            schema: "saas");

        migrationBuilder.DropTable(
            name: "payment_webhook_events",
            schema: "saas");

        migrationBuilder.DropTable(
            name: "billing_reconciliation_runs",
            schema: "saas");

        migrationBuilder.DropTable(
            name: "dunning_cases",
            schema: "saas");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_invoices_tenant_id_id",
            schema: "saas",
            table: "invoices");

        migrationBuilder.DropColumn(
            name: "provider_state_at",
            schema: "saas",
            table: "subscriptions");
    }
}
