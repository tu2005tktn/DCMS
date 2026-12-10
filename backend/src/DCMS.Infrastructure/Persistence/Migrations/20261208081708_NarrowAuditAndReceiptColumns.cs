using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DCMS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    // Narrows AUDIT_LOG (50 -> 19 columns) and COMMAND_RECEIPT (25 -> 11) by sharing generic columns between record types.
    public partial class NarrowAuditAndReceiptColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_APPOINTMENT_AppointmentId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_CLINICAL_DOCUMENT_DocumentId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_FAMILY_RECORD_ACCESS_AccessId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_PATIENT_PROFILE_PatientId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_TREATMENT_DOSSIER_DossierId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_ActorAccountId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_ActorId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_DecidingDentistId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_TargetId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_AUDIT_LOG_VISIT_VisitId",
                table: "AUDIT_LOG");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_APPOINTMENT_AppointmentId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_FAMILY_RECORD_ACCESS_AccessId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_PATIENT_PROFILE_PatientId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_PRESCRIPTION_PrescriptionId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_TREATMENT_DOSSIER_DossierId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_USER_ACCOUNT_ActorAccountId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_USER_ACCOUNT_OwnerAccountId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropForeignKey(
                name: "FK_COMMAND_RECEIPT_VISIT_VisitId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_AccessId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_ActorAccountId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_AppointmentId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_DossierId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_OwnerAccountId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_PatientId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_PrescriptionId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_ResourceId_OccurredAt",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_SessionId_RequestKey",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_VisitId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "UX_RECEIPT_ActorAccountId_RequestKey",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "UX_RECEIPT_Id",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "UX_RECEIPT_OwnerAccountId_RequestKey",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_AccessId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_ActorAccountId",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_ActorAccountId_RequestKey",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_ActorId",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_AggregateId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_AppointmentId",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_AppointmentId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_DecidingDentistId",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_DocumentId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_DossierId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_PatientId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_RequestId_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_Section_At",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_StableKey",
                table: "AUDIT_LOG");

            migrationBuilder.RenameColumn(
                name: "VisitId",
                table: "COMMAND_RECEIPT",
                newName: "SubjectId");

            migrationBuilder.RenameColumn(
                name: "PatientId",
                table: "COMMAND_RECEIPT",
                newName: "RefNo");

            migrationBuilder.RenameColumn(
                name: "Command",
                table: "COMMAND_RECEIPT",
                newName: "Code");

            migrationBuilder.RenameColumn(
                name: "VisitId",
                table: "AUDIT_LOG",
                newName: "SubjectId");

            migrationBuilder.RenameColumn(
                name: "Version",
                table: "AUDIT_LOG",
                newName: "RefNo");

            migrationBuilder.RenameColumn(
                name: "TemplateId",
                table: "AUDIT_LOG",
                newName: "RefId");

            migrationBuilder.RenameColumn(
                name: "TargetId",
                table: "AUDIT_LOG",
                newName: "SubjectNo");

            migrationBuilder.RenameColumn(
                name: "Target",
                table: "AUDIT_LOG",
                newName: "Detail");

            migrationBuilder.RenameColumn(
                name: "StableKey",
                table: "AUDIT_LOG",
                newName: "Code");

            migrationBuilder.RenameIndex(
                name: "IX_AUDIT_LOG_VisitId_OccurredAt",
                table: "AUDIT_LOG",
                newName: "IX_AUDIT_LOG_SubjectId_OccurredAt");

            migrationBuilder.RenameIndex(
                name: "IX_AUDIT_LOG_TargetId_OccurredAt",
                table: "AUDIT_LOG",
                newName: "IX_AUDIT_LOG_SubjectNo_OccurredAt");

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                table: "COMMAND_RECEIPT",
                type: "character varying(96)",
                maxLength: 96,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(48)",
                oldMaxLength: 48,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "AUDIT_LOG",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Detail",
                table: "AUDIT_LOG",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            // Move every value into its shared column before the old columns go (docs/specs/DATABASE-SIMPLIFICATION.vi.md).
            migrationBuilder.Sql("""
UPDATE "AUDIT_LOG" SET
    "OccurredAt" = COALESCE("OccurredAt", "At"),
    "ActorId" = COALESCE("ActorId", "ActorAccountId", "EventActorId"),
    "Action" = COALESCE("Action", "Kind"),
    "Reason" = COALESCE("Reason", "Note", "Notes"),
    "AfterJson" = COALESCE("AfterJson", "ChangesJson", "PayloadJson"),
    "SubjectId" = COALESCE("SubjectId", "DocumentId", "AccessId", "RequestId", "DossierId", "AggregateId",
        CASE WHEN "AuditType" <> 'AppointmentSupportHistory' THEN "AppointmentId" END),
    "SubjectNo" = COALESCE("SubjectNo", "PatientId"),
    "RefId" = COALESCE("RefId", "RequestKey", CASE WHEN "AuditType" = 'AppointmentSupportHistory' THEN "AppointmentId" END),
    "RefNo" = COALESCE("RefNo", "BranchId", "DecidingDentistId", "DossierVersion"),
    "Code" = COALESCE("Code", "ChannelType", "Section"),
    "Detail" = COALESCE("Detail", "Result", "RequesterVerification");

UPDATE "AUDIT_LOG" SET
    "BeforeJson" = jsonb_build_object('Start', to_char("OldStart" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"+00:00"'), 'End', to_char("OldEnd" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"+00:00"'),
        'DentistId', "OldDentistId", 'ChairId', "OldChairId"),
    "AfterJson" = CASE WHEN "NewStart" IS NULL THEN NULL ELSE jsonb_build_object('Start', to_char("NewStart" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"+00:00"'),
        'End', to_char("NewEnd" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"+00:00"'), 'DentistId', "NewDentistId", 'ChairId', "NewChairId") END
WHERE "AuditType" = 'AppointmentChange';

UPDATE "COMMAND_RECEIPT" SET
    "ActorId" = COALESCE("ActorId", "ActorAccountId", "OwnerAccountId"),
    "SubjectId" = COALESCE("SubjectId", "AppointmentId", "SupportRequestId", "AccessId", "PrescriptionId", "ResultId",
        "DossierId", "ResourceId", "SessionId"),
    "RefNo" = COALESCE("RefNo", "ExpectedVersion"),
    "Code" = COALESCE("Code", "ActorScope"),
    "OccurredAt" = COALESCE("OccurredAt", "CreatedAt");
""");

            migrationBuilder.DropColumn(
                name: "AccessId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "ActorAccountId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "ActorScope",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "AppointmentId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "DossierId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "ExpectedVersion",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "OwnerAccountId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "PrescriptionId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "ResourceId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "ResultId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "SessionId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "SupportRequestId",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropColumn(
                name: "AccessId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "ActorAccountId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "AggregateId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "AppointmentId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "At",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "ChangesJson",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "ChannelType",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "DecidingDentistId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "DocumentId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "DossierId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "DossierVersion",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "EventActorId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "NewChairId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "NewDentistId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "NewEnd",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "NewStart",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "OldChairId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "OldDentistId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "OldEnd",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "OldStart",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "PatientId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "PayloadJson",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "RequestKey",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "RequesterVerification",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "Result",
                table: "AUDIT_LOG");

            migrationBuilder.DropColumn(
                name: "Section",
                table: "AUDIT_LOG");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_SubjectId_OccurredAt",
                table: "COMMAND_RECEIPT",
                columns: new[] { "SubjectId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_SubjectId_RequestKey",
                table: "COMMAND_RECEIPT",
                columns: new[] { "SubjectId", "RequestKey" },
                unique: true,
                filter: "\"ReceiptType\" = 'StaffActivityCommandReceipt'");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_ActorId_RefId",
                table: "AUDIT_LOG",
                columns: new[] { "ActorId", "RefId" },
                unique: true,
                filter: "\"AuditType\" = 'AppointmentChange'");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_Code",
                table: "AUDIT_LOG",
                column: "Code",
                unique: true,
                filter: "\"AuditType\" = 'TreatmentProgressionEvent' AND \"Code\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_Code_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "Code", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_SubjectId_OccurredAt",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_COMMAND_RECEIPT_SubjectId_RequestKey",
                table: "COMMAND_RECEIPT");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_ActorId_RefId",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_Code",
                table: "AUDIT_LOG");

            migrationBuilder.DropIndex(
                name: "IX_AUDIT_LOG_Code_OccurredAt",
                table: "AUDIT_LOG");

            migrationBuilder.RenameColumn(
                name: "SubjectId",
                table: "COMMAND_RECEIPT",
                newName: "VisitId");

            migrationBuilder.RenameColumn(
                name: "RefNo",
                table: "COMMAND_RECEIPT",
                newName: "PatientId");

            migrationBuilder.RenameColumn(
                name: "Code",
                table: "COMMAND_RECEIPT",
                newName: "Command");

            migrationBuilder.RenameColumn(
                name: "SubjectNo",
                table: "AUDIT_LOG",
                newName: "TargetId");

            migrationBuilder.RenameColumn(
                name: "SubjectId",
                table: "AUDIT_LOG",
                newName: "VisitId");

            migrationBuilder.RenameColumn(
                name: "RefNo",
                table: "AUDIT_LOG",
                newName: "Version");

            migrationBuilder.RenameColumn(
                name: "RefId",
                table: "AUDIT_LOG",
                newName: "TemplateId");

            migrationBuilder.RenameColumn(
                name: "Detail",
                table: "AUDIT_LOG",
                newName: "Target");

            migrationBuilder.RenameColumn(
                name: "Code",
                table: "AUDIT_LOG",
                newName: "StableKey");

            migrationBuilder.RenameIndex(
                name: "IX_AUDIT_LOG_SubjectNo_OccurredAt",
                table: "AUDIT_LOG",
                newName: "IX_AUDIT_LOG_TargetId_OccurredAt");

            migrationBuilder.RenameIndex(
                name: "IX_AUDIT_LOG_SubjectId_OccurredAt",
                table: "AUDIT_LOG",
                newName: "IX_AUDIT_LOG_VisitId_OccurredAt");

            migrationBuilder.AddColumn<Guid>(
                name: "AccessId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ActorAccountId",
                table: "COMMAND_RECEIPT",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActorScope",
                table: "COMMAND_RECEIPT",
                type: "character varying(96)",
                maxLength: 96,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AppointmentId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "COMMAND_RECEIPT",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DossierId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExpectedVersion",
                table: "COMMAND_RECEIPT",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "Id",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OwnerAccountId",
                table: "COMMAND_RECEIPT",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PrescriptionId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ResourceId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ResultId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SessionId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SupportRequestId",
                table: "COMMAND_RECEIPT",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccessId",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ActorAccountId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AggregateId",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AppointmentId",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "At",
                table: "AUDIT_LOG",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChangesJson",
                table: "AUDIT_LOG",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChannelType",
                table: "AUDIT_LOG",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DecidingDentistId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DocumentId",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DossierId",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DossierVersion",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EventActorId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "AUDIT_LOG",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NewChairId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NewDentistId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NewEnd",
                table: "AUDIT_LOG",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NewStart",
                table: "AUDIT_LOG",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "AUDIT_LOG",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "AUDIT_LOG",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OldChairId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OldDentistId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OldEnd",
                table: "AUDIT_LOG",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OldStart",
                table: "AUDIT_LOG",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PatientId",
                table: "AUDIT_LOG",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayloadJson",
                table: "AUDIT_LOG",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestId",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestKey",
                table: "AUDIT_LOG",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequesterVerification",
                table: "AUDIT_LOG",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Result",
                table: "AUDIT_LOG",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Section",
                table: "AUDIT_LOG",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // Put each value back into its type's own column. A shared column keeps the value of any type that used the
            // column it was renamed from, including record types without a domain class (FinanceLegacyArchive, PrescriptionCommandReceipt).
            migrationBuilder.Sql("""
UPDATE "AUDIT_LOG" SET
    "At" = CASE WHEN "AuditType" IN ('PrescriptionAudit', 'SettingsAudit', 'FinanceLegacyArchive') THEN "OccurredAt" END,
    "OccurredAt" = CASE WHEN "AuditType" IN ('PrescriptionAudit', 'SettingsAudit', 'FinanceLegacyArchive') THEN NULL ELSE "OccurredAt" END,
    "ActorAccountId" = CASE WHEN "AuditType" IN ('AppointmentSupportHistory', 'AppointmentChange', 'FamilyRecordAudit', 'PatientLinkAudit', 'PatientAudit', 'VisitAudit') THEN "ActorId" END,
    "EventActorId" = CASE WHEN "AuditType" IN ('TreatmentEvent', 'TreatmentProgressionEvent') THEN "ActorId" END,
    "ActorId" = CASE WHEN "AuditType" IN ('AppointmentSupportHistory', 'AppointmentChange', 'FamilyRecordAudit', 'PatientLinkAudit', 'PatientAudit', 'VisitAudit', 'TreatmentEvent', 'TreatmentProgressionEvent') THEN NULL ELSE "ActorId" END,
    "Kind" = CASE WHEN "AuditType" IN ('TreatmentEvent', 'TreatmentProgressionEvent') THEN "Action" END,
    "Action" = CASE WHEN "AuditType" IN ('TreatmentEvent', 'TreatmentProgressionEvent') THEN NULL ELSE "Action" END,
    "Note" = CASE WHEN "AuditType" = 'DocumentAudit' THEN "Reason" END,
    "Notes" = CASE WHEN "AuditType" = 'AppointmentSupportHistory' THEN "Reason" END,
    "Reason" = CASE WHEN "AuditType" IN ('DocumentAudit', 'AppointmentSupportHistory') THEN NULL ELSE "Reason" END,
    "ChangesJson" = CASE WHEN "AuditType" = 'PatientAudit' THEN "AfterJson" END,
    "PayloadJson" = CASE WHEN "AuditType" IN ('TreatmentEvent', 'TreatmentProgressionEvent', 'FinanceLegacyArchive') THEN "AfterJson" END,
    "OldStart" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("BeforeJson"->>'Start')::timestamptz END,
    "OldEnd" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("BeforeJson"->>'End')::timestamptz END,
    "OldDentistId" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("BeforeJson"->>'DentistId')::int END,
    "OldChairId" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("BeforeJson"->>'ChairId')::int END,
    "NewStart" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("AfterJson"->>'Start')::timestamptz END,
    "NewEnd" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("AfterJson"->>'End')::timestamptz END,
    "NewDentistId" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("AfterJson"->>'DentistId')::int END,
    "NewChairId" = CASE WHEN "AuditType" = 'AppointmentChange' THEN ("AfterJson"->>'ChairId')::int END,
    "BeforeJson" = CASE WHEN "AuditType" = 'AppointmentChange' THEN NULL ELSE "BeforeJson" END,
    "AfterJson" = CASE WHEN "AuditType" IN ('PatientAudit', 'AppointmentChange', 'TreatmentEvent', 'TreatmentProgressionEvent', 'FinanceLegacyArchive') THEN NULL ELSE "AfterJson" END,
    "DocumentId" = CASE WHEN "AuditType" = 'DocumentAudit' THEN "VisitId" END,
    "AccessId" = CASE WHEN "AuditType" = 'FamilyRecordAudit' THEN "VisitId" END,
    "RequestId" = CASE WHEN "AuditType" = 'AppointmentSupportHistory' THEN "VisitId" END,
    "DossierId" = CASE WHEN "AuditType" = 'TreatmentEvent' THEN "VisitId" END,
    "AggregateId" = CASE WHEN "AuditType" = 'TreatmentProgressionEvent' THEN "VisitId" END,
    "AppointmentId" = CASE WHEN "AuditType" = 'AppointmentChange' THEN "VisitId"
        WHEN "AuditType" = 'AppointmentSupportHistory' THEN "TemplateId" END,
    "VisitId" = CASE WHEN "AuditType" IN ('DocumentAudit', 'FamilyRecordAudit', 'AppointmentSupportHistory', 'TreatmentEvent', 'TreatmentProgressionEvent', 'AppointmentChange') THEN NULL ELSE "VisitId" END,
    "PatientId" = CASE WHEN "AuditType" = 'PatientAudit' THEN "TargetId" END,
    "TargetId" = CASE WHEN "AuditType" = 'PatientAudit' THEN NULL ELSE "TargetId" END,
    "RequestKey" = CASE WHEN "AuditType" = 'AppointmentChange' THEN "TemplateId" END,
    "TemplateId" = CASE WHEN "AuditType" IN ('AppointmentChange', 'AppointmentSupportHistory') THEN NULL ELSE "TemplateId" END,
    "BranchId" = CASE WHEN "AuditType" = 'PrescriptionAudit' THEN "Version" END,
    "DecidingDentistId" = CASE WHEN "AuditType" = 'VisitAudit' THEN "Version" END,
    "DossierVersion" = CASE WHEN "AuditType" = 'TreatmentEvent' THEN "Version" END,
    "Version" = CASE WHEN "AuditType" IN ('PrescriptionAudit', 'VisitAudit', 'TreatmentEvent') THEN NULL ELSE "Version" END,
    "ChannelType" = CASE WHEN "AuditType" = 'RecoveryAudit' THEN "StableKey" END,
    "Section" = CASE WHEN "AuditType" = 'SettingsAudit' THEN "StableKey" END,
    "StableKey" = CASE WHEN "AuditType" IN ('RecoveryAudit', 'SettingsAudit') THEN NULL ELSE "StableKey" END,
    "Result" = CASE WHEN "AuditType" = 'RecoveryAudit' THEN "Target" END,
    "RequesterVerification" = CASE WHEN "AuditType" = 'AppointmentChange' THEN "Target" END,
    "Target" = CASE WHEN "AuditType" IN ('RecoveryAudit', 'AppointmentChange') THEN NULL ELSE "Target" END;

UPDATE "COMMAND_RECEIPT" SET
    "ActorAccountId" = CASE WHEN "ReceiptType" IN ('SupportRequestReceipt', 'AppointmentChangeReceipt', 'FamilyRecordReceipt', 'ReceptionReceipt') THEN "ActorId" END,
    "OwnerAccountId" = CASE WHEN "ReceiptType" = 'FamilyMemberReceipt' THEN "ActorId" END,
    "ActorId" = CASE WHEN "ReceiptType" IN ('SupportRequestReceipt', 'AppointmentChangeReceipt', 'FamilyRecordReceipt', 'ReceptionReceipt', 'FamilyMemberReceipt') THEN NULL ELSE "ActorId" END,
    "AppointmentId" = CASE WHEN "ReceiptType" IN ('AppointmentChangeReceipt', 'AppointmentReceipt') THEN "VisitId" END,
    "SupportRequestId" = CASE WHEN "ReceiptType" = 'SupportRequestReceipt' THEN "VisitId" END,
    "AccessId" = CASE WHEN "ReceiptType" = 'FamilyRecordReceipt' THEN "VisitId" END,
    "PrescriptionId" = CASE WHEN "ReceiptType" = 'PatientPrescriptionReceipt' THEN "VisitId" END,
    "ResultId" = CASE WHEN "ReceiptType" = 'ClinicalCommandReceipt' THEN "VisitId" END,
    "DossierId" = CASE WHEN "ReceiptType" = 'TreatmentReceipt' THEN "VisitId" END,
    "ResourceId" = CASE WHEN "ReceiptType" = 'SystemCatalogChange' THEN "VisitId" END,
    "SessionId" = CASE WHEN "ReceiptType" = 'StaffActivityCommandReceipt' THEN "VisitId" END,
    "Id" = CASE WHEN "ReceiptType" = 'StaffActivityCommandReceipt' THEN gen_random_uuid() END,
    "VisitId" = CASE WHEN "ReceiptType" IN ('AppointmentChangeReceipt', 'AppointmentReceipt', 'SupportRequestReceipt', 'FamilyRecordReceipt', 'PatientPrescriptionReceipt', 'ClinicalCommandReceipt', 'TreatmentReceipt', 'SystemCatalogChange', 'StaffActivityCommandReceipt') THEN NULL ELSE "VisitId" END,
    "ExpectedVersion" = CASE WHEN "ReceiptType" = 'StaffActivityCommandReceipt' THEN "PatientId" END,
    "PatientId" = CASE WHEN "ReceiptType" = 'StaffActivityCommandReceipt' THEN NULL ELSE "PatientId" END,
    "ActorScope" = CASE WHEN "ReceiptType" = 'AppointmentReceipt' THEN "Command" END,
    "Command" = CASE WHEN "ReceiptType" = 'AppointmentReceipt' THEN NULL ELSE "Command" END,
    "CreatedAt" = CASE WHEN "ReceiptType" IN ('FamilyMemberReceipt', 'PatientCreateReceipt') THEN "OccurredAt" END,
    "OccurredAt" = CASE WHEN "ReceiptType" IN ('FamilyMemberReceipt', 'PatientCreateReceipt') THEN NULL ELSE "OccurredAt" END;
""");

            migrationBuilder.AlterColumn<string>(
                name: "Command",
                table: "COMMAND_RECEIPT",
                type: "character varying(48)",
                maxLength: 48,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(96)",
                oldMaxLength: 96,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "AUDIT_LOG",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Target",
                table: "AUDIT_LOG",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_AccessId",
                table: "COMMAND_RECEIPT",
                column: "AccessId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_ActorAccountId",
                table: "COMMAND_RECEIPT",
                column: "ActorAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_AppointmentId",
                table: "COMMAND_RECEIPT",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_DossierId",
                table: "COMMAND_RECEIPT",
                column: "DossierId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_OwnerAccountId",
                table: "COMMAND_RECEIPT",
                column: "OwnerAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_PatientId",
                table: "COMMAND_RECEIPT",
                column: "PatientId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_PrescriptionId",
                table: "COMMAND_RECEIPT",
                column: "PrescriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_ResourceId_OccurredAt",
                table: "COMMAND_RECEIPT",
                columns: new[] { "ResourceId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_SessionId_RequestKey",
                table: "COMMAND_RECEIPT",
                columns: new[] { "SessionId", "RequestKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_COMMAND_RECEIPT_VisitId",
                table: "COMMAND_RECEIPT",
                column: "VisitId");

            migrationBuilder.CreateIndex(
                name: "UX_RECEIPT_ActorAccountId_RequestKey",
                table: "COMMAND_RECEIPT",
                columns: new[] { "ReceiptType", "ActorAccountId", "RequestKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_RECEIPT_Id",
                table: "COMMAND_RECEIPT",
                columns: new[] { "ReceiptType", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_RECEIPT_OwnerAccountId_RequestKey",
                table: "COMMAND_RECEIPT",
                columns: new[] { "ReceiptType", "OwnerAccountId", "RequestKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_AccessId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "AccessId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_ActorAccountId",
                table: "AUDIT_LOG",
                column: "ActorAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_ActorAccountId_RequestKey",
                table: "AUDIT_LOG",
                columns: new[] { "ActorAccountId", "RequestKey" },
                unique: true,
                filter: "\"AuditType\" = 'AppointmentChange'");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_ActorId",
                table: "AUDIT_LOG",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_AggregateId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "AggregateId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_AppointmentId",
                table: "AUDIT_LOG",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_AppointmentId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "AppointmentId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_DecidingDentistId",
                table: "AUDIT_LOG",
                column: "DecidingDentistId");

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_DocumentId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "DocumentId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_DossierId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "DossierId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_PatientId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "PatientId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_RequestId_OccurredAt",
                table: "AUDIT_LOG",
                columns: new[] { "RequestId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_Section_At",
                table: "AUDIT_LOG",
                columns: new[] { "Section", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_AUDIT_LOG_StableKey",
                table: "AUDIT_LOG",
                column: "StableKey",
                unique: true,
                filter: "\"AuditType\" = 'TreatmentProgressionEvent' AND \"StableKey\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_APPOINTMENT_AppointmentId",
                table: "AUDIT_LOG",
                column: "AppointmentId",
                principalTable: "APPOINTMENT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_CLINICAL_DOCUMENT_DocumentId",
                table: "AUDIT_LOG",
                column: "DocumentId",
                principalTable: "CLINICAL_DOCUMENT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_FAMILY_RECORD_ACCESS_AccessId",
                table: "AUDIT_LOG",
                column: "AccessId",
                principalTable: "FAMILY_RECORD_ACCESS",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_PATIENT_PROFILE_PatientId",
                table: "AUDIT_LOG",
                column: "PatientId",
                principalTable: "PATIENT_PROFILE",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_TREATMENT_DOSSIER_DossierId",
                table: "AUDIT_LOG",
                column: "DossierId",
                principalTable: "TREATMENT_DOSSIER",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_ActorAccountId",
                table: "AUDIT_LOG",
                column: "ActorAccountId",
                principalTable: "USER_ACCOUNT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_ActorId",
                table: "AUDIT_LOG",
                column: "ActorId",
                principalTable: "USER_ACCOUNT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_DecidingDentistId",
                table: "AUDIT_LOG",
                column: "DecidingDentistId",
                principalTable: "USER_ACCOUNT",
                principalColumn: "EmployeeId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_USER_ACCOUNT_TargetId",
                table: "AUDIT_LOG",
                column: "TargetId",
                principalTable: "USER_ACCOUNT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AUDIT_LOG_VISIT_VisitId",
                table: "AUDIT_LOG",
                column: "VisitId",
                principalTable: "VISIT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_APPOINTMENT_AppointmentId",
                table: "COMMAND_RECEIPT",
                column: "AppointmentId",
                principalTable: "APPOINTMENT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_FAMILY_RECORD_ACCESS_AccessId",
                table: "COMMAND_RECEIPT",
                column: "AccessId",
                principalTable: "FAMILY_RECORD_ACCESS",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_PATIENT_PROFILE_PatientId",
                table: "COMMAND_RECEIPT",
                column: "PatientId",
                principalTable: "PATIENT_PROFILE",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_PRESCRIPTION_PrescriptionId",
                table: "COMMAND_RECEIPT",
                column: "PrescriptionId",
                principalTable: "PRESCRIPTION",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_TREATMENT_DOSSIER_DossierId",
                table: "COMMAND_RECEIPT",
                column: "DossierId",
                principalTable: "TREATMENT_DOSSIER",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_USER_ACCOUNT_ActorAccountId",
                table: "COMMAND_RECEIPT",
                column: "ActorAccountId",
                principalTable: "USER_ACCOUNT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_USER_ACCOUNT_OwnerAccountId",
                table: "COMMAND_RECEIPT",
                column: "OwnerAccountId",
                principalTable: "USER_ACCOUNT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_COMMAND_RECEIPT_VISIT_VisitId",
                table: "COMMAND_RECEIPT",
                column: "VisitId",
                principalTable: "VISIT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
