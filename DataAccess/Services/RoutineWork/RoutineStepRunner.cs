namespace DataAccess.Services.RoutineWork
{
    /// <summary>
    /// 依序執行排程的步驟。一步失敗只記錄，其餘照做；全部做完後由 <see cref="ThrowIfFailed"/> 讓整次執行標記為失敗。
    /// </summary>
    /// <param name="functionName">排程名稱，寫在最後的例外訊息裡</param>
    /// <param name="onFailedAsync">步驟失敗時的處理（記錄錯誤與重要事件）</param>
    public sealed class RoutineStepRunner(string functionName, Func<string, Exception, Task> onFailedAsync)
    {
        private readonly List<string> _failedSteps = [];

        /// <summary>
        /// 失敗與略過的步驟
        /// </summary>
        public IReadOnlyList<string> FailedSteps => _failedSteps;

        /// <summary>
        /// 執行一個步驟，失敗時不丟例外
        /// </summary>
        /// <param name="stepName">步驟名稱</param>
        /// <param name="step">步驟內容</param>
        /// <param name="cancellationToken">取消權杖，會傳給步驟</param>
        /// <returns>成功時為 true</returns>
        public async Task<bool> RunAsync(string stepName, Func<CancellationToken, Task> step, CancellationToken cancellationToken = default)
        {
            try
            {
                await step(cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                _failedSteps.Add(stepName);
                await onFailedAsync(stepName, ex);
                return false;
            }
        }

        /// <summary>
        /// 前面的步驟失敗，所以這一步不能做。也算失敗，讓錯誤訊息看得到少做了什麼
        /// </summary>
        /// <param name="stepName">步驟名稱</param>
        public void Skip(string stepName) => _failedSteps.Add($"{stepName} (skipped)");

        /// <summary>
        /// 有步驟失敗時丟出例外，這次執行在 Azure 上才會標記為失敗
        /// </summary>
        public void ThrowIfFailed()
        {
            if (_failedSteps.Count > 0)
            {
                throw new InvalidOperationException($"{functionName} failed steps: {string.Join(", ", _failedSteps)}");
            }
        }
    }
}
