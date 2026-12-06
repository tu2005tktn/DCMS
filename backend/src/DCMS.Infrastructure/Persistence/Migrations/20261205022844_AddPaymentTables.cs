using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DCMS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "LastPaymentReceiptNo",
                table: "SCHEDULING_BRANCH",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "PAYOS_ORDER",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DossierId = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<int>(type: "integer", nullable: false),
                    BranchId = table.Column<int>(type: "integer", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<int>(type: "integer", nullable: false),
                    OrderCode = table.Column<long>(type: "bigint", nullable: false),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    PaymentLinkId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    QrCode = table.Column<string>(type: "text", nullable: false),
                    BankBin = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    AccountNumber = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AccountName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PAYOS_ORDER", x => x.Id);
                    table.CheckConstraint("CK_PAYOS_ORDER_AMOUNT", "\"AmountVnd\" > 0");
                    table.CheckConstraint("CK_PAYOS_ORDER_CANCEL", "(\"CancelledAt\" IS NULL) = (\"CancelledBy\" IS NULL)");
                    table.CheckConstraint("CK_PAYOS_ORDER_PURPOSE", "\"Purpose\" IN ('Treatment','Advance')");
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_PATIENT_PROFILE_PatientId",
                        column: x => x.PatientId,
                        principalTable: "PATIENT_PROFILE",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_SCHEDULING_BRANCH_BranchId",
                        column: x => x.BranchId,
                        principalTable: "SCHEDULING_BRANCH",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_TREATMENT_DOSSIER_DossierId",
                        column: x => x.DossierId,
                        principalTable: "TREATMENT_DOSSIER",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_USER_ACCOUNT_ActorId",
                        column: x => x.ActorId,
                        principalTable: "USER_ACCOUNT",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_USER_ACCOUNT_CancelledBy",
                        column: x => x.CancelledBy,
                        principalTable: "USER_ACCOUNT",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PAYMENT",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestKey = table.Column<Guid>(type: "uuid", nullable: true),
                    DossierId = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<int>(type: "integer", nullable: false),
                    BranchId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActorId = table.Column<int>(type: "integer", nullable: true),
                    PayOsOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReceiptNo = table.Column<long>(type: "bigint", nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ExpectedVersion = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "App"),
                    LegacyTable = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PAYMENT", x => x.Id);
                    table.CheckConstraint("CK_PAYMENT_AMOUNT", "\"AmountVnd\" > 0");
                    table.CheckConstraint("CK_PAYMENT_FORFEIT", "\"Kind\" <> 'AdvanceForfeited' OR (\"Note\" IS NOT NULL AND \"ExpectedVersion\" IS NOT NULL)");
                    table.CheckConstraint("CK_PAYMENT_KIND", "\"Kind\" IN ('TreatmentPayment','AdvanceReceived','AdvanceApplied','AdvanceForfeited')");
                    table.CheckConstraint("CK_PAYMENT_METHOD", "(\"Kind\" IN ('TreatmentPayment','AdvanceReceived') AND \"Method\" IN ('Cash','Transfer')) OR (\"Kind\" IN ('AdvanceApplied','AdvanceForfeited') AND \"Method\" IS NULL)");
                    table.CheckConstraint("CK_PAYMENT_PAYOS", "\"PayOsOrderId\" IS NULL OR \"Method\" = 'Transfer'");
                    table.CheckConstraint("CK_PAYMENT_RECEIPT_NO", "\"ReceiptNo\" IS NULL OR (\"ReceiptNo\" > 0 AND \"Kind\" IN ('TreatmentPayment','AdvanceReceived'))");
                    table.CheckConstraint("CK_PAYMENT_SOURCE", "(\"Source\" = 'App' AND \"LegacyTable\" IS NULL) OR (\"Source\" = 'Legacy' AND \"LegacyTable\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_PAYMENT_PATIENT_PROFILE_PatientId",
                        column: x => x.PatientId,
                        principalTable: "PATIENT_PROFILE",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYMENT_PAYOS_ORDER_PayOsOrderId",
                        column: x => x.PayOsOrderId,
                        principalTable: "PAYOS_ORDER",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYMENT_SCHEDULING_BRANCH_BranchId",
                        column: x => x.BranchId,
                        principalTable: "SCHEDULING_BRANCH",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYMENT_TREATMENT_DOSSIER_DossierId",
                        column: x => x.DossierId,
                        principalTable: "TREATMENT_DOSSIER",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYMENT_USER_ACCOUNT_ActorId",
                        column: x => x.ActorId,
                        principalTable: "USER_ACCOUNT",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PAYOS_ORDER_LINE",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActivityId = table.Column<Guid>(type: "uuid", nullable: true),
                    LabOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PAYOS_ORDER_LINE", x => x.Id);
                    table.CheckConstraint("CK_PAYOS_ORDER_LINE_AMOUNT", "\"AmountVnd\" > 0");
                    table.CheckConstraint("CK_PAYOS_ORDER_LINE_TARGET", "(\"ActivityId\" IS NULL) <> (\"LabOrderId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_LINE_CLINICAL_ACTIVITY_ActivityId",
                        column: x => x.ActivityId,
                        principalTable: "CLINICAL_ACTIVITY",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYOS_ORDER_LINE_PAYOS_ORDER_OrderId",
                        column: x => x.OrderId,
                        principalTable: "PAYOS_ORDER",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PAYMENT_ALLOCATION",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActivityId = table.Column<Guid>(type: "uuid", nullable: true),
                    LabOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PAYMENT_ALLOCATION", x => x.Id);
                    table.CheckConstraint("CK_PAYMENT_ALLOCATION_AMOUNT", "\"AmountVnd\" > 0");
                    table.CheckConstraint("CK_PAYMENT_ALLOCATION_TARGET", "(\"ActivityId\" IS NULL) <> (\"LabOrderId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_PAYMENT_ALLOCATION_CLINICAL_ACTIVITY_ActivityId",
                        column: x => x.ActivityId,
                        principalTable: "CLINICAL_ACTIVITY",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYMENT_ALLOCATION_LAB_ORDER_LabOrderId",
                        column: x => x.LabOrderId,
                        principalTable: "LAB_ORDER",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PAYMENT_ALLOCATION_PAYMENT_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "PAYMENT",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_BRANCH_RECEIPT_COUNTER",
                table: "SCHEDULING_BRANCH",
                sql: "\"LastPaymentReceiptNo\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_ActorId",
                table: "PAYMENT",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_BranchId_RecordedAt",
                table: "PAYMENT",
                columns: new[] { "BranchId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_DossierId_RecordedAt",
                table: "PAYMENT",
                columns: new[] { "DossierId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_PatientId",
                table: "PAYMENT",
                column: "PatientId");

            migrationBuilder.CreateIndex(
                name: "UX_PAYMENT_Branch_ReceiptNo",
                table: "PAYMENT",
                columns: new[] { "BranchId", "ReceiptNo" },
                unique: true,
                filter: "\"ReceiptNo\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_PAYMENT_PayOsOrderId",
                table: "PAYMENT",
                column: "PayOsOrderId",
                unique: true,
                filter: "\"PayOsOrderId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_PAYMENT_RequestKey",
                table: "PAYMENT",
                column: "RequestKey",
                unique: true,
                filter: "\"RequestKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_ALLOCATION_ActivityId",
                table: "PAYMENT_ALLOCATION",
                column: "ActivityId");

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_ALLOCATION_LabOrderId",
                table: "PAYMENT_ALLOCATION",
                column: "LabOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_ALLOCATION_PaymentId_ActivityId",
                table: "PAYMENT_ALLOCATION",
                columns: new[] { "PaymentId", "ActivityId" },
                unique: true,
                filter: "\"ActivityId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PAYMENT_ALLOCATION_PaymentId_LabOrderId",
                table: "PAYMENT_ALLOCATION",
                columns: new[] { "PaymentId", "LabOrderId" },
                unique: true,
                filter: "\"LabOrderId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_ActorId",
                table: "PAYOS_ORDER",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_BranchId",
                table: "PAYOS_ORDER",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_CancelledBy",
                table: "PAYOS_ORDER",
                column: "CancelledBy");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_CreatedAt",
                table: "PAYOS_ORDER",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_DossierId_Purpose_CreatedAt",
                table: "PAYOS_ORDER",
                columns: new[] { "DossierId", "Purpose", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_PatientId",
                table: "PAYOS_ORDER",
                column: "PatientId");

            migrationBuilder.CreateIndex(
                name: "UX_PAYOS_ORDER_OrderCode",
                table: "PAYOS_ORDER",
                column: "OrderCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_LINE_ActivityId",
                table: "PAYOS_ORDER_LINE",
                column: "ActivityId");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_LINE_OrderId_ActivityId",
                table: "PAYOS_ORDER_LINE",
                columns: new[] { "OrderId", "ActivityId" },
                unique: true,
                filter: "\"ActivityId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PAYOS_ORDER_LINE_OrderId_LabOrderId",
                table: "PAYOS_ORDER_LINE",
                columns: new[] { "OrderId", "LabOrderId" },
                unique: true,
                filter: "\"LabOrderId\" IS NOT NULL");

            migrationBuilder.Sql(MoveFinanceRowsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RestoreFinanceRowsSql);

            migrationBuilder.DropTable(
                name: "PAYMENT_ALLOCATION");

            migrationBuilder.DropTable(
                name: "PAYOS_ORDER_LINE");

            migrationBuilder.DropTable(
                name: "PAYMENT");

            migrationBuilder.DropTable(
                name: "PAYOS_ORDER");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BRANCH_RECEIPT_COUNTER",
                table: "SCHEDULING_BRANCH");

            migrationBuilder.DropColumn(
                name: "LastPaymentReceiptNo",
                table: "SCHEDULING_BRANCH");
        }
    }
}
