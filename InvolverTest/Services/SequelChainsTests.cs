using System.Collections.Generic;
using System.Linq;

using DataAccess.Services.Sequels;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 續作串的計算（Issue #241）：依前作串起來、跳過看不到的作品、迴圈與重複續作的防禦
    /// </summary>
    [TestFixture]
    public class SequelChainsTests
    {
        [Test]
        public void Build_WithPrequels_ReturnsChainsFromFirstToLast()
        {
            // 魔戒 1 → 2 → 3；哈比人、精靈寶鑽各自一串
            var links = new[]
            {
                new SequelLink(3, 2),
                new SequelLink(1, null),
                new SequelLink(2, 1),
                new SequelLink(10, null),
                new SequelLink(11, null),
            };

            var chains = SequelChains.Build(links);

            Assert.That(chains, Has.Count.EqualTo(3));
            Assert.That(chains[0], Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(chains[1], Is.EqualTo(new[] { 10 }));
            Assert.That(chains[2], Is.EqualTo(new[] { 11 }));
        }

        [Test]
        public void Build_WhenPrequelIsOutsideLinks_TreatsAsFirst()
        {
            var chains = SequelChains.Build([new SequelLink(5, 99), new SequelLink(6, 5)]);

            Assert.That(chains.Single(), Is.EqualTo(new[] { 5, 6 }));
        }

        [Test]
        public void Build_WithCycle_DoesNotLoopForever()
        {
            var chains = SequelChains.Build([new SequelLink(1, 3), new SequelLink(2, 1), new SequelLink(3, 2)]);

            Assert.That(chains.SelectMany(c => c).Order(), Is.EqualTo(new[] { 1, 2, 3 }));
        }

        [Test]
        public void Build_WithDuplicateSequels_KeepsEveryWorkOnce()
        {
            var chains = SequelChains.Build([new SequelLink(1, null), new SequelLink(2, 1), new SequelLink(3, 1)]);

            Assert.That(chains[0], Is.EqualTo(new[] { 1, 2 }));
            Assert.That(chains.SelectMany(c => c).Order(), Is.EqualTo(new[] { 1, 2, 3 }));
        }

        [Test]
        public void ChainOf_WhenMiddleWorkIsHidden_SkipsIt()
        {
            var links = new[] { new SequelLink(1, null), new SequelLink(2, 1), new SequelLink(3, 2) };

            var chain = SequelChains.ChainOf(links, 3, id => id != 2);

            Assert.That(chain, Is.EqualTo(new[] { 1, 3 }));
        }

        [Test]
        public void ChainOf_WhenWorkIsMissing_ReturnsEmpty()
        {
            Assert.That(SequelChains.ChainOf([new SequelLink(1, null)], 9, _ => true), Is.Empty);
        }

        [TestCase(1, 3, true)]
        [TestCase(1, 2, true)]
        [TestCase(3, 1, false)]
        [TestCase(2, 3, true)]
        public void WouldCreateCycle_WithChain_DetectsDescendants(int id, int prequelId, bool expected)
        {
            var links = new List<SequelLink> { new(1, null), new(2, 1), new(3, 2) };

            Assert.That(SequelChains.WouldCreateCycle(links, id, prequelId), Is.EqualTo(expected));
        }

        [Test]
        public void WouldCreateCycle_WhenWorkIsNew_ReturnsFalse()
        {
            Assert.That(SequelChains.WouldCreateCycle([new SequelLink(1, null)], null, 1), Is.False);
        }

        [Test]
        public void SequelsByPrequel_WithSequel_MapsPrequelToSequel()
        {
            var links = new[] { new SequelLink(1, null), new SequelLink(2, 1) };

            var sequels = SequelChains.SequelsByPrequel(links);

            Assert.That(sequels, Is.EqualTo(new Dictionary<int, int> { [1] = 2 }));
        }

        [Test]
        public void SelfAndSequels_WithBranchesAndLoop_MatchesWouldCreateCycle()
        {
            // 1 → 2 → 3、1 → 4，另有 5 ⇄ 6 的迴圈與獨立的 7
            var links = new List<SequelLink> { new(1, null), new(2, 1), new(3, 2), new(4, 1), new(5, 6), new(6, 5), new(7, null) };

            foreach (var id in links.Select(l => l.Id))
            {
                var expected = links.Select(l => l.Id).Where(prequelId => SequelChains.WouldCreateCycle(links, id, prequelId));

                Assert.That(SequelChains.SelfAndSequels(links, id), Is.EquivalentTo(expected), $"作品 {id}");
            }
        }
    }
}
