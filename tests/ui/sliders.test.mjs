import test from 'node:test';
import assert from 'node:assert/strict';
import { snap, pollingFromPos, posFromPolling, validDpi, hidUsage } from '../../ui/js/sliders.js';

test('snaps when close', () => assert.equal(snap(1590, [1600]), 1600));
test('no snap when far: rounds to step', () => assert.equal(snap(1250, [1600]), 1300));
test('above 5000 rounds to 200', () => assert.equal(snap(5300, []), 5400));
test('clamps', () => { assert.equal(snap(50, []), 200); assert.equal(snap(99999, []), 10000); });
test('polling positions', () => {
  assert.deepEqual([0, 1, 2, 3].map(pollingFromPos), [125, 250, 500, 1000]);
  assert.equal(posFromPolling(500), 2);
});
test('valid dpi', () => { assert.ok(validDpi(5000)); assert.ok(!validDpi(5100)); assert.ok(validDpi(5200)); });
test('hid usage', () => { assert.equal(hidUsage('KeyA'), 4); assert.equal(hidUsage('Digit0'), 39); assert.equal(hidUsage('F12'), 69); });
