using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// 撤回成就改成標記時間，不刪除紀錄。之前撤回的紀錄已經刪除，不回填
    /// </summary>
    public partial class AchievementRevokedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RevokedAt",
                table: "ProfileAchievement",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 舊版的程式沒有撤回的標記，留著這些紀錄會變成還擁有，所以照舊版的做法刪除
            migrationBuilder.Sql("EXEC(N'DELETE FROM [ProfileAchievement] WHERE [RevokedAt] IS NOT NULL');");

            migrationBuilder.DropColumn(
                name: "RevokedAt",
                table: "ProfileAchievement");
        }
    }
}
