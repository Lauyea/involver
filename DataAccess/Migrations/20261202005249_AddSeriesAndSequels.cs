using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddSeriesAndSequels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PrequelNovelId",
                table: "Novels",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SeriesId",
                table: "Novels",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PrequelArticleId",
                table: "Articles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SeriesId",
                table: "Articles",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Series",
                columns: table => new
                {
                    SeriesId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProfileId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreateTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdateTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Series", x => x.SeriesId);
                    table.ForeignKey(
                        name: "FK_Series_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "ProfileID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Novels_PrequelNovelId",
                table: "Novels",
                column: "PrequelNovelId",
                unique: true,
                filter: "[PrequelNovelId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Novels_SeriesId",
                table: "Novels",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_Articles_PrequelArticleId",
                table: "Articles",
                column: "PrequelArticleId",
                unique: true,
                filter: "[PrequelArticleId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Articles_SeriesId",
                table: "Articles",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_Series_ProfileId_IsDeleted",
                table: "Series",
                columns: new[] { "ProfileId", "IsDeleted" });

            migrationBuilder.AddForeignKey(
                name: "FK_Articles_Articles_PrequelArticleId",
                table: "Articles",
                column: "PrequelArticleId",
                principalTable: "Articles",
                principalColumn: "ArticleID");

            migrationBuilder.AddForeignKey(
                name: "FK_Articles_Series_SeriesId",
                table: "Articles",
                column: "SeriesId",
                principalTable: "Series",
                principalColumn: "SeriesId");

            migrationBuilder.AddForeignKey(
                name: "FK_Novels_Novels_PrequelNovelId",
                table: "Novels",
                column: "PrequelNovelId",
                principalTable: "Novels",
                principalColumn: "NovelID");

            migrationBuilder.AddForeignKey(
                name: "FK_Novels_Series_SeriesId",
                table: "Novels",
                column: "SeriesId",
                principalTable: "Series",
                principalColumn: "SeriesId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Articles_Articles_PrequelArticleId",
                table: "Articles");

            migrationBuilder.DropForeignKey(
                name: "FK_Articles_Series_SeriesId",
                table: "Articles");

            migrationBuilder.DropForeignKey(
                name: "FK_Novels_Novels_PrequelNovelId",
                table: "Novels");

            migrationBuilder.DropForeignKey(
                name: "FK_Novels_Series_SeriesId",
                table: "Novels");

            migrationBuilder.DropTable(
                name: "Series");

            migrationBuilder.DropIndex(
                name: "IX_Novels_PrequelNovelId",
                table: "Novels");

            migrationBuilder.DropIndex(
                name: "IX_Novels_SeriesId",
                table: "Novels");

            migrationBuilder.DropIndex(
                name: "IX_Articles_PrequelArticleId",
                table: "Articles");

            migrationBuilder.DropIndex(
                name: "IX_Articles_SeriesId",
                table: "Articles");

            migrationBuilder.DropColumn(
                name: "PrequelNovelId",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "SeriesId",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "PrequelArticleId",
                table: "Articles");

            migrationBuilder.DropColumn(
                name: "SeriesId",
                table: "Articles");
        }
    }
}
