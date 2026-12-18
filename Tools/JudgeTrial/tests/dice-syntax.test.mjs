// 留言擲骰指令的語法檢查（Involver/wwwroot/js/dice-syntax.js）的測試。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。
// getPlainText 需要瀏覽器的 DOMParser，這裡只測不依賴 DOM 的部分。

import assert from 'node:assert/strict';
import { describe, test } from 'node:test';

import {
  countRolledCommands,
  findDiceSyntaxIssues,
  getFixHint
} from '../../../Involver/wwwroot/js/dice-syntax.js';

describe('findDiceSyntaxIssues', () => {
  test('findDiceSyntaxIssues_WithValidCommands_ReturnsEmpty', () => {
    assert.deepEqual(findDiceSyntaxIssues('攻擊 Dice02D10，防禦 Dice01D06'), []);
  });

  test('findDiceSyntaxIssues_WithDiceTotalAndPlainText_ReturnsEmpty', () => {
    assert.deepEqual(findDiceSyntaxIssues('總和 DiceTotal，3D 列印機型號 2D10，Dice 遊戲'), []);
  });

  test('findDiceSyntaxIssues_WhenNotTwoDigits_SuggestsZeroPadding', () => {
    const issues = findDiceSyntaxIssues('Dice2D6');
    assert.equal(issues.length, 1);
    assert.equal(issues[0].text, 'Dice2D6');
    assert.match(issues[0].hint, /Dice02D06/);
  });

  test('findDiceSyntaxIssues_WhenCountOver99_SuggestsSplitting', () => {
    const [issue] = findDiceSyntaxIssues('Dice100D10');
    assert.match(issue.hint, /Dice50D10 Dice50D10/);
  });

  test('findDiceSyntaxIssues_WhenFacesHaveThreeDigits_WarnsLeftoverDigit', () => {
    const [issue] = findDiceSyntaxIssues('Dice02D100');
    assert.equal(issue.text, 'Dice02D100');
    assert.match(issue.hint, /Dice02D10/);
    assert.match(issue.hint, /「0」/);
  });

  test('findDiceSyntaxIssues_WhenFacesHaveSpace_SuggestsFix', () => {
    // 伺服器把「 1」解析成 1，擲成 2D1，後面的 0 留在文字裡
    const [issue] = findDiceSyntaxIssues('Dice02D 10');
    assert.match(issue.hint, /擲成 Dice02D 1/);
    assert.match(issue.hint, /Dice02D10/);
    assert.doesNotMatch(issue.hint, /最多 99 面/);
  });

  test('findDiceSyntaxIssues_WhenFacesOver99AndNotRolled_ExplainsLimit', () => {
    const [issue] = findDiceSyntaxIssues('Dice1D100');
    assert.match(issue.hint, /最多 99 面/);
  });

  test('findDiceSyntaxIssues_WithWrongCase_ReturnsIssues', () => {
    const issues = findDiceSyntaxIssues('dice02D10 Dice02d10');
    assert.deepEqual(issues.map(i => i.text), ['dice02D10', 'Dice02d10']);
  });

  test('findDiceSyntaxIssues_WhenCountIsZero_ReturnsIssue', () => {
    const [issue] = findDiceSyntaxIssues('Dice00D10');
    assert.match(issue.hint, /至少要 1/);
  });

  test('findDiceSyntaxIssues_WhenBracketedWithoutPrefix_ReturnsIssues', () => {
    const issues = findDiceSyntaxIssues('【02D10】 [2d6] ［1Ｄ20］');
    assert.equal(issues.length, 3);
    assert.match(issues[0].hint, /少了 Dice.*Dice02D10/);
    assert.match(issues[1].hint, /Dice02D06/);
    assert.match(issues[2].hint, /Dice01D20/);
  });

  test('findDiceSyntaxIssues_WhenBracketedValidCommand_ReturnsEmpty', () => {
    assert.deepEqual(findDiceSyntaxIssues('【Dice02D10】'), []);
  });

  test('findDiceSyntaxIssues_WhenServerParsesSpace_ReturnsEmpty', () => {
    // DiceHelper 用 int.TryParse，「 2」也解析得出來
    assert.deepEqual(findDiceSyntaxIssues('Dice 2D06'), []);
  });

  test('findDiceSyntaxIssues_WithDuplicateMistakes_ListsOnce', () => {
    assert.equal(findDiceSyntaxIssues('Dice2D6 Dice2D6').length, 1);
  });

  test('findDiceSyntaxIssues_WhenSplitByHtmlFormatting_ReturnsIssue', () => {
    const issues = findDiceSyntaxIssues('Dice02D10', '<p><strong>Dice</strong>02D10</p>');
    assert.equal(issues.length, 1);
    assert.equal(issues[0].text, '');
    assert.match(issues[0].hint, /格式切開/);
  });
});

describe('countRolledCommands', () => {
  test('countRolledCommands_WithMixedCommands_CountsOnlyRolled', () => {
    assert.equal(countRolledCommands('Dice02D10 Dice2D6 Dice01D06 dice01D06'), 2);
  });
});

describe('getFixHint', () => {
  test('getFixHint_WhenCountOver99_SplitsEvenly', () => {
    assert.match(getFixHint(199, 6), /Dice67D06 Dice66D06 Dice66D06/);
  });
});
