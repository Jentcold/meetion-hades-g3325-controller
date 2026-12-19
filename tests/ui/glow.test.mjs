import test from 'node:test';
import assert from 'node:assert/strict';
import { holdSeconds } from '../../ui/js/embers.js';

const breath = { speed_values: [10, 7, 5, 3, 1] };

test('one measurement scales to every speed by the speed byte', () => {
  const m = { speed: 2, seconds: 1 };
  assert.equal(holdSeconds(breath, 2, m), 1);
  assert.equal(holdSeconds(breath, 0, m), 2);
  assert.equal(holdSeconds(breath, 4, m), 0.2);
});

test('unmeasured effects use the rough guess', () => {
  assert.ok(Math.abs(holdSeconds(breath, 2, null) - 0.6) < 1e-9);
  assert.equal(holdSeconds({ speed_values: [] }, 2, null), 2);
});

test('an effect without speed uses its measured time as is', () => {
  assert.equal(holdSeconds({ speed_values: [] }, 2, { speed: 0, seconds: 0.7 }), 0.7);
});
