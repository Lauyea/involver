// 文字整理工具（Involver/wwwroot/js/tools/text-formatter-core.js）復原資料的測試。
// 執行：在 Tools/JudgeTrial 資料夾執行 node --test（不需要安裝任何套件）。

import assert from 'node:assert/strict';
import { describe, test } from 'node:test';

import { createUndo } from '../../../Involver/wwwroot/js/tools/text-formatter-core.js';

describe('createUndo', () => {
  test('createUndo_WithoutPreviousUndo_KeepsSource', () => {
    assert.deepEqual(createUndo(null, '草稿', '範例', '已填入範例。'), { text: '草稿', after: '範例', message: '已填入範例。' });
  });

  test('createUndo_AfterAnotherReplacement_KeepsOriginalDraft', () => {
    const afterSample = createUndo(null, '草稿', '範例', '已填入範例。');

    assert.deepEqual(createUndo(afterSample, '範例', '', '已清除原文。'), { text: '草稿', after: '', message: '已清除原文。' });
  });

  test('createUndo_WhenUserTypedAfterReplacement_KeepsTypedText', () => {
    const afterSample = createUndo(null, '草稿', '範例', '已填入範例。');

    assert.equal(createUndo(afterSample, '範例加上新字', '', '已清除原文。').text, '範例加上新字');
  });

  test('createUndo_WithEmptySource_ReturnsNull', () => {
    assert.equal(createUndo(null, '', '範例', '已填入範例。'), null);
  });
});