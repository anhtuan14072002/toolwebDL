const html = value => String(value).replace(/[&<>"]/g, char => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[char]);
const notificationTypes = ['Balance', 'Thủ công', 'Nhắc việc', 'Lỗi'];
const defaultTypes = ['Balance', 'Thủ công'];
const chatPattern = /^-[1-9]\d{0,15}$/;
const staffPattern = /^[1-9]\d{0,15}$/;

function normalize(value) {
  return value.toLowerCase().normalize('NFD').replace(/\p{Mn}/gu, '').replaceAll('đ', 'd');
}

function text(value, max) {
  if (typeof value !== 'string' || value.trim().length > max) throw Error('Dữ liệu nhập không hợp lệ.');
  return value.trim();
}

function chatId(value) {
  const id = text(value, 20);
  if (!chatPattern.test(id) || !Number.isSafeInteger(Number(id))) throw Error('Chat ID nhóm phải là số âm hợp lệ.');
  return id;
}

function topicId(value, zero = false) {
  if (!Number.isInteger(value) || value < (zero ? 0 : 1) || value > 2147483647) throw Error('Topic ID không hợp lệ.');
  return value;
}

function destination(rawChat, rawTopic) {
  let chat = rawChat.trim() ? chatId(rawChat) : '';
  let input = rawTopic.trim();
  if (/^t\.me\//i.test(input)) input = 'https://' + input;
  if (/^https:\/\//i.test(input)) {
    const url = new URL(input);
    const match = url.pathname.match(/^\/c\/([1-9]\d{0,11})\/([1-9]\d*)(?:\/\d+)?\/?$/);
    if (url.origin !== 'https://t.me' || url.username || url.password || !match) throw Error('Dán link Topic dạng https://t.me/c/nhóm/topic.');
    const linkedChat = String(-1_000_000_000_000 - Number(match[1]));
    if (chat && linkedChat !== chat) throw Error('Link Topic thuộc nhóm khác.');
    chat = linkedChat;
    input = url.searchParams.getAll('thread').at(-1) ?? match[2];
  }
  if (!input) return { chat, topic: 0 };
  if (!chat || !/^[1-9]\d*$/.test(input)) throw Error('Nhập Chat ID và Topic ID dương, hoặc dán link Topic.');
  return { chat, topic: topicId(Number(input)) };
}

function confirmedMessage(result, chat, topic) {
  const thread = result?.message_thread_id;
  if (!Number.isInteger(result?.message_id) || result.message_id < 1 || String(result.chat?.id) !== chat ||
      (topic === 0 ? thread !== undefined : (thread ?? 1) !== topic)) {
    throw Error('Telegram chưa xác nhận đúng nhóm / Topic.');
  }
  return result.message_id;
}

function createTelegramAdmin(db, { callBot, unprotectNotice, now = Date.now } = {}) {
  db.exec([
    'CREATE TABLE IF NOT EXISTS tg_admin_staff (id INTEGER PRIMARY KEY, name TEXT NOT NULL, search TEXT NOT NULL, uid TEXT NOT NULL, username TEXT NOT NULL, active INTEGER NOT NULL, bot INTEGER NOT NULL, destination TEXT NOT NULL, destination_topic INTEGER NOT NULL, deleted INTEGER NOT NULL DEFAULT 0, desktop_id INTEGER UNIQUE)',
    "CREATE UNIQUE INDEX IF NOT EXISTS tg_admin_staff_uid ON tg_admin_staff(uid) WHERE deleted=0 AND uid<>''",
    'CREATE TABLE IF NOT EXISTS tg_admin_groups (chat TEXT PRIMARY KEY, title TEXT NOT NULL, forum INTEGER NOT NULL, source TEXT NOT NULL, managed INTEGER NOT NULL DEFAULT 0)',
    'CREATE TABLE IF NOT EXISTS tg_admin_topics (chat TEXT NOT NULL REFERENCES tg_admin_groups(chat), topic INTEGER NOT NULL, title TEXT NOT NULL, source TEXT NOT NULL, since INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(chat,topic))',
    'CREATE TABLE IF NOT EXISTS tg_admin_assignments (staff INTEGER NOT NULL REFERENCES tg_admin_staff(id), chat TEXT NOT NULL, topic INTEGER NOT NULL, types TEXT NOT NULL, enabled INTEGER NOT NULL, PRIMARY KEY(staff,chat,topic), FOREIGN KEY(chat,topic) REFERENCES tg_admin_topics(chat,topic))',
    'CREATE TABLE IF NOT EXISTS tg_admin_delivery (id TEXT PRIMARY KEY, staff INTEGER NOT NULL, chat TEXT NOT NULL, topic INTEGER NOT NULL, state TEXT NOT NULL, message INTEGER, at INTEGER NOT NULL)',
    'CREATE TABLE IF NOT EXISTS tg_admin_routing (id INTEGER PRIMARY KEY CHECK(id=1), enabled INTEGER NOT NULL, chat TEXT NOT NULL, topic INTEGER NOT NULL)',
    'CREATE TABLE IF NOT EXISTS tg_admin_outbox (id INTEGER PRIMARY KEY, source TEXT NOT NULL, message INTEGER NOT NULL, chat TEXT NOT NULL, topic INTEGER NOT NULL, part INTEGER NOT NULL, content TEXT NOT NULL, state TEXT NOT NULL, at INTEGER NOT NULL, UNIQUE(source,message,chat,topic,part))',
    'CREATE INDEX IF NOT EXISTS tg_admin_outbox_state ON tg_admin_outbox(state,id)',
    'CREATE TABLE IF NOT EXISTS tg_admin_replies (chat TEXT NOT NULL, message INTEGER NOT NULL, uid TEXT NOT NULL, name TEXT NOT NULL, at INTEGER NOT NULL, PRIMARY KEY(chat,message,uid))',
    'CREATE TABLE IF NOT EXISTS tg_admin_presence (staff INTEGER NOT NULL, chat TEXT NOT NULL, uid TEXT NOT NULL, status TEXT NOT NULL, checked INTEGER NOT NULL, PRIMARY KEY(staff,chat))'
  ].join(';'));
  const outboxColumns = db.prepare('PRAGMA table_info(tg_admin_outbox)').all();
  if (!outboxColumns.some(column => column.name === 'message_id')) db.exec('ALTER TABLE tg_admin_outbox ADD COLUMN message_id INTEGER');
  if (!outboxColumns.some(column => column.name === 'reply_count')) db.exec('ALTER TABLE tg_admin_outbox ADD COLUMN reply_count INTEGER NOT NULL DEFAULT 0');
  const getStaff = db.prepare('SELECT * FROM tg_admin_staff WHERE id=? AND deleted=0');
  const getGroup = db.prepare('SELECT * FROM tg_admin_groups WHERE chat=?');
  const getTopic = db.prepare('SELECT t.*,g.forum,g.title AS group_name FROM tg_admin_topics t JOIN tg_admin_groups g USING(chat) WHERE t.chat=? AND t.topic=?');
  const upsertGroup = db.prepare('INSERT INTO tg_admin_groups(chat,title,forum,source) VALUES(?,?,?,?) ON CONFLICT(chat) DO UPDATE SET title=excluded.title,forum=excluded.forum,source=excluded.source');
  const upsertTopic = db.prepare('INSERT INTO tg_admin_topics(chat,topic,title,source) VALUES(?,?,?,?) ON CONFLICT(chat,topic) DO UPDATE SET title=excluded.title,source=excluded.source');
  const upsertAssignment = db.prepare('INSERT INTO tg_admin_assignments VALUES(?,?,?,?,?) ON CONFLICT(staff,chat,topic) DO UPDATE SET types=excluded.types,enabled=excluded.enabled');


  db.exec("CREATE TABLE IF NOT EXISTS tg_notice_recipients (notice INTEGER NOT NULL REFERENCES tg_admin_outbox(id) ON DELETE CASCADE, uid TEXT NOT NULL, name TEXT NOT NULL, ping_at INTEGER, PRIMARY KEY(notice,uid))");
  const addRecipient = db.prepare('INSERT OR IGNORE INTO tg_notice_recipients(notice,uid,name) VALUES(?,?,?)');
  const sentJoin = " FROM tg_admin_outbox q JOIN tg_notice_recipients n ON n.notice=q.id " +
    "LEFT JOIN tg_admin_replies r ON r.chat=q.source AND r.message=q.message AND r.uid=n.uid " +
    "LEFT JOIN tg_admin_staff s ON s.uid=n.uid AND s.deleted=0 AND s.active=1 " +
    "WHERE q.state='sent' AND q.message_id IS NOT NULL ";
  const unescapeText = value => value.replace(/&(amp|lt|gt|quot);/g, (_, entity) =>
    ({ amp: '&', lt: '<', gt: '>', quot: '"' })[entity]);

  function sentHistory({ page = 1, filter = 'all' } = {}) {
    if (!Number.isSafeInteger(page) || page < 1 || page > 100000 || !['all', 'pending', 'replied'].includes(filter)) {
      throw Error('Bộ lọc lịch sử không hợp lệ.');
    }
    // Older notifications only stored the recipient mentions in the encrypted first line.
    const legacy = db.prepare("SELECT id,content FROM tg_admin_outbox q WHERE state='sent' AND content<>'' AND NOT EXISTS (SELECT 1 FROM tg_notice_recipients WHERE notice=q.id)").all();
    for (const row of legacy) {
      const header = unprotectNotice(row.content).split('\n', 1)[0];
      for (const match of header.matchAll(/<a href="tg:\/\/user\?id=(\d+)">([^<]*)<\/a>/g)) {
        addRecipient.run(row.id, match[1], unescapeText(match[2]));
      }
    }
    const where = sentJoin + (filter === 'all' ? '' : filter === 'pending' ? 'AND r.at IS NULL ' : 'AND r.at IS NOT NULL ');
    const total = db.prepare('SELECT COUNT(*) AS n' + where).get().n;
    const rows = db.prepare('SELECT q.id,q.at,q.content,q.chat,q.topic,n.uid,n.name,n.ping_at,r.at AS replied,s.id AS staff' +
      where + 'ORDER BY q.id DESC,n.uid LIMIT 30 OFFSET ?').all((page - 1) * 30);
    const items = rows.map(({ content, chat, topic, staff, ...item }) => {
      const body = unprotectNotice(content);
      const link = body.match(/<a href="(https:\/\/t\.me\/c\/\d+(?:\/\d+){1,2})">Đi tới tin nhắn<\/a>$/);
      const preview = body.split('\n').slice(3, link ? -1 : undefined).join('\n');
      const target = getTopic.get(chat, topic);
      const destination = [target?.group_name || chat, topic ? target?.title || 'Topic ' + topic : ''].filter(Boolean).join(' / ');
      return { ...item, destination, preview: unescapeText(preview), link: link?.[1], active: Boolean(staff) };
    });
    return { items, total, enabled: Boolean(routing().enabled) };
  }

  async function pingRecipient({ id, uid }) {
    if (!Number.isSafeInteger(id) || typeof uid !== 'string' || !staffPattern.test(uid)) throw Error('Người nhận không hợp lệ.');
    const notice = db.prepare('SELECT q.chat,q.topic,q.message_id,n.name,r.at AS replied,s.id AS staff' +
      sentJoin + 'AND q.id=? AND n.uid=?').get(id, uid);
    if (!notice?.staff) throw Error('Không tìm thấy lượt gửi cho nhân viên đang hoạt động.');
    if (notice.replied != null) throw Error('Nhân viên đã trả lời tin này.');
    const time = now();
    const claimed = db.prepare('UPDATE tg_notice_recipients SET ping_at=? WHERE notice=? AND uid=? AND (ping_at IS NULL OR ping_at<=?)')
      .run(time, id, uid, time - 60000);
    if (!claimed.changes) throw Error('Đã yêu cầu Ping trong phút vừa rồi.');
    const params = {
      chat_id: notice.chat, parse_mode: 'HTML',
      reply_parameters: { message_id: notice.message_id, allow_sending_without_reply: false },
      text: '<a href="tg://user?id=' + uid + '">' + html(notice.name) + '</a>, vui lòng kiểm tra và trả lời tin khách ở trên.'
    };
    if (notice.topic > 1) params.message_thread_id = notice.topic;
    const sent = await callBot('sendMessage', params);
    return { message: confirmedMessage(sent, notice.chat, notice.topic) };
  }

  function transaction(run) {
    db.exec('BEGIN IMMEDIATE');
    try {
      const value = run();
      db.exec('COMMIT');
      return value;
    } catch (error) {
      db.exec('ROLLBACK');
      throw error;
    }
  }

  function requireStaff(id) {
    const row = Number.isSafeInteger(id) && id > 0 && getStaff.get(id);
    if (!row) throw Error('Không tìm thấy nhân viên.');
    return row;
  }

  function requireTopic(chat, topic) {
    const row = getTopic.get(chatId(chat), topicId(topic, true));
    if (!row || Boolean(row.forum) !== (topic > 0)) throw Error('Topic không còn phù hợp với nhóm đã chọn.');
    return row;
  }

  function saveStaff(body) {
    const original = body.id === undefined ? null : requireStaff(body.id);
    const name = text(body.name, 120), uid = text(body.uid ?? '', 20);
    const username = text(body.username ?? '', 40).replace(/^@/, '');
    if (!name) throw Error('Nhập tên nhân viên.');
    if (uid && (!staffPattern.test(uid) || !Number.isSafeInteger(Number(uid)))) throw Error('Telegram User ID phải là số dương hợp lệ.');
    if (username && !/^[a-zA-Z0-9_]{1,32}$/.test(username)) throw Error('Username Telegram không hợp lệ.');
    const target = destination(text(body.chat ?? '', 30), text(body.topic ?? '', 150));
    const values = [name, normalize(name + ' ' + username), uid, username, Number(body.active === true), Number(body.bot === true), target.chat, target.topic];
    if (uid && db.prepare('SELECT id FROM tg_admin_staff WHERE uid=? AND deleted=0 AND id<>?').get(uid, original?.id ?? 0)) {
      throw Error('Telegram User ID đã được gán cho nhân viên khác.');
    }
    if (original) {
      db.prepare('UPDATE tg_admin_staff SET name=?,search=?,uid=?,username=?,active=?,bot=?,destination=?,destination_topic=? WHERE id=?').run(...values, original.id);
      return { id: original.id };
    }
    const result = db.prepare('INSERT INTO tg_admin_staff(name,search,uid,username,active,bot,destination,destination_topic) VALUES(?,?,?,?,?,?,?,?)').run(...values);
    return { id: Number(result.lastInsertRowid) };
  }

  function staffList({ query = '', page = 1 }) {
    const search = normalize(text(query, 150));
    if (!Number.isInteger(page) || page < 1 || page > 100000) throw Error('Trang không hợp lệ.');
    const clause = ' FROM tg_admin_staff s WHERE s.deleted=0 AND instr(s.search,?)>0';
    const total = db.prepare('SELECT count(*) AS count' + clause).get(search || ' ').count;
    const staff = db.prepare('SELECT s.id,s.name,s.uid,s.username,s.active,s.bot,s.destination,s.destination_topic,' +
      '(SELECT p.status FROM tg_admin_presence p WHERE p.staff=s.id AND p.uid=s.uid ORDER BY p.checked DESC LIMIT 1) AS verified' +
      clause + ' ORDER BY s.name COLLATE NOCASE,s.id LIMIT 100 OFFSET ?').all(search || ' ', (page - 1) * 100);
    return { staff, total, page };
  }

  function staffDetails(id) {
    const { search, desktop_id, deleted, ...staff } = requireStaff(id);
    const assignments = db.prepare(
      'SELECT a.chat,a.topic,a.types,a.enabled,g.title AS group_name,t.title FROM tg_admin_assignments a ' +
      'JOIN tg_admin_topics t USING(chat,topic) JOIN tg_admin_groups g USING(chat) WHERE a.staff=? ORDER BY g.title,t.title'
    ).all(id);
    return { staff, assignments };
  }

  function catalog(_body, legacyGroups) {
    const legacy = new Map(legacyGroups.map(group => [group.id, group]));
    const groups = db.prepare('SELECT * FROM tg_admin_groups ORDER BY title COLLATE NOCASE,chat').all();
    const topics = db.prepare('SELECT t.*,g.managed FROM tg_admin_topics t JOIN tg_admin_groups g USING(chat) WHERE g.forum=(t.topic>0) ORDER BY t.topic,t.chat').all();
    for (const topic of topics) {
      const group = legacy.get(topic.chat);
      if (!topic.managed && group && (!group.topics.length || group.topics.includes(topic.topic))) topic.since = group.since;
    }
    return {
      groups, topics,
      routing: routing(),
      managers: db.prepare(
        'SELECT a.staff,a.chat,a.topic,a.types,s.name,s.active FROM tg_admin_assignments a ' +
        'JOIN tg_admin_staff s ON s.id=a.staff WHERE a.enabled=1 AND s.deleted=0 ORDER BY s.name,s.id'
      ).all()
    };
  }

  function saveGroup(body) {
    const id = chatId(body.chat);
    const title = text(body.title, 160);
    if (!title) throw Error('Nhập tên nhóm.');
    const forum = body.forum === true;
    transaction(() => {
      upsertGroup.run(id, title, Number(forum), 'Nhập thủ công');
      if (!forum && !getTopic.get(id, 0)) upsertTopic.run(id, 0, 'Toàn nhóm', 'Nhập thủ công');
      if (forum && !getTopic.get(id, 1)) upsertTopic.run(id, 1, 'General', 'Telegram');
    });
    return { chat: id };
  }

  function saveTopic(body) {
    const chat = chatId(body.chat);
    if (!getGroup.get(chat)?.forum) throw Error('Chọn một nhóm Telegram có Topic.');
    const target = destination(chat, text(body.topic, 150));
    if (!target.topic) throw Error('Nhập Topic ID hoặc link.');
    const title = text(body.title, 160);
    if (!title) throw Error('Nhập tên Topic.');
    upsertTopic.run(chat, target.topic, title, 'Nhập thủ công');
    return target;
  }

  function seedLegacy(groups) {
    for (const group of groups) {
      const forum = group.forum === true || group.topics.length > 0;
      if (!getGroup.get(group.id)) upsertGroup.run(group.id, group.title, Number(forum), 'Cấu hình bot');
      for (const topic of group.topics.length ? group.topics : [forum ? 1 : 0]) {
        if (!getTopic.get(group.id, topic)) upsertTopic.run(group.id, topic, topic === 0 ? 'Toàn nhóm' : topic === 1 ? 'General' : 'Topic ' + topic, 'Cấu hình bot');
      }
    }
  }

  function setFollow({ changes }, legacyGroups) {
    if (!Array.isArray(changes) || changes.length > 1000) throw Error('Chọn tối đa 1000 Topic.');
    const update = db.prepare('UPDATE tg_admin_topics SET since=CASE WHEN ?=0 THEN 0 WHEN since=0 THEN ? ELSE since END WHERE chat=? AND topic=?');
    const manage = db.prepare('UPDATE tg_admin_groups SET managed=1 WHERE chat=? AND managed=0');
    const knownTopics = db.prepare('SELECT topic FROM tg_admin_topics WHERE chat=?');
    transaction(() => {
      for (const change of changes) {
        const topic = requireTopic(change.chat, change.topic);
        if (typeof change.follow !== 'boolean') throw Error('Trạng thái theo dõi không hợp lệ.');
        const managed = manage.run(topic.chat);
        const legacy = managed.changes && legacyGroups.find(group => group.id === topic.chat);
        if (legacy) {
          const prior = legacy.topics.length ? legacy.topics : knownTopics.all(topic.chat).map(row => row.topic);
          for (const selected of prior) update.run(1, legacy.since, topic.chat, selected);
        }
        update.run(Number(change.follow), Math.floor(now() / 1000), topic.chat, topic.topic);
      }
    });
    return { ok: true };
  }

  function assignments({ staff, changes }) {
    const employee = requireStaff(staff);
    if (!Array.isArray(changes) || changes.length > 1000) throw Error('Chọn tối đa 1000 gán Topic.');
    const existing = db.prepare('SELECT types FROM tg_admin_assignments WHERE staff=? AND chat=? AND topic=?');
    transaction(() => {
      for (const change of changes) {
        const topic = requireTopic(change.chat, change.topic);
        if (typeof change.enabled !== 'boolean' || (change.enabled && !employee.active)) throw Error('Nhân viên phải hoạt động trước khi bật gán Topic.');
        const prior = existing.get(staff, topic.chat, topic.topic);
        const types = change.types ?? (prior ? JSON.parse(prior.types) : defaultTypes);
        if (!Array.isArray(types) || !types.length || types.some(type => !notificationTypes.includes(type))) {
          throw Error('Chọn ít nhất một loại thông báo hợp lệ.');
        }
        upsertAssignment.run(staff, topic.chat, topic.topic, JSON.stringify([...new Set(types)]), Number(change.enabled));
      }
    });
    return { ok: true };
  }

  function discover(message) {
    if (!['group', 'supergroup'].includes(message?.chat?.type) || !Number.isSafeInteger(message.chat.id) || message.chat.id >= 0) return null;
    const chat = String(message.chat.id);
    const forum = message.chat.is_forum === true || message.is_topic_message === true;
    const group = getGroup.get(chat);
    if (!group || (forum && !group.forum && group.source !== 'Nhập thủ công')) {
      upsertGroup.run(chat, String(message.chat.title || chat).slice(0, 160), Number(forum), 'Telegram');
    }
    const topic = Number(forum || group?.forum)
      ? (message.is_topic_message && Number.isInteger(message.message_thread_id) ? message.message_thread_id : 1) : 0;
    if (topic < 0 || topic > 2147483647) return null;
    const old = getTopic.get(chat, topic);
    const observedTitle = message.forum_topic_created?.name || message.forum_topic_edited?.name ||
      message.reply_to_message?.forum_topic_created?.name;
    if (!old || (typeof observedTitle === 'string' && old.source !== 'Nhập thủ công')) {
      const title = typeof observedTitle === 'string' ? observedTitle.slice(0, 160) : topic === 0 ? 'Toàn nhóm' : topic === 1 ? 'General' : 'Topic ' + topic;
      upsertTopic.run(chat, topic, title, 'Telegram');
    }
    return { chat, topic, managed: Boolean(group?.managed), since: old?.since ?? 0 };
  }

  async function verifyStaff({ id, chat }) {
    const employee = requireStaff(id);
    if (!employee.uid) throw Error('Nhân viên chưa liên kết Telegram User ID.');
    const group = chatId(chat);
    if (!getGroup.get(group)) throw Error('Chọn nhóm đã lưu.');
    const allowed = db.prepare('SELECT 1 FROM tg_admin_assignments WHERE staff=? AND chat=? AND enabled=1').get(id, group);
    if (!allowed) throw Error('Gán nhân viên vào một Topic của nhóm trước khi xác minh.');
    const member = await callBot('getChatMember', { chat_id: group, user_id: Number(employee.uid) });
    const status = ['creator', 'administrator', 'member'].includes(member.status) || member.is_member === true
      ? 'Đã xác minh thành viên' : 'Không thuộc nhóm';
    db.prepare('INSERT INTO tg_admin_presence VALUES(?,?,?,?,?) ON CONFLICT(staff,chat) DO UPDATE SET uid=excluded.uid,status=excluded.status,checked=excluded.checked')
      .run(id, group, employee.uid, status, now());
    return { status };
  }

  async function testDelivery({ id, staff, chat, topic, content, live, confirmed }) {
    if (typeof id !== 'string' || !/^[0-9a-f-]{36}$/i.test(id)) throw Error('Yêu cầu gửi thử không hợp lệ.');
    const employee = requireStaff(staff);
    const target = requireTopic(chat, topic);
    const active = db.prepare('SELECT 1 FROM tg_admin_assignments WHERE staff=? AND chat=? AND topic=? AND enabled=1').get(staff, chat, topic);
    if (!active || !employee.active) throw Error('Nhân viên phải hoạt động và có gán Topic này.');
    const message = text(content, 4096);
    if (!message) throw Error('Nhập nội dung gửi thử.');
    if (live === true && confirmed !== true) throw Error('Xác nhận đích và nội dung trước khi gửi thật.');
    const state = live === true ? 'pending' : 'preview';
    const added = db.prepare('INSERT OR IGNORE INTO tg_admin_delivery VALUES(?,?,?,?,?,NULL,?)').run(id, staff, chat, topic, state, now());
    if (!added.changes) throw Error('Yêu cầu đã ghi nhận. Kiểm tra lịch sử trước khi tạo lượt gửi mới.');
    if (state === 'preview') return { state, chat, topic };
    try {
      const params = { chat_id: target.chat, text: message };
      if (target.topic > 1) params.message_thread_id = target.topic;
      const result = await callBot('sendMessage', params);
      const messageId = confirmedMessage(result, target.chat, target.topic);
      db.prepare("UPDATE tg_admin_delivery SET state='sent',message=? WHERE id=?").run(messageId, id);
      return { state: 'sent', message: messageId };
    } catch {
      db.prepare("UPDATE tg_admin_delivery SET state='unknown' WHERE id=?").run(id);
      throw Error('Chưa xác định kết quả gửi. Kiểm tra Telegram trước khi thử lại.');
    }
  }

  function routing() {
    return db.prepare('SELECT enabled,chat,topic FROM tg_admin_routing WHERE id=1').get() || { enabled: 0, chat: '', topic: 0 };
  }

  function saveRouting(body) {
    if (typeof body.enabled !== 'boolean') throw Error('Trạng thái thông báo không hợp lệ.');
    const target = destination(text(body.chat ?? '', 30), text(body.topic ?? '', 150));
    if (target.chat) requireTopic(target.chat, target.topic);
    db.prepare('INSERT INTO tg_admin_routing VALUES(1,?,?,?) ON CONFLICT(id) DO UPDATE SET enabled=excluded.enabled,chat=excluded.chat,topic=excluded.topic')
      .run(Number(body.enabled), target.chat, target.topic);
    if (!body.enabled) db.prepare("UPDATE tg_admin_outbox SET state='cancelled',content='' WHERE state='queued'").run();
    return { ok: true };
  }

  function recipientDestination(recipient, settings) {
    const chat = recipient.destination || settings.chat;
    const topic = recipient.destination ? recipient.destination_topic : settings.topic;
    const target = getTopic.get(chat, topic);
    if (target && Boolean(target.forum) === (topic > 0)) return target;
    if (!recipient.destination) return null;
    return { chat, topic, group_name: getGroup.get(chat)?.title || chat, title: topic ? 'Topic ' + topic : 'Toàn nhóm' };
  }

  function routingReport() {
    const settings = routing();
    const staff = db.prepare(
      "SELECT s.id,s.name,s.uid,s.active,s.destination,s.destination_topic," +
      "(SELECT count(*) FROM tg_admin_assignments a JOIN tg_admin_topics t USING(chat,topic) WHERE a.staff=s.id AND a.enabled=1 AND t.since>0) AS followed " +
      "FROM tg_admin_staff s WHERE s.deleted=0 ORDER BY s.id"
    ).all();
    return {
      enabled: Boolean(settings.enabled),
      deliveries: db.prepare("SELECT q.chat,q.topic,q.state,q.at,q.message_id,g.title AS group_name,t.title FROM tg_admin_outbox q " +
        "LEFT JOIN tg_admin_topics t ON t.chat=q.chat AND t.topic=q.topic LEFT JOIN tg_admin_groups g ON g.chat=q.chat " +
        "WHERE q.state IN ('sent','unknown','pending') ORDER BY q.id DESC LIMIT 10").all(),
      staff: staff.map(person => {
        const target = recipientDestination(person, settings);
        return { name: person.name, followed: person.followed, active: Boolean(person.active), linked: Boolean(person.uid),
          destination: target ? { chat: target.chat, topic: target.topic, group: target.group_name, title: target.title,
            type: person.destination ? 'personal' : 'default' } : null };
      })
    };
  }

  function queueNotice(message, source, protect, originalLink) {
    const settings = routing();
    if (!settings.enabled) return;
    const topic = getTopic.get(source.chat, source.topic);
    if (!topic) return;
    const staff = db.prepare(
      "SELECT s.name,s.uid,s.destination,s.destination_topic FROM tg_admin_assignments a JOIN tg_admin_staff s ON s.id=a.staff " +
      "WHERE a.chat=? AND a.topic=? AND a.enabled=1 AND s.deleted=0 AND s.active=1 AND s.uid<>'' ORDER BY s.id"
    ).all(source.chat, source.topic);
    if (staff.some(recipient => recipient.uid === String(message.from?.id))) return;
    const destinations = new Map();
    for (const recipient of staff) {
      const target = recipientDestination(recipient, settings);
      if (!target || (target.chat === source.chat && target.topic === source.topic)) continue;
      const { chat, topic: targetTopic } = target;
      const key = chat + '/' + targetTopic;
      if (!destinations.has(key)) destinations.set(key, { chat, topic: targetTopic, recipients: [] });
      destinations.get(key).recipients.push(recipient);
    }
    const sender = [message.from?.first_name, message.from?.last_name].filter(Boolean).join(' ').slice(0, 120);
    const preview = Array.from(message.text || message.caption || '').slice(0, 300).join('');
    const location = topic.group_name + (topic.topic > 0 ? ' / ' + topic.title : '');
    const link = originalLink ? '\n<a href="' + originalLink + '">Đi tới tin nhắn</a>' : '';
    const insert = db.prepare("INSERT OR IGNORE INTO tg_admin_outbox(source,message,chat,topic,part,content,state,at) VALUES(?,?,?,?,?,?,'queued',?)");
    for (const target of destinations.values()) {
      for (let offset = 0; offset < target.recipients.length; offset += 10) {
        const mentions = target.recipients.slice(offset, offset + 10)
          .map(recipient => '<a href="tg://user?id=' + recipient.uid + '">' + html(recipient.name.slice(0, 55)) + '</a>').join(', ');
        const content = mentions + '\n\n<b>Tin mới trong ' + html(location.slice(0, 210)) + '</b>\n' +
          (sender ? html(sender) + '\n' : '') + html(preview || '[Tin không có văn bản]') + link;
        const added = insert.run(source.chat, message.message_id, target.chat, target.topic, offset, protect(content), now());
        if (added.changes) {
          for (const recipient of target.recipients.slice(offset, offset + 10)) {
            addRecipient.run(added.lastInsertRowid, recipient.uid, recipient.name);
          }
        }
      }
    }
  }

  const replyTime = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'medium'
  });

  async function editNotice(unprotect) {
    const note = db.prepare(
      "SELECT q.* FROM tg_admin_outbox q WHERE q.state='sent' AND q.message_id IS NOT NULL AND q.content<>'' " +
      "AND q.reply_count<(SELECT count(*) FROM tg_admin_replies r WHERE r.chat=q.source AND r.message=q.message) ORDER BY q.id LIMIT 1"
    ).get();
    if (!note) return;
    const replies = db.prepare('SELECT name,at FROM tg_admin_replies WHERE chat=? AND message=? ORDER BY at,uid').all(note.source, note.message);
    const summary = replies.slice(0, 12).map(reply => '<b>' + html(reply.name.slice(0, 55)) + ' đã trả lời</b> · ' + replyTime.format(reply.at)).join('\n');
    const content = unprotect(note.content);
    const abbreviated = content.length + summary.length > 4000 ? '<b>Đã trả lời</b> · ' + replies.length + ' nhân viên' : summary;
    db.prepare('UPDATE tg_admin_outbox SET reply_count=? WHERE id=?').run(replies.length, note.id);
    await callBot('editMessageText', { chat_id: note.chat, message_id: note.message_id, text: content + '\n\n' + abbreviated, parse_mode: 'HTML' });
  }

  async function sendNotice(unprotect) {
    if (!routing().enabled) return;
    const queued = db.prepare("SELECT * FROM tg_admin_outbox WHERE state='queued' ORDER BY id LIMIT 1").get();
    if (!queued) return editNotice(unprotect);
    const claim = db.prepare("UPDATE tg_admin_outbox SET state='pending' WHERE id=? AND state='queued'").run(queued.id);
    if (!claim.changes) return;
    let state = 'unknown';
    let messageId = null;
    try {
      const params = { chat_id: queued.chat, text: unprotect(queued.content), parse_mode: 'HTML' };
      if (queued.topic > 1) params.message_thread_id = queued.topic;
      const sent = await callBot('sendMessage', params);
      messageId = confirmedMessage(sent, queued.chat, queued.topic);
      state = 'sent';
    } finally {
      db.prepare('UPDATE tg_admin_outbox SET state=?,message_id=?,content=?,at=? WHERE id=?').run(state, messageId, state === 'sent' ? queued.content : '', now(), queued.id);
    }
  }

  const actions = new Map([
    ['sent-history', sentHistory], ['ping', pingRecipient],
    ['notice-enabled', ({ enabled }) => {
      const current = routing();
      return saveRouting({ enabled, chat: current.chat, topic: String(current.topic || '') });
    }],
    ['staff', staffList], ['staff-details', body => staffDetails(body.id)], ['staff-save', saveStaff],
    ['staff-active', body => {
      const employee = requireStaff(body.id);
      if (typeof body.active !== 'boolean') throw Error('Trạng thái không hợp lệ.');
      db.prepare('UPDATE tg_admin_staff SET active=? WHERE id=?').run(Number(body.active), employee.id);
      return { ok: true };
    }],
    ['staff-delete', body => {
      const employee = requireStaff(body.id);
      db.prepare('UPDATE tg_admin_staff SET deleted=1,active=0 WHERE id=?').run(employee.id);
      return { ok: true };
    }],
    ['staff-verify', verifyStaff], ['catalog', catalog], ['group-save', saveGroup], ['topic-save', saveTopic],
    ['follow', setFollow], ['assign', assignments], ['delivery-test', testDelivery], ['routing-save', saveRouting], ['routing-report', routingReport],
    ['deliveries', ({ staff }) => {
      requireStaff(staff);
      return db.prepare('SELECT chat,topic,state,message,at FROM tg_admin_delivery WHERE staff=? ORDER BY at DESC,rowid DESC LIMIT 20').all(staff);
    }]
  ]);

  function handleReply(message, source) {
    const staff = message.from?.id;
    const parent = message.reply_to_message?.message_id;
    if (!Number.isSafeInteger(staff) || !Number.isInteger(parent)) return false;
    const assigned = db.prepare('SELECT s.name FROM tg_admin_assignments a JOIN tg_admin_staff s ON s.id=a.staff WHERE a.chat=? AND a.topic=? AND a.enabled=1 AND s.uid=? AND s.active=1 AND s.deleted=0').get(source.chat, source.topic, String(staff));
    if (!assigned) return false;
    const original = db.prepare('SELECT status FROM tg_control_tasks WHERE chat=? AND message=? AND topic=?').get(source.chat,parent,source.topic);
    const notice = db.prepare("SELECT 1 FROM tg_admin_outbox WHERE source=? AND message=? AND state IN ('queued','pending','sent') LIMIT 1").get(source.chat,parent);
    if (!original && !notice) return false;
    if (original && original.status !== 'ignored') db.prepare("UPDATE tg_control_tasks SET status='done' WHERE chat=? AND message=?").run(source.chat,parent);
    if (notice) db.prepare('INSERT OR IGNORE INTO tg_admin_replies VALUES(?,?,?,?,?)').run(source.chat,parent,String(staff),assigned.name,message.date * 1000);
    return true;
  }

  return {
    discover, seedLegacy, handleReply, queueNotice, sendNotice, groupTitle: chat => getGroup.get(chat)?.title, sourceGroup: chat => getGroup.get(chat),
    trackedGroupIds(legacyGroups) {
      const ids = new Set(db.prepare('SELECT DISTINCT chat FROM tg_admin_topics WHERE since>0').all().map(row => row.chat));
      for (const group of legacyGroups) if (!getGroup.get(group.id)?.managed) ids.add(group.id);
      return ids;
    },
    request(action, body, legacyGroups = []) {
      const handler = actions.get(action);
      if (!handler) throw Error('Không tìm thấy chức năng quản trị Telegram.');
      return handler(body, legacyGroups);
    }
  };
}

module.exports = { createTelegramAdmin, normalize };
