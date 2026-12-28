using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using DataAccess.Common;

using Involver.Services;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 角色卡的匯入與匯出：匯出再匯入結果相同、括號提示視為空白、兩種 Markdown 樣式、JSON、對不上的欄位、超長與惡意內容。
    /// Markdown 用 Markdig 解析，惡意內容的解析時間不能依賴逾時
    /// </summary>
    [TestFixture]
    public class CharacterCardFormatTests
    {
        private static readonly CharacterCardContext Context = new("中土世界", "測試支線", "一位熟悉山路的嚮導。\n和主角團沒有交情。", "這個世界沒有魔法。");

        /// <summary>
        /// 四個欄位的角色卡：年齡（重點）、種族、成長經歷（長、重點）、重要事件（長、沒有提示）
        /// </summary>
        private static List<CharacterField> CardFields() =>
        [
            new() { Group = "基本資訊", Label = "年齡", Long = false, Hint = "當下角色年齡", Featured = true },
            new() { Group = "基本資訊", Label = "種族", Long = false, Hint = "若有特殊種族（或血統），在此說明" },
            new() { Group = "個人背景", Label = "成長經歷", Long = true, Hint = "重要的童年事件", Featured = true },
            new() { Group = "個人背景", Label = "重要事件", Long = true, Hint = string.Empty },
        ];

        /// <summary>
        /// 讀取 TestData/CharacterCardFormatTests 底下的檔案
        /// </summary>
        private static string ReadTestData(string name)
            => File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", nameof(CharacterCardFormatTests), name));

        [Test]
        public void ImportFormat_WithExportedMarkdown_ReturnsSameFields()
        {
            var fields = CharacterCard.Default.ToList();

            var result = CharacterCardFormat.ImportFormat(CharacterCardFormat.RenderFormatMarkdown("中土世界", fields));

            Assert.That(result.ErrorMessage, Is.Null);
            AssertSameFields(result.Fields, fields);
        }

        /// <summary>
        /// 名稱超過上限時，用截斷後的名稱比對，和存檔的名稱一致；截在 emoji 中間也不會出錯
        /// </summary>
        [TestCase("名")]
        [TestCase("a😀")]
        public void ImportFormat_WithLabelsSameAfterTruncation_KeepsFirst(string unit)
        {
            var prefix = string.Concat(Enumerable.Repeat(unit, CharacterCard.LabelLength));

            var result = CharacterCardFormat.ImportFormat($"- **{prefix}甲**：（一）\n- **{prefix}乙**：（二）\n- **年齡**：（三）");

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Fields.Select(f => f.Hint), Is.EqualTo(new[] { "一", "三" }));
            Assert.That(result.Fields[0].Label, Is.EqualTo(CharacterCard.Truncate(prefix, CharacterCard.LabelLength)));
            Assert.That(result.Warnings, Has.Count.EqualTo(1));
        }

        [Test]
        public void ImportFormat_WithLabelsAtLimit_KeepsBoth()
        {
            var prefix = new string('名', CharacterCard.LabelLength - 1);

            var result = CharacterCardFormat.ImportFormat($"- **{prefix}甲**：（一）\n- **{prefix}乙**：（二）");

            Assert.That(result.Fields.Select(f => f.Label), Is.EqualTo(new[] { prefix + "甲", prefix + "乙" }));
            Assert.That(result.Warnings, Is.Empty);
        }

        [Test]
        public void ImportCard_WithFullWidthAndComposedLabels_MatchesFields()
        {
            List<CharacterField> fields = [new() { Group = "ＩＤ", Label = "Cafe\u0301 名" }, new() { Group = "基本資訊", Label = "年齡" }];

            var result = CharacterCardFormat.ImportCard("__ID__\n- **ｃaf\u00e9名**：甲\n- **Ｃaf\u00e9　名**：乙\n\n__基本 資訊__\n- **年　齡**：20", fields);

            Assert.That(result.Values, Is.EqualTo(new[] { "乙", "20" }));
            Assert.That(result.Unmatched.Select(u => u.Value), Is.EqualTo(new[] { "甲" }));
        }

        [TestCase("- **{0}**：內容")]
        [TestCase("## {0}\n內容")]
        [TestCase("__{0}__\n- **年齡**：20")]
        [TestCase("[{{\"label\":\"{0}\",\"value\":\"內容\"}}]")]
        public void ImportCard_WithVeryLongLabel_ReturnsResultInTime(string format)
        {
            var label = new string('Ａ', CharacterCardFormat.MaxImportLength - 100);
            var stopwatch = Stopwatch.StartNew();

            var result = CharacterCardFormat.ImportCard(string.Format(format, label), CardFields());

            stopwatch.Stop();
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        }

        [Test]
        public void ImportFormat_WithExportedJson_ReturnsSameFields()
        {
            var fields = CardFields();

            var result = CharacterCardFormat.ImportFormat(CharacterCardFormat.RenderFormatJson("中土世界", fields));

            Assert.That(result.ErrorMessage, Is.Null);
            AssertSameFields(result.Fields, fields);
        }

        [Test]
        public void ImportFormat_WithUngroupedField_KeepsEmptyGroup()
        {
            var fields = new List<CharacterField>
            {
                new() { Group = string.Empty, Label = "外號", Hint = "怎麼稱呼" },
                new() { Group = "背景", Label = "過去", Long = true, Hint = "發生過什麼" },
            };

            var result = CharacterCardFormat.ImportFormat(CharacterCardFormat.RenderFormatMarkdown("系列", fields));

            AssertSameFields(result.Fields, fields);
        }

        [Test]
        public void ImportFormat_WithDuplicateField_KeepsFirstAndWarns()
        {
            const string text = "__基本資訊__\n- **年齡**：（第一個）\n- **年齡**：（第二個）\n";

            var result = CharacterCardFormat.ImportFormat(text);

            Assert.That(result.Fields.Select(f => f.Hint), Is.EqualTo(new[] { "第一個" }));
            Assert.That(result.Warnings, Has.Some.Contains("重複"));
        }

        [Test]
        public void ImportFormat_WithTooManyFields_KeepsMaxFieldsAndWarns()
        {
            var lines = Enumerable.Range(1, CharacterCard.MaxFields + 5).Select(i => $"- **欄位{i}**：（提示）");

            var result = CharacterCardFormat.ImportFormat("__分組__\n" + string.Join('\n', lines));

            Assert.That(result.Fields, Has.Count.EqualTo(CharacterCard.MaxFields));
            Assert.That(result.Warnings, Has.Some.Contains(CharacterCard.MaxFields.ToString()));
        }

        [Test]
        public void ImportFormat_WithLongLabel_TruncatesLabel()
        {
            var label = new string('長', CharacterCard.LabelLength + 10);

            var result = CharacterCardFormat.ImportFormat($"- **{label}**：（提示）");

            Assert.That(result.Fields.Single().Label, Has.Length.EqualTo(CharacterCard.LabelLength));
        }

        [Test]
        public void ImportFormat_WithoutFields_ReturnsError()
        {
            var result = CharacterCardFormat.ImportFormat("只是一段文字，沒有任何欄位。");

            Assert.That(result.ErrorMessage, Is.Not.Null);
            Assert.That(result.Fields, Is.Empty);
        }

        [Test]
        public void ImportCard_WithFilledExport_ReturnsSameValues()
        {
            var fields = CardFields();
            var values = new[] { "27", "精靈", "在北方礦鎮長大。\n\n十四歲離家。\n- 當過嚮導學徒\n**秘密**：會說龍語", "礦坑坍塌" };
            var submission = new CharacterSubmissionView(
                1,
                "reader",
                "讀者",
                "艾菈．凡恩",
                [.. fields.Select((f, i) => new CharacterFieldValue { Group = f.Group, Label = f.Label, Long = f.Long, Featured = f.Featured, Value = values[i] })],
                CharacterSubmissionStatus.Adopted,
                null,
                DateTime.UtcNow,
                []);

            var markdown = CharacterCardFormat.RenderSubmissionsMarkdown("測試支線", "採用的角色", [submission]);
            var result = CharacterCardFormat.ImportCard(markdown, fields);

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("艾菈．凡恩"));
            Assert.That(result.Values, Is.EqualTo(values));
            Assert.That(result.Unmatched, Is.Empty);
        }

        [TestCase("---")]
        [TestCase("***")]
        [TestCase("___")]
        [TestCase("- - -")]
        [TestCase("* * *")]
        [TestCase("_ _ _")]
        [TestCase("-----")]
        public void ImportCard_WithSeparatorLineInLongText_ReturnsSameValues(string separator)
        {
            var fields = CardFields();
            var values = new[] { "27", "精靈", $"第一段\n{separator}\n第二段", $"{separator}\n礦坑坍塌" };

            var result = CharacterCardFormat.ImportCard(RenderSubmission(fields, values), fields);

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Values, Is.EqualTo(values));
        }

        [Test]
        public void ImportCard_WithMarkdownLikeLinesInLongText_ReturnsSameValues()
        {
            var fields = CardFields();
            var growth = string.Join('\n', "# 不是標題", "## 也不是", "__不是分組__", "**不是分組**", "- **不是欄位**：內容", "**不是欄位：**內容", "\\開頭的反斜線", "* 項目", "+ 項目", "1. 編號", "> 引言", "```", "[註]: 說明", "（整行括號，但有其他行）");
            var values = new[] { "27", "精靈", growth, "最後一行\n---" };

            var result = CharacterCardFormat.ImportCard(RenderSubmission(fields, values), fields);

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Values, Is.EqualTo(values));
        }

        [Test]
        public void ImportCard_WithIndentedBackslash_KeepsBackslash()
        {
            var fields = CardFields();
            var values = new[] { "27", "精靈", "第一行\n  \\縮排的反斜線", "礦坑坍塌" };

            var result = CharacterCardFormat.ImportCard(RenderSubmission(fields, values), fields);

            // 行首的空白匯入時會去掉，反斜線要留下
            Assert.That(result.Values[2], Is.EqualTo("第一行\n\\縮排的反斜線"));
        }

        [Test]
        public void ImportCard_WithSeparatorInLlmSubItems_KeepsContentAndStopsAtTopLevelSeparator()
        {
            const string text = "## 艾菈\n__個人背景__\n- **成長經歷** ★：\n  - 第一段\n  - ---\n  - 第二段\n  ***\n  第三段\n- **重要事件**：\n  - 礦坑坍塌\n\n---\n\n希望這個角色符合你的故事！";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Values[2], Is.EqualTo("第一段\n---\n第二段\n***\n第三段"));
            Assert.That(result.Values[3], Is.EqualTo("礦坑坍塌"));
        }

        [Test]
        public void ImportCard_WithIndentedSeparatorsInLlmSubItems_KeepsWholeLine()
        {
            const string text = "## 艾菈\n__個人背景__\n- **成長經歷**：\n  - 第一段\n  * * *\n  - 第二段\n  - - -\n  - 第三段\n  - * * *\n  - ___\n  - 第四段";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            // 「  * * *」「  - - -」整行都是分隔線，不是「* *」「- -」這兩個子項目
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Values[2], Is.EqualTo("第一段\n* * *\n第二段\n- - -\n第三段\n* * *\n___\n第四段"));
        }

        [Test]
        public void ImportCard_WithChatTextFollowedBySeparator_DoesNotTreatTextAsHeading()
        {
            const string text = "以下是角色卡\n---\n## 艾菈\n__基本資訊__\n- **年齡**：27";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            // 「文字」下一行是 --- 時是分隔線，不是 Setext 標題，「以下是角色卡」不會變成角色名稱
            Assert.That(result.CharacterName, Is.EqualTo("艾菈"));
            Assert.That(result.Values[0], Is.EqualTo("27"));
        }

        [Test]
        public void ImportCard_WithLinkDefinitionAndCommentLikeItems_KeepsThemAsContent()
        {
            const string text = "## 米拉\n\n## 個人背景\n\n### 成長經歷\n[註]: 港口的名字\n在港口長大。\n\n### 重要事件\n- [事件]: 船難\n- <!-- 沒有結尾的註解\n- 失去了船";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            // Markdig 會把「[名稱]: 網址」當成連結定義從段落裡拿掉，匯入時要補回來；清單項目裡以 <!-- 開頭的一行是內容
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Values[2], Is.EqualTo("[註]: 港口的名字\n在港口長大。"));
            Assert.That(result.Values[3], Is.EqualTo("[事件]: 船難\n<!-- 沒有結尾的註解\n失去了船"));
        }

        [Test]
        public void ImportCard_WithCommentOnlyListItem_SkipsComment()
        {
            const string text = "__個人背景__\n- **成長經歷**：\n  - 在港口長大\n- <!-- 以下是選填 -->\n- **重要事件**：船難";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            Assert.That(result.Values[2], Is.EqualTo("在港口長大"));
            Assert.That(result.Values[3], Is.EqualTo("船難"));
        }

        [Test]
        public void ImportCard_WithCodeBlockInsideNumberedList_ReadsCodeBlock()
        {
            const string text = "以下是角色卡：\n\n1. 內容：\n   ```markdown\n   ## 艾菈\n   __基本資訊__\n   - **年齡**：27\n   ```\n2. 需要調整再告訴我。";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("艾菈"));
            Assert.That(result.Values[0], Is.EqualTo("27"));
        }

        [TestCase("fullwidth-heading")]
        [TestCase("comment-lines")]
        [TestCase("inline-comments")]
        [TestCase("unclosed-links")]
        [TestCase("many-fields")]
        public void ImportCard_WithLargeCraftedContent_ParsesWithinOneSecond(string kind)
        {
            var text = CraftedContent(kind);
            var stopwatch = Stopwatch.StartNew();

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            stopwatch.Stop();
            Assert.That(text, Has.Length.InRange(CharacterCardFormat.MaxImportLength - 10, CharacterCardFormat.MaxImportLength));
            Assert.That(result.ErrorMessage, Is.Not.EqualTo(CharacterCardFormat.TooComplexMessage));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        }

        [TestCase("fullwidth-heading")]
        [TestCase("comment-lines")]
        [TestCase("inline-comments")]
        [TestCase("unclosed-links")]
        public void ImportFormat_WithLargeCraftedContent_ParsesWithinOneSecond(string kind)
        {
            var text = CraftedContent(kind);
            var stopwatch = Stopwatch.StartNew();

            var result = CharacterCardFormat.ImportFormat(text);

            stopwatch.Stop();
            Assert.That(result.ErrorMessage, Is.Not.EqualTo(CharacterCardFormat.TooComplexMessage));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
        }

        [Test]
        public void ImportCard_WithTooDeeplyNestedContent_ReturnsTooComplexError()
        {
            var text = new string('>', 1000) + " **年齡**：27";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            Assert.That(result.ErrorMessage, Is.EqualTo(CharacterCardFormat.TooComplexMessage));
            Assert.That(result.Values, Is.Empty);
        }

        [Test]
        public void ImportCard_WithBlankCardMarkdown_TreatsPlaceholdersAsEmpty()
        {
            var markdown = CharacterCardFormat.RenderBlankCardMarkdown(Context, CardFields());

            var result = CharacterCardFormat.ImportCard(markdown, CardFields());

            // 空白卡沒有任何內容，募集說明也被略過
            Assert.That(result.ErrorMessage, Is.Not.Null);
        }

        [Test]
        public void ImportCard_WithPartlyFilledBlankCard_FillsOnlyWrittenFields()
        {
            var markdown = CharacterCardFormat.RenderBlankCardMarkdown(Context, CardFields())
                .Replace("## （角色名稱）", "## 艾菈")
                .Replace("（若有特殊種族（或血統），在此說明）", "精靈");

            var result = CharacterCardFormat.ImportCard(markdown, CardFields());

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("艾菈"));
            Assert.That(result.Values, Is.EqualTo(new[] { null, "精靈", null, null }));
        }

        [Test]
        public void RenderBlankCardMarkdown_WithContext_IncludesNeedsAndLimits()
        {
            var markdown = CharacterCardFormat.RenderBlankCardMarkdown(Context, CardFields());

            Assert.That(markdown, Does.StartWith(CharacterCardFormat.VersionMarker));
            Assert.That(markdown, Does.Contain("和主角團沒有交情。"));
            Assert.That(markdown, Does.Contain("這個世界沒有魔法。"));
            Assert.That(markdown, Does.Contain(CharacterCard.LongValueLength.ToString()));
            Assert.That(markdown, Does.Contain("- **年齡** ★：（當下角色年齡）"));
        }

        [Test]
        public void ImportCard_WithBlankCardJson_ReadsFilledValues()
        {
            var json = CharacterCardFormat.RenderBlankCardJson(Context, CardFields())
                .Replace("\"characterName\": \"\"", "\"characterName\": \"艾菈\"")
                .Replace("\"value\": \"\"", "\"value\": \"填好了\"");

            var result = CharacterCardFormat.ImportCard(json, CardFields());

            Assert.That(result.CharacterName, Is.EqualTo("艾菈"));
            Assert.That(result.Values, Is.EqualTo(new[] { "填好了", "填好了", "填好了", "填好了" }));
        }

        [Test]
        public void ImportCard_WithLlmOutput_IgnoresContextAndListsUnmatched()
        {
            var result = CharacterCardFormat.ImportCard(ReadTestData("llm-output.md"), CardFields());

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("艾琳"));
            Assert.That(result.Values, Is.EqualTo(new[] { null, "精靈", "在森林裡長大。\n十歲離開家鄉。", null }));
            Assert.That(result.Unmatched.Select(u => $"{u.Name}={u.Value}"), Is.EquivalentTo(new[] { "基本資訊／血型=O 型", "個人背景／秘密=她會說龍語" }));
        }

        [Test]
        public void ImportCard_WithJsonInCodeBlockAfterChat_ReadsJson()
        {
            var text = "好的，這是 JSON：\n```json\n{\"characterName\": \"卡爾\", \"fields\": [{\"group\": \"基本資訊\", \"label\": \"年齡\", \"value\": \"四十\"}]}\n```\n需要調整再告訴我。";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("卡爾"));
            Assert.That(result.Values[0], Is.EqualTo("四十"));
        }

        [Test]
        public void ImportCard_WithHeadingStyle_ReadsGroupsAndFields()
        {
            var result = CharacterCardFormat.ImportCard(ReadTestData("heading-style.md"), CardFields());

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("米拉"));
            Assert.That(result.Values, Is.EqualTo(new[] { "三十二歲", "人類", "在港口長大。\n\n十六歲當上船員。", null }));
        }

        [Test]
        public void ImportCard_WithTemplateStyle_ReadsNestedFieldsAndPlaceholders()
        {
            var fields = CardFields();
            fields.Add(new CharacterField { Group = "性格與動機", Label = "目標與願望", Long = true });
            fields.Add(new CharacterField { Group = "性格與動機", Label = "隱藏動機" });

            var result = CharacterCardFormat.ImportCard(ReadTestData("template-style.md"), fields);

            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.CharacterName, Is.EqualTo("卡爾．維斯"));
            Assert.That(result.Values, Is.EqualTo(new[] { null, "矮人", null, "礦坑坍塌\n失去了兄弟", "重建礦坑", "替兄弟報仇" }));
        }

        [Test]
        public void ImportCard_WhenGroupRenamed_MatchesUniqueLabel()
        {
            var result = CharacterCardFormat.ImportCard("## 艾菈\n__其他分組__\n- **年齡**：27", CardFields());

            Assert.That(result.Values[0], Is.EqualTo("27"));
            Assert.That(result.Unmatched, Is.Empty);
        }

        [Test]
        public void ImportCard_WithFullWidthDifferences_MatchesLabel()
        {
            var fields = new List<CharacterField> { new() { Group = "外貌特徵", Label = "皮膚／外觀特徵" } };

            var result = CharacterCardFormat.ImportCard("__外貌特徵__\n- **皮膚/外觀特徵**：有疤痕", fields);

            Assert.That(result.Values, Is.EqualTo(new[] { "有疤痕" }));
        }

        [Test]
        public void ImportCard_WithTooLongValues_TruncatesAndReports()
        {
            var fields = CardFields();
            var text = $"## {new string('名', Parameters.CharacterNameLength + 5)}\n__基本資訊__\n- **年齡**：{new string('歲', CharacterCard.ShortValueLength + 5)}\n__個人背景__\n- **成長經歷**：\n  - {new string('長', CharacterCard.LongValueLength + 5)}";

            var result = CharacterCardFormat.ImportCard(text, fields);

            Assert.That(result.CharacterName, Has.Length.EqualTo(Parameters.CharacterNameLength));
            Assert.That(result.Values[0], Has.Length.EqualTo(CharacterCard.ShortValueLength));
            Assert.That(result.Values[2], Has.Length.EqualTo(CharacterCard.LongValueLength));
            Assert.That(result.Truncated, Is.EquivalentTo(new[] { "角色名稱", "年齡", "成長經歷" }));
        }

        [Test]
        public void ImportCard_WithShortFieldOnSeveralLines_JoinsIntoOneLine()
        {
            var result = CharacterCardFormat.ImportCard("__基本資訊__\n- **種族**：\n  - 精靈\n  - 與人類混血", CardFields());

            Assert.That(result.Values[1], Is.EqualTo("精靈 與人類混血"));
        }

        [Test]
        public void ImportCard_WithTooLongText_ReturnsError()
        {
            var result = CharacterCardFormat.ImportCard(new string('a', CharacterCardFormat.MaxImportLength + 1), CardFields());

            Assert.That(result.ErrorMessage, Does.Contain("太長"));
        }

        [Test]
        public void ImportCard_WithInvalidJson_ReturnsError()
        {
            var result = CharacterCardFormat.ImportCard("{ \"fields\": [ { \"label\": ", CardFields());

            Assert.That(result.ErrorMessage, Does.Contain("JSON"));
        }

        [Test]
        public void ImportCard_WithDeeplyNestedJson_ReturnsError()
        {
            var json = new string('[', 100) + new string(']', 100);

            var result = CharacterCardFormat.ImportCard(json, CardFields());

            Assert.That(result.ErrorMessage, Is.Not.Null);
        }

        [Test]
        public void ImportCard_WithScriptContent_KeepsTextForSanitizerAndDoesNotBreakParsing()
        {
            const string text = "## <script>alert(1)</script>\n__基本資訊__\n- **種族**：<img src=x onerror=alert(1)>\n<!-- - **年齡**：隱藏在註解裡 -->";

            var result = CharacterCardFormat.ImportCard(text, CardFields());

            // 匯入只填進表單，不存檔；投稿時由 SubmitAsync 消毒。註解裡的內容不會被當成欄位
            Assert.That(result.CharacterName, Is.EqualTo("<script>alert(1)</script>"));
            Assert.That(result.Values, Is.EqualTo(new[] { null, "<img src=x onerror=alert(1)>", null, null }));
        }

        [Test]
        public void ImportCard_WithNewerVersionMarker_Warns()
        {
            var result = CharacterCardFormat.ImportCard("<!-- involver-character-card v9 -->\n__基本資訊__\n- **年齡**：27", CardFields());

            Assert.That(result.Warnings, Has.Some.Contains("v9"));
            Assert.That(result.Values[0], Is.EqualTo("27"));
        }

        [Test]
        public void ToPlainText_WithSanitizedValue_DecodesEntities()
        {
            Assert.That(CharacterCardFormat.ToPlainText("a &lt; b &amp; c"), Is.EqualTo("a < b & c"));
        }

        /// <summary>
        /// 特意構造、接近字數上限的內容：以前的 regex 會跑到 1 秒的逾時上限，Markdig 的連結解析也會跑很久
        /// </summary>
        private static string CraftedContent(string kind)
        {
            var length = CharacterCardFormat.MaxImportLength;
            return kind switch
            {
                "fullwidth-heading" => $"# a{new string('　', length - 4)}x",
                "comment-lines" => Repeat("<!--\n", length),
                "inline-comments" => "x" + Repeat("<!--x", length - 1),
                "unclosed-links" => Repeat("[a](", length),
                "many-fields" => "__基本資訊__\n" + Repeat("- **年齡**：27\n", length - 9),
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
        }

        /// <summary>
        /// 重複一段文字，總長度不超過指定的字數
        /// </summary>
        private static string Repeat(string unit, int length) => string.Concat(Enumerable.Repeat(unit, length / unit.Length));

        /// <summary>
        /// 把一份填好的角色卡匯出成作者的投稿 Markdown
        /// </summary>
        private static string RenderSubmission(IReadOnlyList<CharacterField> fields, IReadOnlyList<string> values)
        {
            var submission = new CharacterSubmissionView(
                1,
                "reader",
                "讀者",
                "艾菈．凡恩",
                [.. fields.Select((f, i) => new CharacterFieldValue { Group = f.Group, Label = f.Label, Long = f.Long, Featured = f.Featured, Value = values[i] })],
                CharacterSubmissionStatus.Adopted,
                null,
                DateTime.UtcNow,
                []);
            return CharacterCardFormat.RenderSubmissionsMarkdown("測試支線", "採用的角色", [submission]);
        }

        /// <summary>
        /// 確認兩份欄位的分組、名稱、長短、重點與提示都相同
        /// </summary>
        private static void AssertSameFields(IReadOnlyList<CharacterField> actual, IReadOnlyList<CharacterField> expected)
        {
            Assert.That(actual.Select(Describe), Is.EqualTo(expected.Select(Describe)));
        }

        /// <summary>
        /// 欄位的比對文字
        /// </summary>
        private static string Describe(CharacterField field) => $"{field.Group}|{field.Label}|{field.Long}|{field.Featured}|{field.Hint}";
    }
}
