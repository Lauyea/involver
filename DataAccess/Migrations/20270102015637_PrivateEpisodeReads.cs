using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// 私人房間的閱讀另存一筆（Issue #488）。既有的紀錄都是公開時讀的，維持 <c>IsPrivate = 0</c>，不必回填
    /// </summary>
    public partial class PrivateEpisodeReads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EpisodeReads_ProfileId_EpisodeId",
                table: "EpisodeReads");

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "EpisodeReads",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeReads_ProfileId_EpisodeId_IsPrivate",
                table: "EpisodeReads",
                columns: new[] { "ProfileId", "EpisodeId", "IsPrivate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 同一章可能有公開與私人房間的兩筆，只留公開的，才能建回舊的唯一索引
            migrationBuilder.Sql("EXEC(N'DELETE FROM [EpisodeReads] WHERE [IsPrivate] = 1');");

            migrationBuilder.DropIndex(
                name: "IX_EpisodeReads_ProfileId_EpisodeId_IsPrivate",
                table: "EpisodeReads");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "EpisodeReads");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeReads_ProfileId_EpisodeId",
                table: "EpisodeReads",
                columns: new[] { "ProfileId", "EpisodeId" },
                unique: true);
        }
    }
}
