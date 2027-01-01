using System;
using System.Collections.Generic;
using System.Text.Json;

using DataAccess.Models.Monitoring;

using Involver.Services.Monitoring;

using Microsoft.Extensions.Logging;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 重要事件匯出成 Markdown 與 JSON
    /// </summary>
    [TestFixture]
    public class ImportantEventExporterTests
    {
        private static readonly DateTime Now = new(2026, 12, 1, 2, 30, 0, DateTimeKind.Utc);

        [Test]
        public void ToMarkdown_EventWithException_IncludesFieldsAndCodeBlocks()
        {
            var markdown = ImportantEventExporter.ToMarkdown([Event()], Info(totalCount: 1));

            Assert.Multiple(() =>
            {
                Assert.That(markdown, Does.Contain("# Involver 重要事件"));
                Assert.That(markdown, Does.Contain("- 篩選：狀態：未處理"));
                Assert.That(markdown, Does.Contain("## 1. [錯誤] 資料庫：`Execution Timeout Expired.`"));
                Assert.That(markdown, Does.Contain("- 次數：14（第一次 2026-11-30 20:30:00 UTC，最後 2026-12-01 01:30:00 UTC）"));
                Assert.That(markdown, Does.Contain("- 例外類型：`Microsoft.Data.SqlClient.SqlException`"));
                Assert.That(markdown, Does.Contain("- Request 路徑：`/Novels/Details/3`"));
                Assert.That(markdown, Does.Contain("~~~text" + Environment.NewLine + "Microsoft.Data.SqlClient.SqlException (0x80131904)"));
            });
        }

        [Test]
        public void ToMarkdown_AnyEvent_DoesNotIncludeUserIdOrHandler()
        {
            var markdown = ImportantEventExporter.ToMarkdown([Event()], Info(totalCount: 1));

            Assert.Multiple(() =>
            {
                Assert.That(markdown, Does.Not.Contain("user-secret-id"));
                Assert.That(markdown, Does.Not.Contain("admin-name"));
            });
        }

        [Test]
        public void ToMarkdown_ContentContainsTildes_UsesLongerFence()
        {
            var importantEvent = Event();
            importantEvent.Message = "before" + Environment.NewLine + "~~~~" + Environment.NewLine + "after";

            var markdown = ImportantEventExporter.ToMarkdown([importantEvent], Info(totalCount: 1));

            Assert.That(markdown, Does.Contain("~~~~~text" + Environment.NewLine + "before"));
        }

        [TestCase("/a\nb", "`/a\\u000Ab`")]
        [TestCase("/a\r\n\r\nb", "`/a\\u000D\\u000A\\u000D\\u000Ab`")]
        [TestCase("/a\u2028b", "`/a\\u2028b`")]
        [TestCase("/a\U000E0041b", "`/a\\uE0041b`")]
        [TestCase("/😀", "`/😀`")]
        [TestCase("/a`b", "`` /a`b ``")]
        [TestCase("/a``b`", "``` /a``b` ```")]
        [TestCase("/小說/詳細", "`/小說/詳細`")]
        public void ToMarkdown_RequestPathWithSpecialCharacters_StaysInOneInlineCode(string path, string expected)
        {
            var importantEvent = Event();
            importantEvent.RequestPath = path;

            var markdown = ImportantEventExporter.ToMarkdown([importantEvent], Info(totalCount: 1));

            Assert.That(markdown, Does.Contain($"- Request 路徑：{expected}{Environment.NewLine}"));
        }

        [Test]
        public void ToMarkdown_MessageFirstLineWithMarkdown_StaysInTitleAsInlineCode()
        {
            var importantEvent = Event();
            importantEvent.Message = "GET /a`b\r## c";

            var markdown = ImportantEventExporter.ToMarkdown([importantEvent], Info(totalCount: 1));

            Assert.That(markdown, Does.Contain($"資料庫：`` GET /a`b\\u000D## c ``{Environment.NewLine}"));
        }

        [Test]
        public void ToMarkdown_MoreEventsThanExported_SaysHowManyMatched()
        {
            var markdown = ImportantEventExporter.ToMarkdown([Event()], Info(totalCount: 250));

            Assert.That(markdown, Does.Contain("符合條件共 250 筆，只匯出最近的 1 筆"));
        }

        [Test]
        public void ToMarkdown_LongFirstLine_TruncatesTitle()
        {
            var importantEvent = Event();
            importantEvent.Message = new string('x', 300);

            var markdown = ImportantEventExporter.ToMarkdown([importantEvent], Info(totalCount: 1));

            Assert.That(markdown, Does.Contain($"資料庫：`{new string('x', 120)}…`"));
        }

        [Test]
        public void ToMarkdown_PersonalDataInMessageAndPath_IsRedacted()
        {
            var importantEvent = Event();
            importantEvent.Message = "付款通知找不到用戶。InvolverID: 00000000-de00-0000-0000-000000000001";
            importantEvent.ExceptionDetail = "Cannot insert duplicate key row. The duplicate key value is (someone@example.com).";
            importantEvent.RequestPath = "/Preview/AbCdEf123secret";

            var markdown = ImportantEventExporter.ToMarkdown([importantEvent], Info(totalCount: 1));

            Assert.Multiple(() =>
            {
                Assert.That(markdown, Does.Not.Contain("00000000-de00-0000-0000-000000000001"));
                Assert.That(markdown, Does.Not.Contain("someone@example.com"));
                Assert.That(markdown, Does.Not.Contain("AbCdEf123secret"));
                Assert.That(markdown, Does.Contain("InvolverID: <id>"));
                Assert.That(markdown, Does.Contain("The duplicate key value is (<email>)"));
                Assert.That(markdown, Does.Contain("- Request 路徑：`/Preview/<token>`"));
                // TraceId 是 32 個十六進位字元，不是 GUID 格式，要保留才能到 App Insights 查
                Assert.That(markdown, Does.Contain("0af7651916cd43dd8448eb211c80319c"));
            });
        }

        [TestCase("/Preview/AbC-123_x", "/Preview/<token>")]
        [TestCase("/api/v1/previews/AbC-123_x/content", "/api/v1/previews/<token>/content")]
        [TestCase("/api/v1/Previews/AbC-123_x/status", "/api/v1/Previews/<token>/status")]
        [TestCase("POST https://involver.tw/api/v1/previews/AbC-123_x/revoke failed", "POST https://involver.tw/api/v1/previews/<token>/revoke failed")]
        [TestCase("/Novels/Join/AbC-123_x?from=mail", "/Novels/Join/<token>?from=mail")]
        [TestCase("/api/v1/previews", "/api/v1/previews")]
        [TestCase("/Functions/Preview", "/Functions/Preview")]
        [TestCase("/Novels/Details/3", "/Novels/Details/3")]
        public void Redact_PathWithLinkToken_HidesOnlyToken(string text, string expected)
        {
            Assert.That(ImportantEventExporter.Redact(text), Is.EqualTo(expected));
        }

        [Test]
        public void ToJson_TimestampsFromDatabase_AreWrittenAsUtc()
        {
            var importantEvent = Event();
            importantEvent.LastOccurredAt = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified);

            var json = ImportantEventExporter.ToJson([importantEvent], Info(totalCount: 1));

            using var document = JsonDocument.Parse(json);
            var first = document.RootElement.GetProperty("events")[0];
            Assert.That(first.GetProperty("lastOccurredAt").GetString(), Is.EqualTo("2026-12-01T02:30:00Z"));
        }

        [Test]
        public void ToJson_AnyEvent_WritesEnumsAsStringsWithoutUserId()
        {
            var json = ImportantEventExporter.ToJson([Event()], Info(totalCount: 3));

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var first = root.GetProperty("events")[0];
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("totalCount").GetInt32(), Is.EqualTo(3));
                Assert.That(root.GetProperty("exportedCount").GetInt32(), Is.EqualTo(1));
                Assert.That(first.GetProperty("category").GetString(), Is.EqualTo("Database"));
                Assert.That(first.GetProperty("level").GetString(), Is.EqualTo("Error"));
                Assert.That(first.GetProperty("status").GetString(), Is.EqualTo("Open"));
                Assert.That(first.GetProperty("occurrenceCount").GetInt32(), Is.EqualTo(14));
                Assert.That(first.TryGetProperty("userId", out _), Is.False);
                Assert.That(first.TryGetProperty("handledByUserName", out _), Is.False);
                Assert.That(json, Does.Not.Contain("user-secret-id"));
            });
        }

        /// <summary>
        /// 建立一筆資料庫逾時的事件（含使用者與處理人，用來確認匯出時會移除）
        /// </summary>
        /// <returns>事件</returns>
        private static ImportantEvent Event() => new()
        {
            Id = 7,
            Fingerprint = "fp",
            Category = ImportantEventCategory.Database,
            Level = LogLevel.Error,
            Source = "Microsoft.EntityFrameworkCore.Database.Command",
            Message = "Execution Timeout Expired." + Environment.NewLine + "second line",
            ExceptionType = "Microsoft.Data.SqlClient.SqlException",
            ExceptionDetail = "Microsoft.Data.SqlClient.SqlException (0x80131904): Execution Timeout Expired." + Environment.NewLine
                + "   at Involver.Pages.Novels.DetailsModel.OnGetAsync(Int32 id)",
            OccurrenceCount = 14,
            FirstOccurredAt = Now.AddHours(-6),
            LastOccurredAt = Now.AddHours(-1),
            TraceId = "0af7651916cd43dd8448eb211c80319c",
            UserId = "user-secret-id",
            RequestPath = "/Novels/Details/3",
            Status = ImportantEventStatus.Open,
            HandledByUserName = "admin-name",
        };

        /// <summary>
        /// 匯出範圍（篩選：未處理）
        /// </summary>
        /// <param name="totalCount">符合條件的總筆數</param>
        /// <returns>匯出範圍</returns>
        private static ImportantEventExportInfo Info(int totalCount) =>
            new(Now, new List<string> { "狀態：未處理" }, totalCount);
    }
}
