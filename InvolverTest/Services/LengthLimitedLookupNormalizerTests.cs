using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 查詢帳號時的長度上限：上限內和 Identity 的預設相同，超過時查不到任何帳號
    /// </summary>
    [TestFixture]
    public class LengthLimitedLookupNormalizerTests
    {
        private static readonly LengthLimitedLookupNormalizer Normalizer = new();

        [TestCase(null)]
        [TestCase("")]
        [TestCase("alice")]
        [TestCase("Alice.B-c_d@example.com")]
        [TestCase("ａｌｉｃｅ")]
        [TestCase("Cafe\u0301")]
        [TestCase("使用者😀")]
        public void NormalizeName_WithinLimit_ReturnsSameAsIdentityDefault(string? input)
        {
            var expected = new UpperInvariantLookupNormalizer();

            Assert.Multiple(() =>
            {
                Assert.That(Normalizer.NormalizeName(input), Is.EqualTo(expected.NormalizeName(input)));
                Assert.That(Normalizer.NormalizeEmail(input), Is.EqualTo(expected.NormalizeEmail(input)));
            });
        }

        [Test]
        public void NormalizeName_AtLimit_IsNormalized()
        {
            var input = new string('a', Parameters.AccountLookupMaxLength);

            Assert.That(Normalizer.NormalizeName(input), Is.EqualTo(input.ToUpperInvariant()));
        }

        [TestCase(Parameters.AccountLookupMaxLength + 1)]
        [TestCase(1_000_000)]
        public void NormalizeName_OverLimit_ReturnsTooLongKey(int length)
        {
            var input = new string('a', length);

            Assert.Multiple(() =>
            {
                Assert.That(Normalizer.NormalizeName(input), Is.EqualTo(LengthLimitedLookupNormalizer.TooLongKey));
                Assert.That(Normalizer.NormalizeEmail(input), Is.EqualTo(LengthLimitedLookupNormalizer.TooLongKey));
            });
        }

        /// <summary>
        /// 查詢值含有用戶名不能用的字元，也沒有 @，所以不可能是某個帳號的用戶名或 Email
        /// </summary>
        [Test]
        public void TooLongKey_IsNotValidUserNameOrEmail()
        {
            Assert.Multiple(() =>
            {
                Assert.That(LengthLimitedLookupNormalizer.TooLongKey.All(c => char.IsAsciiLetterOrDigit(c) || "-._@+".Contains(c)), Is.False);
                Assert.That(LengthLimitedLookupNormalizer.TooLongKey, Does.Not.Contain("@"));
            });
        }

        [Test]
        public async Task FindByNameAsync_WithRegisteredNormalizer_FindsOnlyNamesWithinLimit()
        {
            using var database = new SqliteTestDatabase();
            await using var context = database.CreateContext();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(context);
            // 和 Program.cs 相同的順序：在 Identity 之後註冊才會取代預設
            services.AddIdentityCore<InvolverUser>().AddEntityFrameworkStores<ApplicationDbContext>();
            services.AddScoped<ILookupNormalizer, LengthLimitedLookupNormalizer>();
            await using var provider = services.BuildServiceProvider();
            var userManager = provider.GetRequiredService<UserManager<InvolverUser>>();
            var created = await userManager.CreateAsync(new InvolverUser { UserName = "Alice", Email = "Alice@example.com" });
            // 沒有 Email 的帳號
            await userManager.CreateAsync(new InvolverUser { UserName = "NoEmail" });
            var padding = new string(' ', Parameters.AccountLookupMaxLength);

            Assert.Multiple(async () =>
            {
                Assert.That(created.Succeeded, Is.True);
                Assert.That((await userManager.FindByNameAsync("aLICE"))?.UserName, Is.EqualTo("Alice"));
                Assert.That((await userManager.FindByEmailAsync("ALICE@example.com"))?.UserName, Is.EqualTo("Alice"));
                Assert.That(await userManager.FindByNameAsync("Alice" + padding), Is.Null);
                Assert.That(await userManager.FindByEmailAsync("Alice@example.com" + padding), Is.Null);
            });
        }
    }
}
