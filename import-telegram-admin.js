const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { DatabaseSync } = require('node:sqlite');
const { createTelegramAdmin, normalize } = require('./telegram-admin');

function importDesktop(source, target) {
  const sourcePath = path.resolve(source);
  const targetPath = path.resolve(target);
  if (sourcePath.toLowerCase() === targetPath.toLowerCase() || !fs.existsSync(targetPath)) {
    throw Error('Chọn file Admin Windows và SQLite Chạy tính toán khác nhau, đều có sẵn.');
  }
  const sidecars = [sourcePath + '-wal', sourcePath + '-journal'];
  const fingerprint = () => {
    const stat = fs.statSync(sourcePath);
    if (sidecars.some(file => fs.existsSync(file) && fs.statSync(file).size > 0)) {
      throw Error('Đóng ứng dụng Telegram Control trên Windows trước khi nhập.');
    }
    return stat.size + ':' + stat.mtimeMs;
  };
  const before = fingerprint();
  const snapshot = path.join(os.tmpdir(), 'telegram-admin-import-' + require('node:crypto').randomUUID() + '.db');
  let from, to;
  try {
    fs.copyFileSync(sourcePath, snapshot, fs.constants.COPYFILE_EXCL);
    if (fingerprint() !== before) throw Error('Cơ sở dữ liệu Windows vừa thay đổi. Thử lại khi ứng dụng đã đóng.');
    from = new DatabaseSync(snapshot);
    if (from.prepare('PRAGMA quick_check').get().quick_check !== 'ok') throw Error('Bản sao cơ sở dữ liệu Windows bị lỗi.');
    const employees = from.prepare('SELECT * FROM Employees WHERE Deleted=0 ORDER BY Id').all();
    const groups = from.prepare('SELECT * FROM TelegramGroups').all();
    const topics = from.prepare('SELECT * FROM TelegramTopics').all();
    const assignments = from.prepare('SELECT * FROM Assignments').all();
    to = new DatabaseSync(targetPath);
    to.exec('PRAGMA busy_timeout=5000');
    createTelegramAdmin(to);
    const targetEmployees = to.prepare('SELECT id FROM tg_admin_staff WHERE desktop_id=? OR (uid<>? AND uid=? AND deleted=0) ORDER BY desktop_id=? DESC LIMIT 1');
    const insertEmployee = to.prepare('INSERT INTO tg_admin_staff(name,search,uid,username,active,bot,destination,destination_topic,desktop_id) VALUES(?,?,?,?,?,?,?,?,?)');
    const insertGroup = to.prepare('INSERT OR IGNORE INTO tg_admin_groups(chat,title,forum,source) VALUES(?,?,?,?)');
    const insertTopic = to.prepare('INSERT OR IGNORE INTO tg_admin_topics(chat,topic,title,source,since) VALUES(?,?,?,?,?)');
    const insertAssignment = to.prepare('INSERT OR IGNORE INTO tg_admin_assignments VALUES(?,?,?,?,?)');
    const addGroupOverride = to.prepare('UPDATE tg_admin_groups SET managed=1 WHERE chat=?');
    const findTopic = to.prepare('SELECT 1 FROM tg_admin_topics WHERE chat=? AND topic=?');
    const existing = new Map();
    const counts = { staff: 0, groups: 0, topics: 0, assignments: 0 };
    const followSince = Math.floor(Date.now() / 1000);
    to.exec('BEGIN IMMEDIATE');
    try {
      for (const row of employees) {
        const uid = String(row.TelegramUserId ?? '');
        const matched = targetEmployees.get(row.Id, '', uid, row.Id);
        if (matched) existing.set(row.Id, matched.id);
        else {
          const result = insertEmployee.run(row.Name, normalize(row.Name + ' ' + row.Username), uid, row.Username, row.Active, row.CanUseBot,
            String(row.NotificationChatId ?? ''), row.NotificationTopicId, row.Id);
          existing.set(row.Id, Number(result.lastInsertRowid));
          counts.staff += 1;
        }
      }
      for (const row of groups) {
        counts.groups += Number(insertGroup.run(String(row.ChatId), row.Title, row.Forum, 'Telegram Control Windows').changes);
      }
      for (const row of topics) {
        const added = insertTopic.run(String(row.ChatId), row.TopicId, row.Title, 'Telegram Control Windows', row.Followed ? followSince : 0);
        if (added.changes && row.Followed) addGroupOverride.run(String(row.ChatId));
        counts.topics += Number(added.changes);
      }
      const types = new Set(['Balance', 'Thủ công', 'Nhắc việc', 'Lỗi']);
      for (const row of assignments) {
        const staff = existing.get(row.EmployeeId);
        if (!staff || !findTopic.get(String(row.ChatId), row.TopicId)) continue;
        const selected = row.NotificationTypes.split(',').map(type => type.trim()).filter(type => types.has(type));
        const added = insertAssignment.run(staff, String(row.ChatId), row.TopicId, JSON.stringify(selected.length ? selected : ['Balance', 'Thủ công']), row.Enabled);
        counts.assignments += Number(added.changes);
      }
      to.exec('COMMIT');
      return counts;
    } catch (error) {
      to.exec('ROLLBACK');
      throw error;
    }
  } finally {
    from?.close();
    to?.close();
    for (const file of [snapshot, snapshot + '-shm', snapshot + '-wal']) fs.rmSync(file, { force: true });
  }
}

if (require.main === module) {
  try {
    const [, , source, target] = process.argv;
    if (!source || !target) throw Error('Cách dùng: node --no-warnings import-telegram-admin.js <admin-v3.db> <inventory.sqlite>');
    console.log(JSON.stringify(importDesktop(source, target)));
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}

module.exports = { importDesktop };
