using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddPaymentProviderRouting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "managed_renewal_provider",
            schema: "saas",
            table: "subscriptions",
            type: "character varying(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "charged_amount",
            schema: "saas",
            table: "invoices",
            type: "numeric(19,4)",
            precision: 19,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "charged_currency",
            schema: "saas",
            table: "invoices",
            type: "character(3)",
            fixedLength: true,
            maxLength: 3,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "settled_amount",
            schema: "saas",
            table: "invoices",
            type: "numeric(19,4)",
            precision: 19,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "settled_currency",
            schema: "saas",
            table: "invoices",
            type: "character(3)",
            fixedLength: true,
            maxLength: 3,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "payment_requests",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                subscription_id = table.Column<Guid>(type: "uuid", nullable: true),
                plan_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                purpose = table.Column<int>(type: "integer", nullable: false),
                provider_reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                approval_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                status = table.Column<int>(type: "integer", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                next_poll_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                poll_count = table.Column<int>(type: "integer", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                charged_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                charged_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: true),
                settled_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                settled_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: true),
                failure_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payment_requests", x => x.id);
                table.ForeignKey(
                    name: "fk_payment_requests_invoices_tenant_id_invoice_id",
                    columns: x => new { x.tenant_id, x.invoice_id },
                    principalSchema: "saas",
                    principalTable: "invoices",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_payment_requests_subscriptions_tenant_id_subscription_id",
                    columns: x => new { x.tenant_id, x.subscription_id },
                    principalSchema: "saas",
                    principalTable: "subscriptions",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "payment_routes",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                country_code = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: true),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: true),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                retired_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                retired_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payment_routes", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "tenant_payment_providers",
            schema: "saas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                source = table.Column<int>(type: "integer", nullable: false),
                reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                assigned_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ended_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tenant_payment_providers", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_payment_requests_pending_invoice",
            schema: "saas",
            table: "payment_requests",
            columns: new[] { "tenant_id", "invoice_id" },
            unique: true,
            filter: "status = 1");

        migrationBuilder.CreateIndex(
            name: "ix_payment_requests_provider_provider_reference",
            schema: "saas",
            table: "payment_requests",
            columns: new[] { "provider", "provider_reference" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payment_requests_status_expires_at",
            schema: "saas",
            table: "payment_requests",
            columns: new[] { "status", "expires_at" });

        migrationBuilder.CreateIndex(
            name: "ix_payment_requests_status_next_poll_at",
            schema: "saas",
            table: "payment_requests",
            columns: new[] { "status", "next_poll_at" });

        migrationBuilder.CreateIndex(
            name: "ix_payment_requests_tenant_id",
            schema: "saas",
            table: "payment_requests",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_payment_requests_tenant_id_subscription_id",
            schema: "saas",
            table: "payment_requests",
            columns: new[] { "tenant_id", "subscription_id" });

        migrationBuilder.CreateIndex(
            name: "ix_payment_routes_country_code_currency_retired_at",
            schema: "saas",
            table: "payment_routes",
            columns: new[] { "country_code", "currency", "retired_at" });

        migrationBuilder.CreateIndex(
            name: "ix_tenant_payment_providers_current",
            schema: "saas",
            table: "tenant_payment_providers",
            column: "tenant_id",
            unique: true,
            filter: "ended_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_tenant_payment_providers_tenant_id",
            schema: "saas",
            table: "tenant_payment_providers",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_tenant_payment_providers_tenant_id_assigned_at",
            schema: "saas",
            table: "tenant_payment_providers",
            columns: new[] { "tenant_id", "assigned_at" });

        migrationBuilder.Sql("""
            ALTER TABLE saas.payment_webhook_events
                DROP CONSTRAINT ck_payment_webhook_event_type,
                ADD CONSTRAINT ck_payment_webhook_event_type CHECK (event_type BETWEEN 1 AND 7);
            ALTER TABLE saas.subscriptions
                ADD CONSTRAINT ck_subscription_one_renewer CHECK (provider_subscription_reference IS NULL OR managed_renewal_provider IS NULL);
            ALTER TABLE saas.invoices
                ADD CONSTRAINT ck_invoice_provider_amounts CHECK ((charged_amount IS NULL) = (charged_currency IS NULL)
                    AND (settled_amount IS NULL) = (settled_currency IS NULL)
                    AND coalesce(charged_amount, 0) >= 0 AND coalesce(settled_amount, 0) >= 0);
            ALTER TABLE saas.payment_routes
                ADD CONSTRAINT ck_payment_route_country CHECK (country_code IS NULL OR country_code ~ '^[A-Z]{2}$'),
                ADD CONSTRAINT ck_payment_route_currency CHECK (currency IS NULL OR currency ~ '^[A-Z]{3}$'),
                ADD CONSTRAINT ck_payment_route_retired CHECK ((retired_at IS NULL) = (retired_by IS NULL) AND (retired_at IS NULL) = (retired_reason IS NULL)
                    AND (retired_at IS NULL OR retired_at >= created_at));
            CREATE UNIQUE INDEX ux_payment_routes_active ON saas.payment_routes (coalesce(country_code, '--'), coalesce(currency, '---'))
                WHERE retired_at IS NULL;
            ALTER TABLE saas.tenant_payment_providers
                ADD CONSTRAINT ck_tenant_payment_provider_source CHECK (source BETWEEN 1 AND 2),
                ADD CONSTRAINT ck_tenant_payment_provider_ended CHECK ((ended_at IS NULL) = (ended_by IS NULL) AND (ended_at IS NULL OR ended_at >= assigned_at));
            ALTER TABLE saas.payment_requests
                ADD CONSTRAINT ck_payment_request_status CHECK (status BETWEEN 1 AND 4),
                ADD CONSTRAINT ck_payment_request_purpose CHECK ((purpose = 1 AND plan_version_id IS NOT NULL) OR (purpose = 2 AND subscription_id IS NOT NULL)),
                ADD CONSTRAINT ck_payment_request_amounts CHECK (amount > 0 AND expires_at > created_at
                    AND (charged_amount IS NULL) = (charged_currency IS NULL) AND (settled_amount IS NULL) = (settled_currency IS NULL)
                    AND coalesce(charged_amount, 0) >= 0 AND coalesce(settled_amount, 0) >= 0),
                ADD CONSTRAINT ck_payment_request_finished CHECK ((status = 1) = (completed_at IS NULL) AND (status = 1 OR next_poll_at IS NULL)
                    AND (status = 2 OR charged_amount IS NULL) AND poll_count >= 0);

            CREATE FUNCTION saas.reject_payment_route_rewrite() RETURNS trigger LANGUAGE plpgsql AS $fn$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'payment routes are never deleted; retire them';
                END IF;
                IF OLD.retired_at IS NOT NULL
                    OR (NEW.id, NEW.country_code, NEW.currency, NEW.provider, NEW.reason, NEW.created_at, NEW.created_by)
                        IS DISTINCT FROM (OLD.id, OLD.country_code, OLD.currency, OLD.provider, OLD.reason, OLD.created_at, OLD.created_by) THEN
                    RAISE EXCEPTION 'payment routes are append-only; only retirement may be recorded';
                END IF;
                RETURN NEW;
            END
            $fn$;
            CREATE TRIGGER payment_routes_append_only BEFORE UPDATE OR DELETE ON saas.payment_routes
                FOR EACH ROW EXECUTE FUNCTION saas.reject_payment_route_rewrite();

            CREATE FUNCTION saas.reject_payment_assignment_rewrite() RETURNS trigger LANGUAGE plpgsql AS $fn$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'tenant payment provider history is never deleted';
                END IF;
                IF OLD.ended_at IS NOT NULL
                    OR (NEW.id, NEW.tenant_id, NEW.provider, NEW.source, NEW.reason, NEW.assigned_at, NEW.assigned_by, NEW.created_at_utc)
                        IS DISTINCT FROM (OLD.id, OLD.tenant_id, OLD.provider, OLD.source, OLD.reason, OLD.assigned_at, OLD.assigned_by, OLD.created_at_utc) THEN
                    RAISE EXCEPTION 'tenant payment provider history is append-only; only the end of an assignment may be recorded';
                END IF;
                RETURN NEW;
            END
            $fn$;
            CREATE TRIGGER tenant_payment_providers_append_only BEFORE UPDATE OR DELETE ON saas.tenant_payment_providers
                FOR EACH ROW EXECUTE FUNCTION saas.reject_payment_assignment_rewrite();

            DO $rls$
            DECLARE table_name text;
            BEGIN
                FOREACH table_name IN ARRAY ARRAY['tenant_payment_providers', 'payment_requests'] LOOP
                    EXECUTE format('ALTER TABLE saas.%I ENABLE ROW LEVEL SECURITY', table_name);
                    EXECUTE format('ALTER TABLE saas.%I FORCE ROW LEVEL SECURITY', table_name);
                    EXECUTE format('CREATE POLICY tenant_isolation ON saas.%I USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                END LOOP;
            END
            $rls$;

            CREATE FUNCTION saas.due_managed_renewal_tenants(p_now timestamptz)
            RETURNS TABLE(tenant_id uuid) LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, saas AS $fn$
                SELECT DISTINCT s.tenant_id FROM saas.subscriptions s
                WHERE s.managed_renewal_provider IS NOT NULL AND s.status IN (1, 2, 3) AND s.current_period_ends_at <= p_now
            $fn$;
            CREATE FUNCTION saas.due_payment_request_tenants(p_now timestamptz)
            RETURNS TABLE(tenant_id uuid) LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, saas AS $fn$
                SELECT DISTINCT r.tenant_id FROM saas.payment_requests r
                WHERE r.status = 1 AND (r.next_poll_at <= p_now OR r.expires_at <= p_now)
            $fn$;

            INSERT INTO saas.payment_routes (id, country_code, currency, provider, reason, created_at, created_by)
            SELECT gen_random_uuid(), country, NULL, NULL,
                'Launch default (task 28): no payment provider integrated for this country yet, so tenants are invoiced and marked paid by an operator.',
                now(), 'migration:20261217040538'
            FROM unnest(ARRAY['ZW', 'ZA', 'BW', 'ZM', 'TZ', 'UG', 'KE']) AS country;

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    GRANT SELECT, INSERT, UPDATE ON saas.payment_routes, saas.tenant_payment_providers, saas.payment_requests TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS saas.due_payment_request_tenants(timestamptz);
            DROP FUNCTION IF EXISTS saas.due_managed_renewal_tenants(timestamptz);
            DROP TRIGGER IF EXISTS tenant_payment_providers_append_only ON saas.tenant_payment_providers;
            DROP TRIGGER IF EXISTS payment_routes_append_only ON saas.payment_routes;
            DROP FUNCTION IF EXISTS saas.reject_payment_assignment_rewrite();
            DROP FUNCTION IF EXISTS saas.reject_payment_route_rewrite();
            ALTER TABLE saas.invoices DROP CONSTRAINT IF EXISTS ck_invoice_provider_amounts;
            ALTER TABLE saas.subscriptions DROP CONSTRAINT IF EXISTS ck_subscription_one_renewer;
            DELETE FROM saas.payment_webhook_events WHERE event_type = 7;
            ALTER TABLE saas.payment_webhook_events
                DROP CONSTRAINT ck_payment_webhook_event_type,
                ADD CONSTRAINT ck_payment_webhook_event_type CHECK (event_type BETWEEN 1 AND 6);
            """);

        migrationBuilder.DropTable(
            name: "payment_requests",
            schema: "saas");

        migrationBuilder.DropTable(
            name: "payment_routes",
            schema: "saas");

        migrationBuilder.DropTable(
            name: "tenant_payment_providers",
            schema: "saas");

        migrationBuilder.DropColumn(
            name: "managed_renewal_provider",
            schema: "saas",
            table: "subscriptions");

        migrationBuilder.DropColumn(
            name: "charged_amount",
            schema: "saas",
            table: "invoices");

        migrationBuilder.DropColumn(
            name: "charged_currency",
            schema: "saas",
            table: "invoices");

        migrationBuilder.DropColumn(
            name: "settled_amount",
            schema: "saas",
            table: "invoices");

        migrationBuilder.DropColumn(
            name: "settled_currency",
            schema: "saas",
            table: "invoices");
    }
}
