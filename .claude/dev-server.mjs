// 啟動 Involver 的 dev server（dotnet watch），port 不寫死，讓多個 worktree／session 可以同時跑。
//
// 用法（在儲存庫根目錄或任何 worktree 的根目錄執行）：
//   node .claude/dev-server.mjs            自動找空的 port（從 5000 往上找）
//   PORT=5123 node .claude/dev-server.mjs  指定 port
//
// - Claude Code 桌面版的 preview_start（.claude/launch.json 的 involver，autoPort: true）會把分到的 port 放在 PORT 環境變數。
// - 只開 HTTP（http://localhost:<port>），不開 HTTPS：每個 worktree 只要一個 port，也不會被 UseHttpsRedirection 轉到別的 port。
// - 用 --no-launch-profile，自己設定 ASPNETCORE_ENVIRONMENT 與 ASPNETCORE_URLS，不讀 launchSettings.json 寫死的 5000／5001。
// - dotnet watch 的命令列帶有這個 worktree 的完整 csproj 路徑，.claude/hooks/check-dev-server.mjs 用它分辨是哪個 worktree 的 server。
// - 結束這個行程（Ctrl+C、preview_stop）時，會連同 dotnet watch 與網站行程一起結束。

import { execFileSync, spawn } from 'node:child_process';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const FIRST_PORT = 5000;
const LAST_PORT = 5999;
const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const PROJECT = path.join(ROOT, 'Involver', 'Involver.csproj');

/**
 * 檢查 port 是否可以在 localhost 監聽（IPv4 與 IPv6 都要空著，Kestrel 的 localhost 兩個都會綁）
 * @param {number} port - 要檢查的 port
 * @returns {Promise<boolean>} 可以使用時為 true
 */
const isPortFreeAsync = async (port) => {
  const tryListenAsync = (host) => new Promise((resolve) => {
    const server = net.createServer();
    server.once('error', (error) => resolve(error.code === 'EADDRNOTAVAIL' || error.code === 'EAFNOSUPPORT'));
    server.once('listening', () => server.close(() => resolve(true)));
    server.listen(port, host);
  });

  return await tryListenAsync('127.0.0.1') && await tryListenAsync('::1');
};

/**
 * 決定要用的 port：有 PORT 環境變數就用它，否則從 FIRST_PORT 往上找空的
 * @returns {Promise<number>} port
 */
const resolvePortAsync = async () => {
  const fromEnv = Number.parseInt(process.env.PORT ?? '', 10);
  if (Number.isInteger(fromEnv) && fromEnv > 0) {
    return fromEnv;
  }

  for (let port = FIRST_PORT; port <= LAST_PORT; port++) {
    if (await isPortFreeAsync(port)) {
      return port;
    }
  }

  throw new Error(`${FIRST_PORT}～${LAST_PORT} 都被占用了`);
};

/**
 * 結束子行程與它底下的所有行程（dotnet watch 會再啟動網站行程）
 * @param {import('node:child_process').ChildProcess} child - dotnet watch 行程
 */
const killTree = (child) => {
  if (child.exitCode !== null || !child.pid) {
    return;
  }

  try {
    if (process.platform === 'win32') {
      execFileSync('taskkill', ['/PID', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
    } else {
      process.kill(-child.pid, 'SIGTERM');
    }
  } catch {
    // 已經結束了
  }
};

const port = await resolvePortAsync();
const url = `http://localhost:${port}`;
console.log(`[dev-server] ${url}（${ROOT}）`);

const child = spawn('dotnet', [
  'watch',
  '--non-interactive',
  '--project', PROJECT,
  '--no-launch-profile',
], {
  cwd: ROOT,
  detached: process.platform !== 'win32',
  env: {
    ...process.env,
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: url,
    DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER: '1',
  },
  stdio: 'inherit',
});

child.on('exit', (code) => process.exit(code ?? 0));
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP', 'SIGBREAK']) {
  process.on(signal, () => {
    killTree(child);
    process.exit(0);
  });
}

process.on('exit', () => killTree(child));
