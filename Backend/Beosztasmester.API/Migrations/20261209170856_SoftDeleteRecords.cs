using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beosztasmester.Migrations
{
    /// <inheritdoc />
    public partial class SoftDeleteRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Unavailabilities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "SolverRuns",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "ShiftTypes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Rules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "RosterVersions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Horizons",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Employees",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "EmployeeCompetencies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Department",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "DemandTemplates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Demands",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Competencies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "AuditEntries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Assignments",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Unavailabilities");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "ShiftTypes");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Rules");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "RosterVersions");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Horizons");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "EmployeeCompetencies");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "DemandTemplates");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Demands");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Competencies");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "AuditEntries");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Assignments");
        }
    }
}
