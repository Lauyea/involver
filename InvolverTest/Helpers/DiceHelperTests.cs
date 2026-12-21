using System;

using Involver.Helpers;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    [TestFixture]
    public class DiceHelperTests
    {


        [SetUp]
        public void SetUp()
        {

        }

        [Test]
        public void ReplaceRollDiceString_StateUnderTest_ExpectedBehavior()
        {
            // Arrange
            string strToDice = "Dice05D10";

            // Act
            var result = DiceHelper.ReplaceRollDiceString(
                ref strToDice);

            // Assert
            Assert.That(result == 1);
            Assert.That(strToDice, Does.Match("^<span class=\"dice-inline\">5D10: \\d+</span>$"));
        }

        [Test]
        public void ReplaceRollDiceString_StateUnderTest_ExpectedBehavior2()
        {
            // Arrange
            string strToDice = "Dice10D10";

            // Act
            var result = DiceHelper.ReplaceRollDiceString(
                ref strToDice);

            // Assert
            Assert.That(result == 1);
            Assert.That(strToDice, Does.Match("^<span class=\"dice-inline\">10D10: \\d+</span>$"));
        }

        [Test]
        public void ReplaceRollDiceString_StateUnderTest_ExpectedBehavior_LongString()
        {
            // Arrange
            string strToDice = "<p>Dice05D10</p><p>Dice05D10</p><p>Dice05D10</p><p>Dice05D10</p><p>Dice05D10</p>";

            // Act
            var result = DiceHelper.ReplaceRollDiceString(
                ref strToDice);

            // Assert
            Assert.That(result == 5);
            Assert.That(strToDice, Does.StartWith("<p><span class=\"dice-inline\">5D10: "));
        }

        [Test]
        public void ReplaceRollDiceString_StateUnderTest_ExpectedBehavior_TestEven()
        {
            // Arrange
            int count1 = 0;
            int count2 = 0;
            int count3 = 0;

            // Act
            for (int i = 0; i < 100; i++)
            {
                string strToDice = "Dice01D03";// EX: "<span class="dice-inline">1D03: 2</span>"

                var result = DiceHelper.ReplaceRollDiceString(
                    ref strToDice);

                var lastNumber = strToDice[^8];

                if (lastNumber == '1')
                {
                    count1++;
                }
                else if (lastNumber == '2')
                {
                    count2++;
                }
                else
                {
                    count3++;
                }
            }

            // Assert
            Assert.That(count1 > 0);
            Assert.That(count2 > 0);
            Assert.That(count3 > 0);
        }

        [Test]
        public void RemoveSystemDiceMarkers_WithForgedParagraph_RemovesIt()
        {
            var result = DiceHelper.RemoveSystemDiceMarkers("<p>內容</p><p class=\"dice-roll-info\">🎲 此評論有擲骰 3 次</p>");

            Assert.That(result, Is.EqualTo("<p>內容</p>"));
        }

        [Test]
        public void RemoveSystemDiceMarkers_WithOtherTagCaseAndClasses_RemovesIt()
        {
            var result = DiceHelper.RemoveSystemDiceMarkers("<div class='note DICE-ROLL-INFO'>偽造</div><span class=\"comment-dice\">6 / 6</span><p>留下</p>");

            Assert.That(result, Is.EqualTo("<p>留下</p>"));
        }

        [Test]
        public void RemoveSystemDiceMarkers_WithCalcNote_KeepsIt()
        {
            const string html = "<p class=\"calc-note\">攻擊 2D10: 7</p>";

            Assert.That(DiceHelper.RemoveSystemDiceMarkers(html), Is.EqualTo(html));
        }

        [Test]
        public void RemoveSystemDiceMarkers_WithNull_ReturnsNull()
        {
            Assert.That(DiceHelper.RemoveSystemDiceMarkers(null), Is.Null);
        }

        [Test]
        public void RemoveSystemDiceMarkers_WhenClassUsesCharacterReference_RemovesItAfterSanitize()
        {
            var sanitized = CustomHtmlSanitizer.SanitizeHtml("<p class=\"dice&#45;roll-info\">偽造</p><p>留下</p>");

            var result = DiceHelper.RemoveSystemDiceMarkers(sanitized);

            Assert.That(result, Does.Not.Contain("偽造"));
            Assert.That(result, Does.Contain("留下"));
        }

        [Test]
        public void ReplaceRollDiceString_WithSeveralCommands_ReturnsTotalDiceRolled()
        {
            string text = "攻擊 Dice05D10，防禦 Dice02D06，寫錯的 Dice2D6";

            var replacements = DiceHelper.ReplaceRollDiceString(ref text, out int diceRolled);

            Assert.That(replacements, Is.EqualTo(2));
            Assert.That(diceRolled, Is.EqualTo(7));
        }

        [Test]
        public void ReplaceRollDiceString_WithCommandsInFormattedText_WrapsEachResultInSystemTag()
        {
            string html = "<p>攻擊 <strong>Dice01D20</strong> 與 Dice02D06。</p><p>1D20: 20</p>";

            var replacements = DiceHelper.ReplaceRollDiceString(ref html, out _);

            Assert.That(replacements, Is.EqualTo(2));
            Assert.That(html, Does.Match("^<p>攻擊 <strong><span class=\"dice-inline\">1D20: \\d+</span></strong> 與 <span class=\"dice-inline\">2D06: \\d+</span>。</p><p>1D20: 20</p>$"));
        }

        [Test]
        public void ReplaceRollDiceString_WithCommandInAttribute_DoesNotRollIt()
        {
            string html = "<p><a href=\"https://example.com/Dice01D20\" title=\"Dice01D20\">連結</a></p>";
            var original = html;

            var replacements = DiceHelper.ReplaceRollDiceString(ref html, out int diceRolled);

            Assert.That(replacements, Is.Zero);
            Assert.That(diceRolled, Is.Zero);
            Assert.That(html, Is.EqualTo(original));
        }

        [Test]
        public void RemoveSystemDiceMarkers_WithForgedInlineResult_RemovesIt()
        {
            var sanitized = CustomHtmlSanitizer.SanitizeHtml("<p>擲出 <span class=\"dice-inline\">1D20: 20</span></p>");

            var result = DiceHelper.RemoveSystemDiceMarkers(sanitized);

            Assert.That(result, Does.Not.Contain("dice-inline"));
            Assert.That(result, Does.Not.Contain("1D20: 20"));
        }

        [Test]
        public void ReplaceRollDiceString_AfterRemovingForgedTags_KeepsOnlyServerTags()
        {
            var html = DiceHelper.RemoveSystemDiceMarkers(
                CustomHtmlSanitizer.SanitizeHtml("<p><span class=\"dice-inline\">1D20: 20</span> Dice01D20</p>"));

            DiceHelper.ReplaceRollDiceString(ref html, out _);

            Assert.That(html, Does.Match("^<p> <span class=\"dice-inline\">1D20: \\d+</span></p>$"));
        }
    }
}
