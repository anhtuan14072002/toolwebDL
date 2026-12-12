const { test } = require('node:test');
const assert = require('node:assert/strict');
const { salePrice, validateItem, totals } = require('./inventory');

test('giá bán cố định bằng 110% giá gốc', () => {
  assert.equal(salePrice(100000), 110000);
  assert.equal(salePrice(125), 137.5);
});
test('kiểm tra ID và giá', () => {
  assert.throws(() => validateItem({ id: '', cost: 1 }), /ID/);
  assert.throws(() => validateItem({ id: 'a', cost: -1 }), /giá/i);
  assert.throws(() => validateItem({ id: 'a', cost: 'abc' }), /giá/i);
});
test('tổng hợp nhập xuất tồn', () => {
  assert.deepEqual(totals([{status:'Còn hàng'}, {status:'Đã xuất'}, {status:'Còn hàng'}]), {total:3, stock:2, issued:1});
});
