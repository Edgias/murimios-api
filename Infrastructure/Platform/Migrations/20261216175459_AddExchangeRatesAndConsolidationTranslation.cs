using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddExchangeRatesAndConsolidationTranslation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "consolidation_translation_differences",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                consolidation_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                elimination_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                intercompany_reference = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                common_rate_date = table.Column<DateOnly>(type: "date", nullable: false),
                amount = table.Column<decimal>(type: "numeric(28,2)", precision: 28, scale: 2, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_consolidation_translation_differences", x => x.id);
                table.ForeignKey(
                    name: "fk_consolidation_translation_differences_consolidation_runs_te",
                    columns: x => new { x.tenant_id, x.consolidation_run_id },
                    principalSchema: "finance",
                    principalTable: "consolidation_runs",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "exchange_rates",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                base_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                quote_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                rate = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: false),
                effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                source = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                recorded_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                supersedes_id = table.Column<Guid>(type: "uuid", nullable: true),
                superseded_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                correction_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_exchange_rates", x => x.id);
                table.UniqueConstraint("ak_finance_exchange_rates_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "fk_exchange_rates_exchange_rates_tenant_id_supersedes_id",
                    columns: x => new { x.tenant_id, x.supersedes_id },
                    principalSchema: "finance",
                    principalTable: "exchange_rates",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "consolidation_currency_translations",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                consolidation_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                finance_transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                transaction_date = table.Column<DateOnly>(type: "date", nullable: false),
                source_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                original_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                presentation_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                exchange_rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                rate_effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                rate = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: false),
                translated_amount = table.Column<decimal>(type: "numeric(28,2)", precision: 28, scale: 2, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_consolidation_currency_translations", x => x.id);
                table.ForeignKey(
                    name: "fk_consolidation_currency_translations_consolidation_runs_tena",
                    columns: x => new { x.tenant_id, x.consolidation_run_id },
                    principalSchema: "finance",
                    principalTable: "consolidation_runs",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_consolidation_currency_translations_exchange_rates_tenant_i",
                    columns: x => new { x.tenant_id, x.exchange_rate_id },
                    principalSchema: "finance",
                    principalTable: "exchange_rates",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_consolidation_currency_translations_finance_transactions_te",
                    columns: x => new { x.tenant_id, x.finance_transaction_id },
                    principalSchema: "finance",
                    principalTable: "transactions",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_consolidation_currency_translations_tenant_id",
            schema: "finance",
            table: "consolidation_currency_translations",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_consolidation_currency_translations_tenant_id_consolidation",
            schema: "finance",
            table: "consolidation_currency_translations",
            columns: new[] { "tenant_id", "consolidation_run_id", "finance_transaction_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_consolidation_currency_translations_tenant_id_exchange_rate",
            schema: "finance",
            table: "consolidation_currency_translations",
            columns: new[] { "tenant_id", "exchange_rate_id" });

        migrationBuilder.CreateIndex(
            name: "ix_consolidation_currency_translations_tenant_id_finance_trans",
            schema: "finance",
            table: "consolidation_currency_translations",
            columns: new[] { "tenant_id", "finance_transaction_id" });

        migrationBuilder.CreateIndex(
            name: "ix_consolidation_translation_differences_tenant_id",
            schema: "finance",
            table: "consolidation_translation_differences",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_consolidation_translation_differences_tenant_id_consolidati",
            schema: "finance",
            table: "consolidation_translation_differences",
            columns: new[] { "tenant_id", "consolidation_run_id", "elimination_entry_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_exchange_rates_tenant_id",
            schema: "finance",
            table: "exchange_rates",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_exchange_rates_tenant_id_base_currency_quote_currency_effec",
            schema: "finance",
            table: "exchange_rates",
            columns: new[] { "tenant_id", "base_currency", "quote_currency", "effective_date" });

        migrationBuilder.CreateIndex(
            name: "ix_exchange_rates_tenant_id_supersedes_id",
            schema: "finance",
            table: "exchange_rates",
            columns: new[] { "tenant_id", "supersedes_id" },
            unique: true,
            filter: "supersedes_id IS NOT NULL");

        // An elimination entry's difference is now measured at one common rate date. When translation
        // moved the two sides apart, the rest is a translation-difference line, so the entry check
        // becomes difference + translation difference = seller revenue - buyer expense, enforced by a
        // deferred constraint trigger because the two rows are written in one transaction.
        migrationBuilder.Sql("""
            ALTER TABLE finance.exchange_rates ADD CONSTRAINT ck_finance_exchange_rate
                CHECK(rate>0 AND base_currency<>quote_currency AND base_currency ~ '^[A-Z]{3}$' AND quote_currency ~ '^[A-Z]{3}$'
                    AND nullif(btrim(source),'') IS NOT NULL AND nullif(btrim(recorded_by),'') IS NOT NULL
                    AND (supersedes_id IS NULL OR supersedes_id<>id)
                    AND ((superseded_by_id IS NULL AND correction_reason IS NULL)
                      OR (superseded_by_id IS NOT NULL AND superseded_by_id<>id AND nullif(btrim(correction_reason),'') IS NOT NULL)));
            ALTER TABLE finance.consolidation_currency_translations ADD CONSTRAINT ck_finance_consolidation_translation
                CHECK(rate>0 AND source_currency<>presentation_currency AND rate_effective_date<=transaction_date
                    AND translated_amount=round(original_amount*rate,2));
            ALTER TABLE finance.consolidation_translation_differences ADD CONSTRAINT ck_finance_translation_difference
                CHECK(amount<>0);

            ALTER TABLE finance.consolidation_elimination_entries DROP CONSTRAINT ck_finance_elimination_entry;
            ALTER TABLE finance.consolidation_elimination_entries ADD CONSTRAINT ck_finance_elimination_entry
                CHECK(seller_revenue>=0 AND buyer_expense>=0 AND eliminated_amount>=0 AND tolerance>=0
                    AND eliminated_amount=least(seller_revenue,buyer_expense)
                    AND status=CASE WHEN abs(difference)<=tolerance THEN 1 ELSE 2 END
                    AND jsonb_typeof(seller_transaction_ids_json)='array'
                    AND jsonb_typeof(buyer_transaction_ids_json)='array');

            DO $rls$
            DECLARE table_name text;
            BEGIN
                FOREACH table_name IN ARRAY ARRAY['exchange_rates','consolidation_currency_translations',
                    'consolidation_translation_differences'] LOOP
                    EXECUTE format('ALTER TABLE finance.%I ENABLE ROW LEVEL SECURITY',table_name);
                    EXECUTE format('ALTER TABLE finance.%I FORCE ROW LEVEL SECURITY',table_name);
                    EXECUTE format('CREATE POLICY tenant_isolation ON finance.%I USING (tenant_id=nullif(current_setting(''app.tenant_id'',true),'''')::uuid) WITH CHECK (tenant_id=nullif(current_setting(''app.tenant_id'',true),'''')::uuid)',table_name);
                END LOOP;
            END $rls$;

            CREATE OR REPLACE FUNCTION finance.guard_exchange_rate() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,finance,public AS $function$
            BEGIN
                IF TG_OP='DELETE' THEN RAISE EXCEPTION 'Exchange rates cannot be deleted.' USING ERRCODE='55000'; END IF;
                IF (to_jsonb(NEW)-ARRAY['superseded_by_id','correction_reason','updated_at_utc','version'])
                   IS DISTINCT FROM
                   (to_jsonb(OLD)-ARRAY['superseded_by_id','correction_reason','updated_at_utc','version'])
                   OR OLD.superseded_by_id IS NOT NULL OR NEW.superseded_by_id IS NULL
                   OR NEW.superseded_by_id=NEW.id OR NEW.version<>OLD.version+1 THEN
                    RAISE EXCEPTION 'An exchange rate may only be marked superseded, once.' USING ERRCODE='55000';
                END IF;
                RETURN NEW;
            END $function$;

            CREATE OR REPLACE FUNCTION finance.check_elimination_entry_balance() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,finance,public AS $function$
            BEGIN
                IF NEW.difference+coalesce((SELECT d.amount FROM finance.consolidation_translation_differences d
                    WHERE d.tenant_id=NEW.tenant_id AND d.elimination_entry_id=NEW.id),0)
                   <> NEW.seller_revenue-NEW.buyer_expense THEN
                    RAISE EXCEPTION 'An elimination difference plus its translation difference must equal seller revenue minus buyer expense.' USING ERRCODE='23514';
                END IF;
                RETURN NULL;
            END $function$;

            CREATE TRIGGER finance_exchange_rate_guard BEFORE UPDATE OR DELETE ON finance.exchange_rates
                FOR EACH ROW EXECUTE FUNCTION finance.guard_exchange_rate();
            CREATE TRIGGER finance_consolidation_translations_immutable BEFORE UPDATE OR DELETE ON finance.consolidation_currency_translations
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();
            CREATE TRIGGER finance_translation_differences_immutable BEFORE UPDATE OR DELETE ON finance.consolidation_translation_differences
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();
            CREATE CONSTRAINT TRIGGER finance_elimination_entry_balance AFTER INSERT ON finance.consolidation_elimination_entries
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION finance.check_elimination_entry_balance();

            DO $grant$ BEGIN IF EXISTS(SELECT 1 FROM pg_roles WHERE rolname='murimios_app') THEN
                GRANT SELECT,INSERT,UPDATE ON finance.exchange_rates TO murimios_app;
                GRANT SELECT,INSERT ON finance.consolidation_currency_translations,finance.consolidation_translation_differences TO murimios_app;
            END IF; END $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS finance_elimination_entry_balance ON finance.consolidation_elimination_entries;
            DROP TRIGGER IF EXISTS finance_exchange_rate_guard ON finance.exchange_rates;
            DROP TRIGGER IF EXISTS finance_consolidation_translations_immutable ON finance.consolidation_currency_translations;
            DROP TRIGGER IF EXISTS finance_translation_differences_immutable ON finance.consolidation_translation_differences;
            DROP FUNCTION IF EXISTS finance.check_elimination_entry_balance();
            DROP FUNCTION IF EXISTS finance.guard_exchange_rate();
            ALTER TABLE finance.consolidation_elimination_entries DROP CONSTRAINT ck_finance_elimination_entry;
            ALTER TABLE finance.consolidation_elimination_entries ADD CONSTRAINT ck_finance_elimination_entry
                CHECK(seller_revenue>=0 AND buyer_expense>=0 AND eliminated_amount>=0 AND tolerance>=0
                    AND eliminated_amount=least(seller_revenue,buyer_expense)
                    AND difference=seller_revenue-buyer_expense
                    AND status=CASE WHEN abs(difference)<=tolerance THEN 1 ELSE 2 END
                    AND jsonb_typeof(seller_transaction_ids_json)='array'
                    AND jsonb_typeof(buyer_transaction_ids_json)='array');
            """);

        migrationBuilder.DropTable(
            name: "consolidation_currency_translations",
            schema: "finance");

        migrationBuilder.DropTable(
            name: "consolidation_translation_differences",
            schema: "finance");

        migrationBuilder.DropTable(
            name: "exchange_rates",
            schema: "finance");
    }
}
