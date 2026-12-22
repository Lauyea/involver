using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddOpenAnka : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnkaRejectReason",
                table: "Messages",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAnka",
                table: "Messages",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsAnkaAdopted",
                table: "Messages",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAnkaDrawn",
                table: "Messages",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "AnkaDeadline",
                table: "Comments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AnkaDrawnAt",
                table: "Comments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Messages_CommentID_ProfileID",
                table: "Messages",
                columns: new[] { "CommentID", "ProfileID" },
                unique: true,
                filter: "[IsAnka] = 1 AND [ProfileID] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Messages_CommentID_ProfileID",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AnkaRejectReason",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "IsAnka",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "IsAnkaAdopted",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "IsAnkaDrawn",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "AnkaDeadline",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AnkaDrawnAt",
                table: "Comments");
        }
    }
}
