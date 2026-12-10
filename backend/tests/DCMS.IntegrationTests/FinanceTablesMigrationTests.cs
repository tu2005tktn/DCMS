using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Finance;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DCMS.IntegrationTests;

// docs/specs/CARE-LAB-FINANCE-STORAGE.vi.md: the AddPaymentTables migration moves the finance rows that lived in
// AUDIT_LOG (and the archived payments of the tables removed in 11/2026) into PAYMENT, PAYMENT_ALLOCATION, PAYOS_ORDER
// and PAYOS_ORDER_LINE, and its Down rebuilds the AUDIT_LOG rows.
public sealed class FinanceTablesMigrationTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private const string Previous = "20261126075107_CareTaskOptionalPatient";
    private static readonly DateTimeOffset T0 = new(2030, 1, 5, 3, 0, 0, TimeSpan.Zero);

    private sealed record Seeded(int BranchId, int PatientId, Guid Dossier, Guid Cancelled, Guid A1, Guid A2, Guid Lab,
        int Actor, int Actor2, Guid Cash, Guid Settle1, Guid Settle2, Guid AdvanceCash, Guid Applied, Guid Forfeit,
        Guid Order1, Guid Order2, Guid CancelKey, Guid DeletedLab, Guid LegacyPayment, Guid LegacyDeposit);

    [Fact]
    public async Task FinanceRowsMoveToPaymentTablesWithTheSameFiguresAndComeBackOnDown()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
        var s = await SeedEntitiesAsync(db);
        var migrator = db.GetService<IMigrator>();
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(Previous);
        await SeedOldRowsAsync(db, s);

        await db.Database.MigrateAsync();
        await AssertMovedAsync(db, s);

        // Down rebuilds the rows the old code read; Up again must pass its own verification a second time.
        await migrator.MigrateAsync(Previous);
        Assert.Equal(7, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"AuditType\" = 'FinanceLedger'"));
        Assert.Equal(2, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"AuditType\" = 'FinancePayOsOrder'"));
        Assert.Equal(1, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"AuditType\" = 'FinancePayOsCancelled'"));
        Assert.Equal(0, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = current_schema() AND table_name IN ('PAYMENT','PAYMENT_ALLOCATION','PAYOS_ORDER','PAYOS_ORDER_LINE')"));
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        var paid = await PaymentLedger.PaidByActivityAsync(db, [s.Dossier], default);
        Assert.Equal((480000L, 470000L), (paid[s.A1], paid[s.A2]));
        Assert.Equal(170000L, (await PaymentLedger.PaidByLabOrderAsync(db, [s.Dossier], default))[s.Lab]);
        Assert.Equal(890000L, await PaymentLedger.AdvanceBalanceAsync(db, s.Dossier, default));
        Assert.Equal(1, await db.TreatmentReceipts.CountAsync(x => x.RequestKey == s.CancelKey));
    }

    [Fact]
    public async Task ALedgerRowOfAnUnknownDossierStopsTheMigrationWithoutChangingAnything()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Previous);
        var orphan = Guid.NewGuid();
        try
        {
            await Exec(db, $"""
                INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "At", "Target", "PayloadJson")
                VALUES ({orphan}, 'FinanceLedger', 'AdvanceCash', {T0}, {Guid.NewGuid().ToString()}, {"{\"amountVnd\":1000}"}::jsonb)
                """);
            var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.MigrateAsync());
            Assert.Contains("not an existing treatment dossier", error.ToString());
            Assert.Equal(1, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"StorageId\" = {orphan}"));
            Assert.Equal(0, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'PAYMENT'"));
        }
        finally
        {
            await Exec(db, $"DELETE FROM \"AUDIT_LOG\" WHERE \"StorageId\" = {orphan}");
            await db.Database.MigrateAsync();
        }
    }

    private static async Task<Seeded> SeedEntitiesAsync(DcmsDbContext db)
    {
        var actors = await db.Database.SqlQuery<int>($"SELECT \"Id\" AS \"Value\" FROM \"USER_ACCOUNT\" ORDER BY \"Id\" LIMIT 2").ToListAsync();
        var branch = new SchedulingBranch { Name = "SYNTHETIC finance move " + Guid.NewGuid().ToString("N") };
        var patient = new PatientProfile { PatientCode = "FIN-" + Guid.NewGuid().ToString("N"), FullName = "SYNTHETIC finance patient",
            CreatedAt = T0, UpdatedAt = T0 };
        db.AddRange(branch, patient);
        await db.SaveChangesAsync();
        TreatmentDossier Dossier() => new() { PatientId = patient.Id, BranchId = branch.Id, DentistId = 1,
            Code = "FIN-" + Guid.NewGuid().ToString("N"), StartedOn = new DateOnly(2030, 1, 1), CreatedAt = T0, UpdatedAt = T0 };
        var dossier = Dossier();
        var cancelled = Dossier();
        ClinicalActivity Activity() => new() { DossierId = dossier.Id, ServiceId = 1, Unit = "răng", Quantity = 1, PerformedAt = T0,
            PerformerId = 1, Outcome = "SYNTHETIC", PriceSnapshotVnd = 1000000, CreatedAt = T0 };
        var a1 = Activity();
        var a2 = Activity();
        var lab = new LabOrder { ActivityId = a1.Id, OrderedOn = new DateOnly(2030, 1, 5), DentistId = 1, WorkName = "SYNTHETIC crown",
            Quantity = 1, TotalFeeVnd = 400000 };
        db.AddRange(dossier, cancelled, a1, a2, lab);
        await db.SaveChangesAsync();
        return new Seeded(branch.Id, patient.Id, dossier.Id, cancelled.Id, a1.Id, a2.Id, lab.Id, actors[0], actors[1],
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    }

    // The AUDIT_LOG rows exactly as the payment endpoints wrote them before the move.
    private static async Task SeedOldRowsAsync(DcmsDbContext db, Seeded s)
    {
        async Task Row(Guid id, string type, string? action, int? actor, DateTimeOffset at, string target, object payload) =>
            await Exec(db, $"""
                INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
                VALUES ({id}, {type}, {action}, {actor}, {at}, {s.PatientId}, {s.BranchId}, {target}, {JsonSerializer.Serialize(payload)}::jsonb)
                """);
        var d = s.Dossier.ToString();
        object Line(Guid activity, long amount) => new { activityId = activity, amountVnd = amount };
        object LabLine(Guid lab, long amount) => new { labOrderId = lab, amountVnd = amount };

        // A cash payment of 500,000 on A1, of which 120,000 went to A1's lab order first (30% rule).
        await Row(s.Cash, "FinanceLedger", "TreatmentCashPayment", s.Actor, T0, d, new { kind = "TreatmentCashPayment", method = "Cash",
            paidOn = "2030-01-05", lines = new[] { Line(s.A1, 500000) }, labPriority = new[] { LabLine(s.Lab, 120000) }, labLines = Array.Empty<object>() });
        // A PayOS order for A2 (and a lab order deleted since), settled twice by the webhook and the worker.
        await Row(s.Order1, "FinancePayOsOrder", "Treatment", s.Actor, T0.AddMinutes(1), d, new { id = s.Order1, purpose = "Treatment",
            actorId = s.Actor, orderCode = 9_000_000_001L, amountVnd = 205000, paymentLinkId = "link-1", qrCode = "qr", bankBin = "970",
            accountNumber = "123", accountName = "SYNTHETIC", expiresAt = T0.AddMinutes(31),
            lines = new[] { Line(s.A2, 200000) }, labLines = new[] { LabLine(s.DeletedLab, 5000) } });
        foreach (var (id, at) in new[] { (s.Settle1, T0.AddMinutes(2)), (s.Settle2, T0.AddMinutes(3)) })
            await Row(id, "FinanceLedger", "TreatmentTransferPayment", s.Actor, at, d, new { kind = "TreatmentTransferPayment",
                method = "Transfer", orderId = s.Order1, lines = new[] { Line(s.A2, 200000) }, labLines = Array.Empty<object>() });
        // A deposit QR order cancelled twice (cancel was not idempotent): the first cancel wins.
        await Row(s.Order2, "FinancePayOsOrder", "Advance", s.Actor, T0.AddMinutes(4), d, new { id = s.Order2, purpose = "Advance",
            actorId = s.Actor, orderCode = 9_000_000_002L, amountVnd = 300000, paymentLinkId = "link-2", qrCode = "qr", bankBin = "970",
            accountNumber = "123", accountName = "SYNTHETIC", expiresAt = T0.AddMinutes(34), lines = Array.Empty<object>(), labLines = Array.Empty<object>() });
        await Row(Guid.NewGuid(), "FinancePayOsCancelled", "Advance", s.Actor2, T0.AddMinutes(5), d, new { orderId = s.Order2, purpose = "Advance" });
        await Row(Guid.NewGuid(), "FinancePayOsCancelled", "Advance", s.Actor, T0.AddMinutes(6), d, new { orderId = s.Order2, purpose = "Advance" });
        // A 1,000,000 deposit, 50,000 of it taken for the lab fee; 100,000 applied later; the rest forfeited.
        await Row(s.AdvanceCash, "FinanceLedger", "AdvanceCash", s.Actor, T0.AddMinutes(7), d, new { kind = "AdvanceCash", method = "Cash",
            amountVnd = 1000000, labLines = new[] { LabLine(s.Lab, 50000) } });
        await Row(s.Applied, "FinanceLedger", "AdvanceApplied", s.Actor, T0.AddMinutes(8), d, new { kind = "AdvanceApplied",
            lines = new[] { Line(s.A1, 100000) }, labLines = Array.Empty<object>() });
        await Row(s.Forfeit, "FinanceLedger", "AdvanceForfeited", s.Actor, T0.AddMinutes(9), d, new { kind = "AdvanceForfeited",
            amountVnd = 850000, reason = "SYNTHETIC không đến", expectedVersion = 3 });
        await Row(s.CancelKey, "FinanceLedger", "DossierCancelled", s.Actor, T0.AddMinutes(10), s.Cancelled.ToString(),
            new { kind = "DossierCancelled", reason = "SYNTHETIC hủy", expectedVersion = 2 });

        // The cold archive of the finance tables removed in 11/2026.
        async Task Archive(string table, params object[] rows) => await Exec(db, $"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "At", "Target", "PayloadJson")
            VALUES ({Guid.NewGuid()}, 'FinanceLegacyArchive', {T0.AddDays(-30)}, {table}, {JsonSerializer.Serialize(new { table, rows })}::jsonb)
            """);
        await Archive("TREATMENT_DOSSIER_PAYMENT", new { Id = s.LegacyPayment, DossierId = s.Dossier, PatientId = s.PatientId,
            BranchId = s.BranchId, PaidOn = "2029-12-01", Method = "BankTransfer", TotalVnd = 70000, CreatedBy = s.Actor });
        await Archive("TREATMENT_DOSSIER_PAYMENT_LINE", new { PaymentId = s.LegacyPayment, ActivityId = s.A2, AmountVnd = 70000 });
        await Archive("PAYMENT_RECEIPT",
            new { Id = s.LegacyDeposit, PatientId = s.PatientId, BranchId = s.BranchId, State = "Posted", Purpose = "Advance",
                Method = "Cash", AmountVnd = 40000, CreatedAt = "2029-12-02T02:00:00Z", ConfirmedAt = "2029-12-02T03:00:00Z" },
            new { Id = Guid.NewGuid(), DossierId = s.Dossier, PatientId = s.PatientId, BranchId = s.BranchId, State = "Draft",
                Purpose = "Charge", Method = "Cash", AmountVnd = 99999, CreatedAt = "2029-12-03T02:00:00Z" });
        await Archive("FINANCE_ADVANCE", new { DossierId = s.Dossier, PaymentId = s.LegacyDeposit });
        await Archive("BRANCH_RECEIPT_SEQUENCE", new { BranchId = s.BranchId, NextNumber = 8 });
    }

    private static async Task AssertMovedAsync(DcmsDbContext db, Seeded s)
    {
        db.ChangeTracker.Clear();
        Assert.Equal(0, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"AuditType\" IN ('FinanceLedger','FinancePayOsOrder','FinancePayOsCancelled')"));
        Assert.Equal(5, await Count(db, $"SELECT count(*)::int AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"AuditType\" = 'FinanceLegacyArchive'"));

        // The same figures the old readers computed from the JSON.
        var paid = await PaymentLedger.PaidByActivityAsync(db, [s.Dossier], default);
        Assert.Equal(480000L, paid[s.A1]);                  // 380,000 cash + 100,000 applied deposit
        Assert.Equal(470000L, paid[s.A2]);                  // 2 x 200,000 PayOS + 70,000 legacy payment
        Assert.Equal(170000L, (await PaymentLedger.PaidByLabOrderAsync(db, [s.Dossier], default))[s.Lab]);
        Assert.Equal(890000L, await PaymentLedger.AdvanceBalanceAsync(db, s.Dossier, default)); // 950,000 + 40,000 legacy - 100,000

        var payments = await db.Payments.AsNoTracking().Include(x => x.Allocations).Where(x => x.DossierId == s.Dossier).ToDictionaryAsync(x => x.Id);
        Assert.Equal(8, payments.Count);
        var cash = payments[s.Cash];
        Assert.Equal((PaymentKinds.TreatmentPayment, PaymentMethods.Cash, 500000L, s.Cash, new DateOnly(2030, 1, 5), 8L),
            (cash.Kind, cash.Method, cash.AmountVnd, cash.RequestKey!.Value, cash.PaidOn, cash.ReceiptNo!.Value));
        Assert.Equal(380000L, cash.Allocations.Single(x => x.ActivityId == s.A1).AmountVnd);
        Assert.Equal(120000L, cash.Allocations.Single(x => x.LabOrderId == s.Lab).AmountVnd);
        Assert.Equal((s.Order1, (Guid?)null, 9L), (payments[s.Settle1].PayOsOrderId!.Value, payments[s.Settle1].RequestKey, payments[s.Settle1].ReceiptNo!.Value));
        Assert.Null(payments[s.Settle2].PayOsOrderId);
        Assert.Contains(s.Order1.ToString(), payments[s.Settle2].Note);
        Assert.Equal((PaymentKinds.AdvanceReceived, 1000000L, 11L), (payments[s.AdvanceCash].Kind, payments[s.AdvanceCash].AmountVnd, payments[s.AdvanceCash].ReceiptNo!.Value));
        Assert.Equal((PaymentKinds.AdvanceApplied, (string?)null, (long?)null), (payments[s.Applied].Kind, payments[s.Applied].Method, payments[s.Applied].ReceiptNo));
        Assert.Equal((PaymentKinds.AdvanceForfeited, 850000L, "SYNTHETIC không đến", 3), (payments[s.Forfeit].Kind, payments[s.Forfeit].AmountVnd, payments[s.Forfeit].Note, payments[s.Forfeit].ExpectedVersion!.Value));
        Assert.Empty(payments[s.Forfeit].Allocations);
        Assert.Equal((PaymentSources.Legacy, "TREATMENT_DOSSIER_PAYMENT", PaymentMethods.Transfer, new DateOnly(2029, 12, 1)),
            (payments[s.LegacyPayment].Source, payments[s.LegacyPayment].LegacyTable, payments[s.LegacyPayment].Method, payments[s.LegacyPayment].PaidOn));
        Assert.Equal((PaymentKinds.AdvanceReceived, "PAYMENT_RECEIPT", 40000L), (payments[s.LegacyDeposit].Kind, payments[s.LegacyDeposit].LegacyTable, payments[s.LegacyDeposit].AmountVnd));
        Assert.Equal(11L, await db.Database.SqlQuery<long>($"SELECT \"LastPaymentReceiptNo\" AS \"Value\" FROM \"SCHEDULING_BRANCH\" WHERE \"Id\" = {s.BranchId}").SingleAsync());

        var orders = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines).Where(x => x.DossierId == s.Dossier).ToDictionaryAsync(x => x.Id);
        Assert.Equal((9_000_000_001L, 205000L, "link-1", (DateTimeOffset?)null), (orders[s.Order1].OrderCode, orders[s.Order1].AmountVnd, orders[s.Order1].PaymentLinkId, orders[s.Order1].CancelledAt));
        Assert.Equal(200000L, orders[s.Order1].Lines.Single(x => x.ActivityId == s.A2).AmountVnd);
        Assert.Equal(5000L, orders[s.Order1].Lines.Single(x => x.LabOrderId == s.DeletedLab).AmountVnd);
        Assert.Equal((T0.AddMinutes(5), s.Actor2), (orders[s.Order2].CancelledAt!.Value, orders[s.Order2].CancelledBy!.Value));

        var receipt = await db.TreatmentReceipts.AsNoTracking().SingleAsync(x => x.RequestKey == s.CancelKey);
        Assert.Equal(("PaymentCancelDossier", s.Cancelled), (receipt.Command, receipt.DossierId));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("2\nSYNTHETIC hủy"))), receipt.Fingerprint);
    }

    private static Task<int> Exec(DcmsDbContext db, FormattableString sql) => db.Database.ExecuteSqlInterpolatedAsync(sql);

    private static async Task<int> Count(DcmsDbContext db, FormattableString sql) =>
        (await db.Database.SqlQuery<int>(sql).ToListAsync()).Single();
}
