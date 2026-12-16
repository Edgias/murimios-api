using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddMarketProfiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "market_profile_version",
            schema: "configuration",
            table: "tenant_regional_settings",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string[]>(
            name: "secondary_currencies",
            schema: "configuration",
            table: "tenant_regional_settings",
            type: "character varying(3)[]",
            nullable: false,
            defaultValueSql: "'{}'");

        // Money is stored with two decimals; zero-decimal ISO 4217 currencies are rounded to whole units.
        // Keep this list equal to the zero-minor-unit entries of Domain/Common/Iso4217.cs (a database test checks it).
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION finance.currency_stored_decimals(p_currency text)
            RETURNS integer LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
                SELECT CASE WHEN upper(p_currency) IN ('BIF', 'CLP', 'DJF', 'GNF', 'ISK', 'JPY', 'KMF', 'KRW', 'PYG', 'RWF', 'UGX', 'UYI', 'VND', 'VUV', 'XAF', 'XOF', 'XPF') THEN 0 ELSE 2 END
            $$;

            ALTER TABLE finance.consolidation_currency_translations DROP CONSTRAINT ck_finance_consolidation_translation;
            ALTER TABLE finance.consolidation_currency_translations ADD CONSTRAINT ck_finance_consolidation_translation
                CHECK(rate>0 AND source_currency<>presentation_currency AND rate_effective_date<=transaction_date
                    AND translated_amount=round(original_amount*rate, finance.currency_stored_decimals(presentation_currency)));

            ALTER TABLE supply.contract_reconciliations DROP CONSTRAINT ck_contract_reconciliation_amounts;
            ALTER TABLE supply.contract_reconciliations ADD CONSTRAINT ck_contract_reconciliation_amounts CHECK (
                unit_price >= 0 AND gross_amount = round(accepted_quantity * unit_price, finance.currency_stored_decimals(currency))
                AND payable_amount = round(gross_amount + quality_adjustment_amount + other_adjustment_amount, finance.currency_stored_decimals(currency))
                AND payable_amount >= 0);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE supply.contract_reconciliations DROP CONSTRAINT ck_contract_reconciliation_amounts;
            ALTER TABLE supply.contract_reconciliations ADD CONSTRAINT ck_contract_reconciliation_amounts CHECK (
                unit_price >= 0 AND gross_amount = round(accepted_quantity * unit_price, 2)
                AND payable_amount = round(gross_amount + quality_adjustment_amount + other_adjustment_amount, 2)
                AND payable_amount >= 0);

            ALTER TABLE finance.consolidation_currency_translations DROP CONSTRAINT ck_finance_consolidation_translation;
            ALTER TABLE finance.consolidation_currency_translations ADD CONSTRAINT ck_finance_consolidation_translation
                CHECK(rate>0 AND source_currency<>presentation_currency AND rate_effective_date<=transaction_date
                    AND translated_amount=round(original_amount*rate,2));

            DROP FUNCTION finance.currency_stored_decimals(text);
            """);
        migrationBuilder.DropColumn(
            name: "market_profile_version",
            schema: "configuration",
            table: "tenant_regional_settings");

        migrationBuilder.DropColumn(
            name: "secondary_currencies",
            schema: "configuration",
            table: "tenant_regional_settings");
    }
}
