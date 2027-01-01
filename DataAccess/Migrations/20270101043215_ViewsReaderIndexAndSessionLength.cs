using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <summary>
    /// 觀看紀錄（<c>Views</c>）加上會員的索引，並把工作階段識別碼改成固定 36 字。
    /// 會員 ID 一起從 <c>nvarchar(max)</c> 改成 450 字，因為不限長度的欄位不能當索引鍵
    /// </summary>
    public partial class ViewsReaderIndexAndSessionLength : Migration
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
            // API 改成只接受 GUID 之前，cookie 的值會原樣寫入。不是 GUID 的清成 null 而不截斷：
            // 截斷後可能和別的工作階段相同。觀看次數是另外累計的，不受影響；這張表也只留 30 天。
            // 長度要另外檢查，因為 TRY_CAST 只看前 36 字。DATALENGTH 是位元組，nvarchar 每字 2 個
            migrationBuilder.Sql(Exec("""
                UPDATE [Views]
                SET [SessionId] = NULL
                WHERE [SessionId] IS NOT NULL
                    AND (DATALENGTH([SessionId]) <> 72 OR TRY_CAST([SessionId] AS uniqueidentifier) IS NULL)
                """));

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "Views",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SessionId",
                table: "Views",
                type: "char(36)",
                unicode: false,
                fixedLength: true,
                maxLength: 36,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            // 改欄位型別會把每一列重寫一次並留下舊欄位的空間，主索引會變成約兩倍大。重建後收回空間（正式環境的資料庫有容量上限）
            migrationBuilder.Sql(Exec("ALTER INDEX [PK_Views] ON [Views] REBUILD"));

            migrationBuilder.CreateIndex(
                name: "IX_Views_UserId_NovelId",
                table: "Views",
                columns: new[] { "UserId", "NovelId" },
                filter: "[UserId] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "ArticleId", "CreateTime" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Views_UserId_NovelId",
                table: "Views");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "Views",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)",
                oldMaxLength: 450,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SessionId",
                table: "Views",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "char(36)",
                oldUnicode: false,
                oldFixedLength: true,
                oldMaxLength: 36,
                oldNullable: true);
        }
    }
}
