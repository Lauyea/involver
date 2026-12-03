using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddContentListsAndLikes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContentLikes",
                columns: table => new
                {
                    ContentLikeId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProfileId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ArticleId = table.Column<int>(type: "int", nullable: true),
                    NovelId = table.Column<int>(type: "int", nullable: true),
                    CreateTime = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentLikes", x => x.ContentLikeId);
                    table.CheckConstraint("CK_ContentLikes_ExactlyOneTarget", "(CASE WHEN [ArticleId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [NovelId] IS NULL THEN 0 ELSE 1 END) = 1");
                    table.ForeignKey(
                        name: "FK_ContentLikes_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "ArticleID");
                    table.ForeignKey(
                        name: "FK_ContentLikes_Novels_NovelId",
                        column: x => x.NovelId,
                        principalTable: "Novels",
                        principalColumn: "NovelID");
                    table.ForeignKey(
                        name: "FK_ContentLikes_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "ProfileID");
                });

            migrationBuilder.CreateTable(
                name: "ContentLists",
                columns: table => new
                {
                    ContentListId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProfileId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Visibility = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreateTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdateTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentLists", x => x.ContentListId);
                    table.ForeignKey(
                        name: "FK_ContentLists_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "ProfileID");
                });

            migrationBuilder.CreateTable(
                name: "ContentListItems",
                columns: table => new
                {
                    ContentListItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContentListId = table.Column<int>(type: "int", nullable: false),
                    ArticleId = table.Column<int>(type: "int", nullable: true),
                    NovelId = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    AddedTime = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentListItems", x => x.ContentListItemId);
                    table.CheckConstraint("CK_ContentListItems_ExactlyOneTarget", "(CASE WHEN [ArticleId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [NovelId] IS NULL THEN 0 ELSE 1 END) = 1");
                    table.ForeignKey(
                        name: "FK_ContentListItems_Articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "Articles",
                        principalColumn: "ArticleID");
                    table.ForeignKey(
                        name: "FK_ContentListItems_ContentLists_ContentListId",
                        column: x => x.ContentListId,
                        principalTable: "ContentLists",
                        principalColumn: "ContentListId");
                    table.ForeignKey(
                        name: "FK_ContentListItems_Novels_NovelId",
                        column: x => x.NovelId,
                        principalTable: "Novels",
                        principalColumn: "NovelID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContentLikes_ArticleId",
                table: "ContentLikes",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentLikes_NovelId",
                table: "ContentLikes",
                column: "NovelId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentLikes_ProfileId_ArticleId",
                table: "ContentLikes",
                columns: new[] { "ProfileId", "ArticleId" },
                unique: true,
                filter: "[ArticleId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContentLikes_ProfileId_CreateTime",
                table: "ContentLikes",
                columns: new[] { "ProfileId", "CreateTime" });

            migrationBuilder.CreateIndex(
                name: "IX_ContentLikes_ProfileId_NovelId",
                table: "ContentLikes",
                columns: new[] { "ProfileId", "NovelId" },
                unique: true,
                filter: "[NovelId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContentListItems_ArticleId",
                table: "ContentListItems",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentListItems_ContentListId_ArticleId",
                table: "ContentListItems",
                columns: new[] { "ContentListId", "ArticleId" },
                unique: true,
                filter: "[ArticleId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContentListItems_ContentListId_NovelId",
                table: "ContentListItems",
                columns: new[] { "ContentListId", "NovelId" },
                unique: true,
                filter: "[NovelId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContentListItems_ContentListId_SortOrder",
                table: "ContentListItems",
                columns: new[] { "ContentListId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ContentListItems_NovelId",
                table: "ContentListItems",
                column: "NovelId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentLists_ProfileId",
                table: "ContentLists",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentLists_ProfileId_WatchLater",
                table: "ContentLists",
                column: "ProfileId",
                unique: true,
                filter: "[Kind] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContentLikes");

            migrationBuilder.DropTable(
                name: "ContentListItems");

            migrationBuilder.DropTable(
                name: "ContentLists");
        }
    }
}
