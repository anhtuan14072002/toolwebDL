const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
test('lịch cập nhật AOTU nhảy đúng các phút 04, 19, 34, 49', () => {
  const html=fs.readFileSync('index.html','utf8'),fn=html.match(/^function nextAotuRefresh\(.*$/m);
  assert.ok(fn);const c=vm.createContext({Date});vm.runInContext(fn[0],c);
  for(const [start,end] of [['2026-12-09T09:03:30','2026-12-09T09:04:00'],['2026-12-09T09:04:00','2026-12-09T09:19:00'],['2026-12-09T09:49:01','2026-12-09T10:04:00']]) assert.equal(c.nextAotuRefresh(new Date(start)).getTime(),new Date(end).getTime());
});

test('bảng thống kê hiển thị hàng tổng và khách hàng theo 9 cột', () => {
  const html = fs.readFileSync('index.html', 'utf8');
  const fn = html.match(/^function renderAotuTable\(.*$/m);
  assert.ok(fn, 'Thiếu trình dựng bảng thống kê');
  const elements = {'#aotuHead':{}, '#aotuRows':{}};
  const ctx = vm.createContext({$: key => elements[key], esc: x => String(x).replace(/</g,'&lt;')});
  vm.runInContext(fn[0] + `;renderAotuTable([['Dương','Tổng chi tiêu'],['','$100'],['Khách A','$60','','','','','','follow','300']])`, ctx);
  assert.match(elements['#aotuHead'].innerHTML, /Tổng chi tiêu/);
  assert.match(elements['#aotuRows'].innerHTML, /Khách A/);
  assert.match(elements['#aotuRows'].innerHTML, /follow/);
  assert.match(elements['#aotuRows'].innerHTML, /300/);
});

test('tính phí thuê và số dư từ chi tiêu và tiền nguồn', () => {
  const html = fs.readFileSync('index.html', 'utf8');
  const fn = html.match(/^function calculateAotu\(.*$/m);
  assert.ok(fn, 'Thiếu hàm tính tiền AOTU');
  const result = vm.runInNewContext(fn[0] + '; calculateAotu(1000, 400, 10)');
  assert.equal(result.fee, 40);
  assert.equal(result.balance, 560);
});

test('nhân viên AOTU được lưu riêng và đọc thống kê từ bảng đã chọn', async () => {
  const { createApp } = require('./server');
  const store = {seal: x => x, open: x => x};
  const reads = [];
  const app = createApp({database: ':memory:', secretStore: store, googleAotuRead: async x => {
    reads.push(x);
    return {values: [['Khách hàng','Chi tiêu'],['Tổng','$100'],['Khách A','$100']]};
  }});
  const initial = await app.dispatch('/api/aotu-employees');
  assert.equal(initial.employees[0].name, 'Dương');
  await app.dispatch('/api/aotu-employees', {action:'save', name:'Kiều', spreadsheetId:'123456789012', sheetName:'Check tiền - real time'});
  const all = await app.dispatch('/api/aotu-employees');
  assert.equal(all.employees.length, 2);
  const creds = {type:'service_account',client_email:'test@example.com',private_key:'fake'};
  await app.dispatch('/api/aotu-connection', {credentials:creds});
  assert.equal((await app.dispatch('/api/aotu-report', {name:'Kiều'})).values, null);
  assert.equal(reads.length, 0);
  await app.dispatch('/api/aotu-refresh', {name:'Kiều'});
  const result = await app.dispatch('/api/aotu-report', {name:'Kiều'});
  assert.equal(result.values[2][0], 'Khách A');
  assert.equal(reads[0].spreadsheetId, '123456789012');
  assert.equal(reads.length, 1);
  await app.dispatch('/api/aotu-employees', {action:'delete',name:'Kiều'});
  assert.equal((await app.dispatch('/api/aotu-employees')).employees.length, 1);
  assert.ok((await app.dispatch('/api/data')).employees.some(x => x.name === 'Kiều'));
  app.close();
});

test('đồng bộ theo lịch cập nhật tất cả và giữ bản gần nhất khi Google lỗi', async () => {
  const {createApp}=require('./server');let fail=false,calls=0;
  const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},googleAotuRead:async()=>{calls++;if(fail)throw Error('Lỗi Google');return {values:[['Dương'],['bản đã lưu']]}}});
  await app.dispatch('/api/aotu-connection',{credentials:{type:'service_account',client_email:'x',private_key:'x'}});
  await app.refreshAllAotu();assert.equal(calls,1);
  fail=true;const savedError=console.error;console.error=()=>{};
  try{await app.refreshAllAotu()}finally{console.error=savedError}
  const result=await app.dispatch('/api/aotu-report',{name:'Dương'});
  assert.equal(result.values[1][0],'bản đã lưu');
  app.close();
});
test('đọc trang tổng hợp Google bằng tài khoản được chọn', async () => {
  const {generateKeyPairSync} = require('node:crypto');
  const {googleAotuRead} = require('./sharing');
  const key = generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});
  const requests = [];
  const fetcher = async (url, options) => {
    requests.push({url,options});
    return {ok:true,json:async()=>url.includes('oauth2')?{access_token:'fake'}:{values:[['Dương','Tổng chi tiêu'],['','100']]}};
  };
  const result = await googleAotuRead({credentials:{type:'service_account',client_email:'test@example.com',private_key:key},spreadsheetId:'123456789012',sheetName:'Check tiền - real time'},fetcher);
  assert.equal(result.values[1][1],'100');
  assert.match(decodeURIComponent(requests[1].url),/'Check tiền - real time'!A1:J150/);
});
