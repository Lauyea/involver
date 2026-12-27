using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// 把既有閱讀紀錄的讀完時間（<c>ReachedEndAt</c>）從 UTC 改成台灣時間。
    /// 正式環境的網站是 Linux 容器，時區原本寫成 Windows 的名稱而沒有生效，<c>DateTime.Now</c> 一直是 UTC；
    /// 時區改成 <c>Asia/Taipei</c> 後，舊紀錄的讀完時間會少 8 小時，所以要補上。
    /// <c>EpisodeReads</c> 是改用容器之後才新增的，而且只有網站會寫入，所以整張表都是 UTC。
    /// <c>FirstReadAt</c> 與 <c>LastReadAt</c> 不改：它們會和加入清單、章節更新等其他沒有回填的舊時間比先後，只改一邊會比錯。
    /// 要在網站停止時和 Azure 的時區設定一起改（步驟見 <c>infra/README.md</c> 的「時區」）
    /// </summary>
    public partial class ShiftEpisodeReadsToTaiwanTime : Migration
    {
        /// <summary>
        /// 手寫 SQL 包成 EXEC：idempotent script 把整個 migration 放在同一個批次，見 ef-migration skill
        /// </summary>
        /// <param name="sql">要執行的 SQL</param>
        /// <returns>包成 EXEC 的 SQL</returns>
        private static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 只在 Azure SQL Database（EngineEdition = 5，也就是正式環境）執行：
            // 本機的網站跑在 Windows 的台灣時間，紀錄本來就正確，再加 8 小時反而會錯
            migrationBuilder.Sql(Exec("""
                IF CAST(SERVERPROPERTY('EngineEdition') AS int) = 5
                BEGIN
                    UPDATE [EpisodeReads]
                    SET [ReachedEndAt] = DATEADD(HOUR, 8, [ReachedEndAt])
                    WHERE [ReachedEndAt] IS NOT NULL;
                END
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 不還原：套用之後寫入的紀錄已經是台灣時間，和回填過的舊紀錄分不開，減回去會改錯新紀錄
        }
    }
}
