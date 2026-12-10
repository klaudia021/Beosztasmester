using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beosztasmester.Migrations
{
    /// <inheritdoc />
    public partial class PersistSolverRunResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "BestObjective",
                table: "SolverRuns",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErrorMessage",
                table: "SolverRuns",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinishedAt",
                table: "SolverRuns",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LowerBound",
                table: "SolverRuns",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RosterVersionId",
                table: "SolverRuns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartedAt",
                table: "SolverRuns",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TimeLimitSec",
                table: "SolverRuns",
                type: "integer",
                nullable: false,
                defaultValue: 300);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "RosterVersions",
                type: "text",
                nullable: false,
                defaultValue: "manual");

            migrationBuilder.CreateIndex(
                name: "IX_SolverRuns_RosterVersionId",
                table: "SolverRuns",
                column: "RosterVersionId");

            migrationBuilder.AddForeignKey(
                name: "FK_SolverRuns_RosterVersions_RosterVersionId",
                table: "SolverRuns",
                column: "RosterVersionId",
                principalTable: "RosterVersions",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SolverRuns_RosterVersions_RosterVersionId",
                table: "SolverRuns");

            migrationBuilder.DropIndex(
                name: "IX_SolverRuns_RosterVersionId",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "BestObjective",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "FinishedAt",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "LowerBound",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "RosterVersionId",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "StartedAt",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "TimeLimitSec",
                table: "SolverRuns");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "RosterVersions");
        }
    }
}
