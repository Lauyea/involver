using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class RoutineWorkRuns : Migration
    {
        /// <summary>
        /// 手寫 SQL 包成 EXEC：idempotent script 把整個 migration 放在同一個批次，
        /// 直接參照這個 migration 才新增的資料表，編譯時會出現錯誤。
        /// </summary>
        /// <param name="sql">SQL</param>
        /// <returns>包好的 SQL</returns>
        private static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RoutineWorkRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Step = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Period = table.Column<DateOnly>(type: "date", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoutineWorkRuns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RoutineWorkRuns_Step_Period",
                table: "RoutineWorkRuns",
                columns: new[] { "Step", "Period" },
                unique: true);

            // 部署前，這個月的月累計已經由舊版排程在 1 日歸零。沒有先補上完成紀錄，
            // 新版排程會以為這個月還沒做，把月中累積的數字歸零。月份以台灣時間計算
            migrationBuilder.Sql(Exec("""
                INSERT INTO [RoutineWorkRuns] ([Step], [Period], [CompletedAt])
                SELECT s.[Step], DATEFROMPARTS(YEAR(t.[Now]), MONTH(t.[Now]), 1), SYSUTCDATETIME()
                FROM (VALUES (N'ResetNovelMonthlyCoins'), (N'ResetArticleMonthlyCoins'), (N'ResetInvolvingMonthlyValue')) AS s([Step])
                CROSS JOIN (SELECT DATEADD(HOUR, 8, SYSUTCDATETIME()) AS [Now]) AS t
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoutineWorkRuns");
        }
    }
}
