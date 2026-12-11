using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

using DataAccess.Common;

using HtmlAgilityPack;

using Involver.Extensions;

namespace Involver.Services;

/// <summary>
/// 角色卡的匯入與匯出：作者的角色卡格式、讀者的空白角色卡、作者收到的投稿，都可以轉成 Markdown 或 JSON，
/// 讓作者與讀者用 LLM Agent 輔助設計角色後再匯回來。
/// Markdown 沿用常見的人物設定範本：<c>## 角色名稱</c>、<c>__分組__</c>、<c>- **欄位**：內容</c>；
/// 還沒填的欄位保留全形括號提示，長文字的內容放在下一行的子項目。匯入時也接受 <c>## 分組</c>、<c>### 欄位</c> 的標題樣式。
/// 匯入的內容是不可信的輸入：這裡只解析與截斷，存檔時仍走 <see cref="CharacterCard.Normalize"/> 與投稿的消毒
/// </summary>
public static partial class CharacterCardFormat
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

    /// <summary>內容太複雜、解析逾時的錯誤訊息</summary>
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
            if (IsCharacterNameLabel(entry.Label))
            {
                continue;
            }

            if (!seen.Add(Key(entry.Group, entry.Label)))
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
            byKey.TryAdd(Key(fields[i].Group, fields[i].Label), i);
            var label = Normalize(fields[i].Label);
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
            if (IsCharacterNameLabel(entry.Label))
            {
                // 明確寫出的「角色名稱」或「姓名」欄位優先於標題
                if (entry.Value.Length > 0)
                {
                    name = entry.Value;
                }

                continue;
            }

            if (!byKey.TryGetValue(Key(entry.Group, entry.Label), out var index))
            {
                // 分組名稱被改掉時，欄位名稱在整張卡只有一個就照樣對應
                if (byLabel.TryGetValue(Normalize(entry.Label), out var candidates) && candidates.Count == 1)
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

        // 每個 regex 最多跑 1 秒；特意構造的內容（大量 <!--、超長的一行）可能超過，這時當成讀不出來，不要讓請求回 500
        try
        {
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('﻿');
            var warnings = new List<string>();
            var version = VersionPattern().Match(normalized);
            if (version.Success && int.TryParse(version.Groups["version"].Value, out var number) && number > Version)
            {
                warnings.Add($"這份檔案是比較新的格式（v{number}），可能有些內容讀不到。");
            }

            normalized = ExtractCodeBlocks(normalized);
            var trimmed = normalized.TrimStart();
            var result = trimmed.StartsWith('{') || trimmed.StartsWith('[') ? ParseJson(trimmed) : ParseMarkdown(normalized);
            if (result.Error == null)
            {
                result.Warnings.InsertRange(0, warnings);
            }

            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            return ParseResult.Fail(TooComplexMessage);
        }
    }

    /// <summary>
    /// LLM 常把結果放在 ``` 程式碼區塊裡，前後再加幾句說明：有程式碼區塊時只留區塊裡的內容，
    /// 區塊外的說明不會混進最後一個欄位。最後一個區塊沒有結尾標記時，取到內容結束。
    /// 匯出的內容不會有以 ``` 開頭的行（長文字欄位的每一行前面都有「  - 」）
    /// </summary>
    /// <param name="text">內容（換行已統一成 \n）</param>
    /// <returns>程式碼區塊裡的內容；沒有程式碼區塊時是原本的內容</returns>
    private static string ExtractCodeBlocks(string text)
    {
        var inside = new List<string>();
        var inBlock = false;
        var hasFence = false;
        foreach (var line in text.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                hasFence = true;
                inBlock = !inBlock;
                inside.Add(string.Empty);
                continue;
            }

            if (inBlock)
            {
                inside.Add(line);
            }
        }

        return hasFence ? string.Join('\n', inside) : text;
    }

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
    /// 解析 Markdown：先把每一行分類，再依標題的層級建成樹，判斷每個標題是角色名稱、分組還是欄位
    /// </summary>
    /// <param name="text">Markdown</param>
    /// <returns>解析結果</returns>
    private static ParseResult ParseMarkdown(string text)
    {
        var withoutComments = HtmlCommentPattern().Replace(text, string.Empty);
        var root = new Section(0, string.Empty, false);
        var stack = new Stack<Section>();
        stack.Push(root);
        foreach (var line in withoutComments.Split('\n'))
        {
            var token = Tokenize(line);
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
        if (section.Level > 1 && IsIgnoredHeading(title))
        {
            return;
        }

        if (IsCharacterNameLabel(title))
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
    /// 分類一行 Markdown
    /// </summary>
    /// <param name="line">一行</param>
    /// <returns>分類結果</returns>
    private static Token Tokenize(string line)
    {
        var trimmedEnd = line.TrimEnd();
        if (trimmedEnd.Trim().Length == 0)
        {
            return new Token(TokenKind.Blank);
        }

        var heading = HeadingPattern().Match(trimmedEnd);
        if (heading.Success)
        {
            var label = CleanLabel(heading.Groups["text"].Value, out var starred);
            return new Token(TokenKind.Heading, heading.Groups["level"].Value.Length, label, Featured: starred);
        }

        if (SeparatorPattern().IsMatch(trimmedEnd))
        {
            return new Token(TokenKind.Separator);
        }

        var field = FieldPattern().Match(trimmedEnd);
        if (!field.Success)
        {
            field = FieldColonInsidePattern().Match(trimmedEnd);
        }

        if (field.Success)
        {
            var label = CleanLabel(field.Groups["label"].Value, out var starred);
            if (label.Length > 0)
            {
                return new Token(TokenKind.Field, Label: label, Text: field.Groups["value"].Value.Trim(), Featured: starred || field.Groups["star"].Success);
            }
        }

        var group = GroupPattern().Match(trimmedEnd);
        if (group.Success)
        {
            return new Token(TokenKind.Group, Label: CleanLabel(group.Groups["label"].Value, out _));
        }

        var item = ItemPattern().Match(trimmedEnd);
        if (item.Success)
        {
            return new Token(TokenKind.Item, Text: Unescape(item.Groups["text"].Value.Trim()));
        }

        return new Token(TokenKind.Text, Text: Unescape(trimmedEnd.Trim()));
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
    /// 對應欄位用的名稱：全形半形統一、去掉空白
    /// </summary>
    /// <param name="text">名稱</param>
    /// <returns>比對用的名稱</returns>
    private static string Normalize(string text)
        => string.Concat((text ?? string.Empty).Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// 分組＋欄位名稱的比對鍵
    /// </summary>
    /// <param name="group">分組</param>
    /// <param name="label">欄位名稱</param>
    /// <returns>比對鍵</returns>
    private static string Key(string group, string label) => $"{Normalize(group)}\u0001{Normalize(label)}";

    /// <summary>
    /// 是不是角色名稱的欄位或標題
    /// </summary>
    /// <param name="label">名稱</param>
    /// <returns>是角色名稱時為 true</returns>
    private static bool IsCharacterNameLabel(string label)
    {
        var normalized = Normalize(label);
        return normalized is CharacterNameLabel or "角色名字" or "姓名";
    }

    /// <summary>
    /// 匯入時略過的標題（募集說明）
    /// </summary>
    /// <param name="title">標題</param>
    /// <returns>要略過時為 true</returns>
    private static bool IsIgnoredHeading(string title) => Normalize(title).StartsWith(ContextHeading, StringComparison.Ordinal);

    /// <summary>
    /// 一級標題是不是文件標題（不是角色名稱）
    /// </summary>
    /// <param name="title">標題</param>
    /// <returns>是文件標題時為 true</returns>
    private static bool IsDocumentTitle(string title)
        => title.Contains("角色卡", StringComparison.Ordinal) || title.Contains("人物設定", StringComparison.Ordinal) || title.Contains("角色募集", StringComparison.Ordinal);

    /// <summary>
    /// 長文字的一行看起來像欄位或分組時，前面加反斜線，避免匯入時被當成欄位。
    /// 行首的空白匯入時會被去掉，所以先去掉再判斷，「  \文字」的反斜線才不會被當成跳脫符號吃掉。
    /// 分隔線不用跳脫：這一行前面有「  - 」，有縮排的分隔線是內容（見 <see cref="SeparatorPattern"/>）
    /// </summary>
    /// <param name="line">一行</param>
    /// <returns>跳脫後的一行，行首沒有空白</returns>
    private static string Escape(string line)
    {
        var text = line.TrimStart();
        return text.StartsWith('\\') || FieldPattern().IsMatch(text) || FieldColonInsidePattern().IsMatch(text) || GroupPattern().IsMatch(text) ? $"\\{text}" : text;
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

    /// <summary>版本標記 &lt;!-- involver-character-card vN --&gt;</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"<!--\s*involver-character-card\s+v(?<version>\d+)\s*-->", RegexOptions.None, 1000)]
    private static partial Regex VersionPattern();

    /// <summary>HTML 註解</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline, 1000)]
    private static partial Regex HtmlCommentPattern();

    /// <summary>標題：# 到 ######</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"^\s{0,3}(?<level>#{1,6})\s+(?<text>.+?)\s*#*$", RegexOptions.None, 1000)]
    private static partial Regex HeadingPattern();

    /// <summary>
    /// 分隔線：---、***、___，要從行首開始。有縮排的（例如長文字欄位的子項目「  - ---」）是欄位內容，
    /// 不然分隔線會結束目前的欄位，後面的內容都讀不到
    /// </summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"^([-*_])(\s*\1){2,}\s*$", RegexOptions.None, 1000)]
    private static partial Regex SeparatorPattern();

    /// <summary>欄位：- **名稱**：內容（名稱後面可以有 ★）</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"^\s*(?:[-*+]\s+)?\*\*(?<label>[^\n]+?)\*\*\s*(?<star>[★☆])?\s*[：:]\s*(?<value>.*)$", RegexOptions.None, 1000)]
    private static partial Regex FieldPattern();

    /// <summary>冒號寫在粗體裡的欄位：- **名稱：**內容</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"^\s*(?:[-*+]\s+)?\*\*(?<label>[^\n]+?)[：:]\*\*\s*(?<value>.*)$", RegexOptions.None, 1000)]
    private static partial Regex FieldColonInsidePattern();

    /// <summary>分組：單獨一行的 __名稱__ 或 **名稱**</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"^\s*(?:__(?<label>.+?)__|\*\*(?<label>.+?)\*\*)\s*[：:]?\s*$", RegexOptions.None, 1000)]
    private static partial Regex GroupPattern();

    /// <summary>清單項目：- 內容</summary>
    /// <returns>Regex</returns>
    [GeneratedRegex(@"^\s*[-*+](?:\s+(?<text>.*))?$", RegexOptions.None, 1000)]
    private static partial Regex ItemPattern();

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
