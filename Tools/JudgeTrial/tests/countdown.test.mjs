// 倒數計時共用程式（Involver/wwwroot/js/countdown.js）的測試。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { describe, test } from 'node:test';

import {
  createCountdownTimer,
  getCountdownEnd,
  getCountdownText
} from '../../../Involver/wwwroot/js/countdown.js';

const NOW = 1_000_000;

describe('getCountdownText', () => {
  const cases = [
    [572_000, '9分 32秒'],
    [59_000, '59秒'],
    [60_000, '1分 0秒'],
    [3_600_000, '1時 0分 0秒'],
    [86_700_000, '1天 0時 5分 0秒']
  ];

  cases.forEach(([remaining, expected]) => {
    test(`getCountdownText_With${remaining}Milliseconds_Returns${expected}`, () => {
      assert.equal(getCountdownText(getCountdownEnd(remaining, NOW), NOW), expected);
    });
  });

  test('getCountdownText_WithLessThanOneSecond_RoundsUpToOneSecond', () => {
    assert.equal(getCountdownText(NOW + 1, NOW), '1秒');
  });

  test('getCountdownText_AfterEnd_ReturnsZero', () => {
    assert.equal(getCountdownText(NOW - 5000, NOW), '0秒');
  });
});

describe('createCountdownTimer', () => {
  test('start_CalledTwice_TicksOncePerSecond', (t) => {
    t.mock.timers.enable({ apis: ['setInterval'] });
    let ticks = 0;
    const timer = createCountdownTimer(() => { ticks++; });

    timer.start();
    timer.start();
    t.mock.timers.tick(3000);

    assert.equal(ticks, 3);
  });

  test('stop_AfterStart_StopsTickingAndCanRestart', (t) => {
    t.mock.timers.enable({ apis: ['setInterval'] });
    let ticks = 0;
    const timer = createCountdownTimer(() => { ticks++; });

    timer.start();
    timer.stop();
    t.mock.timers.tick(3000);
    assert.equal(ticks, 0);

    timer.start();
    t.mock.timers.tick(1000);
    assert.equal(ticks, 1);
  });
});
