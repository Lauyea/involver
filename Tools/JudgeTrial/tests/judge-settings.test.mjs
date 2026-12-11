// 判定助手參數檔（Involver/wwwroot/js/tools/judge-settings.js）的測試：匯出的內容、匯入前的檢查與摘要。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { describe, test } from 'node:test';

import {
  EXPORT_VERSION,
  JudgeSettingsError,
  MAX_OPTIONS,
  createBattlePreset,
  createDefaults,
  createSettingsFile,
  createSettingsFileName,
  describeSection,
  normalizeSettings,
  parseSettingsFile,
  toPlainSettings
} from '../../../Involver/wwwroot/js/tools/judge-settings.js';

describe('createSettingsFile', () => {
  test('createSettingsFile_WithSeed_WritesVersionAndSeed', () => {
    const settings = toPlainSettings(createDefaults());

    const file = JSON.parse(createSettingsFile(settings, 123));

    assert.equal(file.version, EXPORT_VERSION);
    assert.equal(file.battle.seed, 123);
    assert.equal(file.check.expression, '2D6');
    assert.equal(settings.battle.seed, undefined, '不能改到傳進來的輸入');
  });

  test('createSettingsFile_WithoutSeed_HasNoSeed', () => {
    const file = JSON.parse(createSettingsFile(toPlainSettings(createDefaults())));

    assert.equal(file.battle.seed, undefined);
  });

  test('createSettingsFile_Output_HasNoLocalIds', () => {
    const text = createSettingsFile(toPlainSettings(createDefaults()));

    assert.doesNotMatch(text, /"id"/);
  });
});

describe('createSettingsFileName', () => {
  test('createSettingsFileName_WithDate_IncludesDateAndTime', () => {
    assert.equal(createSettingsFileName(new Date(2026, 11, 1, 9, 5)), '判定助手參數-20261201-0905.json');
  });
});

describe('parseSettingsFile', () => {
  test('parseSettingsFile_ExportedFile_RoundTripsAllSections', () => {
    const original = toPlainSettings({ ...createDefaults(), battle: createBattlePreset('fis') });
    const text = createSettingsFile(original, 77);

    const { settings, sections, issues } = parseSettingsFile(text);

    assert.deepEqual(sections, ['check', 'table', 'battle']);
    assert.deepEqual(issues, []);
    assert.deepEqual(toPlainSettings(settings), { ...original, battle: { ...original.battle, seed: 77 } });
  });

  test('parseSettingsFile_WithByteOrderMark_Parses', () => {
    const text = `﻿${createSettingsFile(toPlainSettings(createDefaults()))}`;

    assert.equal(parseSettingsFile(text).sections.length, 3);
  });

  test('parseSettingsFile_OnlyBattle_ReportsOnlyBattleSection', () => {
    const battle = toPlainSettings(createBattlePreset('fis'));

    const { settings, sections, issues } = parseSettingsFile(JSON.stringify({ version: 1, battle }));

    assert.deepEqual(sections, ['battle']);
    assert.deepEqual(issues, [], '沒有的區塊不算有問題的欄位');
    assert.equal(settings.battle.combatants[0].name, 'Saber');
  });

  test('parseSettingsFile_WhenNotJson_ThrowsJudgeSettingsError', () => {
    assert.throws(() => parseSettingsFile('not json'), JudgeSettingsError);
  });

  test('parseSettingsFile_WhenNoKnownSection_ThrowsJudgeSettingsError', () => {
    assert.throws(() => parseSettingsFile('{"title":"騎士與狼王","attempts":[]}'), JudgeSettingsError);
    assert.throws(() => parseSettingsFile('[1,2,3]'), JudgeSettingsError);
    assert.throws(() => parseSettingsFile('{"check":"2D6"}'), JudgeSettingsError);
  });

  test('parseSettingsFile_WhenNewerVersion_ThrowsJudgeSettingsError', () => {
    const text = JSON.stringify({ version: EXPORT_VERSION + 1, check: { expression: '1D6' } });

    assert.throws(() => parseSettingsFile(text), /較新版本/);
  });

  test('parseSettingsFile_WhenVersionNotInteger_ThrowsJudgeSettingsError', () => {
    const text = JSON.stringify({ version: '2', check: { expression: '1D6' } });

    assert.throws(() => parseSettingsFile(text), /版本號不正確/);
  });

  test('parseSettingsFile_WithoutVersion_StillImports', () => {
    const { settings } = parseSettingsFile(JSON.stringify({ check: { expression: '1D20', comparison: 'AtLeast', target: 15, opponent: '' } }));

    assert.equal(settings.check.expression, '1D20');
    assert.equal(settings.check.target, 15);
  });

  test('parseSettingsFile_WithWrongTypes_UsesDefaultsAndListsFields', () => {
    const text = JSON.stringify({
      check: { expression: 5, comparison: 'Greater', target: '8', opponent: '' },
      battle: {
        combatants: [
          { name: '甲', hp: '十', combat: '2D6', damage: '1D6', skills: [{ name: '技', startRound: 'x' }] },
          { name: '乙', hp: 10, combat: '2D6', damage: '1D6', skills: [] }
        ],
        table: { sides: 7, evadeFaces: 1, criticalFaces: 1, criticalSuccessCounters: true, criticalFailDoubles: true },
        tieRule: 'NoDamage',
        maxRounds: 20,
        iterations: 5000
      }
    });

    const { settings, issues } = parseSettingsFile(text);

    assert.equal(settings.check.expression, '2D6');
    assert.equal(settings.check.comparison, 'AtLeast');
    assert.equal(settings.check.target, null);
    assert.equal(settings.battle.combatants[0].hp, 10);
    assert.equal(settings.battle.table.sides, 6);
    assert.ok(issues.includes('判定機率的算式'));
    assert.ok(issues.includes('判定機率的成功條件'));
    assert.ok(issues.includes('判定機率的門檻'));
    assert.ok(issues.includes('第一方的體力'));
    assert.ok(issues.includes('第一方技能 1 的第幾回合'));
    assert.ok(issues.includes('傷害-迴避表的骰子'));
  });

  test('parseSettingsFile_WhenTooManyOptions_KeepsFirstAndReports', () => {
    const options = Array.from({ length: MAX_OPTIONS + 3 }, (_, index) => ({ label: `結果 ${index + 1}`, weight: 1 }));
    const text = JSON.stringify({ table: { title: '', sides: 10, includeCritical: false, options } });

    const { settings, issues } = parseSettingsFile(text);

    assert.equal(settings.table.options.length, MAX_OPTIONS);
    assert.equal(issues.length, 1);
    assert.match(issues[0], /最多 20 個/);
  });

  test('parseSettingsFile_WhenCombatantCountWrong_UsesDefaultCombatants', () => {
    const text = JSON.stringify({ battle: { combatants: [{ name: '獨自一人' }] } });

    const { settings, issues } = parseSettingsFile(text);

    assert.equal(settings.battle.combatants.length, 2);
    assert.ok(issues.some((issue) => issue.startsWith('對戰模擬的雙方')));
  });
});

describe('normalizeSettings', () => {
  test('normalizeSettings_WhenNotObject_ReturnsDefaults', () => {
    assert.deepEqual(toPlainSettings(normalizeSettings(null)), toPlainSettings(createDefaults()));
  });

  test('normalizeSettings_Options_GetUniqueLocalIds', () => {
    const settings = normalizeSettings({ table: { options: [{ label: 'A', weight: 1 }, { label: 'B', weight: 2 }] } });

    const ids = settings.table.options.map((o) => o.id);
    assert.equal(new Set(ids).size, ids.length);
  });
});

describe('describeSection', () => {
  test('describeSection_Check_ShowsTargetAndOpponent', () => {
    const settings = normalizeSettings({ check: { expression: '2D6', comparison: 'AtMost', target: 5, opponent: '2D6+1' } });

    assert.equal(describeSection('check', settings), '2D6 ≤ 5，對手 2D6+1');
  });

  test('describeSection_Table_ShowsTitleSidesAndCount', () => {
    const settings = createDefaults();

    assert.equal(describeSection('table', settings), '「結果呢？」，1D10，3 個結果，含大成功／大失敗');
  });

  test('describeSection_Battle_ShowsBothSidesAndSeed', () => {
    const settings = { battle: { ...createBattlePreset('fis'), seed: 9 } };

    assert.equal(describeSection('battle', settings), 'Saber（體力 400、1 個技能）對 Rider（體力 400、1 個技能），模擬 5000 場，亂數種子 9');
  });
});
