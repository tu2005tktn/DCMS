using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DCMS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VisitSourceVisit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceVisitId",
                table: "VISIT",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_VISIT_SourceVisitId",
                table: "VISIT",
                column: "SourceVisitId");

            migrationBuilder.AddForeignKey(
                name: "FK_VISIT_VISIT_SourceVisitId",
                table: "VISIT",
                column: "SourceVisitId",
                principalTable: "VISIT",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_VISIT_VISIT_SourceVisitId",
                table: "VISIT");

            migrationBuilder.DropIndex(
                name: "IX_VISIT_SourceVisitId",
                table: "VISIT");

            migrationBuilder.DropColumn(
                name: "SourceVisitId",
                table: "VISIT");
        }
    }
}
