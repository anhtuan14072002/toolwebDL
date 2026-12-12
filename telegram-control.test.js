const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { DatabaseSync } = require('node:sqlite');
const { createApp } = require('./server');
const { createPortableStore } = require('./portable-secret-store');

const chatId = -1001234567890;
const token = '123456789:abcdefghijklmnopqrstuvwxyz';
const start = Date.UTC(2026, 11, 11, 3);

test('Telegram Control ingests only selected new messages and preserves encrypted tasks and cursor after restart', async () => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'warehouse-tg-test-'));
  const database = path.join(folder, 'warehouse.sqlite');
  let time = start;
  const offsets = [];
  const message = (id, overrides = {}) => ({
    update_id: id + 1000,
    message: {
      chat: { id: chatId, type: 'supergroup' },
      message_id: id, date: start / 1000, is_topic_message: true, message_thread_id: 25,
      from: { first_name: 'Khách hàng' }, text: 'Nhờ anh KIEM TRA GIUP <b>tài liệu</b>',
      ...overrides
    }
  });
  const original = message(1);
  let updates = [
    original,
    message(2, { message_thread_id: 26 }),
    message(3, { date: start / 1000 - 1 }),
    message(4, { from: { is_bot: true } }),
    message(5, { text: 'Chào cả nhà' }),
    message(6, { text: 'Có ai xem được không？' }),
    message(7, { chat: { id: chatId - 1 } })
  ];
  const request = async (credential, method, params) => {
    assert.equal(credential, token);
    switch (method) {
      case 'getMe': return { id: 123456789, is_bot: true, username: 'TestReplyBot', can_read_all_group_messages: true };
      case 'getWebhookInfo': return { url: '' };
      case 'getChat': return { id: chatId, title: 'Nhóm hỗ trợ', type: 'supergroup', is_forum: true };
      case 'getChatMember': return { status: 'member' };
      case 'getUpdates':
        offsets.push(params.offset);
        assert.deepEqual(params.allowed_updates, ['message']);
        return updates;
      default: assert.fail('Unexpected method ' + method);
    }
  };
  const options = {
    database, secretStore: createPortableStore('7'.repeat(64)),
    telegramControlNow: () => time, telegramControlRequest: request
  };
  let app = createApp(options);
  const list = filter => app.dispatch('/api/telegram-control/list', { filter });
  const change = (id, action, minutes) => app.dispatch('/api/telegram-control/change', { id, action, minutes });
  try {
    assert.equal((await list()).total, 0);
    await app.dispatch('/api/telegram-control/save', { token, groupInput: chatId + ':25', keywords: 'kiểm tra giúp', delay: 5 });
    await Promise.all([app.pollTelegramControl(), app.pollTelegramControl()]);
    const initial = await list();
    assert.deepEqual(offsets, [undefined]);
    assert.equal(initial.total, 2);
    assert.equal(initial.username, 'TestReplyBot');
    assert.equal(JSON.stringify(initial).includes(token), false);
    const task = initial.tasks.find(task => task.message === 1);
    assert.equal(task.reason, 'Từ khóa: kiểm tra giúp');
    assert.equal(task.link, 'https://t.me/c/1234567890/25/1');
    assert.equal(task.due, time + 5 * 60000);

    const raw = new DatabaseSync(database, { readOnly: true });
    try {
      assert.equal(raw.prepare('SELECT content FROM tg_control_tasks WHERE id=?').get(task.id).content.includes('tài liệu'), false);
      assert.notEqual(raw.prepare('SELECT secret FROM tg_control_connection').get().secret, token);
    } finally { raw.close(); }

    await change(task.id, 'start');
    assert.equal((await list('in_progress')).total, 1);
    time += 60000;
    await change(task.id, 'snooze', 30);
    assert.equal((await list('snoozed')).tasks[0].due, time + 30 * 60000);
    await change(task.id, 'done');
    await assert.rejects(change(task.id, 'ignore'), /Trạng thái tin đã đổi/);
    assert.equal((await list('done')).total, 1);
    app.close();
    app = createApp(options);

    updates = [original, message(8, { message_id: 1 }), message(9, {text: 'Mình gửi câu hỏi mới?'})];
    await app.pollTelegramControl();
    assert.deepEqual(offsets, [undefined, 1008]);
    assert.equal((await list('all')).total, 3);
    assert.equal((await list('done')).tasks[0].preview, task.preview);
    await change(task.id, 'reopen');
    assert.equal((await list('active')).total, 3);
    await change(task.id, 'ignore');
    assert.equal((await list('ignored')).total, 1);
  } finally {
    app.close();
    fs.rmSync(folder, { recursive: true, force: true });
  }
});

test('Telegram Control keeps its configuration unchanged for webhook or invalid scope', async () => {
  let calls = 0;
  const app = createApp({
    database: ':memory:',
    telegramControlRequest: async (_token, method) => {
      calls += 1;
      if (method === 'getMe') return { id: 123456789, is_bot: true, username: 'TestReplyBot' };
      return { url: 'https://example.invalid/telegram' };
    }
  });
  try {
    const options = { token, keywords: '', delay: 5 };
    await assert.rejects(app.dispatch('/api/telegram-control/save', { ...options, groupInput: '123' }), /Group ID âm/);
    assert.equal(calls, 0);
    await assert.rejects(app.dispatch('/api/telegram-control/save', { ...options, groupInput: String(chatId) }), /đang có webhook/);
    assert.equal((await app.dispatch('/api/telegram-control/list')).username, '');
  } finally { app.close(); }
});
