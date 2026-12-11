using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Accounts;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Persistence;

// Treatment payments, deposits and PayOS QR orders. See docs/specs/CARE-LAB-FINANCE-STORAGE.vi.md.
internal static class FinanceModel
{
    // Last receipt number issued in a branch; see PaymentLedger.NextReceiptNoAsync.
    public const string ReceiptCounter = "LastPaymentReceiptNo";

    public static void Configure(ModelBuilder model)
    {
        model.Entity<SchedulingBranch>(b =>
        {
            b.Property<long>(ReceiptCounter).HasDefaultValue(0L);
            b.ToTable(t => t.HasCheckConstraint("CK_BRANCH_RECEIPT_COUNTER", $"\"{ReceiptCounter}\" >= 0"));
        });

        model.Entity<PayOsOrder>(b =>
        {
            b.ToTable("PAYOS_ORDER", t =>
            {
                t.HasCheckConstraint("CK_PAYOS_ORDER_PURPOSE", "\"Purpose\" IN ('Treatment','Advance')");
                t.HasCheckConstraint("CK_PAYOS_ORDER_AMOUNT", "\"AmountVnd\" > 0");
                t.HasCheckConstraint("CK_PAYOS_ORDER_CANCEL", "(\"CancelledAt\" IS NULL) = (\"CancelledBy\" IS NULL)");
            });
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Purpose).HasMaxLength(16);
            b.Property(x => x.PaymentLinkId).HasMaxLength(100);
            b.Property(x => x.BankBin).HasMaxLength(12);
            b.Property(x => x.AccountNumber).HasMaxLength(40);
            b.Property(x => x.AccountName).HasMaxLength(160);
            b.HasIndex(x => x.OrderCode).IsUnique().HasDatabaseName("UX_PAYOS_ORDER_OrderCode");
            b.HasIndex(x => new { x.DossierId, x.Purpose, x.CreatedAt });
            b.HasIndex(x => x.CreatedAt);
            b.HasOne<TreatmentDossier>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PatientProfile>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SchedulingBranch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CancelledBy).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<PayOsOrderLine>(b =>
        {
            b.ToTable("PAYOS_ORDER_LINE", t =>
            {
                t.HasCheckConstraint("CK_PAYOS_ORDER_LINE_AMOUNT", "\"AmountVnd\" > 0");
                t.HasCheckConstraint("CK_PAYOS_ORDER_LINE_TARGET", "(\"ActivityId\" IS NULL) <> (\"LabOrderId\" IS NULL)");
            });
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.OrderId, x.ActivityId }).IsUnique().HasFilter("\"ActivityId\" IS NOT NULL");
            b.HasIndex(x => new { x.OrderId, x.LabOrderId }).IsUnique().HasFilter("\"LabOrderId\" IS NOT NULL");
            b.HasOne<ClinicalActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Payment>(b =>
        {
            b.ToTable("PAYMENT", t =>
            {
                t.HasCheckConstraint("CK_PAYMENT_KIND",
                    "\"Kind\" IN ('TreatmentPayment','AdvanceReceived','AdvanceApplied','AdvanceForfeited')");
                t.HasCheckConstraint("CK_PAYMENT_AMOUNT", "\"AmountVnd\" > 0");
                t.HasCheckConstraint("CK_PAYMENT_METHOD",
                    "(\"Kind\" IN ('TreatmentPayment','AdvanceReceived') AND \"Method\" IN ('Cash','Transfer')) OR " +
                    "(\"Kind\" IN ('AdvanceApplied','AdvanceForfeited') AND \"Method\" IS NULL)");
                t.HasCheckConstraint("CK_PAYMENT_PAYOS", "\"PayOsOrderId\" IS NULL OR \"Method\" = 'Transfer'");
                t.HasCheckConstraint("CK_PAYMENT_FORFEIT",
                    "\"Kind\" <> 'AdvanceForfeited' OR (\"Note\" IS NOT NULL AND \"ExpectedVersion\" IS NOT NULL)");
                t.HasCheckConstraint("CK_PAYMENT_RECEIPT_NO",
                    "\"ReceiptNo\" IS NULL OR (\"ReceiptNo\" > 0 AND \"Kind\" IN ('TreatmentPayment','AdvanceReceived'))");
                t.HasCheckConstraint("CK_PAYMENT_SOURCE",
                    "(\"Source\" = 'App' AND \"LegacyTable\" IS NULL) OR (\"Source\" = 'Legacy' AND \"LegacyTable\" IS NOT NULL)");
            });
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Kind).HasMaxLength(24);
            b.Property(x => x.Method).HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(1000);
            b.Property(x => x.Source).HasMaxLength(8).HasDefaultValue(PaymentSources.App);
            b.Property(x => x.LegacyTable).HasMaxLength(40);
            b.HasIndex(x => x.RequestKey).IsUnique().HasFilter("\"RequestKey\" IS NOT NULL")
                .HasDatabaseName("UX_PAYMENT_RequestKey");
            b.HasIndex(x => x.PayOsOrderId).IsUnique().HasFilter("\"PayOsOrderId\" IS NOT NULL")
                .HasDatabaseName("UX_PAYMENT_PayOsOrderId");
            b.HasIndex(x => new { x.BranchId, x.ReceiptNo }).IsUnique().HasFilter("\"ReceiptNo\" IS NOT NULL")
                .HasDatabaseName("UX_PAYMENT_Branch_ReceiptNo");
            b.HasIndex(x => new { x.DossierId, x.RecordedAt });
            b.HasIndex(x => new { x.BranchId, x.RecordedAt });
            b.HasOne<TreatmentDossier>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PatientProfile>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SchedulingBranch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PayOsOrder>().WithMany().HasForeignKey(x => x.PayOsOrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Allocations).WithOne().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<PaymentAllocation>(b =>
        {
            b.ToTable("PAYMENT_ALLOCATION", t =>
            {
                t.HasCheckConstraint("CK_PAYMENT_ALLOCATION_AMOUNT", "\"AmountVnd\" > 0");
                t.HasCheckConstraint("CK_PAYMENT_ALLOCATION_TARGET", "(\"ActivityId\" IS NULL) <> (\"LabOrderId\" IS NULL)");
            });
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.PaymentId, x.ActivityId }).IsUnique().HasFilter("\"ActivityId\" IS NOT NULL");
            b.HasIndex(x => new { x.PaymentId, x.LabOrderId }).IsUnique().HasFilter("\"LabOrderId\" IS NOT NULL");
            b.HasIndex(x => x.ActivityId);
            b.HasIndex(x => x.LabOrderId);
            b.HasOne<ClinicalActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Restrict);
            // A lab order the patient has paid for cannot be deleted.
            b.HasOne<LabOrder>().WithMany().HasForeignKey(x => x.LabOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        // Electronic invoice of a receipted payment (SePay); see docs/specs/E-INVOICE-SEPAY.vi.md.
        model.Entity<EInvoice>(b =>
        {
            b.ToTable("E_INVOICE", t =>
            {
                t.HasCheckConstraint("CK_E_INVOICE_STATUS", "\"Status\" IN ('Pending','Issued','Failed','Unknown')");
                t.HasCheckConstraint("CK_E_INVOICE_ATTEMPT", "\"Attempt\" > 0");
                t.HasCheckConstraint("CK_E_INVOICE_AMOUNT", "\"AmountVnd\" > 0");
            });
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Status).HasMaxLength(16);
            b.Property(x => x.ReferenceCode).HasMaxLength(64);
            b.Property(x => x.TemplateCode).HasMaxLength(16);
            b.Property(x => x.InvoiceSeries).HasMaxLength(16);
            b.Property(x => x.InvoiceNumber).HasMaxLength(32);
            b.Property(x => x.BuyerName).HasMaxLength(EInvoiceRules.BuyerNameMaxLength);
            b.Property(x => x.BuyerLegalName).HasMaxLength(EInvoiceRules.BuyerLegalNameMaxLength);
            b.Property(x => x.BuyerTaxCode).HasMaxLength(14);
            b.Property(x => x.BuyerAddress).HasMaxLength(EInvoiceRules.BuyerAddressMaxLength);
            b.Property(x => x.BuyerEmail).HasMaxLength(EInvoiceRules.BuyerEmailMaxLength);
            b.Property(x => x.Message).HasMaxLength(EInvoiceRules.MessageMaxLength);
            b.HasIndex(x => x.PaymentId).IsUnique().HasDatabaseName("UX_E_INVOICE_PaymentId");
            b.HasIndex(x => x.ReferenceCode).IsUnique().HasDatabaseName("UX_E_INVOICE_ReferenceCode");
            b.HasIndex(x => x.DossierId);
            b.HasIndex(x => new { x.Status, x.CheckedAt });
            b.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<TreatmentDossier>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SchedulingBranch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RequestedBy).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
