using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// 留言新增 DiceRolledCount，取代「面數 0、點數 0」的空骰：
    /// 以前指令骰的留言會另外存一顆空骰，當成「擲過骰、不能編輯」的訊號。
    /// 回填後刪除空骰資料列。
    /// </summary>
    public partial class CommentDiceRolledCount : Migration
    {
        /// <summary>
        /// 手寫 SQL 包成 EXEC：idempotent script 把整個 migration 放在同一個批次，
        /// 直接參照這個 migration 才新增的欄位，編譯時會出現 Invalid column name。
        /// </summary>
        private static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DiceRolledCount",
                table: "Comments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // 回填：每則留言的骰子資料列數。介面擲骰一顆一列；指令骰的留言只有一顆空骰，記成 1。
            // 指令骰真正擲了幾顆，舊資料無法可靠地還原（內文的擲骰結果可以手寫），所以記 1；
            // 和改版前的擲骰統計（數骰子資料列）結果相同。
            migrationBuilder.Sql(Exec("""
                UPDATE c
                SET c.[DiceRolledCount] = d.[Cnt]
                FROM [Comments] c
                INNER JOIN (
                    SELECT [CommentID], COUNT(*) AS [Cnt]
                    FROM [Dices]
                    GROUP BY [CommentID]
                ) d ON d.[CommentID] = c.[CommentID]
                WHERE c.[DiceRolledCount] = 0
                """));

            // 空骰只是訊號，不是擲出的骰子；回填後已經用不到
            migrationBuilder.Sql(Exec("""
                DELETE FROM [Dices]
                WHERE [Sides] = 0
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 補回空骰：擲過骰但沒有任何骰子資料列的留言（指令骰的留言），舊版程式靠它判斷不能編輯
            migrationBuilder.Sql(Exec("""
                INSERT INTO [Dices] ([Sides], [Value], [CommentID])
                SELECT 0, 0, c.[CommentID]
                FROM [Comments] c
                WHERE c.[DiceRolledCount] > 0
                    AND NOT EXISTS (SELECT 1 FROM [Dices] d WHERE d.[CommentID] = c.[CommentID])
                """));

            migrationBuilder.DropColumn(
                name: "DiceRolledCount",
                table: "Comments");
        }
    }
}
