using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class VotingComment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CommentID",
                table: "Votings",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Votings_CommentID",
                table: "Votings",
                column: "CommentID",
                unique: true,
                filter: "[CommentID] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Votings_Comments_CommentID",
                table: "Votings",
                column: "CommentID",
                principalTable: "Comments",
                principalColumn: "CommentID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Votings_Comments_CommentID",
                table: "Votings");

            migrationBuilder.DropIndex(
                name: "IX_Votings_CommentID",
                table: "Votings");

            migrationBuilder.DropColumn(
                name: "CommentID",
                table: "Votings");
        }
    }
}
