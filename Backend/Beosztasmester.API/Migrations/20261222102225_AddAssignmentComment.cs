using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beosztasmester.Migrations
{
    /// <inheritdoc />
    public partial class AddAssignmentComment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "Assignments",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Comment",
                table: "Assignments");
        }
    }
}
