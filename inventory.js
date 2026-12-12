function salePrice(cost) { return Math.round(Number(cost) * 110) / 100; }
function validateItem(item) {
  if (!String(item.id || '').trim()) throw new Error('Cần nhập ID');
  if (item.cost == null || String(item.cost).trim() === '' || !Number.isFinite(Number(item.cost)) || Number(item.cost) < 0) throw new Error('Giá gốc không hợp lệ');
}
function validateBatch(item) {
  const kind=String(item.type||'').trim().toUpperCase();
  const fields={type:'Loại tài nguyên',...(['VIA','VIA IG'].includes(kind)?{}:kind==='PAGE'?{page_type:'Loại Page',via:'Via giữ'}:{limit:'Limit',via:'Via giữ'}),link:'Nguồn mua',purchased:'Ngày mua'};
  const missing=Object.entries(fields).filter(([key])=>typeof item[key]!=='string'||!item[key].trim()).map(([,label])=>label);
  if(missing.length) throw Error('Vui lòng điền: '+missing.join(', '));
  const date=item.purchased, parsed=new Date(date+'T00:00:00.000Z');
  if(!/^\d{4}-\d{2}-\d{2}$/.test(date)||!Number.isFinite(parsed.getTime())||parsed.toISOString().slice(0,10)!==date) throw Error('Ngày mua không hợp lệ');
}
function totals(items) {
  return {total: items.length, stock: items.filter(x => x.status === 'Còn hàng').length, issued: items.filter(x => x.status === 'Đã xuất').length};
}
module.exports = { salePrice, validateItem, validateBatch, totals };
