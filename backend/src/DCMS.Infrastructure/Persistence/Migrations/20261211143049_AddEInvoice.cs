using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DCMS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEInvoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "E_INVOICE",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    DossierId = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    ReferenceCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TemplateCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InvoiceSeries = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    BuyerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BuyerLegalName = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    BuyerTaxCode = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: true),
                    BuyerAddress = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    BuyerEmail = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RequestedBy = table.Column<int>(type: "integer", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_E_INVOICE", x => x.Id);
                    table.CheckConstraint("CK_E_INVOICE_AMOUNT", "\"AmountVnd\" > 0");
                    table.CheckConstraint("CK_E_INVOICE_ATTEMPT", "\"Attempt\" > 0");
                    table.CheckConstraint("CK_E_INVOICE_STATUS", "\"Status\" IN ('Pending','Issued','Failed','Unknown')");
                    table.ForeignKey(
                        name: "FK_E_INVOICE_PAYMENT_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "PAYMENT",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_E_INVOICE_SCHEDULING_BRANCH_BranchId",
                        column: x => x.BranchId,
                        principalTable: "SCHEDULING_BRANCH",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_E_INVOICE_TREATMENT_DOSSIER_DossierId",
                        column: x => x.DossierId,
                        principalTable: "TREATMENT_DOSSIER",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_E_INVOICE_USER_ACCOUNT_RequestedBy",
                        column: x => x.RequestedBy,
                        principalTable: "USER_ACCOUNT",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_E_INVOICE_BranchId",
                table: "E_INVOICE",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_E_INVOICE_DossierId",
                table: "E_INVOICE",
                column: "DossierId");

            migrationBuilder.CreateIndex(
                name: "IX_E_INVOICE_RequestedBy",
                table: "E_INVOICE",
                column: "RequestedBy");

            migrationBuilder.CreateIndex(
                name: "IX_E_INVOICE_Status_CheckedAt",
                table: "E_INVOICE",
                columns: new[] { "Status", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_E_INVOICE_PaymentId",
                table: "E_INVOICE",
                column: "PaymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_E_INVOICE_ReferenceCode",
                table: "E_INVOICE",
                column: "ReferenceCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "E_INVOICE");
        }
    }
}
