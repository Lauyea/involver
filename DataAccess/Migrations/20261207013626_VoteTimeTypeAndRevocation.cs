using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class VoteTimeTypeAndRevocation : Migration
    {
        /// <summary>
        /// 手寫 SQL 包成 EXEC：idempotent script 把整個 migration 放在同一個批次，
        /// 直接參照這個 migration 才新增的欄位，編譯時會出現 Invalid column name。
        /// </summary>
        private static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "CoinType",
                table: "Votes",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Votes",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RevokedAt",
                table: "Votes",
                type: "datetime2",
                nullable: true);

            // 回填投票時間與幣別：每人每個投票只能投一次，所以「投票者＋投票 ID」可以對回流水帳的扣款
            // （TransactionType 10 = 投票、ReferenceType 3 = 投票、扣款金額為負）。
            // 免費投票不扣幣、流水帳開始記錄前的票沒有紀錄，維持 null
            migrationBuilder.Sql(Exec("""
                UPDATE v
                SET v.[CreatedAt] = t.[CreatedAt],
                    v.[CoinType] = t.[CoinType]
                FROM [Votes] v
                INNER JOIN [NormalOptions] o ON o.[NormalOptionID] = v.[NormalOptionID]
                CROSS APPLY (
                    SELECT TOP 1 ct.[CreatedAt], ct.[CoinType]
                    FROM [CoinTransactions] ct
                    WHERE ct.[ProfileId] = v.[OwnerID]
                      AND ct.[TransactionType] = 10
                      AND ct.[ReferenceType] = 3
                      AND ct.[ReferenceId] = CAST(o.[VotingID] AS nvarchar(20))
                      AND ct.[Amount] < 0
                    ORDER BY ct.[Id]
                ) t
                WHERE v.[CreatedAt] IS NULL
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CoinType",
                table: "Votes");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Votes");

            migrationBuilder.DropColumn(
                name: "RevokedAt",
                table: "Votes");
        }
    }
}
