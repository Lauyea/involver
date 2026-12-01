using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 排程（InvolverRoutineWork）的函式簽章。isolated worker 不支援把 ILogger 當成函式參數，
    /// 傳進來會是 null，第一次寫 Log 就丟出 ArgumentNullException，整個排程只執行到第一步（Issue #259 發現）。
    /// 測試專案沒有參考 Functions 專案，所以直接檢查原始碼。
    /// </summary>
    [TestFixture]
    public class RoutineWorkFunctionSignatureTests
    {
        /// <summary>
        /// [Function] 屬性與下一行的方法簽章。參數裡有 [TimerTrigger("...")] 這種括號，所以取整行而不是比對括號
        /// </summary>
        private static readonly Regex FunctionDeclaration = new(
            @"\[Function\(""(?<name>[^""]+)""\)\]\s*public\s+(?<parameters>[^\r\n]*)",
            RegexOptions.Compiled);

        [Test]
        public void FunctionMethods_DoNotTakeILoggerParameter()
        {
            var directory = Path.Combine(FindRepositoryRoot(), "InvolverRoutineWork");
            var functions = Directory.GetFiles(directory, "*.cs", SearchOption.TopDirectoryOnly)
                .SelectMany(file => FunctionDeclaration.Matches(File.ReadAllText(file)))
                .Select(match => (Name: match.Groups["name"].Value, Parameters: match.Groups["parameters"].Value))
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(functions, Is.Not.Empty, "找不到任何 [Function] 方法，請確認正規表示式還對得上");
                foreach (var function in functions)
                {
                    Assert.That(function.Parameters, Does.Not.Match(@"\bILogger\b"),
                        $"{function.Name} 不能有 ILogger 參數，請改用建構函式注入 ILogger<T>");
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
}
