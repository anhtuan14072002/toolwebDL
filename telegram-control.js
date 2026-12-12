const { randomBytes } = require('node:crypto');
const { createPortableStore } = require('./portable-secret-store');
const { createTelegramAdmin } = require('./telegram-admin');
const { createTelegramAccountReader } = require('./telegram-account-reader');

const defaultKeywords = 'kiểm tra giúp;hỗ trợ;cho em xin;nhờ anh;nhờ chị;giúp em;giúp mình;check giúp;cập nhật giúp;vui lòng;please;can you;could you';
const minute = 60_000;
const validBotToken = /^\d{5,16}:[A-Za-z0-9_-]{20,100}$/;
const validBot = bot => bot?.is_bot === true && Number.isSafeInteger(bot.id) && bot.id > 0 &&
  /^[a-zA-Z0-9_]{5,32}$/.test(bot.username || '');
const filters = new Set(['active', 'open', 'in_progress', 'snoozed', 'done', 'ignored', 'all']);

function normalize(text) {
  return text.toLowerCase().normalize('NFD').replace(/\p{Mn}/gu, '').replaceAll('đ', 'd');
}

function parseGroups(input) {
  if (typeof input !== 'string' || input.length > 4000) throw Error('Danh sách nhóm không hợp lệ.');
  const groups = new Map();
  for (const line of input.split(/\r?\n/).map(line => line.trim()).filter(Boolean)) {
    const [id, topicList = '', extra] = line.split(':').map(part => part.trim());
    if (!/^-[1-9]\d{0,14}$/.test(id) || extra !== undefined || groups.has(id)) {
      throw Error('Mỗi dòng cần một Group ID âm duy nhất, có thể thêm : và danh sách Topic ID.');
    }
    const topics = topicList ? topicList.split(',').map(topic => Number(topic.trim())) : [];
    if (topics.length > 100 || topics.some(topic => !Number.isSafeInteger(topic) || topic < 1 || topic > 2147483647)) {
      throw Error('Topic ID phải là số nguyên dương, ngăn cách bằng dấu phẩy.');
    }
    groups.set(id, [...new Set(topics)].sort((a, b) => a - b));
  }
  if (groups.size > 12) throw Error('Nhập tối đa 12 nhóm trong cấu hình nhanh.');
  return groups;
}

function messageLink(chat, messageId, topic) {
  const channelId = String(chat.id).match(/^-100([1-9]\d*)$/)?.[1];
  if (chat.type !== 'supergroup' || !channelId) return null;
  return 'https://t.me/c/' + channelId + (topic > 1 ? '/' + topic : '') + '/' + messageId;
}

async function telegramRequest(token, method, body) {
  const response = await fetch('https://api.telegram.org/bot' + token + '/' + method, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    redirect: 'error',
    signal: AbortSignal.timeout(8000)
  });
  const payload = await response.json();
  if (!response.ok || payload.ok !== true) {
    if (response.status === 409) throw Error('Bot đang được dùng ở một tiến trình khác hoặc có webhook.');
    throw Error('Telegram từ chối yêu cầu. Kiểm tra token, Group ID và quyền của bot.');
  }
  return payload.result;
}

function createTelegramControl({ db, secretStore, request = telegramRequest, now = Date.now }) {
  db.exec(
    'CREATE TABLE IF NOT EXISTS tg_control_connection (' +
    'id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL, settings TEXT NOT NULL,' +
    'cursor INTEGER, last_poll INTEGER, error TEXT NOT NULL DEFAULT ' + "''" + ');' +
    'CREATE TABLE IF NOT EXISTS tg_control_reader (' +
    'id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL, bot_id INTEGER NOT NULL, username TEXT NOT NULL,' +
    "cursor INTEGER, last_poll INTEGER, error TEXT NOT NULL DEFAULT '', since INTEGER NOT NULL);" +
    'CREATE TABLE IF NOT EXISTS tg_control_key (id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL);' +
    'CREATE TABLE IF NOT EXISTS tg_control_tasks (' +
    'id INTEGER PRIMARY KEY, chat TEXT NOT NULL, message INTEGER NOT NULL, topic INTEGER NOT NULL,' +
    'content TEXT NOT NULL, received INTEGER NOT NULL, due INTEGER NOT NULL, status TEXT NOT NULL,' +
    'UNIQUE(chat,message));' +
    'CREATE INDEX IF NOT EXISTS tg_control_tasks_received ON tg_control_tasks(received DESC,id DESC);'
  );
  const getConnection = db.prepare('SELECT * FROM tg_control_connection WHERE id=1');
  const getReader = db.prepare('SELECT * FROM tg_control_reader WHERE id=1');
  const stores = [
    { advance: db.prepare("UPDATE tg_control_connection SET cursor=?,last_poll=?,error='' WHERE id=1"), fail: db.prepare('UPDATE tg_control_connection SET error=? WHERE id=1') },
    { advance: db.prepare("UPDATE tg_control_reader SET cursor=?,last_poll=?,error='' WHERE id=1"), fail: db.prepare('UPDATE tg_control_reader SET error=? WHERE id=1') }
  ];
  const insertTask = db.prepare(
    "INSERT INTO tg_control_tasks(chat,message,topic,content,received,due,status) VALUES(?,?,?,?,?,?,'open') ON CONFLICT(chat,message) DO NOTHING"
  );
  let worker;
  let configuring = false;
  let contentStore;
  const tokenCache = new Map();
  let permissionCheck;
  const admin = createTelegramAdmin(db, { callBot, now, unprotectNotice: content => encryptedContent().open(content) });
  const account = createTelegramAccountReader({ db, secretStore, now, findGroup: id => admin.sourceGroup(id), onMessage: message => {
    const connection = getConnection.get();
    if (!connection) return;
    ingest([{ update_id: 0, message }], JSON.parse(connection.settings), null, null, 0, Boolean(connection.secret));
  } });
  const savedSettings = getConnection.get();
  if (savedSettings) admin.seedLegacy(JSON.parse(savedSettings.settings).groups);

  async function callBot(method, body) {
    const config = getConnection.get();
    if (!config?.secret) throw Error('Kết nối bot trong Cài đặt trước.');
    return request(tokenFor(config.secret), method, body);
  }

  function encryptedContent() {
    if (contentStore) return contentStore;
    db.prepare('INSERT OR IGNORE INTO tg_control_key VALUES(1,?)').run(
      secretStore.seal(randomBytes(32).toString('hex'))
    );
    contentStore = createPortableStore(secretStore.open(db.prepare('SELECT secret FROM tg_control_key').get().secret));
    return contentStore;
  }

  function tokenFor(secret) {
    if (!tokenCache.has(secret)) {
      const token = secretStore.open(secret);
      if (tokenCache.size >= 2) tokenCache.delete(tokenCache.keys().next().value);
      tokenCache.set(secret, token);
    }
    return tokenCache.get(secret);
  }

  async function save(body) {
    if (configuring) throw Error('Đang kiểm tra cấu hình bot.');
    configuring = true;
    try {
      await worker;
      const previous = getConnection.get();
      const previousSettings = previous ? JSON.parse(previous.settings) : null;
      const { groupInput, keywords, delay } = body;
      const mode = body.mode ?? previousSettings?.mode ?? 'poll';
      if (!['send', 'poll'].includes(mode)) throw Error('Chế độ kết nối bot không hợp lệ.');
      if (mode === 'poll' && previousSettings?.mode === 'send' && account.status().configured) {
        throw Error('Giữ bot Balance ở chế độ Chỉ gửi và kết nối tài khoản Telegram Reader để nhận tin.');
      }
      const groupIds = parseGroups(groupInput);
      if (typeof keywords !== 'string' || keywords.length > 4000 || !Number.isInteger(delay) || delay < 1 || delay > 1440) {
        throw Error('Nhập thời gian nhắc từ 1 đến 1440 phút và tối đa 4000 ký tự từ khóa.');
      }
      const suppliedToken = typeof body.token === 'string' ? body.token.trim() : '';
      const token = suppliedToken || (previous?.secret && tokenFor(previous.secret));
      if (!validBotToken.test(token || '')) throw Error('Token bot Telegram không hợp lệ.');
      let bot;
      let webhook;
      const groups = [];
      try {
        bot = await request(token, 'getMe', {});
        if (!validBot(bot)) {
          throw Error('Token chưa xác thực được bot Telegram.');
        }
        if (getReader.get()?.bot_id === bot.id) throw Error('Bot gửi phải khác bot đọc riêng.');
        webhook = await request(token, 'getWebhookInfo', {});
        if (webhook.url && mode === 'poll') throw Error('Bot đang có webhook. Dùng chế độ Chỉ gửi hoặc kết nối bot nhận tin riêng.');
        for (const [id, topics] of mode === 'poll' ? groupIds : []) {
          const chat = await request(token, 'getChat', { chat_id: id });
          if (!['group', 'supergroup'].includes(chat.type) || String(chat.id) !== id) {
            throw Error('Chỉ hỗ trợ nhóm hoặc supergroup Telegram.');
          }
          const member = await request(token, 'getChatMember', { chat_id: id, user_id: bot.id });
          if (!['administrator', 'creator', 'member'].includes(member.status)) throw Error('Bot chưa tham gia nhóm ' + id + '.');
          if (member.status === 'member' && bot.can_read_all_group_messages !== true) {
            throw Error('Bot cần quyền quản trị hoặc tắt Group Privacy để đọc tin nhóm ' + id + '.');
          }
          if (topics.length && chat.is_forum !== true) throw Error('Nhóm ' + id + ' chưa bật topic.');
          const existing = previousSettings?.botId === bot.id && previousSettings.groups.find(group => group.id === id);
          const since = existing && JSON.stringify(existing.topics) === JSON.stringify(topics) ? existing.since : Math.floor(now() / 1000);
          groups.push({ id, title: String(chat.title || id).slice(0, 160), forum: chat.is_forum === true, topics, since });
        }
      } catch (error) {
        if (error.message.includes(token)) throw Error('Không thể kết nối Telegram.');
        throw error;
      }
      const settings = { botId: bot.id, username: bot.username, mode, groups: mode === 'send' ? previousSettings?.groups ?? [] : groups, keywords: keywords.trim(), delay, verifiedAt: now(), webhook: Boolean(webhook.url) };
      const sameBot = previousSettings?.botId === bot.id;
      const secret = suppliedToken ? secretStore.seal(token) : previous.secret;
      db.prepare(
        "INSERT INTO tg_control_connection VALUES(1,?,?,?,?,'') ON CONFLICT(id) DO UPDATE SET secret=excluded.secret,settings=excluded.settings,cursor=excluded.cursor,last_poll=excluded.last_poll,error=''"
      ).run(secret, JSON.stringify(settings), sameBot ? previous.cursor : null, sameBot ? previous.last_poll : null);
      admin.seedLegacy(groups);
      return { ok: true, username: settings.username, botVerifiedAt: settings.verifiedAt, botWebhook: settings.webhook };
    } finally {
      configuring = false;
    }
  }

  async function botStatus() {
    const config = getConnection.get();
    if (!config?.secret) return { username: '' };
    const token = tokenFor(config.secret);
    const [bot, webhook] = await Promise.all([request(token, 'getMe', {}), request(token, 'getWebhookInfo', {})]);
    if (!validBot(bot)) throw Error('Không xác minh được bot Telegram.');
    if (getConnection.get()?.secret !== config.secret) return { username: '' };
    return { username: bot.username, botVerifiedAt: now(), botWebhook: Boolean(webhook.url) };
  }

  async function disconnectBot() {
    if (configuring) throw Error('Đang cập nhật cấu hình bot.');
    configuring = true;
    try {
      await worker;
      const config = getConnection.get();
      if (config?.secret) {
        db.prepare("UPDATE tg_control_connection SET secret='',error='' WHERE id=1").run();
        tokenCache.delete(config.secret);
      }
      return { ok: true };
    } finally {
      configuring = false;
    }
  }

  async function saveReader({ token: input }) {
    if (configuring) throw Error('Đang kiểm tra cấu hình bot.');
    configuring = true;
    try {
      await worker;
      const config = getConnection.get();
      if (!config?.secret) throw Error('Kết nối bot gửi trước.');
      const token = typeof input === 'string' ? input.trim() : '';
      if (!validBotToken.test(token)) throw Error('Token bot đọc không hợp lệ.');
      const reader = await request(token, 'getMe', {});
      if (!validBot(reader)) throw Error('Telegram chưa xác nhận bot đọc.');
      if (reader.id === JSON.parse(config.settings).botId) throw Error('Bot đọc phải khác bot gửi đang dùng cho Balance.');
      const webhook = await request(token, 'getWebhookInfo', {});
      if (webhook.url) throw Error('Bot đọc đang có webhook. Dùng bot dành riêng cho web.');
      const previous = getReader.get();
      const sameBot = previous?.bot_id === reader.id;
      db.prepare("INSERT INTO tg_control_reader VALUES(1,?,?,?,?,?,'',?) ON CONFLICT(id) DO UPDATE SET secret=excluded.secret,bot_id=excluded.bot_id,username=excluded.username,cursor=excluded.cursor,last_poll=excluded.last_poll,error=excluded.error,since=excluded.since")
        .run(secretStore.seal(token), reader.id, reader.username, sameBot ? previous.cursor : null, sameBot ? previous.last_poll : null, sameBot ? previous.since : Math.floor(now() / 1000));
      return { username: reader.username };
    } finally {
      configuring = false;
    }
  }

  function ingest(updates, settings, cursor, store, sourceSince, notify = true) {
    if (!Array.isArray(updates)) throw Error('Telegram trả dữ liệu không hợp lệ.');
    const groupById = new Map(settings.groups.map(group => [group.id, group]));
    const keywords = settings.keywords.split(';').map(keyword => [keyword.trim(), normalize(keyword.trim())]).filter(([, value]) => value);
    db.exec('BEGIN');
    try {
      for (const update of updates) {
        if (!Number.isSafeInteger(update.update_id) || (cursor !== null && update.update_id < cursor)) continue;
        cursor = update.update_id + 1;
        const message = update.message;
        const source = admin.discover(message);
        if (!source || !Number.isSafeInteger(message.message_id) || message.message_id < 1 ||
            !Number.isSafeInteger(message.date) || message.from?.is_bot || message.from?.id === settings.botId || message.sender_chat || message.via_bot) continue;
        const { chat, topic } = source;
        const group = groupById.get(chat);
        const since = source.managed ? source.since : group?.topics.length && !group.topics.includes(topic) ? 0 : group?.since;
        if (!since || message.date < Math.max(since, sourceSince)) continue;
        if (admin.handleReply(message, source)) continue;
        if (notify) admin.queueNotice(message, source, content => encryptedContent().seal(content), messageLink(message.chat, message.message_id, topic));
        const text = (message.text || message.caption || '').trim();
        if (!text) continue;
        const matched = keywords.find(([, value]) => normalize(text).includes(value));
        const reason = /[?？]/.test(text) ? 'Có câu hỏi' : matched ? 'Từ khóa: ' + matched[0] : '';
        if (!reason) continue;
        const sender = [message.from?.first_name, message.from?.last_name].filter(Boolean).join(' ').slice(0, 160);
        const content = encryptedContent().seal(JSON.stringify({
          sender, preview: text.slice(0, 1200), reason, link: messageLink(message.chat, message.message_id, topic)
        }));
        const received = message.date * 1000;
        insertTask.run(chat, message.message_id, topic, content, received, received + settings.delay * minute);
      }
      store?.advance.run(cursor, now());
      db.exec('COMMIT');
    } catch (error) {
      db.exec('ROLLBACK');
      contentStore = undefined;
      throw error;
    }
  }

  function poll() {
    if (configuring || worker) return worker;
    const config = getConnection.get();
    if (!config) return;
    const session = account.status();
    if (session.enrolled) {
      account.resume().catch(() => {});
      if (session.connected && config.secret) worker = admin.sendNotice(content => encryptedContent().open(content)).catch(() => {}).finally(() => { worker = undefined; });
      return worker;
    }
    const settings = JSON.parse(config.settings);
    const reader = getReader.get();
    if (!reader && (!config.secret || settings.mode === 'send')) return;
    const source = reader ?? config;
    const store = stores[Number(Boolean(reader))];
    worker = (async () => {
      try {
        const cursor = source.last_poll && now() - source.last_poll > 6 * 24 * 60 * minute ? null : source.cursor;
        const params = { limit: 100, timeout: 0, allowed_updates: ['message'] };
        if (cursor !== null) params.offset = cursor;
        const updates = await request(tokenFor(source.secret), 'getUpdates', params);
        ingest(updates, settings, cursor, store, reader?.since ?? 0, Boolean(config.secret));
      } catch (error) {
        const message = error.message === 'Bot đang được dùng ở một tiến trình khác hoặc có webhook.'
          ? error.message : 'Không nhận được tin Telegram. Kiểm tra kết nối và cấu hình bot.';
        store.fail.run(message);
      }
      if (config.secret) await admin.sendNotice(content => encryptedContent().open(content)).catch(() => {});
    })().finally(() => { worker = undefined; });
    return worker;
  }

  function list({ filter = 'active', page = 1 }) {
    if (!filters.has(filter) || !Number.isSafeInteger(page) || page < 1 || page > 100000) throw Error('Bộ lọc không hợp lệ.');
    const config = getConnection.get();
    const settings = config ? JSON.parse(config.settings) : { username: '', groups: [], keywords: defaultKeywords, delay: 5 };
    const scope = "WHERE (?='all' OR status=? OR (?='active' AND status IN ('open','in_progress','snoozed')))";
    const counts = { open: 0, in_progress: 0, snoozed: 0, done: 0, ignored: 0 };
    for (const { status, count } of db.prepare('SELECT status, COUNT(*) AS count FROM tg_control_tasks GROUP BY status').all()) {
      counts[status] = count;
    }
    counts.active = counts.open + counts.in_progress + counts.snoozed;
    counts.all = counts.active + counts.done + counts.ignored;
    const total = counts[filter];
    const tasks = db.prepare('SELECT * FROM tg_control_tasks ' + scope + ' ORDER BY received DESC,id DESC LIMIT 30 OFFSET ?')
      .all(filter, filter, filter, (page - 1) * 30)
      .map(({ content, ...row }) => ({ ...row, ...JSON.parse(encryptedContent().open(content)),
        group: admin.groupTitle(row.chat) || settings.groups.find(group => group.id === row.chat)?.title || row.chat }));
    const { groups, keywords, delay } = settings;
    const username = config?.secret ? settings.username : '';
    const reader = getReader.get();
    const source = reader ?? config;
    return { tasks, total, counts, page, groups, trackedGroupCount: admin.trackedGroupIds(groups).size, keywords, delay, username,
      mode: settings.mode ?? (account.status().configured ? 'send' : 'poll'), botVerifiedAt: username ? settings.verifiedAt : undefined,
      botWebhook: username ? settings.webhook : undefined, readerUsername: reader?.username, lastPoll: source?.last_poll, error: source?.error };
  }

  function change({ id, action, minutes = 15 }) {
    if (!Number.isSafeInteger(id) || id < 1) throw Error('Tin nhắn không hợp lệ.');
    const task = db.prepare('SELECT status,due FROM tg_control_tasks WHERE id=?').get(id);
    if (!task) throw Error('Không tìm thấy tin nhắn.');
    const statuses = { start: 'in_progress', snooze: 'snoozed', done: 'done', ignore: 'ignored', reopen: 'open' };
    if (!Object.hasOwn(statuses, action)) throw Error('Thao tác không hợp lệ.');
    const closed = ['done', 'ignored'].includes(task.status);
    if (closed !== (action === 'reopen')) throw Error('Trạng thái tin đã đổi. Hãy tải lại danh sách.');
    if (action === 'snooze' && (!Number.isInteger(minutes) || minutes < 1 || minutes > 1440)) throw Error('Nhập thời gian từ 1 đến 1440 phút.');
    const due = action === 'snooze' ? now() + minutes * minute : action === 'reopen' ? now() : task.due;
    db.prepare('UPDATE tg_control_tasks SET status=?,due=? WHERE id=?').run(statuses[action], due, id);
    return { ok: true };
  }

  async function checkPermissions(config, reader, groups) {
    const settings = config ? JSON.parse(config.settings) : {};
    const readerToken = reader ? tokenFor(reader.secret) : config?.secret && settings.mode !== 'send' ? tokenFor(config.secret) : null;
    const senderToken = config?.secret ? tokenFor(config.secret) : null;
    function identify(token) {
      return token ? request(token, 'getMe', {}).catch(() => null) : Promise.resolve(null);
    }
    const [readerBot, senderBot] = await Promise.all([identify(readerToken), identify(senderToken)]);
    const permissionErrors = new Map();
    async function check(chat, token, bot, reading) {
      if (!token) return reading ? 'Chưa kết nối bot đọc' : 'Chưa kết nối bot gửi';
      if (!validBot(bot)) return 'Chưa xác minh được bot';
      const key = bot.id + '/' + chat + '/' + reading;
      if (permissionErrors.has(key)) return permissionErrors.get(key);
      try {
        const member = await request(token, 'getChatMember', { chat_id: chat, user_id: bot.id });
        const admin = ['administrator', 'creator'].includes(member.status);
        const joined = member.status === 'member' || (member.status === 'restricted' && member.is_member === true);
        let result = '';
        if (!admin && !joined) result = 'Bot chưa tham gia nhóm';
        else if (reading && !admin && bot.can_read_all_group_messages !== true) result = 'Bot chưa có quyền đọc tin thường';
        else if (!reading && !admin) {
          const location = await request(token, 'getChat', { chat_id: chat });
          if (member.status === 'restricted' ? member.can_send_messages !== true : location.permissions?.can_send_messages === false) {
            result = 'Bot bị hạn chế gửi tin';
          }
        }
        permissionErrors.set(key, result);
        return result;
      } catch {
        return 'Chưa xác minh được quyền bot trong nhóm';
      }
    }
    const source = [...admin.trackedGroupIds(groups)].map(chat => ({ chat, title: admin.groupTitle(chat) || chat }));
    const destinations = admin.request('routing-report', {}).staff
      .filter(person => person.followed && person.active && person.linked)
      .map(person => ({ name: person.name, destination: person.destination }));
    const sources = [];
    for (let index = 0; index < source.length; index += 4) {
      sources.push(...await Promise.all(source.slice(index, index + 4)
        .map(async item => ({ ...item, issue: await check(item.chat, readerToken, readerBot, true) }))));
    }
    const targets = [];
    for (const person of destinations) {
      targets.push({ ...person, issue: person.destination
        ? await check(person.destination.chat, senderToken, senderBot, false) : 'Chưa có nhóm và Topic nhận hợp lệ' });
    }
    const user = account.status();
    if (user.connected) for (const source of sources) source.issue = 'Kiểm tra bằng một tin mới trong nhóm này';
    return { readerUsername: readerBot?.username, readerAccount: user.connected ? user.account : undefined, senderUsername: senderBot?.username, sources, targets };
  }

  async function adminRequest(action, body) {
    if (action === 'catalog-sync') {
      const config = getConnection.get();
      if (!config) throw Error('Kết nối bot trong Cài đặt theo dõi trước.');
      if (account.status().enrolled) return admin.request('catalog', body, JSON.parse(config.settings).groups);
      if (!getReader.get() && JSON.parse(config.settings).mode === 'send') throw Error('Bot đang ở chế độ Chỉ gửi. Để nhận tin, cần nguồn đọc Telegram riêng hoặc bot có quyền đọc các nhóm nguồn.');
      await poll();
    }
    const config = getConnection.get();
    const groups = config ? JSON.parse(config.settings).groups : [];
    if (action === 'permissions') {
      if (!permissionCheck) permissionCheck = checkPermissions(config, getReader.get(), groups).finally(() => { permissionCheck = undefined; });
      return permissionCheck;
    }
    return admin.request(action === 'catalog-sync' ? 'catalog' : action, body, groups);
  }

  return { save, botStatus, disconnectBot, saveReader, poll, list, change, admin: adminRequest, account };
}

module.exports = { createTelegramControl };
