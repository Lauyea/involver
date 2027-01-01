using System;
using System.IO;
using System.Linq;
using System.Text.Json;

using NUnit.Framework;

namespace InvolverTest.Infrastructure;

/// <summary>
/// 檢查 libman.json 的字型放在名稱帶版本的資料夾
/// </summary>
[TestFixture]
public class LibManFontTests
{
    /// <summary>
    /// 字型的網址沒有指紋，卻快取一年（Involver.csproj 的 StaticWebAssetContentTypeMapping）。
    /// 升級時資料夾沒有跟著換名稱，讀者會一直用到舊字型
    /// </summary>
    [Test]
    public void Destination_LibraryWithFonts_ContainsVersion()
    {
        var root = FindRepositoryRoot();
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "Involver", "libman.json")));
        var fontFolders = manifest.RootElement.GetProperty("libraries").EnumerateArray()
            .Where(l => l.GetProperty("files").EnumerateArray().Any(f => f.GetString()!.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase)))
            .Select(l => (Library: l.GetProperty("library").GetString()!, Destination: l.GetProperty("destination").GetString()!))
            .ToList();

        Assert.That(fontFolders, Is.Not.Empty, "libman.json 裡找不到 .woff2 字型");
        Assert.Multiple(() =>
        {
            foreach (var (library, destination) in fontFolders)
            {
                var version = library[(library.LastIndexOf('@') + 1)..];
                Assert.That(destination, Does.EndWith($"/{version}/"), $"{library} 的 destination 要以版本結尾");
            }

            // 不經過 LibMan 直接放進 wwwroot 的字型也會快取一年，所以一律要在上面的資料夾裡
            var wwwroot = Path.Combine(root, "Involver", "wwwroot");
            foreach (var file in Directory.EnumerateFiles(wwwroot, "*.woff2", SearchOption.AllDirectories))
            {
                var path = Path.GetRelativePath(Path.Combine(root, "Involver"), file).Replace('\\', '/');
                Assert.That(fontFolders.Any(f => path.StartsWith(f.Destination, StringComparison.Ordinal)), Is.True,
                    $"{path} 不在名稱帶版本的資料夾裡");
            }
        });
    }

    /// <summary>
    /// 從測試的執行目錄往上找到儲存庫根目錄（有 Involver.sln 的資料夾）
    /// </summary>
    /// <returns>儲存庫根目錄</returns>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Involver.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("找不到 Involver.sln");
    }
}
