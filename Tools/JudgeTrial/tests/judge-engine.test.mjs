// 判定助手對戰模擬引擎（Involver/wwwroot/js/tools/judge-engine.js）的測試。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { describe, test } from 'node:test';

import {
  JudgeError,
  MAX_EXPRESSION_LENGTH,
  MAX_INPUT_LENGTH,
  buildTableCommentText,
  calculateOpposed,
  createRandom,
  escapeHtml,
  formulaText,
  getDistribution,
  parseExpression,
  playBattleAsync,
  probabilityAtMost,
  resolveFace,
  simulateBattle,
  toCommentRoll
} from '../../../Involver/wwwroot/js/tools/judge-engine.js';

/** 引擎的網址，給另外啟動的 node 行程匯入 */
const ENGINE_URL = new URL('../../../Involver/wwwroot/js/tools/judge-engine.js', import.meta.url).href;

/** 另外啟動 node 解析一批算式的時間上限（毫秒）。實際遠低於這個值，只用來分辨「立刻有結果」和「一直算不完」 */
const TIME_LIMIT_MS = 5000;

/**
 * 重複一段文字並截到指定長度
 * @param {string} unit - 要重複的文字
 * @param {number} length - 長度
 * @returns {string} 結果
 */
const repeatTo = (unit, length) => unit.repeat(Math.ceil(length / unit.length)).slice(0, length);

/**
 * 在另一個 node 行程解析一批算式，回傳每一個是否合法。
 * 解析變慢時呼叫的測試會失敗，而不是讓整個測試流程停住
 * @param {string} inputsSource - 產生算式陣列的 JavaScript 運算式，在另一個行程執行
 * @param {string} slowMessage - 超過時間上限時的說明
 * @returns {boolean[]} 每個算式是否合法
 */
const getValidityInChildProcess = (inputsSource, slowMessage) => {
  const script = `
    import { JudgeError, parseExpression } from ${JSON.stringify(ENGINE_URL)};
    const isValid = (input) => {
      try {
        parseExpression(input);
        return true;
      } catch (error) {
        if (error instanceof JudgeError) {
          return false;
        }

        throw error;
      }
    };
    console.log(JSON.stringify((${inputsSource}).map(isValid)));`;
  const child = spawnSync(process.execPath, ['--input-type=module', '--eval', script], { encoding: 'utf8', timeout: TIME_LIMIT_MS });

  assert.equal(child.status, 0, `解析超過 ${TIME_LIMIT_MS / 1000} 秒或執行失敗：${slowMessage}。${child.stderr ?? ''}`);
  return JSON.parse(child.stdout);
};

/**
 * 建立對戰設定
 * @param {Object} [overrides] - 要覆寫的欄位
 * @returns {Object} 對戰設定
 */
const createRequest = (overrides = {}) => ({
  combatants: [
    { name: '甲', hp: 10, combat: '2D6', damage: '1D6', skills: [] },
    { name: '乙', hp: 10, combat: '2D6', damage: '1D6', skills: [] }
  ],
  table: { sides: 10, evadeFaces: 1, criticalFaces: 1 },
  maxRounds: 30,
  iterations: 2000,
  seed: 42,
  ...overrides
});

describe('parseExpression', () => {
  test('parseExpression_WithFullWidthAndSpaces_Normalizes', () => {
    const expression = parseExpression('２ｄ６ ＋ ３');
    assert.equal(expression.text, '2D6+3');
  });

  test('parseExpression_WithPercentMultiplier_ParsesMultiplier', () => {
    const expression = parseExpression('2D6+1×150%');
    assert.equal(expression.multiplier, 1.5);
    assert.equal(expression.text, '2D6+1×1.5');
  });

  test('parseExpression_WhenTooManyDice_ThrowsJudgeError', () => {
    assert.throws(() => parseExpression('60D6+50D6', '傷害'), (error) => error instanceof JudgeError && error.message.startsWith('傷害：'));
  });

  test('parseExpression_WhenGarbage_ThrowsJudgeError', () => {
    assert.throws(() => parseExpression('2D6+abc'), JudgeError);
    assert.throws(() => parseExpression(''), JudgeError);
  });

  // 以下的測試和伺服器的 InvolverTest/Services/DiceExpressionTests.cs 用同一批算式，兩邊的格式規則要相同
  test('parseExpression_WithWellFormedTerms_ReturnsNormalizedText', () => {
    const cases = [
      ['D6', '1D6'],
      ['+D6', '1D6'],
      ['-D6', '-1D6'],
      ['+5', '5'],
      ['-5+2D6', '-5+2D6'],
      ['007', '7'],
      ['12D6', '12D6'],
      ['2D6-D4+10', '2D6-1D4+10'],
      ['100D2', '100D2'],
      ['100000', '100000'],
      ['1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2', '1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2']
    ];
    for (const [input, expected] of cases) {
      assert.equal(parseExpression(input).text, expected, input);
    }
  });

  test('parseExpression_WhenDiceFollowPreviousTermWithoutSign_AddsThem', () => {
    // 骰子可以直接接在前一項後面，不寫正負號時當成相加
    assert.equal(parseExpression('2D6D8').text, '2D6+1D8');
    assert.equal(parseExpression('D6D6').text, '1D6+1D6');
    assert.equal(parseExpression('3D4D6D8').text, '3D4+1D6+1D8');
  });

  test('parseExpression_WithMalformedTerms_ThrowsJudgeError', () => {
    const inputs = ['+', '-', 'D', '2D+3', 'DD6', '2DD6', '++1', '+-1', '1+', '2D6+', '2D6+a', 'a2D6', '2D6!', '1.5', '2D6+(3)'];
    for (const input of inputs) {
      assert.throws(() => parseExpression(input), JudgeError, input);
    }
  });

  test('parseExpression_WithDigitsFromOtherScripts_ThrowsJudgeError', () => {
    // 數字只接受 0 到 9；全形數字會先轉成半形，其他文字的數字不接受
    for (const input of ['\u0663', '2D\u0666', '\u0662D6+3']) {
      assert.throws(() => parseExpression(input), JudgeError, input);
    }
  });

  test('parseExpression_WithMaxLengthInput_FinishesWithinTimeLimit', () => {
    // 長度剛好是上限的算式：合法的、最後一個字才不合法的，以及各種項目排法
    const max = MAX_EXPRESSION_LENGTH;
    const cases = [
      [repeatTo('+00001', max), true],
      ['1'.repeat(max), false],
      [`${'1'.repeat(max - 1)}!`, false],
      [`D${'1'.repeat(max - 2)}!`, false],
      [`${repeatTo('+1', max - 1)}!`, false],
      [`${repeatTo('D1', max - 1)}!`, false],
      [`${repeatTo('-1D1', max - 1)}!`, false]
    ];
    for (const [input] of cases) {
      assert.equal(input.length, max);
    }

    const validity = getValidityInChildProcess(JSON.stringify(cases.map(([input]) => input)), '格式檢查的時間必須和長度成正比');
    assert.deepEqual(validity, cases.map(([, expected]) => expected));
  });

  test('parseExpression_WithSpacesAndWideCharacters_ReturnsNormalizedText', () => {
    // 原始輸入在長度上限以內時，空白與全形字元照常整理；數學用的粗體數字一個字佔兩個長度
    assert.equal(parseExpression('２Ｄ６　＋　３').text, '2D6+3');
    assert.equal(parseExpression('\u{1D7D0}D\u{1D7D4}+\u{1D7D1}').text, '2D6+3');
    assert.equal(parseExpression(' 2 D 6 + 3 ').text, '2D6+3');
  });

  test('parseExpression_WithInputAtMaxInputLength_ReturnsNormalizedText', () => {
    // 原始長度剛好是上限、整理後合法的算式
    const max = MAX_INPUT_LENGTH;
    const cases = [
      ['2D6+3'.padEnd(max), '2D6+3'],
      ['2D6+3'.padStart(max, '　'), '2D6+3'],
      [`${[...repeatTo('+00001', MAX_EXPRESSION_LENGTH)].join('   ')}   `, '1+1+1+1+1+1+1+1+1+1']
    ];
    for (const [input, expected] of cases) {
      assert.equal(input.length, max);
      assert.equal(parseExpression(input).text, expected);
    }
  });

  test('parseExpression_WithInputOverMaxInputLength_ThrowsJudgeError', () => {
    // 原始長度超過上限的輸入：不論整理後是什麼，都當成太長
    const max = MAX_INPUT_LENGTH;
    const isTooLong = (error) => error instanceof JudgeError && error.message.includes(`最長 ${MAX_EXPRESSION_LENGTH} 個字`);
    for (const input of ['2D6+3'.padEnd(max + 1), '1'.repeat(max + 1), repeatTo('2D6+', max * 2)]) {
      assert.ok(input.length > max);
      assert.throws(() => parseExpression(input), isTooLong);
    }
  });

  test('parseExpression_WithVeryLongInput_FinishesWithinTimeLimit', () => {
    // 遠超過長度上限的輸入，各種字元都有；在另一個行程裡產生，命令列才不會太長
    const inputsSource = `[
      '2D6+'.repeat(50000),
      '\\uFF12\\uFF24\\uFF16\\uFF0B'.repeat(50000),
      ' '.repeat(200000) + '2D6',
      '2D6' + '\\u0301'.repeat(100000) + '\\u0316'.repeat(100000)
    ]`;
    const validity = getValidityInChildProcess(inputsSource, '超過長度上限的輸入要立刻有結果');
    assert.deepEqual(validity, [false, false, false, false]);
  });
});

describe('getDistribution', () => {
  test('getDistribution_For2D6_MatchesKnownProbabilities', () => {
    const distribution = getDistribution(parseExpression('2D6'));
    assert.equal(distribution.min, 2);
    assert.equal(distribution.max, 12);
    assert.ok(Math.abs(distribution.mean - 7) < 1e-9);
    assert.ok(Math.abs(probabilityAtMost(distribution, 7) - (21 / 36)) < 1e-9);
  });

  test('getDistribution_WithSubtractedDie_ShiftsRange', () => {
    const distribution = getDistribution(parseExpression('10-1D4'));
    assert.equal(distribution.min, 6);
    assert.equal(distribution.max, 9);
  });

  test('getDistribution_WithMultiplier_FloorsValues', () => {
    const distribution = getDistribution(parseExpression('1D3×1.5'));
    assert.deepEqual(distribution.values, [1, 3, 4]);
  });

  test('calculateOpposed_WithEqualDice_IsSymmetric', () => {
    const d = getDistribution(parseExpression('2D6'));
    const opposed = calculateOpposed(d, d);
    assert.ok(Math.abs(opposed.winProbability - opposed.loseProbability) < 1e-9);
    assert.ok(Math.abs(opposed.winProbability + opposed.tieProbability + opposed.loseProbability - 1) < 1e-9);
  });
});

describe('留言格式', () => {
  test('toCommentRoll_WithSingleDie_HasNoParentheses', () => {
    assert.equal(toCommentRoll(parseExpression('1D6')).text, 'Dice01D06');
  });

  test('toCommentRoll_WithConstant_WrapsDiceInParentheses', () => {
    assert.equal(toCommentRoll(parseExpression('190+10D10')).text, '190 + (Dice10D10)');
  });

  test('toCommentRoll_WhenOver99_IsNotSupported', () => {
    assert.equal(toCommentRoll(parseExpression('1D100')).supported, false);
  });

  test('formulaText_WithMultiplier_WrapsBody', () => {
    assert.equal(formulaText(parseExpression('2D6+1×2')), '(2D6 + 1) ×2');
  });

  test('buildTableCommentText_WithCriticalRow_UsesSiteDice', () => {
    const text = buildTableCommentText('結果', 10, [
      { from: 1, to: 9, label: '成功', isCritical: false },
      { from: 10, to: 10, label: '', isCritical: true }
    ]);
    assert.equal(text, '結果：【Dice01D10】\n1–9. 成功\n10. 【Dice01D02】（1. 大成功　2. 大失敗）');
  });
});

describe('resolveFace', () => {
  const table = { sides: 10, evadeFaces: 1, criticalFaces: 1, criticalSuccessCounters: true, criticalFailDoubles: true };

  test('resolveFace_OnEvadeFace_Evades', () => {
    assert.equal(resolveFace(table, 1, false, 1, 0).kind, 'evade');
  });

  test('resolveFace_OnEvadeFaceInDoubledTable_TakesDamage', () => {
    assert.equal(resolveFace(table, 1, false, 2, 1).kind, 'damage');
  });

  test('resolveFace_OnCriticalSuccess_Counters', () => {
    assert.equal(resolveFace(table, 10, true, 1, 0).kind, 'counter');
  });

  test('resolveFace_OnCriticalFail_DoublesDamage', () => {
    const outcome = resolveFace(table, 10, false, 1, 0);
    assert.equal(outcome.kind, 'double');
    assert.equal(outcome.multiplier, 2);
  });

  test('resolveFace_OnCriticalSuccessInDoubledTable_HalvesDamage', () => {
    const outcome = resolveFace(table, 10, true, 4, 1);
    assert.equal(outcome.kind, 'damage');
    assert.equal(outcome.multiplier, 2);
  });

  test('resolveFace_WhenCriticalRulesOff_TreatsCriticalAsHit', () => {
    const plain = { ...table, criticalSuccessCounters: false, criticalFailDoubles: false };
    assert.equal(resolveFace(plain, 10, true, 1, 0).kind, 'damage');
  });

  test('simulateBattle_WhenCriticalRulesOff_DoesNotMentionCriticals', () => {
    const result = simulateBattle(createRequest({ table: { sides: 6, evadeFaces: 1, criticalFaces: 1, criticalSuccessCounters: false, criticalFailDoubles: false } }));
    const text = JSON.stringify(result);

    assert.doesNotMatch(text, /大成功|大失敗/);
    assert.ok(Math.abs(result.odds.hit - 5 / 6) < 1e-9);
  });

  test('resolveFace_WhenOnlyCounterOff_CriticalSuccessEvades', () => {
    const noCounter = { ...table, criticalSuccessCounters: false };
    assert.equal(resolveFace(noCounter, 10, true, 1, 0).kind, 'evade');
  });
});

describe('simulateBattle', () => {
  test('simulateBattle_WithSameSeed_IsDeterministic', () => {
    const first = simulateBattle(createRequest());
    const second = simulateBattle(createRequest());
    assert.deepEqual(first.combatants, second.combatants);
    assert.deepEqual(first.sampleLog, second.sampleLog);
  });

  test('simulateBattle_WithStrongerSide_StrongerSideWinsMore', () => {
    const request = createRequest();
    request.combatants[0].combat = '2D6+3';
    const result = simulateBattle(request);
    assert.ok(result.combatants[0].winRate > 0.7, `win rate ${result.combatants[0].winRate}`);
    assert.ok(result.combatants[0].plusOneWinRate >= result.combatants[0].winRate);
  });

  test('simulateBattle_WithEqualSides_IsRoughlyEven', () => {
    const result = simulateBattle(createRequest({ iterations: 10000 }));
    assert.ok(Math.abs(result.combatants[0].winRate - result.combatants[1].winRate) < 0.05);
    const total = result.combatants[0].winRate + result.combatants[1].winRate + result.drawRate;
    assert.ok(Math.abs(total - 1) < 1e-9);
  });

  test('simulateBattle_WhenOneHitKills_EndsInFirstDecidedRound', () => {
    const request = createRequest({ table: { sides: 10, evadeFaces: 0, criticalFaces: 0 }, tieRule: 'Reroll' });
    request.combatants.forEach((c) => {
      c.hp = 1;
    });
    const result = simulateBattle(request);
    assert.ok(Math.abs(result.averageRounds - 1) < 1e-9);
    assert.equal(result.drawRate, 0);
  });

  test('simulateBattle_WithCombatPercentSkill_AppliesMultiplier', () => {
    const request = createRequest();
    request.combatants[0].skills = [{ name: '覺醒', startRound: 1, duration: 0, combatPercent: 300 }];
    const result = simulateBattle(request);
    assert.ok(result.combatants[0].winRate > 0.95, `win rate ${result.combatants[0].winRate}`);
    assert.ok(result.sampleLog.some((line) => line.includes('×300%')));
  });

  test('simulateBattle_WithCriticalFaces_LogsCriticals', () => {
    // 一半的面是大成功／大失敗，體力多一點讓試跑的那一場有很多次判定
    const request = createRequest({ table: { sides: 2, evadeFaces: 0, criticalFaces: 1 } });
    request.combatants.forEach((c) => {
      c.hp = 40;
    });
    const result = simulateBattle(request);
    assert.ok(result.averageCriticalsPerBattle > 0);
    assert.ok(result.sampleLog.some((line) => line.includes('大成功') || line.includes('大失敗')));
  });

  test('simulateBattle_WithDamageSkill_BuildsCommentTemplatesWithSiteDice', () => {
    const request = createRequest();
    request.combatants[0] = { name: '騎士', hp: 14, combat: '2D6+1', damage: '1D6+2', skills: [{ name: '誓約之劍', startRound: 3, duration: 2, combatBonus: 3, damageBonus: '1D6' }] };
    const result = simulateBattle(request);
    assert.equal(result.comments.combat.split('\n')[0], '騎士的戰鬥（2D6 + 1）：(Dice02D06) + 1');
    assert.ok(result.comments.tableB.startsWith('乙的傷害-迴避表：【Dice01D10】'));
    assert.ok(result.comments.tableB.includes('騎士造成傷害（1D6 + 2）：(Dice01D06) + 2'));
    assert.ok(result.comments.tableB.includes('騎士造成傷害（1D6 + 2 + 1D6（誓約之劍））：(Dice01D06) + 2 + (Dice01D06)'));
  });

  test('simulateBattle_RuleCard_HasStepsAndTables', () => {
    const request = createRequest();
    request.combatants[0].skills = [{ name: '必殺技', startRound: 2, duration: 1, combatBonus: 2 }];
    const { ruleCard, ruleCardWithOdds } = simulateBattle(request);
    assert.match(ruleCard.html, /<ol><li>/);
    assert.equal((ruleCard.html.match(/<figure class="table"><table>/g) ?? []).length, 3);
    assert.ok(!ruleCard.html.includes('作者試算'));
    assert.ok(ruleCardWithOdds.html.includes('作者試算 2000 場'));
    assert.ok(!ruleCard.text.includes('<'));
  });

  test('simulateBattle_WithHtmlInNames_EscapesRuleCard', () => {
    const request = createRequest();
    request.combatants[0].name = '<b>甲</b>';
    const { ruleCard } = simulateBattle(request);
    assert.ok(!ruleCard.html.includes('<b>'));
    assert.ok(ruleCard.html.includes(escapeHtml('<b>甲</b>')));
  });

  test('simulateBattle_WithOutOfRangeInput_ThrowsJudgeError', () => {
    assert.throws(() => simulateBattle(createRequest({ iterations: 50 })), JudgeError);
    assert.throws(() => simulateBattle(createRequest({ maxRounds: 51 })), JudgeError);
    assert.throws(() => simulateBattle(createRequest({ table: { sides: 6, evadeFaces: 3, criticalFaces: 3 } })), /至少要留一面/);
    const sameNames = createRequest();
    sameNames.combatants[1].name = '甲';
    assert.throws(() => simulateBattle(sameNames), /名稱不能相同/);
    const noDamage = createRequest();
    noDamage.combatants[0].damage = '1D6-10';
    assert.throws(() => simulateBattle(noDamage), /傷害最大值要大於 0/);
  });

  test('simulateBattle_WithHugeDice_WarnsAboutCommentRolls', () => {
    const request = createRequest();
    request.combatants[0].damage = '1D100';
    assert.ok(simulateBattle(request).warnings.some((w) => w.includes('99D99')));
  });
});

describe('playBattleAsync', () => {
  /**
   * 模擬網站的 DiceHelper：把 DiceNNDSS 換成「NDSS: 點數」
   * @param {Function} random - 亂數
   * @returns {Function} 擲骰函式
   */
  const createSiteRoll = (random) => async (text) => text.replace(/Dice(\d{2})D(\d{2})/g, (_, count, sides) => {
    let sum = 0;
    for (let i = 0; i < Number(count); i++) {
      sum += 1 + Math.floor(random() * Number(sides));
    }

    return `${Number(count)}D${sides}: ${sum}`;
  });

  test('playBattleAsync_WithSiteRolls_FinishesWithWinner', async () => {
    const request = createRequest();
    const simulated = simulateBattle(request);
    const played = await playBattleAsync(request, simulated, createSiteRoll(createRandom(7)));
    assert.ok(played.rounds >= 1);
    assert.match(played.summary, /獲勝|未分出勝負/);
    assert.ok(played.comments.length >= 2);
    assert.ok(played.comments[0].text.includes('結果｜戰鬥開始'));
    assert.ok(played.comments.every((c) => !c.text.includes('Dice')));
  });

  test('playBattleAsync_WithMultiDiceCommands_CountsDiceNotCommands', async () => {
    const request = createRequest();
    const played = await playBattleAsync(request, simulateBattle(request), createSiteRoll(createRandom(7)));
    const rolledComments = played.comments.filter((c) => c.diceCount > 0);
    assert.ok(rolledComments.length > 0);
    for (const comment of rolledComments) {
      const matches = [...comment.text.matchAll(/(\d+)D(\d+): (\d+)/g)];
      assert.equal(comment.diceCount, matches.reduce((sum, m) => sum + Number(m[1]), 0));
    }

    // 戰力是 2D6，至少有一則留言的顆數比指令數多
    assert.ok(rolledComments.some((c) => c.diceCount > [...c.text.matchAll(/\d+D\d+: \d+/g)].length));
  });

  test('playBattleAsync_WithDamageSkill_WritesParenthesizedDamage', async () => {
    const request = createRequest();
    request.combatants[0].skills = [{ name: '誓約之劍', startRound: 1, duration: 0, damageBonus: '1D6' }];
    request.combatants[1].hp = 1000;
    request.maxRounds = 5;
    const played = await playBattleAsync(request, simulateBattle(request), createSiteRoll(createRandom(3)));
    const line = played.comments.flatMap((c) => c.text.split('\n')).find((l) => l.startsWith('甲造成傷害'));
    assert.match(line, /^甲造成傷害（1D6 \+ 1D6（誓約之劍））：\(1D06: \d\) \+ \(1D06: \d\)$/);
  });
});
