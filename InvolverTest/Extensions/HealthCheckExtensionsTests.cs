using Involver.Extensions;

using NUnit.Framework;

namespace InvolverTest.Extensions
{
    /// <summary>
    /// 健康檢查端點回報的版本：部署的 workflow 用它和 commit SHA 比對
    /// </summary>
    [TestFixture]
    public class HealthCheckExtensionsTests
    {
        [TestCase("1.0.0+35aadf2b24796870fdb5a4524e49abc23c64f467", "35aadf2b24796870fdb5a4524e49abc23c64f467")]
        [TestCase("1.0.0", "")]
        [TestCase(null, "")]
        public void GetCommitSha_ReturnsPartAfterPlus(string? informationalVersion, string expected)
        {
            Assert.That(HealthCheckExtensions.GetCommitSha(informationalVersion), Is.EqualTo(expected));
        }
    }
}
