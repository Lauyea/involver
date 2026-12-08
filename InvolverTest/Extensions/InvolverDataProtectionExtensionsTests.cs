using System;
using System.Collections.Generic;

using Azure.Identity;

using DataAccess.Data;

using Involver.Extensions;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using NUnit.Framework;

namespace InvolverTest.Extensions
{
    /// <summary>
    /// Data Protection 金鑰存在資料庫，有設定 Key Vault 網址時再加密
    /// </summary>
    [TestFixture]
    public class InvolverDataProtectionExtensionsTests
    {
        private const string KeyUri = "https://involverkeys.vault.azure.net/keys/dataprotection";

        [Test]
        public void AddInvolverDataProtection_WithoutKeyVaultUri_PersistsToDatabaseWithoutEncryption()
        {
            var options = BuildOptions(keyUri: null);

            Assert.Multiple(() =>
            {
                Assert.That(options.XmlRepository, Is.InstanceOf<EntityFrameworkCoreXmlRepository<ApplicationDbContext>>());
                Assert.That(options.XmlEncryptor, Is.Null);
            });
        }

        [Test]
        public void AddInvolverDataProtection_WithKeyVaultUri_EncryptsKeysWithKeyVault()
        {
            var options = BuildOptions(KeyUri);

            Assert.Multiple(() =>
            {
                Assert.That(options.XmlRepository, Is.InstanceOf<EntityFrameworkCoreXmlRepository<ApplicationDbContext>>());
                Assert.That(options.XmlEncryptor?.GetType().FullName, Does.Contain("AzureKeyVault"));
            });
        }

        [TestCase("dataprotection")]
        [TestCase("http://involverkeys.vault.azure.net/keys/dataprotection")]
        public void AddInvolverDataProtection_InvalidKeyVaultUri_ThrowsInvalidOperationException(string keyUri)
        {
            Assert.Throws<InvalidOperationException>(() => BuildOptions(keyUri));
        }

        [Test]
        public void AddInvolverDataProtection_AnyConfiguration_UsesFixedApplicationName()
        {
            var services = new ServiceCollection();
            services.AddInvolverDataProtection(Configuration(keyUri: null));

            using var provider = services.BuildServiceProvider();
            var options = provider.GetRequiredService<IOptions<DataProtectionOptions>>();

            Assert.That(options.Value.ApplicationDiscriminator, Is.EqualTo(InvolverDataProtectionExtensions.ApplicationName));
        }

        /// <summary>
        /// 註冊 Data Protection 並取得金鑰管理設定（不會連線到資料庫或 Key Vault）
        /// </summary>
        /// <param name="keyUri">Key Vault Key 的網址；null 表示沒有設定</param>
        /// <returns>金鑰管理設定</returns>
        private static KeyManagementOptions BuildOptions(string? keyUri)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddInvolverDataProtection(Configuration(keyUri), new DefaultAzureCredential());

            using var provider = services.BuildServiceProvider();
            return provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        }

        /// <summary>
        /// 只有 Key Vault 網址的設定
        /// </summary>
        /// <param name="keyUri">Key Vault Key 的網址；null 表示沒有設定</param>
        /// <returns>設定</returns>
        private static IConfiguration Configuration(string? keyUri) =>
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [InvolverDataProtectionExtensions.KeyVaultKeyUriSetting] = keyUri,
                })
                .Build();
    }
}
