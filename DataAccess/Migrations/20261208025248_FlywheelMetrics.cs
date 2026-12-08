using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// Issue #294：飛輪指標。章節的發布時間回填與「是否排程發布」、投票的結束時間、追蹤通知的處理時間（#295 使用）、
    /// 「這一集依哪次投票寫成」（#301 規劃）與每日快照的飛輪欄位
    /// </summary>
    public partial class FlywheelMetrics : Migration
    {
        /// <summary>
        /// 手寫 SQL 包成 EXEC：idempotent script 把整個 migration 放在同一個批次，
        /// 直接參照這個 migration 才新增的欄位，編譯時會出現 Invalid column name。
        /// </summary>
        private static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EndedAt",
                table: "Votings",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BasedOnVotingID",
                table: "Episodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsScheduled",
                table: "Episodes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "NotifiedAt",
                table: "Episodes",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MonthlyNewCreators",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MonthlyNewCreatorsFromReaders",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ReturnCohortVoters",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ReturnCohortVotersRead",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyCompletedLoops",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyPublishedEpisodes",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyPublishedEpisodesWithVoting",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyVotingEndReaders",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyVotingEndReadersVoted",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "NotifiedAt",
                table: "Articles",
                type: "datetime2",
                nullable: true);

            // 回填。UpdateTime、DeadLine 是網站的當地時間（正式環境是台灣時間，固定 +8、沒有日光節約時間），
            // 新欄位是 UTC，所以減 8 小時。

            // 在回填發布時間之前：#294 之前只有排程發布的章節才有 PublishAt
            migrationBuilder.Sql(Exec("""
                UPDATE [Episodes]
                SET [IsScheduled] = 1
                WHERE [PublishAt] IS NOT NULL
                """));

            // 立即發布的舊章節沒有發布時間：以更新時間回填（Issue #294 起立即發布也會寫入 PublishAt）
            migrationBuilder.Sql(Exec("""
                UPDATE [Episodes]
                SET [PublishAt] = DATEADD(HOUR, -8, [UpdateTime])
                WHERE [PublishAt] IS NULL
                """));

            // 已結束的限時投票：結束時間就是期限。
            // 限量、限值投票沒有期限，維持 null（指標改用最後一張票的時間推算）
            migrationBuilder.Sql(Exec("""
                UPDATE [Votings]
                SET [EndedAt] = DATEADD(HOUR, -8, [DeadLine])
                WHERE [End] = 1 AND [DeadLine] IS NOT NULL AND [EndedAt] IS NULL
                """));

            // 追蹤通知（#295）不補發：現有的文章與已發布的章節都標記為已處理，排定在未來發布的章節維持 null
            migrationBuilder.Sql(Exec("""
                UPDATE [Articles]
                SET [NotifiedAt] = SYSUTCDATETIME()
                WHERE [NotifiedAt] IS NULL
                """));
            migrationBuilder.Sql(Exec("""
                UPDATE [Episodes]
                SET [NotifiedAt] = SYSUTCDATETIME()
                WHERE [NotifiedAt] IS NULL AND [PublishAt] <= SYSUTCDATETIME()
                """));

            migrationBuilder.CreateIndex(
                name: "IX_Votings_EndedAt",
                table: "Votings",
                column: "EndedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_BasedOnVotingID",
                table: "Episodes",
                column: "BasedOnVotingID");

            migrationBuilder.CreateIndex(
                name: "IX_Episodes_Unnotified",
                table: "Episodes",
                column: "PublishAt",
                filter: "[NotifiedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Articles_Unnotified",
                table: "Articles",
                column: "CreateTime",
                filter: "[NotifiedAt] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Episodes_Votings_BasedOnVotingID",
                table: "Episodes",
                column: "BasedOnVotingID",
                principalTable: "Votings",
                principalColumn: "VotingID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Episodes_Votings_BasedOnVotingID",
                table: "Episodes");

            migrationBuilder.DropIndex(
                name: "IX_Votings_EndedAt",
                table: "Votings");

            migrationBuilder.DropIndex(
                name: "IX_Episodes_BasedOnVotingID",
                table: "Episodes");

            migrationBuilder.DropIndex(
                name: "IX_Episodes_Unnotified",
                table: "Episodes");

            migrationBuilder.DropIndex(
                name: "IX_Articles_Unnotified",
                table: "Articles");

            migrationBuilder.DropColumn(
                name: "EndedAt",
                table: "Votings");

            migrationBuilder.DropColumn(
                name: "BasedOnVotingID",
                table: "Episodes");

            migrationBuilder.DropColumn(
                name: "IsScheduled",
                table: "Episodes");

            migrationBuilder.DropColumn(
                name: "NotifiedAt",
                table: "Episodes");

            migrationBuilder.DropColumn(
                name: "MonthlyNewCreators",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "MonthlyNewCreatorsFromReaders",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "ReturnCohortVoters",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "ReturnCohortVotersRead",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyCompletedLoops",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyPublishedEpisodes",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyPublishedEpisodesWithVoting",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyVotingEndReaders",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyVotingEndReadersVoted",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "NotifiedAt",
                table: "Articles");
        }
    }
}
