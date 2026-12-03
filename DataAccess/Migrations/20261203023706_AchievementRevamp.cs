using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// 成就改版：成就的條件改成「指標＋門檻」存在資料庫，等級取代 Rank，並記錄每次解鎖實際發放的獎勵。
    /// 既有成就的等級由 Rank 換算（1 銅、2 銀、其他金），指標設為 Manual（不會自動發放），由後台匯入新的成就清單。
    /// </summary>
    public partial class AchievementRevamp : Migration
    {
        /// <summary>
        /// 手寫 SQL 包成 EXEC：idempotent script 把整個 migration 放在同一個批次，
        /// 直接參照這個 migration 才新增或刪除的欄位，編譯時會出現 Invalid column name。
        /// </summary>
        private static string Exec(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "RewardedCoins",
                table: "ProfileAchievement",
                type: "money",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Achievements",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Special");

            migrationBuilder.AddColumn<string>(
                name: "Tier",
                table: "Achievements",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Bronze");

            migrationBuilder.AddColumn<decimal>(
                name: "Reward",
                table: "Achievements",
                type: "money",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Icon",
                table: "Achievements",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Metric",
                table: "Achievements",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.AddColumn<int>(
                name: "Threshold",
                table: "Achievements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsHidden",
                table: "Achievements",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Achievements",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                table: "Achievements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Achievements",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "getdate()");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Achievements",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "getdate()");

            // 等級由舊的 Rank 換算
            migrationBuilder.Sql(Exec("""
                UPDATE [Achievements]
                SET [Tier] = CASE [Rank] WHEN 1 THEN N'Bronze' WHEN 2 THEN N'Silver' ELSE N'Gold' END
                """));

            // 過去解鎖時依 Rank 發放的獎勵（10／30／100）
            migrationBuilder.Sql(Exec("""
                UPDATE pa
                SET pa.[RewardedCoins] = CASE a.[Rank] WHEN 1 THEN 10 WHEN 2 THEN 30 ELSE 100 END
                FROM [ProfileAchievement] pa
                INNER JOIN [Achievements] a ON a.[AchievementID] = pa.[AchievementID]
                """));

            migrationBuilder.DropColumn(
                name: "Rank",
                table: "Achievements");

            migrationBuilder.CreateIndex(
                name: "IX_Achievements_Code",
                table: "Achievements",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Achievements_Metric_IsActive",
                table: "Achievements",
                columns: new[] { "Metric", "IsActive" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Achievements_Code",
                table: "Achievements");

            migrationBuilder.DropIndex(
                name: "IX_Achievements_Metric_IsActive",
                table: "Achievements");

            migrationBuilder.AddColumn<int>(
                name: "Rank",
                table: "Achievements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql(Exec("""
                UPDATE [Achievements]
                SET [Rank] = CASE [Tier] WHEN N'Bronze' THEN 1 WHEN N'Silver' THEN 2 ELSE 3 END
                """));

            migrationBuilder.DropColumn(
                name: "RewardedCoins",
                table: "ProfileAchievement");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "Icon",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "IsHidden",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "Metric",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "Reward",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "SortOrder",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "Threshold",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "Tier",
                table: "Achievements");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Achievements");
        }
    }
}
