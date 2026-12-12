const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { DatabaseSync } = require('node:sqlite');
const { createApp } = require('./server');
const { importDesktop } = require('./import-telegram-admin');

const source = '-1001234567890';
const target = '-1001234567891';
const now = Date.UTC(2026, 11, 11, 3);

test('staff, group, topic, assignment, verification, test delivery, and incoming messages share persistent data', async () => {
  const sent = [];
  const edited = [];
  let updates = [];
  const app = createApp({
    database: ':memory:',
    secretStore: { seal: value => value, open: value => value },
    telegramControlNow: () => now,
    telegramControlRequest: async (_token, method, body) => {
      if (method === 'getMe') return { id: 123456, is_bot: true, username: 'TestAdminBot' };
      if (method === 'getWebhookInfo') return { url: '' };
      if (method === 'getUpdates') return updates.filter(update => update.update_id >= (body.offset || 0));
      if (method === 'getChatMember') return { status: 'member' };
      if (method === 'sendMessage') {
        sent.push(body);
        return { message_id: 99 + sent.length, chat: { id: Number(body.chat_id) }, message_thread_id: body.message_thread_id };
      }
      if (method === 'editMessageText') { edited.push(body); return { message_id: body.message_id }; }
      assert.fail(method);
    }
  });
  const request = (action, body) => app.dispatch('/api/telegram-admin/' + action, body);
  const sendTest = { id: '01234567-89ab-cdef-0123-456789abcdef', chat: source, topic: 25, content: '[TEST] Nội dung' };
  const taskList = filter => app.dispatch('/api/telegram-control/list', { filter });
  const update = (sequence, text, sender, extra = {}) => ({
    update_id: sequence,
    message: { message_id: sequence, chat: { id: Number(source), title: 'Khách', type: 'supergroup', is_forum: true },
      is_topic_message: true, message_thread_id: 25, from: { id: sender, first_name: 'Người gửi' }, date: now / 1000, text, ...extra }
  });
  try {
    await app.dispatch('/api/telegram-control/save', { token: '123456:abcdefghijklmnopqrstuvwxyz', groupInput: '', keywords: 'giúp', delay: 5 });
    for (const [chat, title] of [[source, 'Khách'], [target, 'Thông báo']]) await request('group-save', { chat, title, forum: true });
    await request('topic-save', { chat: source, title: 'Khách A', topic: 'https://t.me/c/1234567890/25' });
    await request('topic-save', { chat: target, title: 'CSKH - Chung', topic: '31' });
    await assert.rejects(request('topic-save', { chat: source, title: 'Lỗi', topic: 'https://t.me/c/1234567891/31' }), /nhóm khác/);
    const person = await request('staff-save', { name: 'Dương', uid: '777', username: '@duong', active: true, bot: true,
      topic: 'https://t.me/c/1234567891/31' });
    const staff = person.id;
    assert.equal((await request('staff', { query: 'duong' })).staff[0].name, 'Dương');
    assert.equal((await request('staff-details', { id: staff })).staff.destination_topic, 31);
    await assert.rejects(request('staff-save', { name: 'Trùng', uid: '777', active: true }), /đã được gán/);

    const link = { chat: source, topic: 25, enabled: true, types: ['Balance', 'Nhắc việc'] };
    await assert.rejects(request('assign', { staff, changes: [link, { ...link, topic: 999 }] }), /không còn phù hợp/);
    assert.equal((await request('staff-details', { id: staff })).assignments.length, 0);
    await request('assign', { staff, changes: [link] });
    await request('assign', { staff, changes: [{ chat: source, topic: 25, enabled: true }] });
    assert.deepEqual(JSON.parse((await request('catalog')).managers[0].types), ['Balance', 'Nhắc việc']);
    assert.equal((await request('staff-verify', { id: staff, chat: source })).status, 'Đã xác minh thành viên');
    assert.equal((await request('staff', {})).staff[0].verified, 'Đã xác minh thành viên');
    await request('follow', { changes: [{ chat: source, topic: 25, follow: true }] });
    assert.equal((await request('catalog')).topics.find(topic => topic.chat === source && topic.topic === 25).since, now / 1000);

    assert.equal((await request('delivery-test', { ...sendTest, staff })).state, 'preview');
    assert.equal(sent.length, 0);
    await assert.rejects(request('delivery-test', { ...sendTest, staff, live: true }), /Xác nhận/);
    await assert.rejects(request('delivery-test', { ...sendTest, staff, live: true, confirmed: true }), /đã ghi nhận/);
    const confirmation = { ...sendTest, id: '11234567-89ab-cdef-0123-456789abcdef', staff, live: true, confirmed: true };
    assert.equal((await request('delivery-test', confirmation)).state, 'sent');
    assert.deepEqual(sent[0], { chat_id: source, message_thread_id: 25, text: '[TEST] Nội dung' });

    updates = [update(1, 'Bạn giúp mình?', 778)];
    await app.pollTelegramControl();
    assert.equal((await taskList('open')).total, 1);
    assert.equal(sent.length, 1);
    assert.equal((await request('sent-history', {})).total, 0);
    const colleague = await request('staff-save', { name: 'B & C', uid: '779', active: true, chat: target, topic: '31' });
    await request('assign', { staff: colleague.id, changes: [link] });
    await request('notice-enabled', { enabled: true });
    updates = [update(2, 'Bạn kiểm tra giúp <nội dung>?', 778), update(3, 'Topic khác?', 778, { message_thread_id: 28 })];
    await app.pollTelegramControl();
    assert.equal((await taskList('open')).total, 2);
    assert.equal(sent.length, 2);
    assert.equal(sent[1].chat_id, target);
    assert.equal(sent[1].message_thread_id, 31);
    assert.match(sent[1].text, /tg:\/\/user\?id=777/);
    assert.match(sent[1].text, /&lt;nội dung&gt;/);
    updates = [update(4, 'Đã xử lý', 777, { reply_to_message: { message_id: 2 } })];
    await app.pollTelegramControl();
    assert.equal((await taskList('done')).tasks[0].message, 2);
    assert.equal(sent.length, 2);
    assert.equal(edited[0].chat_id, target);
    assert.match(edited[0].text, /Dương đã trả lời/);
    const replied = await request('sent-history', { filter: 'replied' });
    assert.equal(replied.total, 1);
    assert.equal(replied.items[0].name, 'Dương');
    assert.equal(replied.items[0].replied, now);
    assert.match(replied.items[0].preview, /<nội dung>/);
    await assert.rejects(request('ping', replied.items[0]), /đã trả lời/);
    const pending = await request('sent-history', { filter: 'pending' });
    assert.equal(pending.total, 1);
    const reminder = pending.items[0];
    assert.equal(reminder.uid, '779');
    assert.equal(reminder.destination, 'Thông báo / CSKH - Chung');
    await assert.rejects(request('ping', { id: reminder.id, uid: '123' }), /Không tìm thấy/);
    const firstPing = request('ping', reminder);
    await assert.rejects(request('ping', reminder), /trong phút/);
    await firstPing;
    assert.equal(sent.length, 3);
    assert.equal(sent[2].chat_id, target);
    assert.equal(sent[2].message_thread_id, 31);
    assert.equal(sent[2].reply_parameters.message_id, 101);
    assert.match(sent[2].text, /id=779">B &amp; C/);
    assert.doesNotMatch(sent[2].text, /id=777/);
    await request('staff-active', { id: staff, active: false });
    await assert.rejects(request('assign', { staff, changes: [link] }), /phải hoạt động/);
    await request('staff-delete', { id: colleague.id });
    await assert.rejects(request('ping', reminder), /Không tìm thấy/);
    await request('staff-delete', { id: staff });
    assert.equal((await request('staff', {})).total, 0);
    assert.equal((await request('catalog')).managers.length, 0);
  } finally { app.close(); }
});

test('desktop import preserves existing warehouse data and is idempotent', () => {
  const prefix = path.join(os.tmpdir(), 'tg-admin-' + require('node:crypto').randomUUID());
  const desktop = prefix + '-desktop.sqlite';
  const warehouse = prefix + '-warehouse.sqlite';
  try {
    const sourceDb = new DatabaseSync(desktop);
    sourceDb.exec([
      'CREATE TABLE Employees (Id,Name,TelegramUserId,Username,Active,CanUseBot,Deleted,NotificationChatId,NotificationTopicId)',
      "INSERT INTO Employees VALUES(1,'Kiều',999,'kieu',1,1,0,-1001234567890,25)",
      'CREATE TABLE TelegramGroups (ChatId,Title,Forum)',
      "INSERT INTO TelegramGroups VALUES(-1001234567890,'Khách',1)",
      'CREATE TABLE TelegramTopics (ChatId,TopicId,Title,Followed)',
      "INSERT INTO TelegramTopics VALUES(-1001234567890,25,'Topic A',1)",
      'CREATE TABLE Assignments (EmployeeId,ChatId,TopicId,NotificationTypes,Enabled)',
      "INSERT INTO Assignments VALUES(1,-1001234567890,25,'Balance,Thủ công',1)"
    ].join(';'));
    sourceDb.close();
    const initial = new DatabaseSync(warehouse);
    initial.exec('CREATE TABLE warehouse_sentinel (value); INSERT INTO warehouse_sentinel VALUES(99);');
    initial.close();
    assert.deepEqual(importDesktop(desktop, warehouse), { staff: 1, groups: 1, topics: 1, assignments: 1 });
    assert.deepEqual(importDesktop(desktop, warehouse), { staff: 0, groups: 0, topics: 0, assignments: 0 });
    const imported = new DatabaseSync(warehouse);
    assert.equal(imported.prepare('SELECT value FROM warehouse_sentinel').get().value, 99);
    assert.equal(imported.prepare('SELECT name FROM tg_admin_staff').get().name, 'Kiều');
    assert.equal(imported.prepare('SELECT enabled FROM tg_admin_assignments').get().enabled, 1);
    imported.close();
  } finally {
    for (const file of [desktop, warehouse]) fs.rmSync(file, { force: true });
  }
});

test('send-only mode connects a shared bot without reading or acknowledging Telegram updates', async () => {
  const requests = [];
  const app = createApp({
    database: ':memory:',
    secretStore: { seal: value => value, open: value => value },
    telegramControlRequest: async (_token, method) => {
      requests.push(method);
      if (method === 'getMe') return { id: 123456, is_bot: true, username: 'ExistingBot' };
      if (method === 'getWebhookInfo') return { url: 'https://example.invalid/hooks' };
      assert.fail('Unexpected call: ' + method);
    }
  });
  try {
    await app.dispatch('/api/telegram-control/save', { token: '123456:abcdefghijklmnopqrstuvwxyz', mode: 'send', groupInput: '', keywords: '', delay: 5 });
    await app.pollTelegramControl();
    assert.deepEqual(requests, ['getMe', 'getWebhookInfo']);
    assert.equal((await app.dispatch('/api/telegram-control/list')).mode, 'send');
    await assert.rejects(app.dispatch('/api/telegram-admin/catalog-sync'), /Chỉ gửi/);
  } finally { app.close(); }
});

test('disconnecting the web bot preserves tracking settings and the shared Telegram bot', async () => {
  const calls = [];
  const token = '123456:abcdefghijklmnopqrstuvwxyz';
  const app = createApp({
    database: ':memory:',
    secretStore: { seal: value => value, open: value => value },
    telegramControlRequest: async (usedToken, method) => {
      assert.equal(usedToken, token);
      calls.push(method);
      if (method === 'getMe') return { id: 123456, is_bot: true, username: 'ExistingBot' };
      if (method === 'getWebhookInfo') return { url: '' };
      assert.fail('Unexpected request ' + method);
    }
  });
  const route = (name, body) => app.dispatch('/api/telegram-control/' + name, body);
  const settings = { token, mode: 'send', groupInput: '', keywords: 'nhờ kiểm tra', delay: 9 };
  try {
    await route('save', settings);
    const before = await route('bot-status');
    assert.equal(before.username, 'ExistingBot');
    assert.equal(before.botWebhook, false);
    assert.ok(before.botVerifiedAt > 0);
    assert.ok(!JSON.stringify(before).includes(token));
    calls.length = 0;
    await route('bot-disconnect');
    await app.pollTelegramControl();
    assert.deepEqual(await route('bot-status'), { username: '' });
    const list = await route('list');
    assert.equal(list.username, '');
    assert.equal(list.mode, 'send');
    assert.equal(list.keywords, settings.keywords);
    assert.equal(list.delay, settings.delay);
    await assert.rejects(route('save', { ...settings, token: '' }), /Token/);
    assert.deepEqual(calls, []);
    await route('save', settings);
    assert.equal((await route('list')).username, 'ExistingBot');
    assert.deepEqual(calls, ['getMe', 'getWebhookInfo']);
  } finally { app.close(); }
});

test('dedicated reader sends new source messages with the shared Balance bot and preserves separate checkpoints', async () => {
  const senderToken = '111111:abcdefghijklmnopqrstuvwxyz';
  const readerToken = '222222:abcdefghijklmnopqrstuvwxyz';
  const calls = [];
  const sends = [];
  let time = now;
  let updateId = 1;
  let updates = [];
  const app = createApp({
    database: ':memory:',
    secretStore: { seal: value => value, open: value => value },
    telegramControlNow: () => time,
    telegramControlRequest: async (token, method, body) => {
      calls.push({ token, method, body });
      const own = token === senderToken ? { id: 111111, username: 'CurrentBalanceBot' } : { id: 222222, username: 'DedicatedReaderBot' };
      if (method === 'getMe') return { ...own, is_bot: true, can_read_all_group_messages: token === readerToken };
      if (method === 'getWebhookInfo') return { url: '' };
      if (method === 'getChatMember') return { status: 'member' };
      if (method === 'getChat') return { id: Number(body.chat_id), is_forum: true };
      if (method === 'getUpdates') {
        assert.equal(token, readerToken);
        return updates.filter(update => update.update_id >= (body.offset || 0));
      }
      if (method === 'sendMessage') {
        assert.equal(token, senderToken);
        sends.push(body);
        return { message_id: sends.length, chat: { id: Number(body.chat_id) }, message_thread_id: body.message_thread_id };
      }
      assert.fail(method);
    }
  });
  const action = (name, body) => app.dispatch('/api/telegram-admin/' + name, body);
  const newMessage = (text, date) => {
    const id = updateId++;
    return { update_id: id, message: {
      message_id: id, chat: { id: Number(source), type: 'supergroup', is_forum: true, title: 'Nguồn khách' },
      message_thread_id: 25, is_topic_message: true, from: { id: 8081, first_name: 'Khách' }, text, date
    } };
  };
  try {
    await app.dispatch('/api/telegram-control/save', { token: senderToken, mode: 'send', groupInput: '', keywords: 'giúp', delay: 5 });
    for (const [chat, title] of [[source, 'Nguồn khách'], [target, 'Nhóm nhận']]) await action('group-save', { chat, title, forum: true });
    for (const [chat, topic, title] of [[source, '25', 'Khách A'], [target, '182', 'Đích Dương'], [target, '132', 'CSKH - Chung']]) {
      await action('topic-save', { chat, topic, title });
    }
    await action('follow', { changes: [{ chat: source, topic: 25, follow: true }] });
    const duongDestination = '-1000000000789';
    const duong = await action('staff-save', { name: 'Dương', uid: '10101', active: true, bot: true, topic: 'T.ME/c/789/182/400' });
    await assert.rejects(action('staff-save', {
      id: duong.id, name: 'Dương', uid: '10101', active: true, bot: true, chat: target, topic: 't.me/c/789/182'
    }), /nhóm khác/);
    const staff = (await action('staff-details', { id: duong.id })).staff;
    assert.equal(staff.destination, duongDestination);
    assert.equal(staff.destination_topic, 182);
    assert.equal(staff.bot, 1);
    assert.equal((await action('catalog')).groups.some(group => group.chat === duongDestination), false);
    const admin = await action('staff-save', { name: 'Admin Reader', uid: '10102', active: true });
    for (const person of [duong, admin]) {
      await action('assign', { staff: person.id, changes: [{ chat: source, topic: 25, enabled: true }] });
    }
    await action('routing-save', { enabled: true, chat: target, topic: '132' });
    await assert.rejects(app.dispatch('/api/telegram-control/reader-save', { token: senderToken }), /khác bot gửi/);
    const missing = await action('permissions');
    assert.match(missing.sources[0].issue, /Chưa kết nối bot đọc/);
    time += 60_000;
    await app.dispatch('/api/telegram-control/reader-save', { token: readerToken });
    const verified = await action('permissions');
    assert.equal(verified.readerUsername, 'DedicatedReaderBot');
    assert.equal(verified.senderUsername, 'CurrentBalanceBot');
    assert.equal(verified.sources[0].issue, '');
    assert.deepEqual(verified.targets.map(person => person.destination.topic), [182, 132]);
    assert.equal(verified.targets.every(person => person.issue === ''), true);
    updates = [newMessage('Tin trước khi bật bot?', now / 1000), newMessage('Kiểm tra giúp?', time / 1000)];
    await app.pollTelegramControl();
    await app.pollTelegramControl();
    await app.pollTelegramControl();
    const history = await app.dispatch('/api/telegram-control/list');
    assert.equal(history.readerUsername, 'DedicatedReaderBot');
    assert.equal(history.mode, 'send');
    assert.equal(history.total, 1);
    assert.deepEqual(sends.map(message => [message.chat_id, message.message_thread_id]), [[duongDestination, 182], [target, 132]]);
    assert.match(sends[0].text, /tg:\/\/user\?id=10101/);
    assert.match(sends[1].text, /tg:\/\/user\?id=10102/);
    assert.deepEqual(calls.filter(call => call.method === 'getUpdates').map(call => call.body.offset), [undefined, 3, 3]);
    assert.equal(JSON.stringify(history).includes(readerToken), false);
  } finally {
    app.close();
  }
});
