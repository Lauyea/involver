using Involver.Helpers;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="ImportMapHelper"/> 的測試
/// </summary>
[TestFixture]
public class ImportMapHelperTests
{
    /// <summary>
    /// 測試用的檔案版本提供者：在路徑後面加上 ?v=test
    /// </summary>
    private IFileVersionProvider _fileVersionProvider = null!;

    /// <summary>
    /// 建立測試用的檔案版本提供者
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _fileVersionProvider = Substitute.For<IFileVersionProvider>();
        _fileVersionProvider
            .AddFileVersionToPath(Arg.Any<PathString>(), Arg.Any<string>())
            .Returns(call => $"{call.ArgAt<PathString>(0)}{call.ArgAt<string>(1)}?v=test");
    }

    [Test]
    public void Create_WithFingerprintedAsset_UsesFingerprintedUrl()
    {
        // Arrange：MapStaticAssets 的清單裡，Vue 有指紋網址（label 是原本的路徑）
        var assets = new ResourceAssetCollection(
        [
            new ResourceAsset(
                "lib/vue/vue.esm-browser.prod.min.abc123.js",
                [new ResourceAssetProperty("label", "lib/vue/vue.esm-browser.prod.min.js")]),
        ]);

        // Act
        var importMap = ImportMapHelper.Create(assets, _fileVersionProvider, PathString.Empty);

        // Assert
        Assert.That(importMap.Imports!["vue"], Is.EqualTo("/lib/vue/vue.esm-browser.prod.min.abc123.js"));
    }

    [Test]
    public void Create_WithPathBase_PrefixesFingerprintedUrl()
    {
        // Arrange
        var assets = new ResourceAssetCollection(
        [
            new ResourceAsset(
                "js/api-client.xyz789.js",
                [new ResourceAssetProperty("label", "js/api-client.js")]),
        ]);

        // Act
        var importMap = ImportMapHelper.Create(assets, _fileVersionProvider, new PathString("/app"));

        // Assert
        Assert.That(importMap.Imports!["/js/api-client.js"], Is.EqualTo("/app/js/api-client.xyz789.js"));
    }

    [Test]
    public void Create_WhenAssetNotInCollection_FallsBackToFileVersion()
    {
        // Arrange：清單裡沒有 Chart.js
        var assets = new ResourceAssetCollection([]);

        // Act
        var importMap = ImportMapHelper.Create(assets, _fileVersionProvider, PathString.Empty);

        // Assert
        Assert.That(importMap.Imports!["chart.js"], Is.EqualTo("/lib/chart.js/dist/chart.js?v=test"));
    }

    [Test]
    public void Create_WhenAssetsIsNull_FallsBackToFileVersion()
    {
        // Act：頁面端點沒有 WithStaticAssets 的 metadata
        var importMap = ImportMapHelper.Create((ResourceAssetCollection?)null, _fileVersionProvider, PathString.Empty);

        // Assert
        Assert.That(importMap.Imports!["vue"], Is.EqualTo("/lib/vue/vue.esm-browser.prod.min.js?v=test"));
    }
}
