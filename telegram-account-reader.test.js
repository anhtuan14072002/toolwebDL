const test = require('node:test');
const assert = require('node:assert/strict');
const { DatabaseSync } = require('node:sqlite');
const { createTelegramAccountReader, normalizeGroupMessage } = require('./telegram-account-reader');

test('account Reader maps a private forum group and its direct reply to the web routing identifiers', () => {
  const timestamp = new Date('2026-12-11T10:00:00Z');
  const raw = { chatId: BigInt('-1001234567890'), id: 97, date: timestamp, isGroup: true,
    senderId: 951n, sender: { firstName: 'Dương' }, replyTo: { forumTopic: true, replyToTopId: 25, replyToMsgId: 83 },
    message: 'Đã trả lời' };
  const group = { title: 'Khách A', forum: 1 };
  const message = normalizeGroupMessage(raw, group);
  assert.equal(message.chat.id, -1001234567890);
  assert.equal(message.chat.type, 'supergroup');
  assert.equal(message.date, 1796983200);
  assert.equal(message.message_thread_id, 25);
  assert.equal(message.reply_to_message.message_id, 83);
  assert.equal(message.from.id, 951);
  assert.equal(normalizeGroupMessage({ ...raw, isPrivate: true }, group), null);
  assert.equal(normalizeGroupMessage({ ...raw, sender: { bot: true } }, group), null);
  assert.equal(normalizeGroupMessage(raw, null), null);
  assert.equal(normalizeGroupMessage({ ...raw, replyTo: undefined }, group).message_thread_id, 1);
  assert.equal(normalizeGroupMessage({ ...raw, chatId: -1234n, replyTo: undefined }, { ...group, forum: 0 }).message_thread_id, 0);
});

test('account Reader configuration is encrypted and returned status omits application credentials', () => {
  const db = new DatabaseSync(':memory:');
  try {
    const secretStore = { seal: value => Buffer.from(value).toString('base64'), open: value => Buffer.from(value, 'base64').toString() };
    const reader = createTelegramAccountReader({ db, secretStore });
    const apiHash = '0'.repeat(32);
    reader.configure({ apiId: 123456, apiHash });
    const state = reader.status();
    assert.equal(state.configured, true);
    assert.equal(state.enrolled, false);
    assert.equal(JSON.stringify(state).includes(apiHash), false);
    assert.equal(db.prepare('SELECT secret FROM tg_account_reader').get().secret.includes(apiHash), false);
  } finally {
    db.close();
  }
});
