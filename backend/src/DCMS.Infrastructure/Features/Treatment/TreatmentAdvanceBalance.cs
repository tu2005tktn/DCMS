using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

// The unused deposit of a treatment sheet: deposits received, minus their share already taken for lab fees, minus
// the amounts later applied to services or lab fees. Shared by the staff payment screen and the patient's record.
public static class TreatmentAdvanceBalance
{
    public static Task<long> ReadAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct) =>
        db.Database.SqlQuery<long>($"""
            SELECT COALESCE((SELECT sum((item.row->>'AmountVnd')::bigint)
                FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') item(row)
                WHERE a."AuditType" = 'FinanceLegacyArchive' AND a."Target" = 'PAYMENT_RECEIPT'
                  AND item.row->>'Purpose' = 'Advance' AND item.row->>'State' = 'Posted'
                  AND item.row->>'DossierId' = {dossierId.ToString()}), 0)
              - COALESCE((SELECT sum((allocation.row->>'AmountVnd')::bigint)
                  FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') allocation(row)
                  JOIN "AUDIT_LOG" i ON i."AuditType" = 'FinanceLegacyArchive'
                      AND i."Target" = 'FINANCE_INVOICE_LINE'
                  CROSS JOIN LATERAL jsonb_array_elements(i."PayloadJson"->'rows') invoice(row)
                  JOIN "AUDIT_LOG" c ON c."AuditType" = 'FinanceLegacyArchive'
                      AND c."Target" = 'FINANCE_CHARGE'
                  CROSS JOIN LATERAL jsonb_array_elements(c."PayloadJson"->'rows') charge(row)
                  WHERE a."AuditType" = 'FinanceLegacyArchive' AND a."Target" = 'FINANCE_ADVANCE_ALLOCATION'
                    AND invoice.row->>'Id' = allocation.row->>'InvoiceLineId'
                    AND charge.row->>'Id' = invoice.row->>'ChargeId'
                    AND charge.row->>'DossierId' = {dossierId.ToString()}), 0)
              + COALESCE((SELECT sum((entry."PayloadJson"->>'amountVnd')::bigint
                  - COALESCE((SELECT sum((priority.row->>'amountVnd')::bigint)
                      FROM jsonb_array_elements(COALESCE(entry."PayloadJson"->'labPriority', '[]'::jsonb)
                          || COALESCE(entry."PayloadJson"->'labLines', '[]'::jsonb)) priority(row)), 0))
                FROM "AUDIT_LOG" entry WHERE entry."AuditType" = 'FinanceLedger'
                  AND entry."Action" IN ('AdvanceCash', 'AdvanceTransfer')
                  AND entry."Target" = {dossierId.ToString()}), 0)
              - COALESCE((SELECT sum(COALESCE((
                    SELECT sum((line.row->>'amountVnd')::bigint)
                    FROM jsonb_array_elements(COALESCE(entry."PayloadJson"->'lines', '[]'::jsonb)
                        || COALESCE(entry."PayloadJson"->'labLines', '[]'::jsonb)) line(row)), 0))
                  FROM "AUDIT_LOG" entry
                  WHERE entry."AuditType" = 'FinanceLedger'
                    AND entry."Action" = 'AdvanceApplied'
                    AND entry."Target" = {dossierId.ToString()}), 0) AS "Value"
            """).SingleAsync(ct);
}
