using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    /// <summary>
    /// 小說名稱的比對格式：開頭的標籤不算名稱，其餘要完全相等才算同名
    /// </summary>
    [TestFixture]
    public class NovelTitleNormalizerTests
    {
        [TestCase("[同人二創] Fate/ if Somewhere", "Fate/ if Somewhere")]
        [TestCase("【同人二創】Fate/ if Somewhere", "Fate/ if Somewhere")]
        [TestCase("［同人二創］Fate/ if Somewhere", "Fate/ if Somewhere")]
        [TestCase("（完結）Fate/ if Somewhere", "Fate/ if Somewhere")]
        [TestCase("[同人][二創] 〔長篇〕 Fate/ if Somewhere", "Fate/ if Somewhere")]
        [TestCase("[同人 [Fate] 二創] Fate/ if Somewhere", "Fate/ if Somewhere")]
        [TestCase("Fate/if Somewhere", "Fate/ if Somewhere")]
        [TestCase("ＦＡＴＥ／ ＩＦ ＳＯＭＥＷＨＥＲＥ", "Fate/ if Somewhere")]
        [TestCase("  Fate/ if Somewhere  ", "Fate/ if Somewhere")]
        public void Normalize_WhenOnlyTagsSpacingOrWidthDiffer_ReturnsSameValue(string left, string right)
        {
            Assert.That(NovelTitleNormalizer.Normalize(left), Is.EqualTo(NovelTitleNormalizer.Normalize(right)));
        }

        [TestCase("Fate/ if Somewhere", "Fate/ if Somewhere Another")]
        [TestCase("Fate/ if Somewhere", "Another Fate/ if Somewhere")]
        [TestCase("某作（上）", "某作（下）")]
        [TestCase("《某作》外傳", "外傳")]
        [TestCase("「某作」外傳", "外傳")]
        [TestCase("Fate [if] Somewhere", "Fate Somewhere")]
        public void Normalize_WhenTitleTextDiffers_ReturnsDifferentValue(string left, string right)
        {
            Assert.That(NovelTitleNormalizer.Normalize(left), Is.Not.EqualTo(NovelTitleNormalizer.Normalize(right)));
        }

        [TestCase("[同人二創] Fate/ if Somewhere", "fateifsomewhere")]
        [TestCase("【公告】", "公告")]
        [TestCase("[同人二創", "同人二創")]
        [TestCase("[] 名稱", "名稱")]
        public void Normalize_WithVariousInputs_ReturnsComparableTitle(string input, string expected)
        {
            Assert.That(NovelTitleNormalizer.Normalize(input), Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void Normalize_WhenNullOrWhitespace_ReturnsEmpty(string? input)
        {
            Assert.That(NovelTitleNormalizer.Normalize(input!), Is.Empty);
        }

        [Test]
        public void FindDuplicate_WhenTagPrefixedTitleExists_ReturnsExistingTitle()
        {
            var existing = new[] { "別的小說", "[同人二創] Fate/ if Somewhere" };

            var duplicate = NovelTitleNormalizer.FindDuplicate("Fate/ if Somewhere", existing);

            Assert.That(duplicate, Is.EqualTo("[同人二創] Fate/ if Somewhere"));
        }

        [Test]
        public void FindDuplicate_WhenOnlyLongerTitleExists_ReturnsNull()
        {
            var existing = new[] { "Fate/ if Somewhere Another" };

            var duplicate = NovelTitleNormalizer.FindDuplicate("Fate/ if Somewhere", existing);

            Assert.That(duplicate, Is.Null);
        }
    }
}
