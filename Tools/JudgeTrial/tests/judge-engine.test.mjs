// 判定助手對戰模擬引擎（Involver/wwwroot/js/tools/judge-engine.js）的測試。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { describe, test } from 'node:test';

import {
  JudgeError,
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
