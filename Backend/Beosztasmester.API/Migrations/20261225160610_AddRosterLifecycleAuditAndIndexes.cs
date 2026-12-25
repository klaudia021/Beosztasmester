using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beosztasmester.Migrations
{
    /// <inheritdoc />
    public partial class AddRosterLifecycleAuditAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RosterVersions_HorizonId",
                table: "RosterVersions");

            migrationBuilder.DropIndex(
                name: "IX_Assignments_EmployeeId",
                table: "Assignments");

            migrationBuilder.RenameColumn(
                name: "Operation",
                table: "AuditEntries",
                newName: "Action");

            migrationBuilder.RenameColumn(
                name: "ChangesJson",
                table: "AuditEntries",
                newName: "ChangeJson");

            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "AuditEntries",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RosterVersions_HorizonId_Status",
                table: "RosterVersions",
                columns: new[] { "HorizonId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_Entity_EntityId",
                table: "AuditEntries",
                columns: new[] { "Entity", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_Timestamp",
                table: "AuditEntries",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_EmployeeId_Date",
                table: "Assignments",
                columns: new[] { "EmployeeId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_RosterVersionId_EmployeeId_Date",
                table: "Assignments",
                columns: new[] { "RosterVersionId", "EmployeeId", "Date" },
                unique: true,
                filter: "\"DeletedAtUtc\" IS NULL");

            migrationBuilder.Sql(
                """
                UPDATE "RosterVersions"
                SET "Status" = 'PENDING_APPROVAL'
                WHERE lower("Status") IN ('pending', 'pending_approval', 'pendingapproval');

                UPDATE "RosterVersions"
                SET "Status" = upper("Status")
                WHERE lower("Status") IN ('draft', 'published', 'archived');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RosterVersions_HorizonId_Status",
                table: "RosterVersions");

            migrationBuilder.DropIndex(
                name: "IX_AuditEntries_Entity_EntityId",
                table: "AuditEntries");

            migrationBuilder.DropIndex(
                name: "IX_AuditEntries_Timestamp",
                table: "AuditEntries");

            migrationBuilder.DropIndex(
                name: "IX_Assignments_EmployeeId_Date",
                table: "Assignments");

            migrationBuilder.DropIndex(
                name: "IX_Assignments_RosterVersionId_EmployeeId_Date",
                table: "Assignments");

            migrationBuilder.DropColumn(
                name: "Comment",
                table: "AuditEntries");

            migrationBuilder.RenameColumn(
                name: "ChangeJson",
                table: "AuditEntries",
                newName: "ChangesJson");

            migrationBuilder.RenameColumn(
                name: "Action",
                table: "AuditEntries",
                newName: "Operation");

            migrationBuilder.CreateIndex(
                name: "IX_RosterVersions_HorizonId",
                table: "RosterVersions",
                column: "HorizonId");

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_EmployeeId",
                table: "Assignments",
                column: "EmployeeId");
        }
    }
}
