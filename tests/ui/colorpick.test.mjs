import test from 'node:test';
import assert from 'node:assert/strict';
import { hsvToRgb, rgbToHsv, toHex, fromHex } from '../../ui/js/colorpick.js';

test('colours round-trip through hue/saturation/brightness', () => {
  for (const c of [[255, 0, 0], [0, 255, 85], [6, 118, 141], [255, 255, 255], [0, 0, 0], [200, 120, 30]])
    assert.deepEqual(hsvToRgb(...rgbToHsv(c)), c);
});

test('hex conversion', () => {
  assert.equal(toHex([0, 255, 85]), '#00ff55');
  assert.deepEqual(fromHex('#e8462c'), [232, 70, 44]);
});
