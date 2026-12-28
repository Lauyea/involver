using DataAccess.Common;

using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    /// <summary>
    /// Issue #234：標籤名稱的格式統一
    /// </summary>
    [TestFixture]
    public class TagNameNormalizerTests
    {
        [TestCase("奇幻", "奇幻")]
        [TestCase("  奇幻  ", "奇幻")]
        [TestCase("奇 幻", "奇幻")]
        [TestCase("奇　幻", "奇幻")]
        [TestCase("Fate", "fate")]
        [TestCase("ＦＡＴＥ", "fate")]
        [TestCase("Ｆａｔｅ２", "fate2")]
        [TestCase("Type-Moon", "typemoon")]
        [TestCase("Type Moon", "typemoon")]
        [TestCase("崩壞：星穹鐵道", "崩壞星穹鐵道")]
        [TestCase("「讀書心得」", "讀書心得")]
        [TestCase("讀書心得！", "讀書心得")]
        [TestCase("臺灣", "台灣")]
        [TestCase("台灣", "台灣")]
        [TestCase("C++", "c++")]
        [TestCase("零​寬", "零寬")]
        public void Normalize_WithVariousInputs_ReturnsUnifiedName(string input, string expected)
        {
            Assert.That(TagNameNormalizer.Normalize(input), Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("!!!")]
        [TestCase("、。")]
        public void Normalize_WhenOnlyWhitespaceOrPunctuation_ReturnsEmpty(string? input)
        {
            Assert.That(TagNameNormalizer.Normalize(input!), Is.Empty);
        }

        [TestCase("Cafe\u0301", "caf\u00e9")]
        [TestCase("㍻", "平成")]
        public void Normalize_WithComposedCharacters_ReturnsUnifiedName(string input, string expected)
        {
            Assert.That(TagNameNormalizer.Normalize(input), Is.EqualTo(expected));
        }

        [Test]
        public void Normalize_AtMaxInputLength_IsNormalized()
        {
            var input = new string('Ａ', TagNameNormalizer.MaxInputLength);

            Assert.That(TagNameNormalizer.Normalize(input), Is.EqualTo(new string('a', TagNameNormalizer.MaxInputLength)));
        }

        [TestCase(TagNameNormalizer.MaxInputLength + 1)]
        [TestCase(1_000_000)]
        public void Normalize_OverMaxInputLength_ReturnsEmpty(int length)
        {
            Assert.That(TagNameNormalizer.Normalize(new string('Ａ', length)), Is.Empty);
        }

        [Test]
        public void MaxInputLength_ComparedWithCallers_IsWider()
        {
            Assert.That(TagNameNormalizer.MaxInputLength, Is.GreaterThan(Parameters.SearchStringMaxLength));
            // NFKC 展開最多的字元是 U+FDFA，一個字變成 18 個字
            Assert.That(TagNameNormalizer.MaxInputLength, Is.GreaterThanOrEqualTo(Parameters.ArticleTitleLength * "\uFDFA".Normalize(System.Text.NormalizationForm.FormKC).Length));
        }

        [Test]
        public void Normalize_WhenFullWidthAndHalfWidth_ReturnsSameValue()
        {
            Assert.That(TagNameNormalizer.Normalize("ＡＩ　創作"), Is.EqualTo(TagNameNormalizer.Normalize("ai創作")));
        }

        [TestCase("  奇幻  ", "奇幻")]
        [TestCase("Type   Moon", "Type Moon")]
        [TestCase("ＦＡＴＥ", "ＦＡＴＥ")]
        [TestCase("奇\t幻", "奇 幻")]
        public void CleanDisplayName_WithVariousInputs_KeepsOriginalFormExceptSpaces(string input, string expected)
        {
            Assert.That(TagNameNormalizer.CleanDisplayName(input), Is.EqualTo(expected));
        }
    }
}
