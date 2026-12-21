using System.Text;

using HtmlAgilityPack;

namespace Involver.Helpers
{
    public static class DiceHelper
    {
        /// <summary>
        /// 系統骰（網站擲出、讀者用來確認結果真的隨機）的顯示用 class：留言結尾的擲骰標記與介面擲骰的點數。
        /// 使用者送出的內容不能帶這些 class，否則可以偽造系統骰（Issue #301）。
        /// 指令骰（DiceXXDYY）的結果也包在系統標籤裡（<see cref="InlineResultClass"/>，Issue #403）：
        /// 作者仍然可以手寫「1D20: 20」，但手寫的沒有標籤，讀者分得出來。
        /// </summary>
        public static readonly IReadOnlyList<string> SystemDiceClasses = ["dice-roll-info", "comment-dice", InlineResultClass];

        /// <summary>
        /// 指令骰結果的標籤 class：伺服器把 DiceXXDYY 換成結果時包在這個 class 的 span 裡（Issue #403）
        /// </summary>
        public const string InlineResultClass = "dice-inline";

        /// <summary>
        /// 擲骰指令的開頭
        /// </summary>
        private const string CommandPrefix = "Dice";

        /// <summary>
        /// 介面擲骰一次最多擲幾顆（留言視窗的「次數」欄位上限）。
        /// </summary>
        public const int MaxUiRollTimes = 12;

        /// <summary>
        /// 介面擲骰的骰子最多幾面（留言視窗的「面數」欄位上限）。
        /// </summary>
        public const int MaxUiDiceSides = 999;

        /// <summary>
        /// 移除 HTML 裡所有帶系統骰 class 的元素（連同內容），防止使用者偽造系統骰。
        /// class 不分大小寫、不論是不是唯一的 class、不論是哪一種標籤都會移除。
        /// 要傳入 <see cref="CustomHtmlSanitizer.SanitizeHtml"/> 消毒過的 HTML：消毒會把屬性裡的字元參照（例如 <c>&amp;#45;</c>）
        /// 還原成一般字元，這裡的快速判斷才不會漏掉。
        /// </summary>
        /// <param name="html">使用者送出的留言 HTML，可以是 null 或空字串</param>
        /// <returns>移除後的 HTML；沒有系統骰 class 時原樣回傳</returns>
        public static string RemoveSystemDiceMarkers(string html)
        {
            if (!MayContainSystemDiceClass(html))
            {
                return html;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(html);
            var markers = FindSystemDiceElements(doc, SystemDiceClasses);
            if (markers.Count == 0)
            {
                return html;
            }

            foreach (var marker in markers)
            {
                marker.Remove();
            }

            return doc.DocumentNode.OuterHtml;
        }

        /// <summary>
        /// 快速判斷內容有沒有可能帶系統骰 class，沒有就不必解析 HTML（正式環境只有一顆核心）。
        /// </summary>
        /// <param name="html">要判斷的 HTML</param>
        /// <returns>可能帶有時為 true</returns>
        private static bool MayContainSystemDiceClass(string html)
        {
            return !string.IsNullOrEmpty(html)
                && SystemDiceClasses.Any(c => html.Contains(c, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 找出帶有指定 class 的元素；外層已經符合的元素，就不再列出它裡面的元素。
        /// </summary>
        /// <param name="doc">已載入的 HTML</param>
        /// <param name="classes">要找的 class</param>
        /// <returns>符合的元素</returns>
        private static List<HtmlNode> FindSystemDiceElements(HtmlDocument doc, IReadOnlyList<string> classes)
        {
            var matches = doc.DocumentNode
                .Descendants()
                .Where(n => n.NodeType == HtmlNodeType.Element
                    && HtmlEntity.DeEntitize(n.GetAttributeValue("class", string.Empty))
                        .Split((char[])[' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries)
                        .Any(token => classes.Contains(token, StringComparer.OrdinalIgnoreCase)))
                .ToList();

            // 用 HashSet 查祖先，避免大量巢狀元素時變成平方級的成本（正式環境只有一顆核心）
            var matchSet = matches.ToHashSet();
            return matches
                .Where(n => !n.Ancestors().Any(matchSet.Contains))
                .ToList();
        }

        /// <summary>
        /// 取代留言內容中的擲骰指令字串，並回傳成功取代的數量。
        /// </summary>
        /// <param name="strToDice">要處理的留言內容字串。</param>
        /// <returns>成功取代的指令數量。</returns>
        public static int ReplaceRollDiceString(ref string strToDice)
        {
            return ReplaceRollDiceString(ref strToDice, out _);
        }

        /// <summary>
        /// 取代留言內容中的擲骰指令字串，回傳成功取代的數量，並給出總共擲了幾顆骰子（Issue #301）。
        /// 只取代文字裡的指令，結果包在 <see cref="InlineResultClass"/> 的標籤裡，讀者分得出哪些結果是網站擲的（Issue #403）；
        /// 連結網址、圖片說明這類屬性裡的指令不擲，標籤放不進屬性。
        /// 要傳入 <see cref="RemoveSystemDiceMarkers"/> 處理過的 HTML，使用者自己寫的同名標籤才不會被當成網站擲的。
        /// </summary>
        /// <param name="strToDice">要處理的留言內容 HTML。</param>
        /// <param name="diceRolled">所有指令合計擲出的骰子顆數，例如 Dice05D10 算 5 顆。</param>
        /// <returns>成功取代的指令數量。</returns>
        public static int ReplaceRollDiceString(ref string strToDice, out int diceRolled)
        {
            diceRolled = 0;

            // 沒有指令就不必解析 HTML（正式環境只有一顆核心）
            if (string.IsNullOrEmpty(strToDice) || !strToDice.Contains(CommandPrefix, StringComparison.Ordinal))
            {
                return 0;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(strToDice);
            var random = new Random();
            var replacements = 0;
            foreach (var textNode in doc.DocumentNode.Descendants().OfType<HtmlTextNode>().ToList())
            {
                // HtmlTextNode.Text 是原始的 HTML 文字（字元參照沒有還原），寫回時原樣輸出，所以可以直接放進標籤
                var text = textNode.Text;
                var count = RollCommandsInText(ref text, random, out int rolled);
                if (count > 0)
                {
                    textNode.Text = text;
                    replacements += count;
                    diceRolled += rolled;
                }
            }

            if (replacements > 0)
            {
                strToDice = doc.DocumentNode.OuterHtml;
            }

            return replacements;
        }

        /// <summary>
        /// 擲一段文字裡的 DiceXXDYY 指令，換成包在 <see cref="InlineResultClass"/> 標籤裡的結果，例如「5D10: 27」。
        /// 格式是 Dice 加上兩位數的顆數、D、兩位數的面數（共 9 個字元），顆數與面數都要大於 0；
        /// 前端的 dice-syntax.js 依同樣的規則提醒寫錯的指令。
        /// </summary>
        /// <param name="text">一個文字節點的原始 HTML 文字</param>
        /// <param name="random">亂數產生器</param>
        /// <param name="diceRolled">這段文字擲出的骰子顆數</param>
        /// <returns>取代的指令數量</returns>
        private static int RollCommandsInText(ref string text, Random random, out int diceRolled)
        {
            diceRolled = 0;
            var replacements = 0;
            var builder = new StringBuilder(text.Length);
            var copied = 0;
            var start = 0;

            while ((start = text.IndexOf(CommandPrefix, start, StringComparison.Ordinal)) != -1)
            {
                if (text.Length >= start + 9
                    && text[start + 6] == 'D'
                    && int.TryParse(text.AsSpan(start + 4, 2), out int rollTimes)
                    && int.TryParse(text.AsSpan(start + 7, 2), out int diceSides)
                    && rollTimes > 0
                    && diceSides > 0)
                {
                    var diceValue = 0;
                    for (var i = 0; i < rollTimes; i++)
                    {
                        diceValue += random.Next(1, diceSides + 1);
                    }

                    builder.Append(text, copied, start - copied);
                    builder.Append($"<span class=\"{InlineResultClass}\">{rollTimes:D1}D{diceSides:D2}: {diceValue}</span>");
                    replacements++;
                    diceRolled += rollTimes;
                    start += 9;
                    copied = start;
                }
                else
                {
                    start++;
                }
            }

            if (replacements > 0)
            {
                builder.Append(text, copied, text.Length - copied);
                text = builder.ToString();
            }

            return replacements;
        }
    }
}