const TC_PROTOCOL = 'telegram-control-sheets-v1';
const TC_TARGETS = {
  activity: {spreadsheetId: '__ACTIVITY_SPREADSHEET__', sheetId: Number('__ACTIVITY_GID__')},
  notifications: {spreadsheetId: '__NOTIFICATIONS_SPREADSHEET__', sheetId: Number('__NOTIFICATIONS_GID__')}
};
const TC_HEADERS = {
  activity: ['Thời gian', 'Nhân viên', 'Khách hàng', 'Hành động', 'Trạng thái', 'Ghi chú'],
  notifications: ['Thời gian', 'Nhân viên', 'Khách hàng', 'Nội dung thông báo', 'Trạng thái', 'Ghi chú']
};

function configureBridge() {
  const targets = Object.values(TC_TARGETS);
  if (targets.some(t => !/^[A-Za-z0-9_-]{1,200}$/.test(t.spreadsheetId) || t.spreadsheetId.startsWith('__') || !Number.isSafeInteger(t.sheetId) || t.sheetId < 0) ||
      new Set(targets.map(t => t.spreadsheetId + ':' + t.sheetId)).size !== targets.length) tcFail_('WRONG_TARGET');
  tcLog_('activity'); tcLog_('notifications');
  const properties = PropertiesService.getScriptProperties();
  if (!properties.getProperty('TC_BRIDGE_TOKEN')) properties.setProperty('TC_BRIDGE_TOKEN', tcNewToken_());
  console.log('Ready. Copy TC_BRIDGE_TOKEN from Project Settings > Script properties. Do not share it in chat.');
}
function rotateBridgeToken() {
  PropertiesService.getScriptProperties().setProperty('TC_BRIDGE_TOKEN', tcNewToken_());
  console.log('Token rotated. Update authorized apps.');
}
function tcNewToken_() { return (Utilities.getUuid() + Utilities.getUuid()).replace(/-/g, '').toLowerCase(); }
function doGet() { return tcJson_({protocol: TC_PROTOCOL, ok: true}); }
function doPost(e) {
  let lock;
  let acquired = false;
  try {
    if (!e || !e.postData || typeof e.postData.contents !== 'string' || e.postData.contents.length > 2 * 1024 * 1024) tcFail_('BAD_REQUEST');
    const body = JSON.parse(e.postData.contents);
    const secret = PropertiesService.getScriptProperties().getProperty('TC_BRIDGE_TOKEN');
    if (!secret) tcFail_('NOT_CONFIGURED');
    if (!body || body.protocol !== TC_PROTOCOL || !tcEqual_(body.token, secret)) tcFail_('UNAUTHORIZED');
    if (body.operation === 'sources') {
      tcValidateTarget_(body.target);
      if (body.target.role !== 'balance') tcFail_('WRONG_TARGET');
    } else if (body.operation === 'inspect') {
      if (!Array.isArray(body.targets) || body.targets.length !== 3 || new Set(body.targets.map(t => t && t.role)).size !== 3) tcFail_('WRONG_TARGET');
      body.targets.forEach(tcValidateTarget_);
    } else if (body.operation === 'append') {
      tcValidateTarget_(body.target);
      if (body.target.role !== 'activity' && body.target.role !== 'notifications') tcFail_('WRONG_TARGET');
      tcValidateRows_(body.rows);
    } else tcFail_('BAD_REQUEST');
    lock = LockService.getScriptLock(); acquired = lock.tryLock(20000);
    if (!acquired) tcFail_('BUSY');
    return tcJson_({protocol: TC_PROTOCOL, ok: true, result: body.operation === 'sources' ? tcSources_(body.target) : body.operation === 'inspect' ? tcInspect_(body.targets.find(t => t.role === 'balance')) : tcAppend_(body.target.role, body.rows)});
  } catch (error) {
    const code = error && /^TC_[A-Z_]+$/.test(error.message) ? error.message.substring(3) : 'GOOGLE_ERROR';
    return tcJson_({protocol: TC_PROTOCOL, ok: false, error: code});
  } finally { if (acquired) lock.releaseLock(); }
}
function tcEqual_(candidate, expected) {
  if (typeof candidate !== 'string' || candidate.length !== 64 || expected.length !== 64) return false;
  let mismatch = 0;
  for (let i = 0; i < 64; i++) mismatch |= candidate.charCodeAt(i) ^ expected.charCodeAt(i);
  return mismatch === 0;
}
function tcValidateTarget_(target) {
  if (!target || typeof target.spreadsheetId !== 'string' || !/^[A-Za-z0-9_-]{1,200}$/.test(target.spreadsheetId) || !Number.isSafeInteger(target.sheetId) || target.sheetId < 0) tcFail_('WRONG_TARGET');
  if (target.role === 'balance') {
    // The bridge key authorizes reading any accessible Balance template; log write targets remain fixed.
    if ([TC_TARGETS.activity, TC_TARGETS.notifications].some(t => t.spreadsheetId === target.spreadsheetId && t.sheetId === target.sheetId)) tcFail_('WRONG_TARGET');
    return;
  }
  const expected = Object.prototype.hasOwnProperty.call(TC_TARGETS, target.role) ? TC_TARGETS[target.role] : null;
  if (!expected || target.spreadsheetId !== expected.spreadsheetId || target.sheetId !== expected.sheetId) tcFail_('WRONG_TARGET');
}
function tcSheet_(role, selected) {
  const target = selected || TC_TARGETS[role];
  const sheet = SpreadsheetApp.openById(target.spreadsheetId).getSheets().find(s => s.getSheetId() === target.sheetId);
  if (!sheet) tcFail_('WRONG_TARGET');
  // Ponytail: scans are capped at 50k rows. Archive old logs or add a durable index beyond this ceiling.
  if (sheet.getLastRow() > 50000) tcFail_('ROW_LIMIT');
  return sheet;
}
function tcLog_(role) {
  const sheet = tcSheet_(role);
  const header = sheet.getRange(1, 1, 1, 6).getValues()[0];
  if (!TC_HEADERS[role].every((text, i) => header[i] === text)) tcFail_('WRONG_TEMPLATE');
  const count = Math.max(0, sheet.getLastRow() - 1);
  const notes = count ? sheet.getRange(2, 1, count, 1).getNotes() : [];
  const keys = new Map();
  notes.forEach((row, i) => {
    if (typeof row[0] === 'string' && row[0].startsWith('TelegramControl:')) {
      if (keys.has(row[0])) tcFail_('CONFLICT');
      keys.set(row[0], i + 2);
    }
  });
  return {sheet: sheet, keys: keys};
}
function tcSources_(target) {
  const sheet = tcSheet_('balance', target);
  const values = sheet.getRange(1, 1, Math.max(1, sheet.getLastRow()), 7).getValues();
  if (!['ID', 'Tên', 'Link', 'Topic ID', 'Data Sheet', 'Enabled', 'Owner User ID'].every((header, i) => String(values[0][i]).trim() === header)) tcFail_('WRONG_TEMPLATE');
  const sources = [], seen = new Set();
  for (const row of values.slice(1)) {
    if (row.every(value => value === '')) continue;
    const enabled = String(row[5]).trim().toLowerCase();
    if (enabled === '' || enabled === 'false') continue;
    if (enabled !== 'true') tcFail_('WRONG_TEMPLATE');
    const link = String(row[2]).trim();
    const match = /^https:\/\/docs\.google\.com\/spreadsheets\/d\/([A-Za-z0-9_-]{1,200})(?:\/[^?#]*)?(?:\?([^#]*))?(?:#(.*))?$/.exec(link);
    if (!match) tcFail_('WRONG_TARGET');
    let sheetId = 0;
    for (const part of ((match[2] || '') + '&' + (match[3] || '')).split('&')) {
      if (!part.startsWith('gid=')) continue;
      if (!/^gid=[0-9]+$/.test(part)) tcFail_('WRONG_TARGET');
      sheetId = Number(part.substring(4));
    }
    let selected = {role: 'balance', spreadsheetId: match[1], sheetId: sheetId};
    tcValidateTarget_(selected);
    const name = String(row[4]).trim();
    if (name) {
      const tab = SpreadsheetApp.openById(selected.spreadsheetId).getSheets().find(s => s.getName() === name);
      if (!tab) tcFail_('WRONG_TARGET');
      selected.sheetId = tab.getSheetId(); tcValidateTarget_(selected);
    }
    const key = selected.spreadsheetId + ':' + selected.sheetId;
    if (seen.has(key)) tcFail_('CONFLICT');
    seen.add(key); sources.push({...selected, name: String(row[1]).trim(), ownerUserId: String(row[6]).trim()});
  }
  return {sources: sources};
}
function tcInspect_(target) {
  const balance = tcSheet_('balance', target);
  const values = balance.getRange(1, 1, Math.max(2, balance.getLastRow()), 9).getValues();
  const text = value => String(value || '').trim().replace(/\s+/g, ' ').toLowerCase();
  const header = (column, expected) => {
    const first = text(values[0][column]), second = text(values[1][column]);
    if (!second && first === expected) values[1][column] = values[0][column];
    return second === expected || (!second && (!first || first === expected));
  };
  const balanceHeader = text(values[0][2]).includes('số dư còn lại') || (text(values[0][2]) === 'balance' && text(values[0][1]) === 'total spend');
  if (!balanceHeader || !header(7, 'theo dõi số dư') || !header(8, 'đã set limit')) tcFail_('WRONG_TEMPLATE');
  return {balanceTitle: balance.getName(), balanceValues: values, activityKeys: Array.from(tcLog_('activity').keys.keys()), notificationKeys: Array.from(tcLog_('notifications').keys.keys())};
}
function tcValidateRows_(rows) {
  if (!Array.isArray(rows) || rows.length > 100 || new Set(rows.map(r => r && r.key)).size !== rows.length) tcFail_('BAD_REQUEST');
  rows.forEach(row => {
    if (!row || typeof row.key !== 'string' || !/^TelegramControl:[A-Za-z0-9_-]{1,64}:(activity|notifications):[1-9][0-9]*$/.test(row.key) ||
        !Array.isArray(row.cells) || row.cells.length !== 6 || row.cells.some(c => typeof c !== 'string' || c.length > 8192)) tcFail_('BAD_REQUEST');
  });
}
function tcAppend_(role, rows) {
  const log = tcLog_(role);
  const pending = [];
  for (const row of rows) {
    if (row.key.split(':')[2] !== role) tcFail_('BAD_REQUEST');
    if (log.keys.has(row.key)) {
      const existing = log.sheet.getRange(log.keys.get(row.key), 1, 1, 6).getValues()[0];
      if (existing.some((cell, i) => cell !== row.cells[i])) tcFail_('CONFLICT');
    } else pending.push(row);
  }
  if (log.sheet.getLastRow() + pending.length > 50000) tcFail_('ROW_LIMIT');
  if (pending.length) {
    const data = pending.map(row => ({values: row.cells.map((cell, i) => ({userEnteredValue: {stringValue: cell}, note: i === 0 ? row.key : ''}))}));
    // The script lock serializes retries; one atomic request stores values and dedup notes.
    Sheets.Spreadsheets.batchUpdate({requests: [{appendCells: {sheetId: TC_TARGETS[role].sheetId, rows: data, fields: 'userEnteredValue,note'}}]}, TC_TARGETS[role].spreadsheetId);
  }
  return {added: pending.length};
}
function tcFail_(code) { throw new Error('TC_' + code); }
function tcJson_(value) { return ContentService.createTextOutput(JSON.stringify(value)).setMimeType(ContentService.MimeType.JSON); }
