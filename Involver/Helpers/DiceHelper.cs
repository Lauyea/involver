using System.Text;

using HtmlAgilityPack;

namespace Involver.Helpers
{
    public static class DiceHelper
    {
        /// <summary>
        /// 系統骰（網站擲出、讀者用來確認結果真的隨機）的顯示用 class：留言結尾的擲骰標記與介面擲骰的點數。
        /// 使用者送出的內容不能帶這些 class，否則可以偽造系統骰（Issue #301）。
        /// 指令骰（DiceXXDYY 取代成的文字）可以手寫是刻意的設計，不在此列。
        /// </summary>
        public static readonly IReadOnlyList<string> SystemDiceClasses = ["dice-roll-info", "comment-dice"];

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
        /// </summary>
        /// <param name="strToDice">要處理的留言內容字串。</param>
        /// <param name="diceRolled">所有指令合計擲出的骰子顆數，例如 Dice05D10 算 5 顆。</param>
        /// <returns>成功取代的指令數量。</returns>
        public static int ReplaceRollDiceString(ref string strToDice, out int diceRolled)
        {
            diceRolled = 0;
            Random random = new();
            int start = 0;
            int replacements = 0;

            // 使用 while 迴圈來尋找所有 "Dice" 關鍵字
            while ((start < strToDice.Length) && (start = strToDice.IndexOf("Dice", start)) != -1)
            {
                // 檢查格式是否為 DiceXXDYY (共9個字元)
                if (strToDice.Length >= start + 9 && strToDice[start + 6] == 'D')
                {
                    // 嘗試解析擲骰次數與骰子面數
                    if (int.TryParse(strToDice.Substring(start + 4, 2), out int rollTimes) &&
                        int.TryParse(strToDice.Substring(start + 7, 2), out int diceSides))
                    {
                        // 確保數值有效
                        if (rollTimes > 0 && diceSides > 0)
                        {
                            int diceValue = 0;
                            for (int i = 0; i < rollTimes; i++)
                            {
                                diceValue += random.Next(1, diceSides + 1);
                            }

                            string strToBeChanged = strToDice.Substring(start, 9);
                            string changingStr = $"{rollTimes:D1}D{diceSides:D2}: {diceValue}";

                            // 使用 StringBuilder 以提升效率
                            var stringBuilder = new StringBuilder(strToDice);
                            stringBuilder.Replace(strToBeChanged, changingStr, start, strToBeChanged.Length);
                            strToDice = stringBuilder.ToString();

                            replacements++;
                            diceRolled += rollTimes;
                            // 從取代後字串的結尾繼續搜尋
                            start += changingStr.Length;
                        }
                        else
                        {
                            // 如果 rollTimes 或 diceSides 為 0，則跳過此 "Dice"
                            start++;
                        }
                    }
                    else
                    {
                        // 解析數字失敗，跳過
                        start++;
                    }
                }
                else
                {
                    // 格式不符，跳過
                    start++;
                }
            }

            return replacements;
        }
    }
}