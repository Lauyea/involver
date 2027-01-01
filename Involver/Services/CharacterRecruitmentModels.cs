using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

using DataAccess.Common;

using Involver.Extensions;

namespace Involver.Services;

/// <summary>
/// 角色卡的一個欄位（Issue #340）。作者自訂，提示文字就是給投稿人的範本
/// </summary>
public sealed class CharacterField
{
    /// <summary>分組，例如「基本資訊」</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>欄位名稱，例如「年齡」</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>true 為長文字（多行），false 為短文字（一行）</summary>
    public bool Long { get; set; }

    /// <summary>提示文字（範本）</summary>
    public string Hint { get; set; } = string.Empty;

    /// <summary>重點欄位：讀者填寫時先看到，其他欄位收在「選填細節」裡。舊資料沒有這個屬性時為 false</summary>
    public bool Featured { get; set; }
}

/// <summary>
/// 投稿裡一個欄位的內容。連同欄位的分組與名稱一起存，作者之後修改欄位也不影響已送出的投稿
/// </summary>
public sealed class CharacterFieldValue
{
    /// <summary>分組</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>欄位名稱</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>是否為長文字</summary>
    public bool Long { get; set; }

    /// <summary>投稿時這個欄位是不是重點欄位；舊的投稿沒有這個屬性時為 false</summary>
    public bool Featured { get; set; }

    /// <summary>內容（已消毒）</summary>
    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// 角色卡的欄位上限與預設範本
/// </summary>
public static class CharacterCard
{
    /// <summary>欄位數上限</summary>
    public const int MaxFields = 40;

    /// <summary>分組與欄位名稱最多的字數</summary>
    public const int LabelLength = 30;

    /// <summary>提示文字最多的字數</summary>
    public const int HintLength = 200;

    /// <summary>短文字內容最多的字數</summary>
    public const int ShortValueLength = 200;

    /// <summary>長文字內容最多的字數</summary>
    public const int LongValueLength = 2000;

    /// <summary>
    /// 欄位內容消毒後的長度上限：輸入上限的兩倍，留給補上的標籤與跳脫的符號
    /// </summary>
    /// <param name="isLong">是否為長文字</param>
    /// <returns>長度上限（字元）</returns>
    public static int MaxSanitizedLength(bool isLong) => 2 * (isLong ? LongValueLength : ShortValueLength);

    /// <summary>每位讀者在同一個募集，同時等待作者回覆的投稿上限</summary>
    public const int MaxPendingPerReader = 3;

    // 中文直接存，不轉成跳脫字元；HTML 的特殊字元仍會跳脫
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// 預設的角色卡：沿用常見的人物設定分組與提示，不含任何特定世界觀的範例值。
    /// 標成重點的 7 個欄位讀者會先看到，其他欄位收在各分組的「選填細節」裡
    /// </summary>
    public static IReadOnlyList<CharacterField> Default { get; } =
    [
        Field("基本資訊", "暱稱或稱號", false, "暱稱或特別稱號"),
        Field("基本資訊", "年齡", false, "當下角色年齡", featured: true),
        Field("基本資訊", "性別", false, "男／女／無性別／其他"),
        Field("基本資訊", "種族", false, "若有特殊種族或血統，在此說明", featured: true),
        Field("外貌特徵", "身高與體型", false, "可使用公分／公尺等單位，並描述角色的體態"),
        Field("外貌特徵", "髮色與髮型", false, "如有特殊的顏色或造型，可詳細描述"),
        Field("外貌特徵", "眼睛顏色", false, "也可寫特殊瞳色或是否帶有特殊花紋"),
        Field("外貌特徵", "皮膚／外觀特徵", false, "是否有疤痕、刺青、鱗片、角等"),
        Field("外貌特徵", "穿著風格", false, "角色平常穿著、盔甲、配飾等風格"),
        Field("個人背景", "成長經歷", true, "重要的童年事件、家庭背景、學習經歷等", featured: true),
        Field("個人背景", "社會地位或職業", false, "角色目前的社會身分、工作或特定稱號"),
        Field("個人背景", "重要事件", true, "角色過去經歷中最關鍵的故事或轉折點，可以列出多項，如重大使命、家族恩怨、英雄事蹟等"),
        Field("性格與動機", "性格特點", false, "勇敢、謹慎、衝動、冷靜等", featured: true),
        Field("性格與動機", "價值觀或信仰", false, "相信的宗教、信條、人生觀等"),
        Field("性格與動機", "目標與願望", true, "角色行動的驅動力，想要達成的長期或短期目標", featured: true),
        Field("性格與動機", "隱藏動機", false, "角色行動背後的底層動機"),
        Field("性格與動機", "恐懼或弱點", false, "心理上或生理上的弱點，或最害怕的事物", featured: true),
        Field("性格與動機", "言行風格", false, "說話語氣、用詞習慣、待人接物的方式等"),
        Field("性格與動機", "常見動作或小習慣", false, "例如習慣性皺眉、咬指甲、撫摸護身符等"),
        Field("人際關係", "家人", true, "父母、手足、近親等，以及與他們的關係如何"),
        Field("人際關係", "朋友／盟友", true, "親密友人、同伴或隊友等"),
        Field("人際關係", "敵人／對手", true, "個人宿敵或對手、曾被背叛或心存懷疑的人"),
        Field("人際關係", "師徒／上下屬", true, "師父或徒弟、上司或部屬"),
        Field("所屬地區與陣營歷程", "地區與陣營歷程", true, "依時間列出事件期間、待過的地區或陣營，以及當時的身分或職務"),
        Field("能力與技能", "專長技能", false, "劍術、駭客技巧、醫療知識等", featured: true),
        Field("能力與技能", "武器或裝備", false, "角色常使用的武器、護具或特殊道具"),
        Field("能力與技能", "特殊能力", true, "具備的超能力、特殊科技等"),
        Field("能力與技能", "弱點或限制", false, "使用能力時必須付出的代價，或必要條件"),
        Field("額外備註", "重要道具", false, "可能擁有的關鍵物品，對劇情或角色個性有影響"),
        Field("額外備註", "內在矛盾", true, "角色心中常會糾結於兩種衝突的渴望，可能是信念上的衝突或情感上的糾葛"),
        Field("額外備註", "外在衝突", true, "角色與其他人物或環境的衝突，也會凸顯角色的行事風格與內在成長"),
        Field("額外備註", "未來發展", true, "故事預計走向，可能的劇情伏筆或發展"),
        Field("額外備註", "其他", true, "補充的內容都可以放在這裡"),
        Field("額外備註", "參考資料", true, "參考的作品、圖片連結或其他資料"),
    ];

    /// <summary>
    /// 欄位轉成 JSON
    /// </summary>
    /// <param name="fields">欄位</param>
    /// <returns>JSON</returns>
    public static string Serialize(IEnumerable<CharacterField> fields) => JsonSerializer.Serialize(fields, JsonOptions);

    /// <summary>
    /// 欄位內容轉成 JSON
    /// </summary>
    /// <param name="values">欄位內容</param>
    /// <returns>JSON</returns>
    public static string Serialize(IEnumerable<CharacterFieldValue> values) => JsonSerializer.Serialize(values, JsonOptions);

    /// <summary>
    /// 從 JSON 讀出欄位；格式不對時回傳空清單
    /// </summary>
    /// <param name="json">JSON</param>
    /// <returns>欄位</returns>
    public static List<CharacterField> ParseFields(string json) => Parse<CharacterField>(json);

    /// <summary>
    /// 從 JSON 讀出欄位內容；格式不對時回傳空清單
    /// </summary>
    /// <param name="json">JSON</param>
    /// <returns>欄位內容</returns>
    public static List<CharacterFieldValue> ParseValues(string json) => Parse<CharacterFieldValue>(json);

    /// <summary>
    /// 整理作者送出的欄位：去掉空白、名稱空白或勾選刪除的欄位，截斷過長的文字，最多 <see cref="MaxFields"/> 個
    /// </summary>
    /// <param name="fields">作者送出的欄位</param>
    /// <returns>整理後的欄位</returns>
    public static List<CharacterField> Normalize(IEnumerable<CharacterFieldInput> fields)
    {
        return fields
            .Where(f => !f.Remove && !string.IsNullOrWhiteSpace(f.Label))
            .Select(f => new CharacterField
            {
                Group = Truncate(f.Group, LabelLength),
                Label = Truncate(f.Label, LabelLength),
                Long = f.Long,
                Hint = Truncate(f.Hint, HintLength),
                Featured = f.Featured,
            })
            .Take(MaxFields)
            .ToList();
    }

    /// <summary>
    /// 讀者填寫表單的分組：有重點欄位的分組預設展開、只顯示重點欄位，其他欄位收在「選填細節」；
    /// 沒有重點欄位的分組整個收合。整張卡都沒有重點欄位（作者還沒標）時，只展開第一個分組
    /// </summary>
    /// <param name="fields">角色卡欄位</param>
    /// <returns>分組，順序是每個分組第一次出現的順序</returns>
    public static List<CharacterCardFormGroup> GroupForForm(IReadOnlyList<CharacterField> fields)
    {
        var anyFeatured = fields.Any(f => f.Featured);
        return fields
            .Select((field, index) => new CharacterCardFormField(index, field))
            .GroupBy(f => f.Field.Group ?? string.Empty)
            .Select((group, groupIndex) =>
            {
                var featured = group.Where(f => f.Field.Featured).ToList();
                if (!anyFeatured || featured.Count == 0)
                {
                    return new CharacterCardFormGroup(group.Key, !anyFeatured && groupIndex == 0, [.. group], []);
                }

                return new CharacterCardFormGroup(group.Key, true, featured, [.. group.Where(f => !f.Field.Featured)]);
            })
            .ToList();
    }

    /// <summary>
    /// 去掉前後空白並截斷。瀏覽器送出的換行是 CRLF，但輸入框的字數上限把換行算成一個字，所以先統一成 LF，
    /// 否則照上限填滿又有換行時，結尾會被截掉
    /// </summary>
    /// <param name="text">文字</param>
    /// <param name="length">最多的字數</param>
    /// <returns>整理後的文字；null 時為空字串</returns>
    public static string Truncate(string text, int length)
    {
        return (text ?? string.Empty).ReplaceLineEndings("\n").Trim().TruncateTo(length);
    }

    /// <summary>
    /// 建立預設範本的一個欄位
    /// </summary>
    /// <param name="group">分組</param>
    /// <param name="label">欄位名稱</param>
    /// <param name="isLong">是否為長文字</param>
    /// <param name="hint">提示文字</param>
    /// <param name="featured">是否為重點欄位</param>
    /// <returns>欄位</returns>
    private static CharacterField Field(string group, string label, bool isLong, string hint, bool featured = false)
        => new() { Group = group, Label = label, Long = isLong, Hint = hint, Featured = featured };

    /// <summary>
    /// 解析 JSON 清單；空白或格式錯誤時回傳空清單
    /// </summary>
    /// <typeparam name="T">元素型別</typeparam>
    /// <param name="json">JSON 文字</param>
    /// <returns>清單</returns>
    private static List<T> Parse<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// 讀者填寫表單裡的一個欄位
/// </summary>
/// <param name="Index">在角色卡裡的順序，也是表單送出的 Values 索引</param>
/// <param name="Field">欄位</param>
public sealed record CharacterCardFormField(int Index, CharacterField Field);

/// <summary>
/// 讀者填寫表單裡的一個分組
/// </summary>
/// <param name="Name">分組名稱；空字串是沒有分組的欄位</param>
/// <param name="IsOpen">預設展開</param>
/// <param name="Primary">直接顯示的欄位</param>
/// <param name="More">收在「選填細節」裡的欄位</param>
public sealed record CharacterCardFormGroup(
    string Name,
    bool IsOpen,
    IReadOnlyList<CharacterCardFormField> Primary,
    IReadOnlyList<CharacterCardFormField> More);

/// <summary>
/// 作者編輯角色卡時的一列欄位
/// </summary>
public sealed class CharacterFieldInput
{
    /// <summary>分組</summary>
    public string Group { get; set; }

    /// <summary>欄位名稱；空白的列不會存檔</summary>
    public string Label { get; set; }

    /// <summary>是否為長文字</summary>
    public bool Long { get; set; }

    /// <summary>提示文字</summary>
    public string Hint { get; set; }

    /// <summary>是否為重點欄位</summary>
    public bool Featured { get; set; }

    /// <summary>勾選後刪除這個欄位</summary>
    public bool Remove { get; set; }
}

/// <summary>
/// 作者的角色募集表單
/// </summary>
public sealed class RecruitmentInput
{
    /// <summary>需要什麼角色</summary>
    public string Needs { get; set; }

    /// <summary>世界有哪些限制</summary>
    public string Constraints { get; set; }

    /// <summary>是否開放投稿</summary>
    public bool IsOpen { get; set; } = true;
}

/// <summary>
/// 作者編輯系列角色卡格式的頁面資料
/// </summary>
/// <param name="SeriesId">系列 ID</param>
/// <param name="SeriesTitle">系列標題</param>
/// <param name="IsCustom">作者改過格式；false 時是預設範本</param>
/// <param name="Fields">目前的欄位</param>
/// <param name="RecruitmentCount">系列裡已經建立的角色募集數</param>
public sealed record CharacterCardEditor(
    int SeriesId,
    string SeriesTitle,
    bool IsCustom,
    IReadOnlyList<CharacterField> Fields,
    int RecruitmentCount);

/// <summary>
/// 一則投稿（作者或投稿人看到的內容）
/// </summary>
/// <param name="SubmissionId">投稿 ID</param>
/// <param name="ProfileId">投稿人</param>
/// <param name="UserName">投稿人名稱</param>
/// <param name="CharacterName">角色名稱</param>
/// <param name="Values">各欄位內容（只列出有填的欄位）</param>
/// <param name="Status">審閱狀態</param>
/// <param name="ReviewNote">作者的話</param>
/// <param name="CreatedAt">投稿時間（UTC）</param>
/// <param name="Appearances">出場的章節</param>
public sealed record CharacterSubmissionView(
    int SubmissionId,
    string ProfileId,
    string UserName,
    string CharacterName,
    IReadOnlyList<CharacterFieldValue> Values,
    CharacterSubmissionStatus Status,
    string ReviewNote,
    DateTime CreatedAt,
    IReadOnlyList<CharacterAppearanceView> Appearances);

/// <summary>
/// 投稿角色出場的一章
/// </summary>
/// <param name="AppearanceId">出場紀錄 ID</param>
/// <param name="EpisodeId">章節 ID</param>
/// <param name="Label">顯示文字，例如「《小說》〈章節〉」</param>
public sealed record CharacterAppearanceView(int AppearanceId, int EpisodeId, string Label);

/// <summary>
/// 可以標記角色出場的章節選項
/// </summary>
/// <param name="EpisodeId">章節 ID</param>
/// <param name="NovelTitle">小說標題</param>
/// <param name="EpisodeTitle">章節標題</param>
public sealed record AppearanceEpisodeOption(int EpisodeId, string NovelTitle, string EpisodeTitle);

/// <summary>
/// 作者的角色募集管理頁資料
/// </summary>
/// <param name="NovelId">支線小說 ID</param>
/// <param name="NovelTitle">支線小說標題</param>
/// <param name="SeriesId">系列 ID</param>
/// <param name="SeriesTitle">系列標題</param>
/// <param name="Exists">是否已經建立募集</param>
/// <param name="Input">目前的設定</param>
/// <param name="CardFields">系列的角色卡格式</param>
/// <param name="CardIsCustom">作者改過系列的角色卡格式；false 時是預設範本</param>
/// <param name="Submissions">收到的投稿，等待回覆的在前</param>
/// <param name="EpisodeOptions">可以標記角色出場的已發布章節（同一個系列）</param>
public sealed record RecruitmentEditor(
    int NovelId,
    string NovelTitle,
    int SeriesId,
    string SeriesTitle,
    bool Exists,
    RecruitmentInput Input,
    IReadOnlyList<CharacterField> CardFields,
    bool CardIsCustom,
    IReadOnlyList<CharacterSubmissionView> Submissions,
    IReadOnlyList<AppearanceEpisodeOption> EpisodeOptions);

/// <summary>
/// 讀者看到的角色募集頁
/// </summary>
/// <param name="NovelId">支線小說 ID</param>
/// <param name="NovelTitle">支線小說標題</param>
/// <param name="SeriesId">系列 ID</param>
/// <param name="SeriesTitle">系列標題</param>
/// <param name="AuthorId">作者</param>
/// <param name="Needs">需要什麼角色</param>
/// <param name="Constraints">世界的限制</param>
/// <param name="IsOpen">是否開放投稿</param>
/// <param name="FieldsVersion">系列角色卡格式的版本（最後修改時間的 Ticks，沒改過是 0），送出時用來確認格式沒有變動</param>
/// <param name="Fields">角色卡欄位</param>
/// <param name="IsAuthor">登入者是作者</param>
/// <param name="IsCoreReader">登入者是系列的核心讀者</param>
/// <param name="PendingCount">登入者等待回覆的投稿數</param>
/// <param name="MySubmissions">登入者的投稿</param>
public sealed record RecruitmentPublicView(
    int NovelId,
    string NovelTitle,
    int SeriesId,
    string SeriesTitle,
    string AuthorId,
    string Needs,
    string Constraints,
    bool IsOpen,
    long FieldsVersion,
    IReadOnlyList<CharacterField> Fields,
    bool IsAuthor,
    bool IsCoreReader,
    int PendingCount,
    IReadOnlyList<CharacterSubmissionView> MySubmissions)
{
    /// <summary>
    /// 登入者現在可以投稿
    /// </summary>
    public bool CanSubmit => IsOpen && IsCoreReader && !IsAuthor && PendingCount < CharacterCard.MaxPendingPerReader;

    /// <summary>
    /// 登入者可以匯出空白角色卡、匯入填好的角色卡：只有系列的核心讀者（不含作者自己）
    /// </summary>
    public bool CanUseCard => IsCoreReader && !IsAuthor;
}

/// <summary>
/// 章節裡出場的讀者原創角色
/// </summary>
/// <param name="CharacterName">角色名稱</param>
/// <param name="CreatorId">原創者</param>
/// <param name="CreatorName">原創者名稱</param>
public sealed record EpisodeCharacterCredit(string CharacterName, string CreatorId, string CreatorName);

/// <summary>
/// 新增、編輯章節時可以勾選的出場角色（同一個系列裡採用的投稿）
/// </summary>
/// <param name="SubmissionId">投稿 ID</param>
/// <param name="CharacterName">角色名稱</param>
/// <param name="CreatorName">原創者名稱</param>
/// <param name="NovelId">募集這個角色的小說 ID</param>
/// <param name="NovelTitle">募集這個角色的小說標題</param>
/// <param name="IsMarked">已經標記在這一章出場</param>
public sealed record EpisodeCharacterOption(int SubmissionId, string CharacterName, string CreatorName, int NovelId, string NovelTitle, bool IsMarked);

/// <summary>
/// 操作結果
/// </summary>
/// <param name="ErrorMessage">失敗原因；成功時為 null</param>
public sealed record RecruitmentResult(string ErrorMessage = null)
{
    /// <summary>成功</summary>
    public static RecruitmentResult Ok { get; } = new();

    /// <summary>是否成功</summary>
    public bool Succeeded => ErrorMessage == null;
}
