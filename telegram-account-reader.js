function normalizeGroupMessage(message, group) {
  const chat = Number(message.chatId?.toString());
  if (!group || !Number.isSafeInteger(chat) || chat >= 0 || !Number.isInteger(message.id) || message.id <= 0) return null;
  if (message.isPrivate || message.chat?.broadcast || message.isGroup === false || message.sender?.bot) return null;
  const forum = Boolean(group.forum);
  const reply = message.replyTo;
  const topic = forum ? reply?.replyToTopId || (reply?.forumTopic ? reply.replyToMsgId : null) || 1 : 0;
  const date = message.date instanceof Date ? Math.floor(message.date.getTime() / 1000) : message.date;
  if (!Number.isInteger(date)) return null;
  const senderId = Number(message.senderId?.toString());
  return {
    message_id: message.id,
    chat: { id: chat, title: group.title, is_forum: forum, type: String(chat).startsWith('-100') ? 'supergroup' : 'group' },
    date, is_topic_message: forum, message_thread_id: topic, text: message.message || '',
    from: { id: Number.isSafeInteger(senderId) && senderId > 0 ? senderId : undefined,
      first_name: message.sender?.firstName || message.sender?.title, last_name: message.sender?.lastName },
    reply_to_message: reply?.replyToMsgId && !reply.replyToPeerId ? { message_id: reply.replyToMsgId } : undefined
  };
}

function createTelegramAccountReader({ db, secretStore, onMessage, findGroup, now = Date.now }) {
  db.exec('CREATE TABLE IF NOT EXISTS tg_account_reader (id INTEGER PRIMARY KEY CHECK(id=1),secret TEXT NOT NULL,session TEXT NOT NULL,account TEXT NOT NULL)');
  const saved = db.prepare('SELECT * FROM tg_account_reader WHERE id=1');
  let client;
  let attempt;
  let phase = 'idle';
  let error = '';
  let lastMessage;
  let lastConnect = null;

  function configure({ apiId, apiHash }) {
    if (!Number.isInteger(apiId) || apiId < 1 || !/^[a-f0-9]{32}$/i.test(apiHash || '')) throw Error('Thông tin ứng dụng Telegram không hợp lệ.');
    const prior = saved.get();
    if (prior) throw Error('Web đã có thông tin ứng dụng Telegram.');
    db.prepare("INSERT INTO tg_account_reader VALUES(1,?,'','')").run(secretStore.seal(JSON.stringify({ apiId, apiHash })));
    return { ok: true };
  }

  function status() {
    const value = saved.get();
    const qr = attempt?.qr && attempt.expires > now() / 1000 ? attempt.qr : undefined;
    return { configured: Boolean(value), account: value?.account, enrolled: Boolean(value?.session),
      connected: phase === 'connected' && !!client?.connected, phase, qr, error, lastMessage };
  }

  function build(value, session) {
    const { TelegramClient } = require('teleproto');
    const { StringSession } = require('teleproto/sessions');
    const credentials = JSON.parse(secretStore.open(value.secret));
    const instance = new TelegramClient(new StringSession(session), credentials.apiId, credentials.apiHash, {
      connectionRetries: 1, requestRetries: 1, deviceModel: 'Chạy tính toán Web'
    });
    instance.setLogLevel('none');
    return { instance, credentials };
  }

  function attach(instance) {
    const { NewMessage } = require('teleproto/events');
    instance.addEventHandler(event => {
      try {
        if (client !== instance) return;
        const chat = event.message.chatId?.toString();
        const group = chat && findGroup(chat);
        const message = normalizeGroupMessage(event.message, group);
        if (!message) return;
        onMessage(message);
        lastMessage = now();
      } catch {
        error = 'Đã nhận tin từ Telegram nhưng chưa lưu được vào web.';
      }
    }, new NewMessage({}));
  }

  function clearPassword(pending) {
    pending.cancelPassword?.();
    pending.cancelPassword = undefined;
    pending.acceptPassword = undefined;
  }

  function startQr() {
    const value = saved.get();
    if (!value) throw Error('Chưa có thông tin ứng dụng Telegram Reader.');
    if (attempt || phase === 'connecting') throw Error('Đang kết nối Telegram.');
    if (value.session) throw Error('Đã lưu phiên Telegram. Xóa phiên web trước khi đổi tài khoản.');
    const { instance, credentials } = build(value, '');
    const controller = new AbortController();
    const pending = { controller };
    attempt = pending;
    phase = 'connecting';
    error = '';
    const until = setTimeout(() => controller.abort(), 180000);
    until.unref?.();
    controller.signal.addEventListener('abort', () => {
      clearPassword(pending);
      Promise.resolve(instance.disconnect()).catch(() => {});
    }, { once: true });
    (async () => {
      try {
        await instance.connect();
        const account = await instance.signInUserWithQrCode(credentials, {
          abortSignal: controller.signal,
          qrCode: async ({ token, expires }) => {
            const matrix = require('qrcode').create('tg://login?token=' + Buffer.from(token).toString('base64url')).modules;
            pending.qr = { size: matrix.size, cells: Buffer.from(matrix.data).toString('base64') };
            pending.expires = expires;
            phase = 'qr';
          },
          password: () => new Promise((resolve, reject) => {
            if (controller.signal.aborted) return reject(Error('Đã hủy.'));
            pending.qr = undefined;
            pending.cancelPassword = () => reject(Error('Đã hủy.'));
            pending.acceptPassword = resolve;
            phase = 'password';
          }),
          onError: async () => false
        });
        if (controller.signal.aborted) throw Error('Đã hủy.');
        const name = String(account.username ? '@' + account.username : [account.firstName, account.lastName].filter(Boolean).join(' ')).slice(0, 120);
        db.prepare('UPDATE tg_account_reader SET session=?,account=? WHERE id=1')
          .run(secretStore.seal(instance.session.save()), name || 'Telegram Reader');
        client = instance;
        attach(instance);
        phase = 'connected';
      } catch {
        phase = 'idle';
        error = controller.signal.aborted ? 'Phiên QR đã dừng hoặc hết thời gian.' : 'Telegram chưa xác nhận đăng nhập. Mở lại mã QR để thử.';
        await instance.destroy().catch(() => {});
      } finally {
        clearTimeout(until);
        clearPassword(pending);
        if (attempt === pending) attempt = undefined;
      }
    })();
    return status();
  }

  function password({ value }) {
    if (!attempt?.acceptPassword || typeof value !== 'string' || !value || value.length > 256) throw Error('Phiên này chưa yêu cầu mật khẩu Telegram.');
    const accept = attempt.acceptPassword;
    attempt.acceptPassword = undefined;
    attempt.cancelPassword = undefined;
    phase = 'connecting';
    accept(value);
    return { ok: true };
  }

  async function resume() {
    const value = saved.get();
    if (!value?.session || client || attempt || phase === 'connecting' ||
        (lastConnect !== null && now() - lastConnect < 30_000)) return;
    lastConnect = now();
    phase = 'connecting';
    let instance;
    try {
      ({ instance } = build(value, secretStore.open(value.session)));
      await instance.connect();
      if (!await instance.checkAuthorization()) throw Error('Phiên đã hết hiệu lực.');
      client = instance;
      attach(instance);
      phase = 'connected';
      error = '';
    } catch {
      if (instance) await instance.destroy().catch(() => {});
      client = undefined;
      phase = 'idle';
      error = 'Chưa khôi phục được phiên Telegram Reader. Kiểm tra kết nối hoặc xóa phiên web rồi quét QR lại.';
    }
  }

  async function reset() {
    if (attempt) {
      attempt.controller.abort();
      return { ok: true };
    }
    if (phase === 'connecting') throw Error('Chờ lần kết nối hoàn tất trước khi dừng.');
    const previous = client;
    client = undefined;
    if (previous) await previous.destroy().catch(() => {});
    db.prepare("UPDATE tg_account_reader SET session='',account='' WHERE id=1").run();
    phase = 'idle';
    error = '';
    lastConnect = null;
    lastMessage = undefined;
    return { ok: true };
  }

  async function close() {
    attempt?.controller.abort();
    const previous = client;
    client = undefined;
    if (previous) await previous.destroy().catch(() => {});
  }

  return { configure, status, startQr, password, resume, reset, close };
}

module.exports = { createTelegramAccountReader, normalizeGroupMessage };
