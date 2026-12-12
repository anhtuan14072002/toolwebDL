const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
let checks = 0;
const check = (condition, message) => { assert.ok(condition, message); checks++; };
let source = fs.readFileSync(path.join(__dirname, '../gas/SheetsBridge/Code.gs'), 'utf8');
const roles = ['balance', 'activity', 'notifications'];
for (const role of roles) source = source.replaceAll('__' + role.toUpperCase() + '_SPREADSHEET__', 'book_' + role).replaceAll('__' + role.toUpperCase() + '_GID__', role === 'balance' ? '42' : '0');
const token = 'a'.repeat(64), properties = new Map([['TC_BRIDGE_TOKEN', token]]), tables = {};
let opens = 0, commits = 0, locked = false, busy = false;
const headers = {
  activity: ['Thời gian', 'Nhân viên', 'Khách hàng', 'Hành động', 'Trạng thái', 'Ghi chú'],
  notifications: ['Thời gian', 'Nhân viên', 'Khách hàng', 'Nội dung thông báo', 'Trạng thái', 'Ghi chú']
};
for (const role of roles) {
  const rows = role === 'balance' ? [['', '', 'Số dư còn lại của khách hàng'], ['', 1000, 999, '', '', '', '', 'Theo dõi số dư', 'Đã set limit'], ['Khách A', 0, -12.345, '', '', '', '', 'follow', 10]] : [headers[role].slice()];
  const notes = new Map();
  tables['book_' + role] = {rows, notes, getSheetId: () => role === 'balance' ? 42 : 0, getName: () => role, getLastRow: () => rows.length,
    getRange: (r, c, nr, nc) => ({getValues: () => Array.from({length: nr}, (_, i) => Array.from({length: nc}, (_, j) => rows[r + i - 1]?.[c + j - 1] ?? '')), getNotes: () => Array.from({length: nr}, (_, i) => [notes.get(r + i) || ''])})};
}
const context = {
  console: {log: message => assert.ok(!message.includes(token))},
  Utilities: {getUuid: () => '12345678-1234-4234-8234-123456789abc'},
  PropertiesService: {getScriptProperties: () => ({getProperty: key => properties.get(key) || null, setProperty: (key, value) => properties.set(key, value)})},
  ContentService: {MimeType: {JSON: 'json'}, createTextOutput: text => ({text, setMimeType() { return this; }})},
  SpreadsheetApp: {openById: id => { opens++; assert.ok(tables[id]); return {getSheets: () => [tables[id]]}; }},
  LockService: {getScriptLock: () => ({tryLock: () => { if (busy) return false; assert.ok(!locked); locked = true; return true; }, releaseLock: () => { assert.ok(locked); locked = false; }})},
  Sheets: {Spreadsheets: {batchUpdate: (request, id) => {
    assert.ok(locked); assert.notEqual(id, 'book_balance');
    const append = request.requests[0].appendCells; assert.equal(append.sheetId, 0); assert.equal(append.fields, 'userEnteredValue,note');
    for (const row of append.rows) {
      assert.equal(row.values.length, 6);
      tables[id].rows.push(row.values.map(cell => { assert.deepEqual(Object.keys(cell.userEnteredValue), ['stringValue']); return cell.userEnteredValue.stringValue; }));
      tables[id].notes.set(tables[id].rows.length, row.values[0].note);
    }
    commits++;
  }}}
};
tables.book_extra={...tables.book_balance,getName:()=> 'Extra Balance'};
vm.createContext(context); vm.runInContext(source, context);
const targets = roles.map(role => ({role, spreadsheetId: 'book_' + role, sheetId: role === 'balance' ? 42 : 0}));
const call = extra => JSON.parse(context.doPost({postData: {contents: JSON.stringify({protocol: 'telegram-control-sheets-v1', token, ...extra})}}).text);
const row = {key: 'TelegramControl:test:activity:1', cells: ['2026-11-16T00:00:00Z', 'Windows:test', '=IMPORTXML("evil")', 'Cập nhật', 'local', '']};
check(!context.doGet().text.includes('book_'), 'public health does not disclose spreadsheet data');
check(call({operation: 'inspect', targets, token: 'wrong'}).error === 'UNAUTHORIZED' && opens === 0, 'no spreadsheet opened without valid token');
check(call({operation: 'inspect', targets: targets.map((t, i) => i === 0 ? {...t, spreadsheetId: 'https://evil.invalid/file'} : t)}).error === 'WRONG_TARGET' && opens === 0, 'malformed dynamic Balance ID rejected before opening owner files');
check(call({operation: 'inspect', targets: targets.map((t, i) => i === 0 ? {...t, sheetId: 0} : t)}).error === 'WRONG_TARGET', 'dynamic Balance still requires exact existing tab ID');
check(call({operation:'inspect',targets:targets.map(t=>t.role==='balance'?{...t,spreadsheetId:'book_extra'}:t)}).result.balanceTitle==='Extra Balance','previously unconfigured Balance is read using its requested ID and gid');
let openedBefore=opens;
const extraTargets=targets.map(t=>t.role==='balance'?{...t,spreadsheetId:'book_extra'}:t);
check(call({operation:'inspect',targets:extraTargets,token:'wrong'}).error==='UNAUTHORIZED'&&opens===openedBefore,'new Balance cannot be read without the bridge key');
for(const sheetId of [-1,1.5,'42',null])check(call({operation:'inspect',targets:targets.map(t=>t.role==='balance'?{...t,sheetId}:t)}).error==='WRONG_TARGET'&&opens===openedBefore,'invalid dynamic gid rejected before reading');
check(call({operation:'append',target:extraTargets[0],rows:[row]}).error==='WRONG_TARGET'&&commits===0,'dynamic Balance can never be written');
check(call({operation:'append',target:{...extraTargets[0],role:'activity'},rows:[row]}).error==='WRONG_TARGET'&&opens===openedBefore,'dynamic Balance cannot replace fixed Log destination');
check(call({operation:'inspect',targets:targets.map(t=>t.role==='balance'?{...targets[1],role:'balance'}:t)}).error==='WRONG_TARGET'&&opens===openedBefore,'fixed Log cannot be requested as Balance');
tables.book_invalid={...tables.book_extra,getRange:()=>({getValues:()=>[['','','Private document'],[]]})};
const invalidBalance=call({operation:'inspect',targets:targets.map(t=>t.role==='balance'?{...t,spreadsheetId:'book_invalid'}:t)});
check(invalidBalance.error==='WRONG_TEMPLATE'&&!JSON.stringify(invalidBalance).includes('Private document'),'non-Balance sheet content never returned');
check(call({operation:'inspect',targets:targets.map(t=>t.role==='balance'?{...t,spreadsheetId:'inaccessible'}:t)}).error==='GOOGLE_ERROR','inaccessible Balance returns redacted permission failure');
check(call({operation: 'inspect', targets}).result.balanceValues[2][2] === -12.345, 'inspection preserves raw signed decimal value');
check(call({operation: 'append', target: targets[0], rows: [row]}).error === 'WRONG_TARGET' && commits === 0, 'Balance cannot be a write target');
check(call({operation: 'append', target: targets[1], rows: [{...row, cells: ['bad']}]}).error === 'BAD_REQUEST', 'six-column row shape validated');
check(call({operation: 'append', target: targets[1], rows: [row, row]}).error === 'BAD_REQUEST', 'duplicate keys in a single batch rejected');
check(call({operation: 'append', target: targets[1], rows: [row]}).result.added === 1 && commits === 1 && tables.book_activity.rows[1][2] === row.cells[2], 'atomic append stores text literally with matching event note');
check(call({operation: 'append', target: targets[1], rows: [row]}).result.added === 0 && commits === 1, 'retry after lost response skips committed event');
check(call({operation: 'append', target: targets[1], rows: [{...row, cells: ['changed', ...row.cells.slice(1)]}]}).error === 'CONFLICT' && commits === 1, 'conflicting payload never overwrites history');
check(call({operation: 'append', target: targets[2], rows: [row]}).error === 'BAD_REQUEST', 'role of event must match destination');
check(call({operation: 'inspect', targets}).result.activityKeys[0] === row.key, 'inspection returns interoperable direct-API markers');
busy = true; const previous = opens;
check(call({operation: 'inspect', targets}).error === 'BUSY' && opens === previous, 'busy lock defers work before reading'); busy = false;
tables.book_activity.rows[0][0] = 'Wrong';
check(call({operation: 'append', target: targets[1], rows: [row]}).error === 'WRONG_TEMPLATE' && !locked, 'wrong template stops write and releases lock'); tables.book_activity.rows[0][0] = 'Thời gian';
const last = tables.book_activity.getLastRow; tables.book_activity.getLastRow = () => 50001;
check(call({operation: 'inspect', targets}).error === 'ROW_LIMIT', 'row scan ceiling fails explicitly'); tables.book_activity.getLastRow = last;
const open = context.SpreadsheetApp.openById; context.SpreadsheetApp.openById = () => { throw new Error(token); };
const failure = call({operation: 'inspect', targets});
check(failure.error === 'GOOGLE_ERROR' && !JSON.stringify(failure).includes(token) && !locked, 'unexpected errors reveal no secret and release lock'); context.SpreadsheetApp.openById = open;
const savedH=tables.book_balance.rows[1][7],savedI=tables.book_balance.rows[1][8];tables.book_balance.rows[1][7]='';tables.book_balance.rows[1][8]='';
check(call({operation:'inspect',targets}).ok,'blank H/I headers in real imported Balance accepted');tables.book_balance.rows[1][7]='Wrong';
check(call({operation:'inspect',targets}).error==='WRONG_TEMPLATE','nonempty wrong Balance header rejected');tables.book_balance.rows[1][7]=savedH;tables.book_balance.rows[1][8]=savedI;
const originalB=tables.book_balance.rows[0][1],originalC=tables.book_balance.rows[0][2];
tables.book_balance.rows[0][1]='Total spend';tables.book_balance.rows[0][2]='Balance';
check(call({operation:'inspect',targets}).ok,'real Kieu/Hieu English Total spend and Balance headers accepted');
tables.book_balance.rows[0][7]=savedH;tables.book_balance.rows[0][8]=savedI;
tables.book_balance.rows[1][7]='';tables.book_balance.rows[1][8]='';
const mergedHeaders=call({operation:'inspect',targets});
check(mergedHeaders.ok&&mergedHeaders.result.balanceValues[1][7]===savedH&&mergedHeaders.result.balanceValues[1][8]===savedI,'merged H/I headings are returned in the row expected by existing clients');
tables.book_balance.rows[0][7]='';tables.book_balance.rows[0][8]='';
tables.book_balance.rows[1][7]=savedH;tables.book_balance.rows[1][8]=savedI;
tables.book_balance.rows[0][1]='Other';check(call({operation:'inspect',targets}).error==='WRONG_TEMPLATE','arbitrary Balance header without matching spend layout rejected');
tables.book_balance.rows[0][1]=originalB;tables.book_balance.rows[0][2]=originalC;
const registryRows=[['ID','Tên','Link','Topic ID','Data Sheet','Enabled','Owner User ID'],[1,'Extra','https://docs.google.com/spreadsheets/d/book_extra/edit?gid=0#gid=0',2,'Extra Balance',true,123],[2,'Off','bad link',4,'',false,456]];
tables.book_registry={getSheetId:()=>99,getName:()=> 'LinkSheet',getLastRow:()=>registryRows.length,getRange:(r,c,nr,nc)=>({getValues:()=>Array.from({length:nr},(_,i)=>Array.from({length:nc},(_,j)=>registryRows[r+i-1]?.[c+j-1]??''))})};
const registryTarget={role:'balance',spreadsheetId:'book_registry',sheetId:99};
let sourceResult=call({operation:'sources',target:registryTarget});
check(sourceResult.ok&&sourceResult.result.sources.length===1&&sourceResult.result.sources[0].spreadsheetId==='book_extra'&&sourceResult.result.sources[0].sheetId===42,'LinkSheet reads enabled rows and resolves exact Data Sheet name');
const registryOpens=opens;check(call({operation:'sources',target:registryTarget,token:'wrong'}).error==='UNAUTHORIZED'&&opens===registryOpens,'registry cannot be read without key');
registryRows[1][4]='Missing';check(call({operation:'sources',target:registryTarget}).error==='WRONG_TARGET','missing named Data Sheet fails rather than choosing first tab');registryRows[1][4]='';
registryRows[1][2]='https://docs.google.com/spreadsheets/d/book_extra/edit?gid=0#gid=42';check(call({operation:'sources',target:registryTarget}).result.sources[0].sheetId===42,'blank Data Sheet uses exact gid with fragment precedence');
registryRows.push(registryRows[1].slice());check(call({operation:'sources',target:registryTarget}).error==='CONFLICT','duplicate enabled sources fail explicitly');registryRows.pop();
registryRows[1][5]='maybe';check(call({operation:'sources',target:registryTarget}).error==='WRONG_TEMPLATE','unknown Enabled flag is not silently skipped');registryRows[1][5]=true;
registryRows[1][2]='https://docs.google.com.evil.invalid/spreadsheets/d/book_extra/edit';check(call({operation:'sources',target:registryTarget}).error==='WRONG_TARGET','registry rejects lookalike Sheets host');
registryRows[1][2]='https://docs.google.com/spreadsheets/d/book_extra/edit#gid=-1';check(call({operation:'sources',target:registryTarget}).error==='WRONG_TARGET','registry rejects malformed gid');
registryRows[0][0]='Wrong';check(call({operation:'sources',target:registryTarget}).error==='WRONG_TEMPLATE','only exact LinkSheet template can return source list');registryRows[0][0]='ID';registryRows[1][5]=false;
check(call({operation:'sources',target:registryTarget}).result.sources.length===0,'all disabled sources return explicit empty list without fallback');
properties.delete('TC_BRIDGE_TOKEN'); check(call({operation: 'inspect', targets}).error === 'NOT_CONFIGURED', 'owner setup required before serving requests');
context.configureBridge(); check(/^[a-f0-9]{64}$/.test(properties.get('TC_BRIDGE_TOKEN')), 'configure creates token privately in Script Properties');
console.log(`PASS: ${checks} Apps Script checks (mock services, no Google requests).`);
