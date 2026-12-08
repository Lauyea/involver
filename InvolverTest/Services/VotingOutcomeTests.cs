using System.Linq;

using DataAccess.Common;
using DataAccess.Services;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #295：勝出選項的判斷（<see cref="VotingOutcome"/>）
    /// </summary>
    [TestFixture]
    public class VotingOutcomeTests
    {
        [Test]
        public void GetLeaders_WhenEqualityPolicy_ComparesVotesFirst()
        {
            var leaders = VotingOutcome.GetLeaders(PolicyType.Equality,
            [
                new OptionTally(1, "A", Votes: 3, Coins: 3),
                new OptionTally(2, "B", Votes: 2, Coins: 50),
            ]);

            Assert.That(leaders.Select(o => o.OptionId), Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void GetLeaders_WhenLibertyPolicy_ComparesCoinsFirst()
        {
            var leaders = VotingOutcome.GetLeaders(PolicyType.Liberty,
            [
                new OptionTally(1, "A", Votes: 3, Coins: 3),
                new OptionTally(2, "B", Votes: 2, Coins: 50),
            ]);

            Assert.That(leaders.Select(o => o.OptionId), Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void GetLeaders_WhenTopOptionsTie_ReturnsAllOfThem()
        {
            var leaders = VotingOutcome.GetLeaders(PolicyType.Equality,
            [
                new OptionTally(1, "A", Votes: 2, Coins: 2),
                new OptionTally(2, "B", Votes: 1, Coins: 1),
                new OptionTally(3, "C", Votes: 2, Coins: 2),
            ]);

            Assert.That(leaders.Select(o => o.OptionId), Is.EqualTo(new[] { 1, 3 }));
        }

        [Test]
        public void GetLeaders_WhenNoVotes_ReturnsEmpty()
        {
            var leaders = VotingOutcome.GetLeaders(PolicyType.Equality,
            [
                new OptionTally(1, "A", Votes: 0, Coins: 0),
                new OptionTally(2, "B", Votes: 0, Coins: 0),
            ]);

            Assert.That(leaders, Is.Empty);
        }
    }
}
