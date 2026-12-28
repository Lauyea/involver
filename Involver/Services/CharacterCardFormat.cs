using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using DataAccess.Common;

using HtmlAgilityPack;

using Involver.Extensions;

using Markdig;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Involver.Services;

/// <summary>
/// 角色卡的匯入與匯出：作者的角色卡格式、讀者的空白角色卡、作者收到的投稿，都可以轉成 Markdown 或 JSON，
/// 讓作者與讀者用 LLM Agent 輔助設計角色後再匯回來。
/// Markdown 沿用常見的人物設定範本：<c>## 角色名稱</c>、<c>__分組__</c>、<c>- **欄位**：內容</c>；
/// 還沒填的欄位保留全形括號提示，長文字的內容放在下一行的子項目。匯入時也接受 <c>## 分組</c>、<c>### 欄位</c> 的標題樣式。
/// 匯入的內容是不可信的輸入：這裡只解析與截斷，存檔時仍走 <see cref="CharacterCard.Normalize"/> 與投稿的消毒
/// </summary>
public static class CharacterCardFormat
{
    /// <summary>格式名稱，寫在 JSON 的 format 與 Markdown 的版本標記</summary>
    public const string FormatName = "involver-character-card";

    /// <summary>格式版本</summary>
    public const int Version = 1;

    /// <summary>Markdown 開頭的版本標記</summary>
    public const string VersionMarker = "<!-- involver-character-card v1 -->";

    /// <summary>匯入內容最多的字數（34 個長文字欄位填滿約 7 萬字，留一倍的空間給格式與提示）</summary>
    public const int MaxImportLength = 150_000;

    /// <summary>Markdown 裡標示重點欄位的符號</summary>
    public const string FeaturedMark = "★";

    /// <summary>角色名稱的欄位名稱</summary>
    public const string CharacterNameLabel = "角色名稱";

    /// <summary>募集說明的標題，匯入時略過這一段</summary>
    public const string ContextHeading = "募集說明";

    /// <summary>內容的巢狀太深（超過 Markdig 的深度上限）、讀不出來的錯誤訊息</summary>
    public const string TooComplexMessage = "內容的格式太複雜，讀不出來。請確認貼上的是角色卡，或刪掉多餘的內容後再試一次。";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static readonly JsonDocumentOptions JsonReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 16,
    };

    /// <summary>解析角色卡用的 Markdig 設定（見 <see cref="BuildMarkdownPipeline"/>）</summary>
    private static readonly MarkdownPipeline CardMarkdownPipeline = BuildMarkdownPipeline();

    /// <summary>
    /// 作者的角色卡格式轉成 Markdown：沒有內容，每個欄位都是括號提示。可以在文字模式編輯，也可以搬到另一個系列匯入
    /// </summary>
    /// <param name="seriesTitle">系列標題</param>
    /// <param name="fields">欄位</param>
    /// <returns>Markdown</returns>
    public static string RenderFormatMarkdown(string seriesTitle, IReadOnlyList<CharacterField> fields)
    {
        var builder = new StringBuilder();
        builder.AppendLine(VersionMarker);
        builder.AppendLine($"# 〈{seriesTitle}〉角色卡格式");
        builder.AppendLine();
        builder.AppendLine("> 寫法：`__分組__` 是分組；`- **欄位**：（提示）` 是短文字欄位；提示寫在下一行子項目的是長文字欄位；欄位名稱後面加 ★ 是重點欄位，讀者會先看到。");
        builder.AppendLine();
        builder.AppendLine($"## （{CharacterNameLabel}）");
        AppendFields(builder, fields, null);
        return builder.ToString();
    }

    /// <summary>
    /// 作者的角色卡格式轉成 JSON
    /// </summary>
    /// <param name="seriesTitle">系列標題</param>
    /// <param name="fields">欄位</param>
    /// <returns>JSON</returns>
    public static string RenderFormatJson(string seriesTitle, IReadOnlyList<CharacterField> fields)
    {
        var document = new
        {
            Format = FormatName,
            Version,
            Kind = "format",
            Series = seriesTitle,
            Fields = fields.Select(f => new { f.Group, f.Label, f.Long, f.Featured, f.Hint }),
        };
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    /// <summary>
    /// 讀者的空白角色卡（Markdown）：開頭的「募集說明」帶上需要的角色、世界的限制與字數上限，當作給 LLM 的背景，匯入時略過
    /// </summary>
    /// <param name="context">募集的背景</param>
    /// <param name="fields">角色卡欄位</param>
    /// <returns>Markdown</returns>
    public static string RenderBlankCardMarkdown(CharacterCardContext context, IReadOnlyList<CharacterField> fields)
    {
        var builder = new StringBuilder();
        builder.AppendLine(VersionMarker);
        builder.AppendLine($"# 角色卡：《{context.NovelTitle}》角色募集");
        builder.AppendLine();
        builder.AppendLine($"## {ContextHeading}");
        builder.AppendLine("（這一段是給 AI 或你自己參考的背景，匯入時會略過。）");
        builder.AppendLine();
        builder.AppendLine($"- **系列**：〈{SingleLine(context.SeriesTitle)}〉");
        AppendLongItem(builder, "需要什麼角色", context.Needs);
        if (!string.IsNullOrWhiteSpace(context.Constraints))
        {
            AppendLongItem(builder, "世界的限制", context.Constraints);
        }

        builder.AppendLine("- **填寫方式**：");
        foreach (var line in Instructions())
        {
            builder.AppendLine($"  - {line}");
        }

        builder.AppendLine();
        builder.AppendLine($"## （{CharacterNameLabel}）");
        AppendFields(builder, fields, null);
        return builder.ToString();
    }

    /// <summary>
    /// 讀者的空白角色卡（JSON）
    /// </summary>
    /// <param name="context">募集的背景</param>
    /// <param name="fields">角色卡欄位</param>
    /// <returns>JSON</returns>
    public static string RenderBlankCardJson(CharacterCardContext context, IReadOnlyList<CharacterField> fields)
    {
        var document = new
        {
            Format = FormatName,
            Version,
            Kind = "card",
            Recruitment = new
            {
                Series = context.SeriesTitle,
                Novel = context.NovelTitle,
                context.Needs,
                Constraints = context.Constraints ?? string.Empty,
                Instructions = Instructions(),
                Limits = new
                {
                    CharacterName = Parameters.CharacterNameLength,
                    Short = CharacterCard.ShortValueLength,
                    Long = CharacterCard.LongValueLength,
                },
            },
            CharacterName = string.Empty,
            Fields = fields.Select(f => new
            {
                f.Group,
                f.Label,
                f.Long,
                f.Featured,
                f.Hint,
                MaxLength = f.Long ? CharacterCard.LongValueLength : CharacterCard.ShortValueLength,
                Value = string.Empty,
            }),
        };
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    /// <summary>
    /// 作者收到的投稿轉成 Markdown，每個角色一段，中間以分隔線隔開
    /// </summary>
    /// <param name="novelTitle">支線小說標題</param>
    /// <param name="heading">標題，例如「採用的角色」</param>
    /// <param name="submissions">投稿</param>
    /// <returns>Markdown</returns>
    public static string RenderSubmissionsMarkdown(string novelTitle, string heading, IReadOnlyList<CharacterSubmissionView> submissions)
    {
        var builder = new StringBuilder();
        builder.AppendLine(VersionMarker);
        builder.AppendLine($"# 《{novelTitle}》{heading}");
        for (var i = 0; i < submissions.Count; i++)
        {
            var submission = submissions[i];
            builder.AppendLine();
            if (i > 0)
            {
                builder.AppendLine("---");
                builder.AppendLine();
            }

            builder.AppendLine($"## {SingleLine(submission.CharacterName)}");
            builder.AppendLine($"原創者：{SingleLine(submission.UserName)} · {submission.CreatedAt.ToLocalTime():yyyy/MM/dd} 投稿 · {submission.Status.GetDisplayName()}");
            var fields = submission.Values
                .Select(v => new CharacterField { Group = v.Group, Label = v.Label, Long = v.Long, Featured = v.Featured })
                .ToList();
            AppendFields(builder, fields, [.. submission.Values.Select(v => ToPlainText(v.Value))]);
        }

        return builder.ToString();
    }

    /// <summary>
    /// 匯入作者的角色卡格式（Markdown 或 JSON）。只解析不存檔：作者預覽後按儲存，才由 <see cref="CharacterCard.Normalize"/> 整理
    /// </summary>
    /// <param name="text">檔案或貼上的內容</param>
    /// <returns>解析結果</returns>
    public static CharacterFormatImport ImportFormat(string text)
    {
        var parsed = Parse(text);
        if (parsed.Error != null)
        {
            return new CharacterFormatImport(parsed.Error, [], []);
        }

        var warnings = new List<string>(parsed.Warnings);
        var seen = new HashSet<string>();
        var inputs = new List<CharacterFieldInput>();
        var duplicates = new List<string>();
        foreach (var entry in parsed.Entries)
        {
            if (IsCharacterNameLabel(entry.NormalizedLabel))
            {
                continue;
            }

            if (!seen.Add(entry.Key))
            {
                duplicates.Add(entry.Display);
                continue;
            }

            inputs.Add(new CharacterFieldInput
            {
                Group = entry.Group,
                Label = entry.Label,
                Long = entry.Long,
                Hint = entry.Hint,
                Featured = entry.Featured,
            });
        }

        if (duplicates.Count > 0)
        {
            warnings.Add($"重複的欄位只保留第一個：{string.Join("、", duplicates)}");
        }

        var fields = CharacterCard.Normalize(inputs);
        if (fields.Count == 0)
        {
            return new CharacterFormatImport("讀不到任何欄位。欄位的寫法是「- **欄位名稱**：（提示）」，分組的寫法是「__分組名稱__」。", [], warnings);
        }

        if (inputs.Count(i => !string.IsNullOrWhiteSpace(i.Label)) > CharacterCard.MaxFields)
        {
            warnings.Add($"欄位超過 {CharacterCard.MaxFields} 個，只保留前 {CharacterCard.MaxFields} 個。");
        }

        return new CharacterFormatImport(null, fields, warnings);
    }

    /// <summary>
    /// 匯入讀者填好的角色卡（Markdown 或 JSON），以「分組＋欄位名稱」對應到目前的角色卡。
    /// 只解析與截斷，不存檔：讀者檢查後自己按送出，才走投稿的消毒與格式版本確認
    /// </summary>
    /// <param name="text">檔案或貼上的內容</param>
    /// <param name="fields">目前的角色卡欄位</param>
    /// <returns>解析結果；<see cref="CharacterCardImport.Values"/> 和欄位的順序相同，檔案裡沒有內容的欄位是 null</returns>
    public static CharacterCardImport ImportCard(string text, IReadOnlyList<CharacterField> fields)
    {
        var parsed = Parse(text);
        if (parsed.Error != null)
        {
            return new CharacterCardImport(parsed.Error, null, [], [], [], []);
        }

        var byKey = new Dictionary<string, int>();
        var byLabel = new Dictionary<string, List<int>>();
        for (var i = 0; i < fields.Count; i++)
        {
            var label = Normalize(fields[i].Label);
            byKey.TryAdd(Key(Normalize(fields[i].Group), label), i);
            if (!byLabel.TryGetValue(label, out var list))
            {
                byLabel[label] = list = [];
            }

            list.Add(i);
        }

        var values = new string[fields.Count];
        var unmatched = new List<CharacterCardUnmatched>();
        var truncated = new List<string>();
        var name = parsed.CharacterName;
        foreach (var entry in parsed.Entries)
        {
            if (IsCharacterNameLabel(entry.NormalizedLabel))
            {
                // 明確寫出的「角色名稱」或「姓名」欄位優先於標題
                if (entry.Value.Length > 0)
                {
                    name = entry.Value;
                }

                continue;
            }

            if (!byKey.TryGetValue(entry.Key, out var index))
            {
                // 分組名稱被改掉時，欄位名稱在整張卡只有一個就照樣對應
                if (byLabel.TryGetValue(entry.NormalizedLabel, out var candidates) && candidates.Count == 1)
                {
                    index = candidates[0];
                }
                else
                {
                    if (entry.Value.Length > 0)
                    {
                        unmatched.Add(new CharacterCardUnmatched(entry.Display, Truncate(entry.Value, CharacterCard.LongValueLength)));
                    }

                    continue;
                }
            }

            if (entry.Value.Length == 0)
            {
                continue;
            }

            if (values[index] != null)
            {
                unmatched.Add(new CharacterCardUnmatched($"{entry.Display}（重複）", Truncate(entry.Value, CharacterCard.LongValueLength)));
                continue;
            }

            var field = fields[index];
            var value = field.Long ? entry.Value : CollapseLines(entry.Value);
            var limit = field.Long ? CharacterCard.LongValueLength : CharacterCard.ShortValueLength;
            if (value.Length > limit)
            {
                truncated.Add(field.Label);
                value = value[..limit].TrimEnd();
            }

            values[index] = value;
        }

        if (name != null)
        {
            name = CollapseLines(name);
            if (name.Length > Parameters.CharacterNameLength)
            {
                truncated.Add(CharacterNameLabel);
                name = name[..Parameters.CharacterNameLength].TrimEnd();
            }

            if (name.Length == 0)
            {
                name = null;
            }
        }

        if (name == null && values.All(v => v == null) && unmatched.Count == 0)
        {
            return new CharacterCardImport("讀不到任何填好的欄位。欄位的寫法是「- **欄位名稱**：內容」，還沒想法的欄位保留括號提示即可。", null, [], [], [], parsed.Warnings);
        }

        return new CharacterCardImport(null, name, values, unmatched, truncated, parsed.Warnings);
    }

    /// <summary>
    /// 下載的檔名：去掉檔名不能用的字元，太長時截斷
    /// </summary>
    /// <param name="title">檔名（不含副檔名）</param>
    /// <param name="extension">副檔名，例如 md</param>
    /// <returns>檔名</returns>
    public static string FileName(string title, string extension)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat((title ?? string.Empty).Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c)).Trim().TrimEnd('.');
        if (name.Length > 60)
        {
            name = name[..60];
        }

        return $"{(name.Length == 0 ? "角色卡" : name)}.{extension}";
    }

    /// <summary>
    /// 存檔的欄位內容（已消毒的 HTML）轉回純文字，匯出時使用
    /// </summary>
    /// <param name="html">已消毒的內容</param>
    /// <returns>純文字</returns>
    public static string ToPlainText(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var document = new HtmlDocument();
        document.LoadHtml(html);
        return HtmlEntity.DeEntitize(document.DocumentNode.InnerText).Trim();
    }

    /// <summary>
    /// 空白角色卡的填寫方式（給讀者與 LLM）
    /// </summary>
    /// <returns>每一行說明</returns>
    private static string[] Instructions() =>
    [
        $"把「（{CharacterNameLabel}）」換成角色的名字（最多 {Parameters.CharacterNameLength} 字），再把每個欄位的括號提示換成內容；還沒有想法的欄位保留括號提示即可。",
        $"欄位名稱後面標 {FeaturedMark} 的是作者最想知道的重點欄位，其他欄位可以留空。",
        $"短文字欄位寫在冒號後面，最多 {CharacterCard.ShortValueLength} 字；長文字欄位寫在下一行的子項目，可以分成多行，最多 {CharacterCard.LongValueLength} 字。",
        "不要修改「__分組__」與「**欄位名稱**」，匯入時用它們對應欄位。",
    ];

    /// <summary>
    /// 寫出欄位：分組相同的欄位放在一起，沒有分組的放最前面
    /// </summary>
    /// <param name="builder">輸出</param>
    /// <param name="fields">欄位</param>
    /// <param name="values">各欄位的內容，順序和欄位相同；null 時寫出括號提示</param>
    private static void AppendFields(StringBuilder builder, IReadOnlyList<CharacterField> fields, IReadOnlyList<string> values)
    {
        var groups = fields
            .Select((field, index) => (Field: field, Value: values?[index]))
            .GroupBy(f => f.Field.Group ?? string.Empty)
            .OrderBy(g => g.Key.Length == 0 ? 0 : 1);
        foreach (var group in groups)
        {
            builder.AppendLine();
            if (group.Key.Length > 0)
            {
                builder.AppendLine($"__{SingleLine(group.Key)}__");
            }

            foreach (var (field, value) in group)
            {
                var label = $"**{SingleLine(field.Label)}**{(field.Featured ? $" {FeaturedMark}" : string.Empty)}";
                var content = values == null ? Placeholder(field.Hint) : value ?? string.Empty;
                if (field.Long)
                {
                    builder.AppendLine($"- {label}：");
                    foreach (var line in SplitLines(content))
                    {
                        builder.AppendLine(line.Length == 0 ? "  -" : $"  - {Escape(line)}");
                    }
                }
                else
                {
                    builder.AppendLine($"- {label}：{CollapseLines(content)}");
                }
            }
        }
    }

    /// <summary>
    /// 寫出募集說明裡的多行項目
    /// </summary>
    /// <param name="builder">輸出</param>
    /// <param name="label">項目名稱</param>
    /// <param name="text">內容</param>
    private static void AppendLongItem(StringBuilder builder, string label, string text)
    {
        builder.AppendLine($"- **{label}**：");
        foreach (var line in SplitLines(text ?? string.Empty).Where(l => l.Length > 0))
        {
            builder.AppendLine($"  - {Escape(line)}");
        }
    }

    /// <summary>
    /// 提示文字加上全形括號，當成還沒填的欄位
    /// </summary>
    /// <param name="hint">提示文字</param>
    /// <returns>括號提示</returns>
    private static string Placeholder(string hint) => $"（{CollapseLines(hint ?? string.Empty)}）";

    /// <summary>
    /// 解析 Markdown 或 JSON
    /// </summary>
    /// <param name="text">內容</param>
    /// <returns>解析結果</returns>
    private static ParseResult Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ParseResult.Fail("沒有內容可以匯入。");
        }

        if (text.Length > MaxImportLength)
        {
            return ParseResult.Fail($"內容太長，最多 {MaxImportLength:N0} 字。");
        }

        var source = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF');
        MarkdownDocument document = null;
        var version = 0;
        if (!IsJson(source))
        {
            if (!TryParseMarkdown(source, out document))
            {
                return ParseResult.Fail(TooComplexMessage);
            }

            version = FindVersion(document, source);
            var code = ExtractCodeBlocks(document);
            if (code != null)
            {
                source = code;
                document = null;
                if (!IsJson(source))
                {
                    if (!TryParseMarkdown(source, out document))
                    {
                        return ParseResult.Fail(TooComplexMessage);
                    }

                    version = Math.Max(version, FindVersion(document, source));
                }
            }
        }

        var result = document == null ? ParseJson(source.TrimStart()) : ParseMarkdown(document, source);
        if (result.Error == null && version > Version)
        {
            result.Warnings.Insert(0, $"這份檔案是比較新的格式（v{version}），可能有些內容讀不到。");
        }

        return result;
    }

    /// <summary>
    /// 建立解析角色卡用的 Markdig 設定。
    /// 行內語法只留跳脫、粗體與換行：欄位與分組只看粗體，其他語法用不到，而連結的解析遇到特意構造的內容（「[a](」重複幾萬次）要跑 10 秒以上。
    /// 粗體採用 CJK 友善的規則，「**種族：**精靈」這種冒號寫在粗體裡、後面緊接中文的寫法才會是粗體。
    /// 不解析 Setext 標題：LLM 常在一段說明的下一行接「---」，那是分隔線，不是標題
    /// </summary>
    /// <returns>Markdig 設定</returns>
    private static MarkdownPipeline BuildMarkdownPipeline()
    {
        var builder = new MarkdownPipelineBuilder()
            .UsePreciseSourceLocation()
            .UseCjkFriendlyEmphasis();
        builder.InlineParsers.RemoveAll(p => p is not (EscapeInlineParser or EmphasisInlineParser or LineBreakInlineParser));
        builder.BlockParsers.Find<ParagraphBlockParser>().ParseSetextHeadings = false;
        return builder.Build();
    }

    /// <summary>
    /// 用 Markdig 解析成語法樹。巢狀超過 Markdig 的深度上限（128 層，例如上千個「&gt;」）時當成讀不出來，不要讓請求回 500
    /// </summary>
    /// <param name="text">Markdown</param>
    /// <param name="document">語法樹；失敗時為 null</param>
    /// <returns>成功時為 true</returns>
    private static bool TryParseMarkdown(string text, out MarkdownDocument document)
    {
        try
        {
            document = Markdown.Parse(text, CardMarkdownPipeline);
            return true;
        }
        catch (ArgumentException)
        {
            document = null;
            return false;
        }
    }

    /// <summary>
    /// 內容是不是 JSON（以 { 或 [ 開頭）
    /// </summary>
    /// <param name="text">內容</param>
    /// <returns>是 JSON 時為 true</returns>
    private static bool IsJson(string text)
    {
        var trimmed = text.TrimStart();
        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }

    /// <summary>
    /// 找最上層 HTML 註解裡的版本標記 &lt;!-- involver-character-card vN --&gt;
    /// </summary>
    /// <param name="document">語法樹</param>
    /// <param name="source">原文</param>
    /// <returns>版本；沒有標記時為 0</returns>
    private static int FindVersion(MarkdownDocument document, string source)
    {
        var version = 0;
        foreach (var block in document.OfType<HtmlBlock>().Where(b => b.Type == HtmlBlockType.Comment))
        {
            var text = SourceText(source, block);
            var open = text.IndexOf("<!--", StringComparison.Ordinal);
            var close = open < 0 ? -1 : text.IndexOf("-->", open + 4, StringComparison.Ordinal);
            if (close < 0)
            {
                continue;
            }

            var inner = text[(open + 4)..close].Trim();
            if (!inner.StartsWith(FormatName, StringComparison.Ordinal) || inner.Length == FormatName.Length || !char.IsWhiteSpace(inner[FormatName.Length]))
            {
                continue;
            }

            var marker = inner[FormatName.Length..].Trim();
            if (marker.Length > 1 && marker[0] == 'v' && int.TryParse(marker.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                version = Math.Max(version, number);
            }
        }

        return version;
    }

    /// <summary>
    /// LLM 常把結果放在 ``` 程式碼區塊裡，前後再加幾句說明：有程式碼區塊時只留區塊裡的內容，
    /// 區塊外的說明不會混進最後一個欄位。最後一個區塊沒有結尾標記時，Markdig 會取到內容結束。
    /// 程式碼區塊可以在清單或引言裡（「1. 角色卡：」下一行縮排的 ```）；
    /// 但緊接在項目符號後面的（「  - ```」，匯出的長文字欄位有一行是 ```）是欄位內容，不算
    /// </summary>
    /// <param name="document">語法樹</param>
    /// <returns>程式碼區塊裡的內容；沒有程式碼區塊時為 null</returns>
    private static string ExtractCodeBlocks(MarkdownDocument document)
    {
        var blocks = document.Descendants<FencedCodeBlock>()
            .Where(b => b.Parent is not ListItemBlock item || item.Count == 0 || item[0] != b || b.Line != item.Line)
            .ToList();
        return blocks.Count == 0 ? null : string.Join("\n\n", blocks.Select(b => b.Lines.ToString()));
    }

    /// <summary>
    /// 區塊在原文裡的文字
    /// </summary>
    /// <param name="source">原文</param>
    /// <param name="block">區塊</param>
    /// <returns>原文；區塊沒有位置時為空字串</returns>
    private static string SourceText(string source, Block block)
        => block.Span.IsEmpty || block.Span.Start < 0 ? string.Empty : source[block.Span.Start..Math.Min(block.Span.End + 1, source.Length)];

    /// <summary>
    /// 解析 JSON：接受匯出的格式（物件的 fields 陣列），也接受欄位陣列本身
    /// </summary>
    /// <param name="text">JSON</param>
    /// <returns>解析結果</returns>
    private static ParseResult ParseJson(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, JsonReadOptions);
        }
        catch (JsonException)
        {
            return ParseResult.Fail("JSON 格式不正確，請確認內容完整。");
        }

        using (document)
        {
            var root = document.RootElement;
            string name = null;
            JsonElement fieldsElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                fieldsElement = root;
            }
            else if (root.ValueKind == JsonValueKind.Object && TryGetProperty(root, "fields", out fieldsElement) && fieldsElement.ValueKind == JsonValueKind.Array)
            {
                name = GetString(root, "characterName");
            }
            else
            {
                return ParseResult.Fail("JSON 裡找不到 fields 欄位清單。");
            }

            var result = new ParseResult { CharacterName = string.IsNullOrWhiteSpace(name) ? null : name.Trim() };
            foreach (var item in fieldsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var label = CleanLabel(GetString(item, "label") ?? string.Empty, out var starred);
                if (label.Length == 0)
                {
                    continue;
                }

                var hint = (GetString(item, "hint") ?? string.Empty).Trim();
                var value = CleanValue(GetString(item, "value") ?? string.Empty, out var placeholder);
                result.Entries.Add(new ParsedEntry(
                    CleanLabel(GetString(item, "group") ?? string.Empty, out _),
                    label,
                    starred || GetBool(item, "featured"),
                    GetBool(item, "long"),
                    value,
                    hint.Length > 0 ? hint : placeholder));
            }

            return result;
        }
    }

    /// <summary>
    /// 解析 Markdown：先把語法樹轉成一行一個的分類，再依標題的層級建成樹，判斷每個標題是角色名稱、分組還是欄位
    /// </summary>
    /// <param name="document">語法樹</param>
    /// <param name="source">原文</param>
    /// <returns>解析結果</returns>
    private static ParseResult ParseMarkdown(MarkdownDocument document, string source)
    {
        var root = new Section(0, string.Empty, false);
        var stack = new Stack<Section>();
        stack.Push(root);
        foreach (var token in MarkdownTokenizer.Read(document, source))
        {
            if (token.Kind == TokenKind.Heading)
            {
                while (stack.Peek().Level >= token.Level)
                {
                    stack.Pop();
                }

                var section = new Section(token.Level, token.Label, token.Featured);
                stack.Peek().Children.Add(section);
                stack.Push(section);
            }
            else
            {
                stack.Peek().Body.Add(token);
            }
        }

        var result = new ParseResult();
        ProcessBody(root.Body, string.Empty, result);
        foreach (var child in root.Children)
        {
            Walk(child, null, result);
        }

        return result;
    }

    /// <summary>
    /// 判斷一個標題的角色：
    /// 內文有 __分組__ 的是角色名稱（範本樣式）；內文有欄位的是分組；子標題都是欄位的是分組，否則是角色名稱；
    /// 沒有子標題的是欄位（標題樣式），在分組外又沒有內文時是角色名稱
    /// </summary>
    /// <param name="section">標題</param>
    /// <param name="group">所在的分組；不在分組標題底下時為 null</param>
    /// <param name="result">解析結果</param>
    private static void Walk(Section section, string group, ParseResult result)
    {
        var title = section.Title;
        if (section.Level > 1 && IsIgnoredHeading(section.NormalizedTitle))
        {
            return;
        }

        if (IsCharacterNameLabel(section.NormalizedTitle))
        {
            result.CharacterName ??= NullIfEmpty(CleanValue(string.Join('\n', BodyLines(section.Body)), out _));
            return;
        }

        var bodyHasGroup = section.Body.Any(t => t.Kind == TokenKind.Group);
        var bodyHasField = section.Body.Any(t => t.Kind == TokenKind.Field);
        if (bodyHasGroup || (section.Level == 1 && bodyHasField))
        {
            if (section.Level > 1 || !IsDocumentTitle(title))
            {
                result.CharacterName ??= NullIfEmpty(CleanValue(title, out _));
            }

            ProcessBody(section.Body, string.Empty, result);
            foreach (var child in section.Children)
            {
                Walk(child, null, result);
            }

            return;
        }

        if (bodyHasField)
        {
            ProcessBody(section.Body, title, result);
            foreach (var child in section.Children)
            {
                Walk(child, title, result);
            }

            return;
        }

        if (section.Children.Count > 0)
        {
            var childrenAreContainers = section.Children.Any(c => c.Children.Count > 0 || c.Body.Any(t => t.Kind is TokenKind.Field or TokenKind.Group));
            if (section.Level == 1 || childrenAreContainers)
            {
                if (section.Level > 1)
                {
                    result.CharacterName ??= NullIfEmpty(CleanValue(title, out _));
                }

                foreach (var child in section.Children)
                {
                    Walk(child, null, result);
                }
            }
            else
            {
                foreach (var child in section.Children)
                {
                    Walk(child, title, result);
                }
            }

            return;
        }

        var lines = BodyLines(section.Body);
        if (section.Level == 1)
        {
            return;
        }

        if (group == null && lines.Count == 0 && result.CharacterName == null)
        {
            result.CharacterName = NullIfEmpty(CleanValue(title, out _));
            return;
        }

        var value = CleanValue(string.Join('\n', lines), out var placeholder);
        var isLong = lines.Count > 1 || section.Body.Any(t => t.Kind == TokenKind.Item);
        result.Entries.Add(new ParsedEntry(group ?? string.Empty, title, section.Featured, isLong, value, placeholder));
    }

    /// <summary>
    /// 處理一段內文裡的 __分組__ 與 - **欄位**：內容
    /// </summary>
    /// <param name="body">內文</param>
    /// <param name="group">開始時的分組</param>
    /// <param name="result">解析結果</param>
    private static void ProcessBody(List<Token> body, string group, ParseResult result)
    {
        PendingEntry current = null;
        foreach (var token in body)
        {
            switch (token.Kind)
            {
                case TokenKind.Group:
                    Close(current, result);
                    current = null;
                    group = token.Label;
                    break;
                case TokenKind.Field:
                    Close(current, result);
                    current = new PendingEntry(group, token.Label, token.Featured, token.Text);
                    break;
                case TokenKind.Separator:
                    Close(current, result);
                    current = null;
                    break;
                case TokenKind.Item:
                case TokenKind.Text:
                    current?.Add(token.Text, token.Kind == TokenKind.Item);
                    break;
                case TokenKind.Blank:
                    current?.AddBlank();
                    break;
            }
        }

        Close(current, result);
    }

    /// <summary>
    /// 欄位讀完，加進結果
    /// </summary>
    /// <param name="entry">讀到一半的欄位</param>
    /// <param name="result">解析結果</param>
    private static void Close(PendingEntry entry, ParseResult result)
    {
        if (entry == null)
        {
            return;
        }

        var value = CleanValue(string.Join('\n', entry.Lines), out var placeholder);
        result.Entries.Add(new ParsedEntry(entry.Group, entry.Label, entry.Featured, entry.IsLong, value, placeholder));
    }

    /// <summary>
    /// 字串是不是分隔線：同一種 -、*、_ 至少 3 個，中間可以有空白
    /// </summary>
    /// <param name="text">文字</param>
    /// <returns>是分隔線時為 true</returns>
    private static bool IsThematicBreak(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed[0] is not ('-' or '*' or '_'))
        {
            return false;
        }

        var count = 0;
        foreach (var c in trimmed)
        {
            if (c == trimmed[0])
            {
                count++;
            }
            else if (c is not (' ' or '\t'))
            {
                return false;
            }
        }

        return count >= 3;
    }

    /// <summary>
    /// 內文裡的文字行（標題樣式的欄位內容）
    /// </summary>
    /// <param name="body">內文</param>
    /// <returns>文字行，前後的空行已去掉</returns>
    private static List<string> BodyLines(List<Token> body)
    {
        var lines = body
            .Select(t => t.Kind switch
            {
                TokenKind.Item or TokenKind.Text => t.Text,
                TokenKind.Blank => string.Empty,
                _ => null,
            })
            .Where(l => l != null)
            .ToList();
        while (lines.Count > 0 && lines[0].Length == 0)
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    /// <summary>
    /// 整理欄位內容：去掉前後空白；每一行都是括號提示時視為空白，並回傳括號裡的提示
    /// </summary>
    /// <param name="value">內容</param>
    /// <param name="placeholder">括號裡的提示；不是括號提示時是內容本身</param>
    /// <returns>內容；是括號提示時為空字串</returns>
    private static string CleanValue(string value, out string placeholder)
    {
        var trimmed = (value ?? string.Empty).Trim();
        var lines = trimmed.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count > 0 && lines.All(IsPlaceholder))
        {
            placeholder = string.Join("；", lines.Select(l => l[1..^1].Trim()).Where(l => l.Length > 0));
            return string.Empty;
        }

        placeholder = trimmed;
        return trimmed;
    }

    /// <summary>
    /// 整段是一組括號（全形或半形，可以有巢狀括號）
    /// </summary>
    /// <param name="text">文字</param>
    /// <returns>是括號提示時為 true</returns>
    private static bool IsPlaceholder(string text)
    {
        if (text.Length < 2 || !IsOpenParen(text[0]) || !IsCloseParen(text[^1]))
        {
            return false;
        }

        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (IsOpenParen(text[i]))
            {
                depth++;
            }
            else if (IsCloseParen(text[i]))
            {
                depth--;
                if (depth == 0 && i < text.Length - 1)
                {
                    return false;
                }
            }
        }

        return depth == 0;
    }

    /// <summary>
    /// 是不是左括號（全形或半形）
    /// </summary>
    /// <param name="c">字元</param>
    /// <returns>是左括號時為 true</returns>
    private static bool IsOpenParen(char c) => c is '（' or '(';

    /// <summary>
    /// 是不是右括號（全形或半形）
    /// </summary>
    /// <param name="c">字元</param>
    /// <returns>是右括號時為 true</returns>
    private static bool IsCloseParen(char c) => c is '）' or ')';

    /// <summary>
    /// 整理欄位或分組名稱：去掉粗體記號、重點符號與前後空白
    /// </summary>
    /// <param name="label">名稱</param>
    /// <param name="starred">名稱裡有重點符號時為 true</param>
    /// <returns>名稱</returns>
    private static string CleanLabel(string label, out bool starred)
    {
        starred = label.Contains('★') || label.Contains('☆');
        return label.Replace("★", string.Empty).Replace("☆", string.Empty).Replace("**", string.Empty).Replace("__", string.Empty).Trim().TrimEnd('：', ':').Trim();
    }

    /// <summary>
    /// 對應欄位用的名稱：全形半形統一、去掉空白。
    /// 先截斷到欄位名稱的上限，和存檔時（<see cref="CharacterCard.Normalize"/>）的截斷一致，所以存檔後同名的欄位在這裡也是同名
    /// </summary>
    /// <param name="text">名稱</param>
    /// <returns>比對用的名稱</returns>
    private static string Normalize(string text)
        => string.Concat(CharacterCard.Truncate(text, CharacterCard.LabelLength).Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// 分組＋欄位名稱的比對鍵
    /// </summary>
    /// <param name="normalizedGroup">比對用的分組（見 <see cref="Normalize"/>）</param>
    /// <param name="normalizedLabel">比對用的欄位名稱（見 <see cref="Normalize"/>）</param>
    /// <returns>比對鍵</returns>
    private static string Key(string normalizedGroup, string normalizedLabel) => $"{normalizedGroup}\u0001{normalizedLabel}";

    /// <summary>
    /// 是不是角色名稱的欄位或標題
    /// </summary>
    /// <param name="normalizedLabel">比對用的名稱（見 <see cref="Normalize"/>）</param>
    /// <returns>是角色名稱時為 true</returns>
    private static bool IsCharacterNameLabel(string normalizedLabel) => normalizedLabel is CharacterNameLabel or "角色名字" or "姓名";

    /// <summary>
    /// 匯入時略過的標題（募集說明）
    /// </summary>
    /// <param name="normalizedTitle">比對用的標題（見 <see cref="Normalize"/>）</param>
    /// <returns>要略過時為 true</returns>
    private static bool IsIgnoredHeading(string normalizedTitle) => normalizedTitle.StartsWith(ContextHeading, StringComparison.Ordinal);

    /// <summary>
    /// 一級標題是不是文件標題（不是角色名稱）
    /// </summary>
    /// <param name="title">標題</param>
    /// <returns>是文件標題時為 true</returns>
    private static bool IsDocumentTitle(string title)
        => title.Contains("角色卡", StringComparison.Ordinal) || title.Contains("人物設定", StringComparison.Ordinal) || title.Contains("角色募集", StringComparison.Ordinal);

    /// <summary>
    /// 長文字的一行以粗體開頭時，前面加反斜線，避免匯入時被當成欄位；以反斜線開頭時也加，匯入時才不會被當成跳脫符號吃掉。
    /// 行首的空白匯入時會被去掉，所以先去掉再判斷。
    /// 其他語法不用跳脫：這一行前面有「  - 」，清單項目裡的標題、分隔線、程式碼區塊等都當成內容（見 <see cref="MarkdownTokenizer"/>）
    /// </summary>
    /// <param name="line">一行</param>
    /// <returns>跳脫後的一行，行首沒有空白</returns>
    private static string Escape(string line)
    {
        var text = line.TrimStart();
        return text.StartsWith('\\') || text.StartsWith("**", StringComparison.Ordinal) ? $"\\{text}" : text;
    }

    /// <summary>
    /// 去掉 <see cref="Escape"/> 加的反斜線
    /// </summary>
    /// <param name="text">一行</param>
    /// <returns>原本的一行</returns>
    private static string Unescape(string text) => text.StartsWith('\\') ? text[1..] : text;

    /// <summary>
    /// 分成多行
    /// </summary>
    /// <param name="text">文字</param>
    /// <returns>每一行，去掉行尾空白</returns>
    private static IEnumerable<string> SplitLines(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd());

    /// <summary>
    /// 多行合併成一行（短文字欄位、名稱）
    /// </summary>
    /// <param name="text">文字</param>
    /// <returns>一行</returns>
    private static string CollapseLines(string text)
        => string.Join(' ', SplitLines(text ?? string.Empty).Select(l => l.Trim()).Where(l => l.Length > 0));

    /// <summary>
    /// 一行文字（標題、名稱裡的換行改成空白）
    /// </summary>
    /// <param name="text">文字</param>
    /// <returns>一行</returns>
    private static string SingleLine(string text) => CollapseLines(text);

    /// <summary>
    /// 截斷到指定的字數
    /// </summary>
    /// <param name="text">文字</param>
    /// <param name="length">最多的字數</param>
    /// <returns>截斷後的文字</returns>
    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

    /// <summary>
    /// 空白時回傳 null，否則去掉前後空白
    /// </summary>
    /// <param name="text">文字</param>
    /// <returns>文字或 null</returns>
    private static string NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// 不分大小寫取得 JSON 物件的屬性
    /// </summary>
    /// <param name="element">JSON 物件</param>
    /// <param name="name">屬性名稱</param>
    /// <param name="value">屬性值</param>
    /// <returns>找到時為 true</returns>
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// 取得字串屬性
    /// </summary>
    /// <param name="element">JSON 物件</param>
    /// <param name="name">屬性名稱</param>
    /// <returns>字串；沒有或不是字串時為 null</returns>
    private static string GetString(JsonElement element, string name)
        => TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>
    /// 取得布林屬性
    /// </summary>
    /// <param name="element">JSON 物件</param>
    /// <param name="name">屬性名稱</param>
    /// <returns>屬性是 true 時為 true</returns>
    private static bool GetBool(JsonElement element, string name)
        => TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>
    /// 把 Markdig 的語法樹轉成一行一個的 <see cref="Token"/>，對應到角色卡的約定：
    /// 只有粗體的段落是分組；開頭是「**欄位**：」的行是欄位（清單項目或一般段落都可以）；最上層的標題與分隔線是結構。
    /// 清單項目裡的其他語法（標題、引言、分隔線、程式碼區塊、另一層清單的符號）都是欄位內容，從原文取出，字元不會被改掉
    /// </summary>
    private sealed class MarkdownTokenizer
    {
        private readonly string _source;
        private readonly Queue<Block> _definitions;
        private readonly List<Token> _tokens = [];
        private int _lastLine = -1;

        /// <summary>
        /// 建立轉換器
        /// </summary>
        /// <param name="document">語法樹</param>
        /// <param name="source">原文</param>
        private MarkdownTokenizer(MarkdownDocument document, string source)
        {
            _source = source;
            // Markdig 把所有連結定義（包括清單項目裡的）收在最上層的一個群組
            IEnumerable<Block> definitions = document.OfType<LinkReferenceDefinitionGroup>().FirstOrDefault();
            _definitions = new Queue<Block>((definitions ?? []).OrderBy(d => d.Line));
        }

        /// <summary>
        /// 語法樹轉成每一行的分類
        /// </summary>
        /// <param name="document">語法樹</param>
        /// <param name="source">原文</param>
        /// <returns>每一行的分類，依原文的順序</returns>
        public static List<Token> Read(MarkdownDocument document, string source)
        {
            var tokenizer = new MarkdownTokenizer(document, source);
            foreach (var block in document)
            {
                tokenizer.AddTopLevel(block);
            }

            tokenizer.FlushDefinitions(int.MaxValue);
            return tokenizer._tokens;
        }

        /// <summary>
        /// 最上層的區塊
        /// </summary>
        /// <param name="block">區塊</param>
        private void AddTopLevel(Block block)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    AddHeading(heading);
                    break;
                case ThematicBreakBlock:
                    Add(new Token(TokenKind.Separator), block.Line);
                    break;
                case ListBlock list:
                    AddList(list);
                    break;
                case LinkReferenceDefinitionGroup:
                    // 定義另外依行號補回（見 FlushDefinitions）
                    break;
                default:
                    AddContent(block);
                    break;
            }
        }

        /// <summary>
        /// 內容區塊：段落逐行判斷是不是欄位或分組；分隔線在清單項目裡是內容；整行的 HTML 註解略過；其他區塊取原文
        /// </summary>
        /// <param name="block">區塊</param>
        private void AddContent(Block block)
        {
            switch (block)
            {
                case ParagraphBlock paragraph:
                    AddParagraph(paragraph, false);
                    break;
                case ListBlock list:
                    AddList(list);
                    break;
                case ThematicBreakBlock:
                    AddThematicBreakContent(block);
                    break;
                case HtmlBlock { Type: HtmlBlockType.Comment }:
                    break;
                default:
                    AddLines(block, TokenKind.Text);
                    break;
            }
        }

        /// <summary>
        /// 清單的每個項目
        /// </summary>
        /// <param name="list">清單</param>
        private void AddList(ListBlock list)
        {
            foreach (var block in list)
            {
                if (block is ListItemBlock item)
                {
                    AddListItem(item);
                }
                else
                {
                    AddContent(block);
                }
            }
        }

        /// <summary>
        /// 清單項目：第一行是欄位或內容的一項，後面的區塊是內容（或巢狀清單裡的欄位）
        /// </summary>
        /// <param name="item">清單項目</param>
        private void AddListItem(ListItemBlock item)
        {
            var next = 0;
            if (item.Count > 0 && item[0].Line == item.Line)
            {
                if (item[0] is ParagraphBlock paragraph)
                {
                    AddParagraph(paragraph, true);
                }
                else if (item[0] is HtmlBlock { Type: HtmlBlockType.Comment } && SourceText(_source, item[0]).Contains("-->", StringComparison.Ordinal))
                {
                    // 「- <!-- 以下是選填 -->」：整個項目是註解，略過；沒有結尾的「<!--」是內容（匯出的長文字不會有完整的註解，存檔時已經去掉）
                }
                else
                {
                    // 「- - 文字」「- # 文字」「- ```」：項目符號後面是其他語法，整行都是內容
                    AddLines(item[0], TokenKind.Item);
                }

                next = 1;
            }
            else
            {
                // 空白的項目（長文字裡的空行），或內容被 Markdig 當成連結定義拿掉的項目（「- [註]: 說明」）
                Add(new Token(TokenKind.Item, Text: Unescape(ItemFirstLine(item))), item.Line);
            }

            for (var i = next; i < item.Count; i++)
            {
                AddContent(item[i]);
            }
        }

        /// <summary>
        /// 段落逐行判斷：開頭是「**欄位**：」的是欄位，只有粗體的是分組（清單項目的第一行除外），其他是內容
        /// </summary>
        /// <param name="paragraph">段落</param>
        /// <param name="firstLineIsItem">段落是清單項目的第一行</param>
        private void AddParagraph(ParagraphBlock paragraph, bool firstLineIsItem)
        {
            // 每一行的第一個行內元素：粗體跨行時不會從下一行的開頭開始，那一行就不是欄位
            var starts = new Dictionary<int, Inline>();
            for (var inline = paragraph.Inline?.FirstChild; inline != null; inline = inline.NextSibling)
            {
                starts.TryAdd(inline.Span.Start, inline);
            }

            var line = paragraph.Line;
            var position = paragraph.Span.Start;
            var end = Math.Min(paragraph.Span.End + 1, _source.Length);
            while (position < end)
            {
                var lineEnd = LineEnd(position, end);
                var start = position;
                while (start < lineEnd && _source[start] is ' ' or '\t')
                {
                    start++;
                }

                var isItem = firstLineIsItem && line == paragraph.Line;
                var token = Classify(start, lineEnd, starts, !isItem)
                    ?? new Token(isItem ? TokenKind.Item : TokenKind.Text, Text: Unescape(_source[start..lineEnd].Trim()));
                Add(token, line);
                position = lineEnd + 1;
                line++;
            }
        }

        /// <summary>
        /// 一行是不是欄位或分組：這一行的第一個行內元素是粗體，而且在同一行結束
        /// </summary>
        /// <param name="start">這一行在原文的開始位置（已略過行首空白）</param>
        /// <param name="end">這一行在原文的結束位置（不含）</param>
        /// <param name="starts">段落裡每個行內元素的開始位置</param>
        /// <param name="allowGroup">可以是分組</param>
        /// <returns>欄位或分組；都不是時為 null</returns>
        private Token Classify(int start, int end, Dictionary<int, Inline> starts, bool allowGroup)
        {
            if (!starts.TryGetValue(start, out var inline) || inline is not EmphasisInline { DelimiterCount: 2 } strong || strong.Span.End >= end)
            {
                return null;
            }

            var inner = _source[(strong.Span.Start + 2)..(strong.Span.End - 1)];
            var label = CleanLabel(inner, out var starred);
            if (label.Length == 0)
            {
                return null;
            }

            var rest = _source[(strong.Span.End + 1)..end];
            if (strong.DelimiterChar == '*')
            {
                // - **名稱** ★：內容
                var after = rest.TrimStart();
                var star = after.Length > 0 && after[0] is '★' or '☆';
                if (star)
                {
                    after = after[1..].TrimStart();
                }

                if (after.Length > 0 && after[0] is '：' or ':')
                {
                    return new Token(TokenKind.Field, Label: label, Text: after[1..].Trim(), Featured: starred || star);
                }

                // - **名稱：**內容
                var trimmedInner = inner.TrimEnd();
                if (trimmedInner.Length > 0 && trimmedInner[^1] is '：' or ':')
                {
                    return new Token(TokenKind.Field, Label: label, Text: rest.Trim(), Featured: starred);
                }
            }

            // __分組__ 或 **分組**，後面可以有冒號
            return allowGroup && rest.Trim() is "" or "：" or ":" ? new Token(TokenKind.Group, Label: label) : null;
        }

        /// <summary>
        /// 標題
        /// </summary>
        /// <param name="heading">標題</param>
        private void AddHeading(HeadingBlock heading)
        {
            var inline = heading.Inline;
            var text = inline?.FirstChild == null ? string.Empty : _source[inline.FirstChild.Span.Start..(inline.LastChild.Span.End + 1)];
            var label = CleanLabel(text, out var starred);
            Add(new Token(TokenKind.Heading, heading.Level, label, Featured: starred), heading.Line);
        }

        /// <summary>
        /// 清單項目裡的分隔線是內容。「- ---」是項目符號加上分隔線（匯出的長文字或 LLM 的子項目），去掉項目符號；
        /// 「* * *」「- - -」去掉項目符號後就不是分隔線了，整行都是內容
        /// </summary>
        /// <param name="block">分隔線</param>
        private void AddThematicBreakContent(Block block)
        {
            var text = SourceText(_source, block).Trim();
            if (text.Length > 2 && text[0] is '-' or '*' or '+' && text[1] is ' ' or '\t' && IsThematicBreak(text[2..]))
            {
                Add(new Token(TokenKind.Item, Text: text[2..].Trim()), block.Line);
            }
            else
            {
                Add(new Token(TokenKind.Text, Text: text), block.Line);
            }
        }

        /// <summary>
        /// 區塊的每一行原文都當成內容
        /// </summary>
        /// <param name="block">區塊</param>
        /// <param name="firstKind">第一行的分類（項目或文字）</param>
        private void AddLines(Block block, TokenKind firstKind)
        {
            // 程式碼區塊等的範圍可能包含結尾的換行，不要多出一個空行
            var text = SourceText(_source, block).TrimEnd('\n');
            var kind = firstKind;
            var line = block.Line;
            foreach (var part in text.Split('\n'))
            {
                var trimmed = part.Trim();
                Add(trimmed.Length == 0 ? new Token(TokenKind.Blank) : new Token(kind, Text: Unescape(trimmed)), line);
                kind = TokenKind.Text;
                line++;
            }
        }

        /// <summary>
        /// 清單項目第一行在項目符號後面的原文
        /// </summary>
        /// <param name="item">清單項目</param>
        /// <returns>原文，去掉前後空白</returns>
        private string ItemFirstLine(ListItemBlock item)
        {
            if (item.Span.IsEmpty || item.Span.Start < 0)
            {
                return string.Empty;
            }

            var end = LineEnd(item.Span.Start, _source.Length);
            var position = item.Span.Start;
            while (position < end && !char.IsWhiteSpace(_source[position]))
            {
                position++;
            }

            return _source[position..end].Trim();
        }

        /// <summary>
        /// 一行的結束位置
        /// </summary>
        /// <param name="position">開始位置</param>
        /// <param name="end">最多找到這裡（不含）</param>
        /// <returns>換行字元的位置；沒有換行時為 end</returns>
        private int LineEnd(int position, int end)
        {
            var index = _source.IndexOf('\n', position, end - position);
            return index < 0 ? end : index;
        }

        /// <summary>
        /// 加一行的分類；和上一行之間隔了空行時先加一個空行，長文字的段落才不會黏在一起
        /// </summary>
        /// <param name="token">分類</param>
        /// <param name="line">在原文的行號</param>
        private void Add(Token token, int line)
        {
            FlushDefinitions(line);
            if (_lastLine >= 0 && line > _lastLine + 1 && token.Kind != TokenKind.Blank)
            {
                _tokens.Add(new Token(TokenKind.Blank));
            }

            _tokens.Add(token);
            _lastLine = Math.Max(_lastLine, line);
        }

        /// <summary>
        /// Markdig 會把「[名稱]: 網址」當成連結定義，從段落裡拿掉，角色卡用不到連結，這裡依行號把它們補回成內容
        /// </summary>
        /// <param name="line">補到這一行之前</param>
        private void FlushDefinitions(int line)
        {
            while (_definitions.Count > 0 && _definitions.Peek().Line <= line)
            {
                var definition = _definitions.Dequeue();
                if (definition.Line == line || definition.Line <= _lastLine)
                {
                    // 這一行已經在別的分類裡（例如只有連結定義的清單項目）
                    continue;
                }

                AddLines(definition, TokenKind.Text);
            }
        }
    }

    /// <summary>一行的分類</summary>
    private enum TokenKind
    {
        Blank,
        Heading,
        Separator,
        Field,
        Group,
        Item,
        Text,
    }

    /// <summary>
    /// 分類後的一行
    /// </summary>
    /// <param name="Kind">分類</param>
    /// <param name="Level">標題層級</param>
    /// <param name="Label">標題、分組或欄位名稱</param>
    /// <param name="Text">欄位冒號後面的內容，或項目、文字行的內容</param>
    /// <param name="Featured">名稱標了重點符號</param>
    private sealed record Token(TokenKind Kind, int Level = 0, string Label = "", string Text = "", bool Featured = false);

    /// <summary>
    /// 標題與它底下的內文、子標題
    /// </summary>
    /// <param name="level">層級，根是 0</param>
    /// <param name="title">標題</param>
    /// <param name="featured">標題標了重點符號</param>
    private sealed class Section(int level, string title, bool featured)
    {
        /// <summary>層級</summary>
        public int Level { get; } = level;

        /// <summary>標題</summary>
        public string Title { get; } = title;

        /// <summary>比對用的標題</summary>
        public string NormalizedTitle { get; } = Normalize(title);

        /// <summary>標題標了重點符號</summary>
        public bool Featured { get; } = featured;

        /// <summary>內文</summary>
        public List<Token> Body { get; } = [];

        /// <summary>子標題</summary>
        public List<Section> Children { get; } = [];
    }

    /// <summary>
    /// 讀到一半的欄位
    /// </summary>
    /// <param name="group">分組</param>
    /// <param name="label">欄位名稱</param>
    /// <param name="featured">重點欄位</param>
    /// <param name="inline">冒號後面的內容</param>
    private sealed class PendingEntry(string group, string label, bool featured, string inline)
    {
        private bool _pendingBlank;

        /// <summary>分組</summary>
        public string Group { get; } = group;

        /// <summary>欄位名稱</summary>
        public string Label { get; } = label;

        /// <summary>重點欄位</summary>
        public bool Featured { get; } = featured;

        /// <summary>內容寫在下一行（長文字）</summary>
        public bool IsLong { get; private set; }

        /// <summary>內容的每一行</summary>
        public List<string> Lines { get; } = inline.Length > 0 ? [inline] : [];

        /// <summary>
        /// 加一行內容
        /// </summary>
        /// <param name="text">內容</param>
        /// <param name="isItem">是子項目</param>
        public void Add(string text, bool isItem)
        {
            if (_pendingBlank && Lines.Count > 0)
            {
                Lines.Add(string.Empty);
            }

            _pendingBlank = false;
            if (isItem && Lines.Count == 0)
            {
                IsLong = true;
            }

            Lines.Add(text);
        }

        /// <summary>
        /// 遇到空行：後面還有內容時保留成段落
        /// </summary>
        public void AddBlank() => _pendingBlank = true;
    }

    /// <summary>
    /// 解析出的一個欄位
    /// </summary>
    /// <param name="Group">分組</param>
    /// <param name="Label">欄位名稱</param>
    /// <param name="Featured">重點欄位</param>
    /// <param name="Long">長文字</param>
    /// <param name="Value">內容；括號提示時為空字串</param>
    /// <param name="Hint">括號裡的提示（匯入格式時當成提示文字）</param>
    private sealed record ParsedEntry(string Group, string Label, bool Featured, bool Long, string Value, string Hint)
    {
        /// <summary>顯示給使用者的名稱，例如「基本資訊／年齡」</summary>
        public string Display => Group.Length > 0 ? $"{Group}／{Label}" : Label;

        /// <summary>比對用的欄位名稱</summary>
        public string NormalizedLabel { get; } = Normalize(Label);

        /// <summary>分組＋欄位名稱的比對鍵</summary>
        public string Key => CharacterCardFormat.Key(Normalize(Group), NormalizedLabel);
    }

    /// <summary>
    /// 解析結果
    /// </summary>
    private sealed class ParseResult
    {
        /// <summary>失敗原因；成功時為 null</summary>
        public string Error { get; private init; }

        /// <summary>角色名稱；沒有讀到時為 null</summary>
        public string CharacterName { get; set; }

        /// <summary>欄位</summary>
        public List<ParsedEntry> Entries { get; } = [];

        /// <summary>提醒</summary>
        public List<string> Warnings { get; } = [];

        /// <summary>
        /// 失敗
        /// </summary>
        /// <param name="error">原因</param>
        /// <returns>解析結果</returns>
        public static ParseResult Fail(string error) => new() { Error = error };
    }
}

/// <summary>
/// 空白角色卡開頭的募集說明
/// </summary>
/// <param name="SeriesTitle">系列標題</param>
/// <param name="NovelTitle">支線小說標題</param>
/// <param name="Needs">需要什麼角色</param>
/// <param name="Constraints">世界的限制</param>
public sealed record CharacterCardContext(string SeriesTitle, string NovelTitle, string Needs, string Constraints);

/// <summary>
/// 匯入作者角色卡格式的結果
/// </summary>
/// <param name="ErrorMessage">失敗原因；成功時為 null</param>
/// <param name="Fields">整理後的欄位</param>
/// <param name="Warnings">提醒，例如重複或超過上限的欄位</param>
public sealed record CharacterFormatImport(string ErrorMessage, IReadOnlyList<CharacterField> Fields, IReadOnlyList<string> Warnings);

/// <summary>
/// 匯入讀者角色卡的結果
/// </summary>
/// <param name="ErrorMessage">失敗原因；成功時為 null</param>
/// <param name="CharacterName">角色名稱；沒有讀到時為 null</param>
/// <param name="Values">各欄位的內容，順序和角色卡欄位相同；檔案裡沒有內容的欄位是 null</param>
/// <param name="Unmatched">對不上目前角色卡的欄位與內容，有內容的才列出，讓讀者自己搬到合適的欄位</param>
/// <param name="Truncated">超過字數上限、已經截斷的欄位名稱</param>
/// <param name="Warnings">其他提醒</param>
public sealed record CharacterCardImport(
    string ErrorMessage,
    string CharacterName,
    IReadOnlyList<string> Values,
    IReadOnlyList<CharacterCardUnmatched> Unmatched,
    IReadOnlyList<string> Truncated,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 匯入時對不上目前角色卡的欄位
/// </summary>
/// <param name="Name">分組／欄位名稱</param>
/// <param name="Value">內容</param>
public sealed record CharacterCardUnmatched(string Name, string Value);
