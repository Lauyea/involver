// 讓 judgetrial.cs 用網站的對戰模擬引擎（Involver/wwwroot/js/tools/judge-engine.js），和瀏覽器跑的是同一份。
// 一行一個 JSON：先從 stdin 讀一個指令，結果寫到 stdout。
//   { "mode": "simulate", "requests": [...] }          → { "type": "done", "results": [...] }
//   { "mode": "play", "request": {...}, "simulated": {...} }
//       每則留言要擲骰時 → { "type": "roll", "text": "..." }，等 stdin 回 { "text": "擲完骰的文字" }
//       打完            → { "type": "done", "result": {...} }
//   輸入不合法          → { "type": "error", "message": "..." }

import { createInterface } from 'node:readline';

const engine = await import(new URL('../../Involver/wwwroot/js/tools/judge-engine.js', import.meta.url));
const reader = createInterface({ input: process.stdin, crlfDelay: Infinity });
const lines = reader[Symbol.asyncIterator]();

/**
 * 讀下一行 JSON
 * @returns {Promise<Object>} 內容
 */
const readAsync = async () => {
  const { value, done } = await lines.next();
  if (done) {
    throw new Error('stdin closed');
  }

  return JSON.parse(value);
};

/**
 * 寫一行 JSON
 * @param {Object} message - 內容
 */
const send = (message) => {
  process.stdout.write(`${JSON.stringify(message)}\n`);
};

try {
  const command = await readAsync();
  if (command.mode === 'simulate') {
    send({ type: 'done', results: command.requests.map((request) => engine.simulateBattle(request)) });
  } else if (command.mode === 'play') {
    const result = await engine.playBattleAsync(command.request, command.simulated, async (text) => {
      send({ type: 'roll', text });
      return (await readAsync()).text;
    });
    send({ type: 'done', result });
  } else {
    send({ type: 'error', message: `unknown mode: ${command.mode}` });
  }
} catch (error) {
  send({ type: 'error', message: error instanceof engine.JudgeError ? error.message : String(error?.stack ?? error) });
  process.exitCode = 1;
} finally {
  reader.close();
}
