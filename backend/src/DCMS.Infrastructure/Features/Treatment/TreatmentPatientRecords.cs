using System.Text.Json;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

public sealed record PatientDossierPayments(OwnTreatmentPaymentItem[] Items, long AdvanceBalanceVnd);

// What a patient may read about work and money on treatment sheets, shared by their own record and by the record a
// family member was granted. The caller must pass only dossiers the reader is allowed to see.
public static class TreatmentPatientRecords
{
    public static PerformedTreatmentItem[] Performed(TreatmentDossier dossier, IEnumerable<ClinicalActivity> activities) =>
        activities.Where(activity => activity.DossierId == dossier.Id).Select(activity =>
            new PerformedTreatmentItem(activity.Id, activity.PerformedAt,
                activity.ServiceNameSnapshot ?? dossier.Items.FirstOrDefault(item => item.Id == activity.ItemId)?.ServiceName ?? "Dịch vụ điều trị",
                activity.Region, activity.Quantity, activity.Unit,
                string.IsNullOrWhiteSpace(activity.Outcome) ? null : activity.Outcome)).ToArray();

    // Only dossiers with money received from the patient have an entry.
    public static async Task<IReadOnlyDictionary<Guid, PatientDossierPayments>> PaymentsAsync(DcmsDbContext db,
        IReadOnlyList<TreatmentDossier> dossiers, CancellationToken ct)
    {
        if (dossiers.Count == 0) return new Dictionary<Guid, PatientDossierPayments>();
        var dossierIds = dossiers.Select(x => x.Id).ToArray();
        var patientIds = dossiers.Select(x => x.PatientId).Distinct().ToArray();
        // Legacy finance rows are archived before the compact-schema migration drops their tables.
        var archived = await db.Database.SqlQuery<string>($"""
            SELECT jsonb_build_object('source', a."Target", 'row', item.row)::text AS "Value"
            FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') AS item(row)
            WHERE a."AuditType" = 'FinanceLegacyArchive'
              AND a."Target" IN ('TREATMENT_DOSSIER_PAYMENT', 'PAYMENT_RECEIPT')
              AND (item.row->>'PatientId')::integer = ANY({patientIds})
              AND (item.row->>'DossierId')::uuid = ANY({dossierIds})
            """).ToArrayAsync(ct);
        var payments = new List<(Guid DossierId, OwnTreatmentPaymentItem Item)>();
        foreach (var snapshot in archived)
        {
            using var document = JsonDocument.Parse(snapshot);
            var root = document.RootElement;
            var source = root.GetProperty("source").GetString();
            var row = root.GetProperty("row");
            var dossierValue = row.GetProperty("DossierId");
            if (dossierValue.ValueKind == JsonValueKind.Null) continue;
            var dossierId = dossierValue.GetGuid();
            var patientId = row.GetProperty("PatientId").GetInt32();
            if (!dossierIds.Contains(dossierId) || !patientIds.Contains(patientId)) continue;
            if (source == "PAYMENT_RECEIPT" && row.GetProperty("State").GetString() != "Posted") continue;
            var date = source == "PAYMENT_RECEIPT"
                ? DateOnly.FromDateTime((row.TryGetProperty("ConfirmedAt", out var confirmed) && confirmed.ValueKind != JsonValueKind.Null
                    ? confirmed : row.GetProperty("CreatedAt")).GetDateTimeOffset().UtcDateTime)
                : DateOnly.Parse(row.GetProperty("PaidOn").GetString()!);
            payments.Add((dossierId, new OwnTreatmentPaymentItem(row.GetProperty("Id").GetGuid(), date,
                row.GetProperty("Method").GetString() ?? "", row.GetProperty(source == "PAYMENT_RECEIPT" ? "AmountVnd" : "TotalVnd").GetInt64(),
                source == "PAYMENT_RECEIPT" ? "PaymentReceipt" : "DossierPayment")));
        }
        // Current payments are FinanceLedger rows. Only money received from the patient is listed:
        // AdvanceApplied moves an earlier deposit and a pending PayOS order has no ledger row yet.
        var dossierTargets = dossierIds.Select(x => x.ToString()).ToArray();
        var ledger = await db.Database.SqlQuery<string>($"""
            SELECT jsonb_build_object('id', a."StorageId", 'action', a."Action", 'at', a."At", 'dossierId', a."Target",
                'patientId', a."PatientId", 'branchId', a."BranchId", 'payload', a."PayloadJson")::text AS "Value"
            FROM "AUDIT_LOG" a
            WHERE a."AuditType" = 'FinanceLedger'
              AND a."Action" IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceCash', 'AdvanceTransfer')
              AND a."Target" = ANY({dossierTargets})
              AND a."PatientId" = ANY({patientIds})
            ORDER BY a."At" DESC
            """).ToArrayAsync(ct);
        var dossierById = dossiers.ToDictionary(x => x.Id);
        foreach (var snapshot in ledger)
        {
            using var document = JsonDocument.Parse(snapshot);
            var row = document.RootElement;
            var dossier = dossierById[Guid.Parse(row.GetProperty("dossierId").GetString()!)];
            if (row.GetProperty("patientId").GetInt32() != dossier.PatientId
                || row.GetProperty("branchId").GetInt32() != dossier.BranchId) continue;
            var payment = LedgerPayment(row.GetProperty("id").GetGuid(), row.GetProperty("action").GetString()!,
                row.GetProperty("at").GetDateTimeOffset(), row.GetProperty("payload"));
            if (payment.TotalVnd > 0) payments.Add((dossier.Id, payment));
        }
        var result = new Dictionary<Guid, PatientDossierPayments>();
        foreach (var group in payments.GroupBy(x => x.DossierId))
        {
            // The part of the deposits not used yet, so the patient's total does not count it as already paid.
            var balance = Math.Max(0, await TreatmentAdvanceBalance.ReadAsync(db, group.Key, ct));
            result[group.Key] = new(group.Select(x => x.Item).OrderByDescending(x => x.PaidOn).ToArray(), balance);
        }
        return result;
    }

    private static OwnTreatmentPaymentItem LedgerPayment(Guid id, string action, DateTimeOffset at, JsonElement payload)
    {
        var advance = action is "AdvanceCash" or "AdvanceTransfer";
        // A deposit is its whole amount (labLines are a share of it); a payment is its service lines plus its lab lines.
        var total = advance ? payload.GetProperty("amountVnd").GetInt64()
            : new[] { "lines", "labLines" }.Sum(name =>
                payload.TryGetProperty(name, out var lines) && lines.ValueKind == JsonValueKind.Array
                    ? lines.EnumerateArray().Sum(line => line.GetProperty("amountVnd").GetInt64()) : 0L);
        var paidOn = payload.TryGetProperty("paidOn", out var entered) && DateOnly.TryParse(entered.GetString(), out var date)
            ? date : DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(at, "Asia/Ho_Chi_Minh").DateTime);
        var transfer = action is "TreatmentTransferPayment" or "AdvanceTransfer";
        return new(id, paidOn, transfer ? "Transfer" : "Cash", total, advance ? "Advance" : "TreatmentPayment");
    }
}
