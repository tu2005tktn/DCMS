using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DCMS.Infrastructure.Persistence.Migrations
{
    /// Sample treatment plans (TREATMENT_TEMPLATE) become generic: their rows no longer keep a date, teeth,
    /// dentist or assistant. Those are chosen on the patient's sheet after the sample is applied.
    public partial class SampleItemPlanGenericRows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "TREATMENT_TEMPLATE" SET "Items" = COALESCE((
                    SELECT jsonb_agg(item - 'Date' - 'TeethJson' - 'DentistId' - 'DentistName' - 'AssistantId' - 'AssistantName' ORDER BY ord)
                    FROM jsonb_array_elements("Items") WITH ORDINALITY AS rows(item, ord)), '[]'::jsonb)
                WHERE jsonb_array_length("Items") > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The removed values cannot be restored; rows get the empty tooth list the older model requires.
            migrationBuilder.Sql("""
                UPDATE "TREATMENT_TEMPLATE" SET "Items" = COALESCE((
                    SELECT jsonb_agg(item || '{"TeethJson":"[]"}'::jsonb ORDER BY ord)
                    FROM jsonb_array_elements("Items") WITH ORDINALITY AS rows(item, ord)), '[]'::jsonb)
                WHERE jsonb_array_length("Items") > 0;
                """);
        }
    }
}
