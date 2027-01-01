// 賽程表（Involver/wwwroot/js/tools/bracket-core.js）補回賽果的測試。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { describe, test } from 'node:test';

import { computeBracket, createTournament, restoreResults, setScore } from '../../../Involver/wwwroot/js/tools/bracket-core.js';

/**
 * 建立 4 人、比分制的賽程，打完兩場準決賽與決賽
 * @returns { tournament: Object, first: Object } 賽程與第一場準決賽
 */
const playAll = () => {
  let tournament = createTournament({ title: '測試', names: ['甲', '乙', '丙', '丁'], seededCount: 4, scoring: true, thirdPlace: true });
  const [first, second] = computeBracket(tournament).rounds[0];
  for (const [key, a, b] of [[first.key, 10, 5], [second.key, 3, 1]]) {
    tournament = setScore(setScore(tournament, key, 'a', a), key, 'b', b);
  }
  const { rounds, thirdPlace } = computeBracket(tournament);
  for (const key of [rounds[1][0].key, thirdPlace.key]) {
    tournament = setScore(setScore(tournament, key, 'a', 2), key, 'b', 0);
  }
  return { tournament, first };
};

/**
 * 依序改第一場的比分，每一步都和頁面一樣補回賽果
 * @param {Object} tournament - 賽程
 * @param {string} key - 賽果 key
 * @param {Array<['a'|'b', number]>} edits - 每一步改的比分
 * @returns {Object} 改完的賽程
 */
const editScores = (tournament, key, edits) => {
  let current = tournament;
  let saved = {};
  for (const [side, value] of edits) {
    saved = { ...saved, ...current.results };
    delete saved[key];
    current = restoreResults(setScore(current, key, side, value), saved);
  }
  return current;
};

describe('restoreResults', () => {
  test('restoreResults_WhenWinnerChangesTemporarily_KeepsLaterResults', () => {
    const { tournament, first } = playAll();
    // 10:5 改成 3:2：先改左邊時變成 3:5，勝者暫時換人
    const edited = editScores(tournament, first.key, [['a', 3], ['b', 2]]);

    assert.equal(Object.keys(edited.results).length, 4);
    assert.deepEqual(computeBracket(edited).rounds[1][0].result, computeBracket(tournament).rounds[1][0].result);
  });

  test('restoreResults_WhenWinnerReallyChanges_DropsLaterResults', () => {
    const { tournament, first } = playAll();

    const edited = editScores(tournament, first.key, [['a', 3]]);

    assert.equal(computeBracket(edited).rounds[1][0].result, null);
    assert.equal(computeBracket(edited).thirdPlace.result, null);
  });

  test('restoreResults_WithCurrentResult_DoesNotOverwriteIt', () => {
    const { tournament } = playAll();
    const final = computeBracket(tournament).rounds[1][0];
    const changed = setScore(tournament, final.key, 'a', 7);

    assert.equal(computeBracket(restoreResults(changed, tournament.results)).rounds[1][0].result.scoreA, 7);
  });
});