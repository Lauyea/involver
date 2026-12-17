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
            Assert.That("5D10: " == strToDice[..6]);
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
            Assert.That("10D10: " == strToDice[..7]);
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
            Assert.That("<p>5D10: " == strToDice[..9]);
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
                string strToDice = "Dice01D03";// EX: "1D3: 2"

                var result = DiceHelper.ReplaceRollDiceString(
                    ref strToDice);

                var lastNumber = strToDice[6];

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
    }
}
