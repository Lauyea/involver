// Stop hook：Claude 要結束這一輪時，如果這個 session 的 worktree 用 .claude/dev-server.mjs 啟動的 dev server 還在跑，
// 就擋下一次，提醒先用 preview_stop 停掉、關閉瀏覽器分頁（AGENTS.md「驗證完要釋放資源」；dotnet build-server shutdown 等工作都做完才執行）。
// dev-server.mjs 會把 worktree 的完整 csproj 路徑放進 dotnet watch 的命令列，這裡只認這個 session 所在 worktree 的路徑，
// 所以其他 worktree／session 的 server 與使用者自己在 Visual Studio 跑的網站都不會被當成要關掉的對象。
// stop_hook_active 為 true（已經被擋過一次）時一律放行，避免無限迴圈。

import { execFileSync } from 'node:child_process';
import path from 'node:path';

/**
 * 讀取 stdin 的 hook 輸入
 * @returns {Promise<Object>} hook 輸入的 JSON
 */
const readInputAsync = async () => {
  const chunks = [];
  for await (const chunk of process.stdin) {
    chunks.push(chunk);
  }

  return JSON.parse(Buffer.concat(chunks).toString('utf8') || '{}');
};

/**
 * 找出 session 所在的 git 工作目錄根目錄（主儲存庫或 worktree）
 * @param {string} cwd - session 的目前目錄
 * @returns {string} 根目錄的完整路徑
 */
const findWorktreeRoot = (cwd) => {
  try {
    const output = execFileSync('git', ['rev-parse', '--show-toplevel'], { cwd, encoding: 'utf8', timeout: 5000 });
    return path.resolve(output.trim());
  } catch {
    return path.resolve(cwd);
  }
};

/**
 * 是否有這個 worktree 的 dotnet watch 行程
 * @param {string} projectPath - 這個 worktree 的 Involver.csproj 完整路徑
 * @returns {boolean} 找到時為 true
 */
const hasDevServer = (projectPath) => {
  try {
    const output = execFileSync('powershell', [
      '-NoProfile',
      '-Command',
      "Get-CimInstance Win32_Process -Filter \"Name='dotnet.exe'\" | Select-Object -ExpandProperty CommandLine",
    ], { encoding: 'utf8', timeout: 5000 });
    const needle = projectPath.toLowerCase();
    return output.split(/\r?\n/).some((line) => line.toLowerCase().includes(needle));
  } catch {
    return false;
  }
};

const input = await readInputAsync();
if (input?.stop_hook_active || process.platform !== 'win32') {
  process.exit(0);
}

const root = findWorktreeRoot(input?.cwd || process.cwd());
if (hasDevServer(path.join(root, 'Involver', 'Involver.csproj'))) {
  process.stdout.write(JSON.stringify({
    decision: 'block',
    reason: `這個 worktree（${root}）用 .claude/dev-server.mjs 啟動的 dev server 還在執行。驗證已完成的話，請用 preview_stop 停掉它、關閉 Browser pane 的分頁（這個 session 的工作都做完、不會再 build 時，再執行 dotnet build-server shutdown）；如果使用者要求保留，就直接結束。其他 worktree 的 server 不要停。`,
  }));
}
