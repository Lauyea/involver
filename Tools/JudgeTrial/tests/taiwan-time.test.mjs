// 台灣時間（Involver/wwwroot/js/taiwan-time.js）與投票範本期限的測試。時區用另一個行程的 TZ 切換。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { describe, test } from 'node:test';

const SCRIPT = `
  import { toTaiwanInputValue } from '../../Involver/wwwroot/js/taiwan-time.js';
  import { getTemplateDeadline } from '../../Involver/wwwroot/js/components/voting-templates.js';
  const now = new Date('2026-12-31T20:05:30Z');
  console.log(toTaiwanInputValue(now), getTemplateDeadline(now));
`;

describe('toTaiwanInputValue', () => {
  for (const timeZone of ['Asia/Taipei', 'Asia/Tokyo', 'America/New_York']) {
    test(`toTaiwanInputValue_In${timeZone}_ReturnsTaiwanTime`, () => {
      const { stdout, stderr } = spawnSync(process.execPath, ['--input-type=module', '-e', SCRIPT], {
        encoding: 'utf8',
        cwd: new URL('..', import.meta.url),
        env: { ...process.env, TZ: timeZone }
      });

      assert.equal(stdout.trim(), '2027-01-01T04:05 2027-01-04T04:05', stderr);
    });
  }
});