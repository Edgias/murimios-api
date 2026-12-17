using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <summary>
/// Task 19: ledger account mappings and production-cost journal postings (with their lines and transaction
/// claims) for external accounting connections such as QuickBooks Online.
/// </summary>
public partial class AddAccountingLedgerPostings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "accounting_account_mappings",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<int>(type: "integer", nullable: false),
                mapping_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                cost_centre_id = table.Column<Guid>(type: "uuid", nullable: true),
                category = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                external_account_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                external_account_name = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                external_account_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                changed_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounting_account_mappings", x => x.id);
                table.ForeignKey(
                    name: "fk_accounting_account_mappings_cost_centres_tenant_id_cost_cen",
                    columns: x => new { x.tenant_id, x.cost_centre_id },
                    principalSchema: "finance",
                    principalTable: "cost_centres",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_accounting_account_mappings_integration_connections_tenant_",
                    columns: x => new { x.tenant_id, x.connection_id },
                    principalSchema: "integrations",
                    principalTable: "connections",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "accounting_journal_postings",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                provider_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                period_start = table.Column<DateOnly>(type: "date", nullable: false),
                period_end = table.Column<DateOnly>(type: "date", nullable: false),
                currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                total_debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                transaction_count = table.Column<int>(type: "integer", nullable: false),
                journal_number = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: false),
                reversal_journal_number = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                prepared_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                approved_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                posted_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                external_journal_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reversed_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                reversal_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                reversal_external_journal_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                discarded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_error_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                last_error_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounting_journal_postings", x => x.id);
                table.UniqueConstraint("ak_finance_accounting_journal_postings_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "fk_accounting_journal_postings_farms_tenant_id_farm_id",
                    columns: x => new { x.tenant_id, x.farm_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_accounting_journal_postings_integration_connections_tenant_",
                    columns: x => new { x.tenant_id, x.connection_id },
                    principalSchema: "integrations",
                    principalTable: "connections",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "accounting_journal_posting_lines",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                posting_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_number = table.Column<int>(type: "integer", nullable: false),
                external_account_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                external_account_name = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                side = table.Column<int>(type: "integer", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                source = table.Column<int>(type: "integer", nullable: false),
                cost_centre_id = table.Column<Guid>(type: "uuid", nullable: true),
                category = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounting_journal_posting_lines", x => x.id);
                table.ForeignKey(
                    name: "fk_accounting_journal_posting_lines_accounting_journal_posting",
                    columns: x => new { x.tenant_id, x.posting_id },
                    principalSchema: "finance",
                    principalTable: "accounting_journal_postings",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "accounting_journal_posting_transactions",
            schema: "finance",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                posting_id = table.Column<Guid>(type: "uuid", nullable: false),
                connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                signed_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounting_journal_posting_transactions", x => x.id);
                table.ForeignKey(
                    name: "fk_accounting_journal_posting_transactions_accounting_journal_",
                    columns: x => new { x.tenant_id, x.posting_id },
                    principalSchema: "finance",
                    principalTable: "accounting_journal_postings",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_accounting_journal_posting_transactions_finance_transaction",
                    columns: x => new { x.tenant_id, x.transaction_id },
                    principalSchema: "finance",
                    principalTable: "transactions",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_accounting_account_mappings_tenant_id",
            schema: "finance",
            table: "accounting_account_mappings",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_accounting_account_mappings_tenant_id_connection_id_kind_ma",
            schema: "finance",
            table: "accounting_account_mappings",
            columns: new[] { "tenant_id", "connection_id", "kind", "mapping_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_accounting_account_mappings_tenant_id_cost_centre_id",
            schema: "finance",
            table: "accounting_account_mappings",
            columns: new[] { "tenant_id", "cost_centre_id" });

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_posting_lines_tenant_id",
            schema: "finance",
            table: "accounting_journal_posting_lines",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_posting_lines_tenant_id_posting_id_line_",
            schema: "finance",
            table: "accounting_journal_posting_lines",
            columns: new[] { "tenant_id", "posting_id", "line_number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_posting_transactions_tenant_id",
            schema: "finance",
            table: "accounting_journal_posting_transactions",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_posting_transactions_tenant_id_connectio",
            schema: "finance",
            table: "accounting_journal_posting_transactions",
            columns: new[] { "tenant_id", "connection_id", "transaction_id" },
            unique: true,
            filter: "released_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_posting_transactions_tenant_id_posting_id",
            schema: "finance",
            table: "accounting_journal_posting_transactions",
            columns: new[] { "tenant_id", "posting_id" });

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_posting_transactions_tenant_id_transacti",
            schema: "finance",
            table: "accounting_journal_posting_transactions",
            columns: new[] { "tenant_id", "transaction_id" });

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_postings_tenant_id",
            schema: "finance",
            table: "accounting_journal_postings",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_postings_tenant_id_connection_id_farm_id",
            schema: "finance",
            table: "accounting_journal_postings",
            columns: new[] { "tenant_id", "connection_id", "farm_id", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_postings_tenant_id_connection_id_journal",
            schema: "finance",
            table: "accounting_journal_postings",
            columns: new[] { "tenant_id", "connection_id", "journal_number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_accounting_journal_postings_tenant_id_farm_id",
            schema: "finance",
            table: "accounting_journal_postings",
            columns: new[] { "tenant_id", "farm_id" });

        // Ledger mappings and journal postings for external accounting connections (task 19). Journals are
        // append-only apart from their status trail; a posted journal is undone by a reversing journal.
        migrationBuilder.Sql("""
            ALTER TABLE finance.accounting_account_mappings ADD CONSTRAINT ck_finance_accounting_account_mapping
                CHECK(kind BETWEEN 1 AND 3 AND nullif(btrim(external_account_id),'') IS NOT NULL
                    AND (kind=2)=(cost_centre_id IS NOT NULL) AND (kind=1)=(category IS NOT NULL)
                    AND (kind<>3 OR mapping_key='DEFAULT'));
            ALTER TABLE finance.accounting_journal_postings ADD CONSTRAINT ck_finance_accounting_journal_posting
                CHECK(status BETWEEN 1 AND 5 AND total_debit>0 AND transaction_count>0 AND period_end>=period_start
                    AND currency ~ '^[A-Z]{3}$' AND journal_number<>reversal_journal_number
                    AND (status NOT IN (2,3,4) OR (approved_at IS NOT NULL AND approved_by IS NOT NULL))
                    AND (status NOT IN (3,4) OR (posted_at IS NOT NULL AND external_journal_id IS NOT NULL))
                    AND (status=4)=(reversed_at IS NOT NULL AND reversal_external_journal_id IS NOT NULL AND reversal_reason IS NOT NULL)
                    AND (status=5)=(discarded_at IS NOT NULL));
            ALTER TABLE finance.accounting_journal_posting_lines ADD CONSTRAINT ck_finance_accounting_journal_posting_line
                CHECK(line_number>0 AND amount>0 AND side BETWEEN 1 AND 2 AND source BETWEEN 1 AND 3);
            ALTER TABLE finance.accounting_journal_posting_transactions ADD CONSTRAINT ck_finance_accounting_journal_posting_transaction
                CHECK(signed_amount<>0);

            DO $rls$
            DECLARE table_name text;
            BEGIN
                FOREACH table_name IN ARRAY ARRAY['accounting_account_mappings','accounting_journal_postings',
                    'accounting_journal_posting_lines','accounting_journal_posting_transactions'] LOOP
                    EXECUTE format('ALTER TABLE finance.%I ENABLE ROW LEVEL SECURITY',table_name);
                    EXECUTE format('ALTER TABLE finance.%I FORCE ROW LEVEL SECURITY',table_name);
                    EXECUTE format('CREATE POLICY tenant_isolation ON finance.%I USING (tenant_id=nullif(current_setting(''app.tenant_id'',true),'''')::uuid) WITH CHECK (tenant_id=nullif(current_setting(''app.tenant_id'',true),'''')::uuid)',table_name);
                END LOOP;
            END $rls$;

            CREATE TRIGGER finance_accounting_journal_posting_lines_immutable BEFORE UPDATE OR DELETE ON finance.accounting_journal_posting_lines
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();

            DO $grant$ BEGIN IF EXISTS(SELECT 1 FROM pg_roles WHERE rolname='murimios_app') THEN
                GRANT SELECT,INSERT,UPDATE,DELETE ON finance.accounting_account_mappings TO murimios_app;
                GRANT SELECT,INSERT,UPDATE ON finance.accounting_journal_postings,finance.accounting_journal_posting_transactions TO murimios_app;
                GRANT SELECT,INSERT ON finance.accounting_journal_posting_lines TO murimios_app;
            END IF; END $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS finance_accounting_journal_posting_lines_immutable ON finance.accounting_journal_posting_lines;");

        migrationBuilder.DropTable(
            name: "accounting_account_mappings",
            schema: "finance");

        migrationBuilder.DropTable(
            name: "accounting_journal_posting_lines",
            schema: "finance");

        migrationBuilder.DropTable(
            name: "accounting_journal_posting_transactions",
            schema: "finance");

        migrationBuilder.DropTable(
            name: "accounting_journal_postings",
            schema: "finance");
    }
}
