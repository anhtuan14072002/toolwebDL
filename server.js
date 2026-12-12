const http=require('node:http');
const fs=require('node:fs');
const path=require('node:path');
const {DatabaseSync}=require('node:sqlite');
const {randomUUID}=require('node:crypto');
const {validateItem,validateBatch,salePrice}=require('./inventory');
const sharing=require('./sharing');
const billing=require('./billing');
const {formatReport:formatAotuReport}=require('./aotu_telegram');
const {createAotuBalance}=require('./aotu_balance');
const {checkProfile}=require('./checklive');
const {createAlertEngine}=require('./alert_engine');
const {createTelegramControl}=require('./telegram-control');
function telegramProfileMatches(profileType,resourceType){const p=String(profileType||'').trim().toLocaleUpperCase('vi'),r=String(resourceType||'').trim().toLocaleUpperCase('vi');if(p==='TÀI KHOẢN')return ['SCAN','BM'].includes(r);if(p==='PAGE - VIA')return ['PAGE','VIA','VIA IG'].includes(r);return p===r}

function syncProfileScope(body){
  const scope=body.scope??'issued';
  if(scope!=='stock'&&scope!=='issued')throw Error('Mục cấu hình đồng bộ không hợp lệ');
  return scope;
}
function createApp(options={}) {
  const db=new DatabaseSync(options.database || path.join(__dirname,'inventory.sqlite'));
  const secretStore=options.secretStore||require('./secure-store');
  const telegramControl=createTelegramControl({db,secretStore,request:options.telegramControlRequest,now:options.telegramControlNow});
  db.exec(`PRAGMA journal_mode=WAL;
    CREATE TABLE IF NOT EXISTS employees (name TEXT PRIMARY KEY, active INTEGER NOT NULL DEFAULT 1);
    CREATE TABLE IF NOT EXISTS aotu_employees (name TEXT PRIMARY KEY, spreadsheet_id TEXT NOT NULL, sheet_name TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS aotu_connection (id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS aotu_snapshots (name TEXT PRIMARY KEY, spreadsheet_id TEXT NOT NULL, sheet_name TEXT NOT NULL, values_json TEXT NOT NULL, updated_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS aotu_telegram (name TEXT PRIMARY KEY, secret TEXT NOT NULL, chat_id TEXT NOT NULL, topic TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS aotu_balance_telegram (name TEXT PRIMARY KEY, secret TEXT NOT NULL, chat_id TEXT NOT NULL, topic TEXT NOT NULL, threshold REAL NOT NULL);
    CREATE TABLE IF NOT EXISTS aotu_telegram_log (name TEXT NOT NULL, slot TEXT NOT NULL, status TEXT NOT NULL, PRIMARY KEY(name,slot));
    CREATE TABLE IF NOT EXISTS page_types (name TEXT PRIMARY KEY);
    CREATE TABLE IF NOT EXISTS bm_account_types (name TEXT PRIMARY KEY);
    CREATE TABLE IF NOT EXISTS scan_account_types (name TEXT PRIMARY KEY);
    CREATE TABLE IF NOT EXISTS sync_connection (id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL, spreadsheet_id TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS sync_configs (type TEXT PRIMARY KEY, sheet_name TEXT NOT NULL, fields TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS sync_jobs (id TEXT PRIMARY KEY, type TEXT NOT NULL, sheet_name TEXT NOT NULL, payload TEXT NOT NULL, status TEXT NOT NULL, error TEXT, created_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS sync_job_items (job_id TEXT NOT NULL, item_id TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS import_sync_jobs (job_id TEXT PRIMARY KEY);
    CREATE TABLE IF NOT EXISTS items (id TEXT PRIMARY KEY, data TEXT NOT NULL, status TEXT NOT NULL DEFAULT 'Còn hàng', employee TEXT, issued_at TEXT);
    CREATE TABLE IF NOT EXISTS sheet_profiles (id TEXT PRIMARY KEY, name TEXT NOT NULL, type TEXT NOT NULL, spreadsheet_id TEXT NOT NULL, sheet_name TEXT NOT NULL, fields TEXT NOT NULL, secret TEXT NOT NULL, auto INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS telegram_profiles (id TEXT PRIMARY KEY, name TEXT NOT NULL, type TEXT NOT NULL, chat_id TEXT NOT NULL, topics TEXT NOT NULL, fields TEXT NOT NULL, secret TEXT NOT NULL, auto INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS stock_sync_configs (id TEXT PRIMARY KEY, name TEXT NOT NULL, sheet_id TEXT REFERENCES sheet_profiles(id) ON DELETE SET NULL, telegram_id TEXT REFERENCES telegram_profiles(id) ON DELETE SET NULL, sync_sheets INTEGER NOT NULL DEFAULT 0, sync_telegram INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS stock_sync_selection (id INTEGER PRIMARY KEY CHECK(id=1), config_id TEXT REFERENCES stock_sync_configs(id) ON DELETE SET NULL);
    CREATE TABLE IF NOT EXISTS telegram_jobs (id TEXT PRIMARY KEY, profile_name TEXT NOT NULL, payload TEXT NOT NULL, status TEXT NOT NULL, error TEXT, sent INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS telegram_history (job_id TEXT NOT NULL, item_id TEXT NOT NULL, chat_id TEXT NOT NULL, topic TEXT NOT NULL, status TEXT NOT NULL, created_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS backup_connection (id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL, targets TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS backup_profiles (id TEXT PRIMARY KEY, name TEXT NOT NULL, secret TEXT NOT NULL, targets TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 0 CHECK(active IN (0,1)));
    CREATE UNIQUE INDEX IF NOT EXISTS backup_profiles_one_active ON backup_profiles(active) WHERE active=1;
    CREATE TABLE IF NOT EXISTS backup_jobs (id TEXT PRIMARY KEY, target INTEGER NOT NULL, spreadsheet_id TEXT NOT NULL, sheet_name TEXT NOT NULL, payload TEXT NOT NULL, status TEXT NOT NULL, error TEXT, count INTEGER NOT NULL, created_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS billing_entries (id TEXT PRIMARY KEY, item_id TEXT NOT NULL, type TEXT NOT NULL, employee TEXT NOT NULL, cents INTEGER NOT NULL, month TEXT NOT NULL, issued_at TEXT NOT NULL, returned INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS billing_history (id TEXT PRIMARY KEY, entry_id TEXT NOT NULL, item_id TEXT NOT NULL, type TEXT NOT NULL, action TEXT NOT NULL, from_employee TEXT, to_employee TEXT, cents INTEGER NOT NULL, month TEXT NOT NULL, at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS billing_expenses (id TEXT PRIMARY KEY, month TEXT NOT NULL, name TEXT NOT NULL, cents INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS billing_connection (id INTEGER PRIMARY KEY CHECK(id=1), spreadsheet_id TEXT NOT NULL, secret TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS billing_sync (month TEXT PRIMARY KEY, status TEXT NOT NULL, error TEXT, updated_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS scan_profile_ids (item_id TEXT PRIMARY KEY, profile_id TEXT NOT NULL UNIQUE);
    CREATE TABLE IF NOT EXISTS checklive_tracking (kind TEXT NOT NULL, item_id TEXT NOT NULL, enabled INTEGER NOT NULL DEFAULT 1, observed TEXT, checked_at TEXT, error TEXT, PRIMARY KEY(kind,item_id));
    CREATE TABLE IF NOT EXISTS checklive_config (id INTEGER PRIMARY KEY CHECK(id=1), secret TEXT NOT NULL, chat_id TEXT NOT NULL, topic TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS checklive_history (id TEXT PRIMARY KEY, kind TEXT NOT NULL, item_id TEXT NOT NULL, profile_id TEXT NOT NULL, old_status TEXT, new_status TEXT NOT NULL, created_at TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS app_migrations (name TEXT PRIMARY KEY);`);
  if(!db.prepare('PRAGMA table_info(aotu_snapshots)').all().some(x=>x.name==='previous_total'))db.exec('ALTER TABLE aotu_snapshots ADD COLUMN previous_total TEXT');
  if(!db.prepare('PRAGMA table_info(billing_expenses)').all().some(x=>x.name==='date'))db.exec('ALTER TABLE billing_expenses ADD COLUMN date TEXT');
  if(!db.prepare('PRAGMA table_info(checklive_config)').all().some(x=>x.name==='message'))db.exec("ALTER TABLE checklive_config ADD COLUMN message TEXT NOT NULL DEFAULT 'Thay đổi trạng thái:'");
  db.exec("CREATE TABLE IF NOT EXISTS checklive_profiles (id TEXT PRIMARY KEY,name TEXT NOT NULL,secret TEXT NOT NULL,chat_id TEXT NOT NULL,topic TEXT NOT NULL,message TEXT NOT NULL,active INTEGER NOT NULL DEFAULT 0)");
  for(const table of ['checklive_config','checklive_profiles'])if(!db.prepare('PRAGMA table_info('+table+')').all().some(x=>x.name==='via_message'))db.exec("ALTER TABLE "+table+" ADD COLUMN via_message TEXT NOT NULL DEFAULT ''");
  if(!db.prepare('SELECT 1 FROM checklive_profiles LIMIT 1').get()){const legacy=db.prepare('SELECT * FROM checklive_config WHERE id=1').get();if(legacy)db.prepare('INSERT INTO checklive_profiles(id,name,secret,chat_id,topic,message,active) VALUES(?,?,?,?,?,?,1)').run(randomUUID(),'Cấu hình hiện có',legacy.secret,legacy.chat_id,legacy.topic,legacy.message)}
  if(!db.prepare('PRAGMA table_info(checklive_tracking)').all().some(x=>x.name==='last_result'))db.exec('ALTER TABLE checklive_tracking ADD COLUMN last_result TEXT');
  if(!db.prepare('PRAGMA table_info(checklive_history)').all().some(x=>x.name==='delivery'))db.exec("ALTER TABLE checklive_history ADD COLUMN delivery TEXT NOT NULL DEFAULT 'pending'");
  if(!db.prepare('SELECT 1 FROM app_migrations WHERE name=?').get('sheet-profiles-v1')){
    db.exec('BEGIN');try{const conn=db.prepare('SELECT * FROM sync_connection WHERE id=1').get();if(conn)for(const c of db.prepare('SELECT * FROM sync_configs').all())db.prepare('INSERT INTO sheet_profiles(id,name,type,spreadsheet_id,sheet_name,fields,secret,auto) VALUES(?,?,?,?,?,?,?,1)').run(randomUUID(),`Cấu hình ${c.type}`,c.type,conn.spreadsheet_id,c.sheet_name,c.fields,conn.secret);db.prepare('INSERT INTO app_migrations VALUES(?)').run('sheet-profiles-v1');db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}
  }
  if(!db.prepare('SELECT 1 FROM app_migrations WHERE name=?').get('stock-sync-profiles-v1')){
    db.exec('BEGIN IMMEDIATE');
    try{
      if(db.prepare('INSERT OR IGNORE INTO app_migrations VALUES(?)').run('stock-sync-profiles-v1').changes){
        for(const table of ['sheet_profiles','telegram_profiles']){
          if(!db.prepare('PRAGMA table_info('+table+')').all().some(column=>column.name==='scope')){
            db.exec("ALTER TABLE "+table+" ADD COLUMN scope TEXT NOT NULL DEFAULT 'issued' CHECK(scope IN ('issued','stock'))");
          }
        }
        const sheets=db.prepare("INSERT INTO sheet_profiles(id,name,type,spreadsheet_id,sheet_name,fields,secret,auto,scope) SELECT ?,name,type,spreadsheet_id,sheet_name,fields,secret,auto,'stock' FROM sheet_profiles WHERE id=?");
        const telegram=db.prepare("INSERT INTO telegram_profiles(id,name,type,chat_id,topics,fields,secret,auto,scope) SELECT ?,name,type,chat_id,topics,fields,secret,auto,'stock' FROM telegram_profiles WHERE id=?");
        for(const {id} of db.prepare("SELECT id FROM sheet_profiles WHERE auto=1 AND scope='issued'").all())sheets.run(randomUUID(),id);
        for(const {id} of db.prepare("SELECT id FROM telegram_profiles WHERE auto=1 AND scope='issued'").all())telegram.run(randomUUID(),id);
      }
      db.exec('COMMIT');
    }catch(error){db.exec('ROLLBACK');throw error}
  }
  if(!db.prepare('SELECT 1 FROM app_migrations WHERE name=?').get('stock-sync-employees-v1')){
    db.exec('BEGIN IMMEDIATE');
    try{
      if(db.prepare('INSERT OR IGNORE INTO app_migrations VALUES(?)').run('stock-sync-employees-v1').changes){
        db.exec('ALTER TABLE stock_sync_configs ADD COLUMN employee TEXT REFERENCES employees(name)');
        db.exec('ALTER TABLE stock_sync_selection ADD COLUMN employee_mode INTEGER NOT NULL DEFAULT 0 CHECK(employee_mode IN (0,1))');
        db.exec('CREATE UNIQUE INDEX stock_sync_employee ON stock_sync_configs(employee) WHERE employee IS NOT NULL');
      }
      db.exec('COMMIT');
    }catch(error){db.exec('ROLLBACK');throw error}
  }
  if(!db.prepare('SELECT 1 FROM app_migrations WHERE name=?').get('backup-profiles-v1')){
    db.exec('BEGIN IMMEDIATE');
    try{
      if(db.prepare('INSERT OR IGNORE INTO app_migrations VALUES(?)').run('backup-profiles-v1').changes){
        db.prepare('INSERT INTO backup_profiles(id,name,secret,targets,active) SELECT ?,?,secret,targets,1 FROM backup_connection WHERE id=1').run(randomUUID(),'Cấu hình Backup hiện có');
        db.prepare('DELETE FROM backup_connection WHERE id=1').run();
      }
      db.exec('COMMIT');
    }catch(e){db.exec('ROLLBACK');throw e}
  }
  if(!db.prepare("SELECT 1 FROM sqlite_master WHERE type='table' AND name='account_types'").get()) {
    db.exec('BEGIN');
    try {
      db.exec('CREATE TABLE account_types (name TEXT PRIMARY KEY)');
      const add=db.prepare('INSERT OR IGNORE INTO account_types(name) VALUES (?)');
      for(const row of db.prepare('SELECT data FROM items').all()) {const type=JSON.parse(row.data).type; if(typeof type==='string' && type.trim()) add.run(type.trim());}
      db.exec('COMMIT');
    } catch(e) {db.exec('ROLLBACK'); throw e;}
  }
  for(const name of ['Dương','Kiều','Hiếu','Lương','Hưng']) db.prepare('INSERT OR IGNORE INTO employees(name) VALUES (?)').run(name);
  if(!db.prepare('SELECT 1 FROM app_migrations WHERE name=?').get('aotu-duong-v1')){db.prepare('INSERT OR IGNORE INTO aotu_employees VALUES(?,?,?)').run('Dương','1hzSPkbY3pfOIcA42sEnB_d_LdOx3yn6uBioJKJjqHyM','Check tiền - real time');db.prepare('INSERT INTO app_migrations VALUES(?)').run('aotu-duong-v1')}
  db.prepare("UPDATE sync_jobs SET status='unknown', error='Ứng dụng đóng khi đang gửi; hãy kiểm tra Sheet trước khi gửi lại.' WHERE status='sending'").run();
  db.prepare("UPDATE sync_jobs SET status='cancelled',error='Đã tắt đồng bộ khi nhập hàng.' WHERE status IN ('queued','conflict') AND id IN (SELECT job_id FROM import_sync_jobs)").run();
  db.prepare("UPDATE telegram_jobs SET status='unknown',error='Ứng dụng đóng khi đang gửi; hãy kiểm tra topic trước khi gửi lại.' WHERE status='sending'").run();
  db.prepare("UPDATE telegram_history SET status='unknown' WHERE status='sending'").run();
  db.prepare("UPDATE checklive_history SET delivery='unknown' WHERE delivery='sending'").run();
  const scanProfileByItem=db.prepare('SELECT profile_id FROM scan_profile_ids WHERE item_id=?');
  function itemFromRow(row){const obj=JSON.parse(row.data),history=Array.isArray(obj.history)?obj.history:(row.status==='Đã xuất'&&row.employee?[{action:'issue',to:row.employee,at:row.issued_at,legacy:true}]:[]);return {...obj,history,profile_id:String(obj.type||'').trim().toUpperCase()==='SCAN'?(scanProfileByItem.get(row.id)?.profile_id||''):undefined,page_bm_id:String(obj.type||'').trim().toUpperCase()==='PAGE'?obj.bm_id:undefined,id:row.id,status:row.status,employee:row.employee,issued_at:row.issued_at,sale:salePrice(obj.cost)}}
  const itemById=db.prepare('SELECT * FROM items WHERE id=?');
  function items() {return db.prepare('SELECT * FROM items ORDER BY rowid DESC').all().map(itemFromRow)}
  function selected(ids) {
    if (!Array.isArray(ids) || !ids.length || new Set(ids).size!==ids.length) throw Error('Hãy chọn ít nhất một hàng');
    const rows=ids.map(id=>typeof id==='string'?itemById.get(id):undefined);if(rows.some(row=>!row))throw Error('Hàng đã chọn không tồn tại');return rows.map(itemFromRow);
  }
  async function sendSyncJob(id,overwrite=false){
    if(db.prepare('SELECT 1 FROM import_sync_jobs WHERE job_id=?').get(id))throw Error('Đã tắt đồng bộ khi nhập hàng');
    const job=db.prepare('SELECT * FROM sync_jobs WHERE id=?').get(id);if(!job)throw Error('Không tìm thấy lần đồng bộ');if(job.status==='done'||job.status==='confirmed')throw Error('Lần này đã gửi thành công');if(job.status==='sending')throw Error('Lần này đang được gửi');
    db.prepare("UPDATE sync_jobs SET status='sending',error=NULL WHERE id=?").run(id);
    try{const payload=JSON.parse(secretStore.open(job.payload)),conn=db.prepare('SELECT * FROM sync_connection WHERE id=1').get(),credentials=payload.credentials||(conn&&JSON.parse(secretStore.open(conn.secret)));const sender=payload.operation==='replace'?(options.googleReplace||sharing.googleReplace):(options.googleSend||sharing.googleSend);const result=await sender({...payload,credentials,createIfMissing:payload.createIfMissing??true,overwrite,approvedDuplicates:overwrite?JSON.parse(job.error||'[]'):[]});if(result?.status==='conflict'){db.prepare("UPDATE sync_jobs SET status='conflict',error=? WHERE id=?").run(JSON.stringify(result.duplicates),id);return {id,status:'conflict',duplicates:result.duplicates,sheetName:job.sheet_name,profileName:payload.profileName||''}}db.prepare("UPDATE sync_jobs SET status='done',error=NULL WHERE id=?").run(id);return {id,status:'done'}}
    catch(e){const error=String(e.message||'Không thể gửi').slice(0,500);db.prepare("UPDATE sync_jobs SET status='unknown',error=? WHERE id=?").run(error,id);return {id,status:'unknown',error}}
  }
  let syncTail=Promise.resolve();const scheduledSyncJobs=new Set();
  function scheduleSyncJob(id,overwrite=false){if(scheduledSyncJobs.has(id))throw Error('Lần đồng bộ này đang chờ hoặc đang gửi');scheduledSyncJobs.add(id);const run=syncTail.then(()=>sendSyncJob(id,overwrite));syncTail=run.catch(()=>{});return run.finally(()=>scheduledSyncJobs.delete(id))}
  let telegramTail=Promise.resolve();const scheduledTelegramJobs=new Set();
  async function sendTelegramJob(id,confirmed=false){
    const job=db.prepare('SELECT * FROM telegram_jobs WHERE id=?').get(id);if(!job||!['queued','conflict'].includes(job.status))throw Error('Lần gửi Telegram không còn chờ xử lý');
    const p=JSON.parse(secretStore.open(job.payload)),find=db.prepare("SELECT 1 FROM telegram_history WHERE item_id=? AND chat_id=? AND topic=? AND status IN ('sent','unknown') LIMIT 1"),duplicates=p.items.filter(x=>find.get(x.id,p.chatId,p.topic)).map(x=>x.id);
    if(duplicates.length&&(!confirmed||job.error!==JSON.stringify(duplicates))){db.prepare("UPDATE telegram_jobs SET status='conflict',error=? WHERE id=?").run(JSON.stringify(duplicates),id);return {id,status:'conflict',duplicates,profileName:job.profile_name,topic:p.topic}}
    db.prepare("UPDATE telegram_jobs SET status='sending',error=NULL WHERE id=?").run(id);let count=0;
    try{
      const clean=v=>String(v??'').replace(/[\r\n]+/g,' ').trim(),line=item=>{const kind=String(item.type||'').trim().toUpperCase();if(['SCAN','BM'].includes(kind))return [item.type,sharing.fieldValue(item,'currency_timezone'),item.id,item.via].map(clean).filter(Boolean).join(' ');return [item.type,item.id,...p.fields.filter(k=>!['type','id','employee','issued_at'].includes(k)).map(k=>sharing.fieldValue(item,k))].map(clean).filter(Boolean).join(' ')};
      const synced=db.prepare("SELECT 1 WHERE EXISTS(SELECT 1 FROM sync_jobs j JOIN sync_job_items i ON i.job_id=j.id WHERE i.item_id=?1 AND j.status IN ('done','confirmed') AND j.created_at>=?2) AND NOT EXISTS(SELECT 1 FROM sync_jobs j JOIN sync_job_items i ON i.job_id=j.id WHERE i.item_id=?1 AND j.status NOT IN ('done','confirmed') AND j.created_at>=?2)"),sendAt=sharing.displayValue('issued_at',new Date().toISOString());
      const html=value=>String(value).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
      const isPageVia=chunk=>chunk.every(item=>['PAGE','VIA','VIA IG'].includes(String(item.type||'').trim().toUpperCase()));
      const textFor=chunk=>{const done=chunk.every(item=>item.issued_at&&synced.get(item.id,item.issued_at));if(isPageVia(chunk)){const counts=new Map();for(const item of chunk){const name=clean(item.type);counts.set(name,(counts.get(name)||0)+1)}return [...counts].map(([name,count])=>`Đã cấp ${count} ${html(name)}.`).join('\n')+'\n'+(done?'Đã đồng bộ lên Google Sheets, hãy kiểm tra.':'Chưa xác nhận đồng bộ Google Sheets, hãy kiểm tra.')}return 'Trả đơn:\n'+chunk.map(item=>html(line(item))).join('\n')+'\n\nDanh sách ID (bấm để sao chép):\n<pre>'+chunk.map(item=>html(clean(item.id))).join('\n')+'</pre>\n\nNgày giờ: '+sendAt+'\n'+(done?'Đã đồng bộ lên Google Sheets':'Chưa xác nhận đồng bộ Google Sheets')};
      const chunks=[];let chunk=[];for(const item of p.items){if(textFor([item]).length>4096)throw Error(`Nội dung ID ${item.id} vượt giới hạn Telegram`);if(chunk.length&&textFor([...chunk,item]).length>4096){chunks.push(chunk);chunk=[]}chunk.push(item)}if(chunk.length)chunks.push(chunk);
      for(const group of chunks){const at=new Date().toISOString(),insert=db.prepare('INSERT INTO telegram_history VALUES(?,?,?,?,?,?)');db.exec('BEGIN');try{for(const item of group)insert.run(id,item.id,p.chatId,p.topic,'sending',at);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}await (options.telegramSend||sharing.telegramSend)(p.token,p.chatId,p.topic,textFor(group),undefined,'HTML',isPageVia(group)?undefined:group.map(item=>clean(item.id)).join('\n'));db.prepare("UPDATE telegram_history SET status='sent' WHERE job_id=? AND status='sending'").run(id);count+=group.length;db.prepare('UPDATE telegram_jobs SET sent=? WHERE id=?').run(count,id)}db.prepare("UPDATE telegram_jobs SET status='done' WHERE id=?").run(id);return {id,status:'done',count}}
    catch(e){db.prepare("UPDATE telegram_history SET status='unknown' WHERE job_id=? AND status='sending'").run(id);const error=String(e.message||'Không thể gửi').split(p.token).join('[ẩn token]').slice(0,400);db.prepare("UPDATE telegram_jobs SET status='unknown',error=? WHERE id=?").run(error,id);return {id,status:'unknown',count,error}}
  }
  function scheduleTelegram(id,confirmed=false){if(scheduledTelegramJobs.has(id))throw Error('Lần gửi Telegram đang xử lý');scheduledTelegramJobs.add(id);const run=telegramTail.then(()=>sendTelegramJob(id,confirmed));telegramTail=run.catch(()=>{});return run.finally(()=>scheduledTelegramJobs.delete(id))}
  db.prepare("UPDATE backup_jobs SET status='unknown',error='Ứng dụng đóng khi đang gửi; hãy kiểm tra Sheet trước khi gửi lại.' WHERE status='sending'").run();
  let backupTail=Promise.resolve();
  function scheduleBackup(id){const run=backupTail.then(async()=>{const job=db.prepare('SELECT * FROM backup_jobs WHERE id=?').get(id);if(!job||job.status!=='queued')return;db.prepare("UPDATE backup_jobs SET status='sending' WHERE id=?").run(id);try{await (options.backupSend||sharing.googleBackup)(JSON.parse(secretStore.open(job.payload)));db.prepare("UPDATE backup_jobs SET status='done',error=NULL WHERE id=?").run(id)}catch(e){db.prepare("UPDATE backup_jobs SET status='unknown',error=? WHERE id=?").run(String(e.message||'Không xác nhận được kết quả').slice(0,400),id)}});backupTail=run.catch(()=>{});return run}
  for(const job of db.prepare("SELECT id FROM backup_jobs WHERE status='queued' ORDER BY rowid").all())scheduleBackup(job.id).catch(()=>{});
  const activeBackup = db.prepare('SELECT * FROM backup_profiles WHERE active=1');
  const backupById = db.prepare('SELECT * FROM backup_profiles WHERE id=?');
  function enqueueBackupSnapshot(profile, snapshot) {
    if(!snapshot.length)return [];
    const credentials=JSON.parse(secretStore.open(profile.secret));
    const insert=db.prepare('INSERT INTO backup_jobs VALUES(?,?,?,?,?,?,?,?,?)');
    const createdAt=new Date().toISOString();
    return JSON.parse(profile.targets).map((target,index)=>{
      const id=randomUUID();
      const payload=secretStore.seal(JSON.stringify({...target,credentials,items:snapshot}));
      insert.run(id,index+1,target.spreadsheetId,target.sheetName,payload,'queued',null,snapshot.length,createdAt);
      return id;
    });
  }
  function billForMonth(month){const entries=db.prepare('SELECT item_id AS id,type,employee,cents,issued_at AS issuedAt,returned FROM billing_entries WHERE month=? ORDER BY rowid').all(month),expenses=db.prepare('SELECT id,name,cents,date FROM billing_expenses WHERE month=? ORDER BY rowid').all(month),history=db.prepare('SELECT item_id AS itemId,type,action,from_employee AS fromEmployee,to_employee AS toEmployee,cents,at FROM billing_history WHERE month=? ORDER BY rowid').all(month);return {month,...billing.calculateBill(entries,expenses),daily:billing.dailyBill(month,entries,expenses),history}}
  let billingTail=Promise.resolve();const billingVersions=new Map();function scheduleBilling(month){const conn=db.prepare('SELECT * FROM billing_connection WHERE id=1').get();if(!conn)return;const version=(billingVersions.get(month)||0)+1;billingVersions.set(month,version);db.prepare("INSERT INTO billing_sync VALUES(?,?,?,?) ON CONFLICT(month) DO UPDATE SET status=excluded.status,error=NULL,updated_at=excluded.updated_at").run(month,'queued',null,new Date().toISOString());const run=billingTail.then(async()=>{const current=db.prepare('SELECT * FROM billing_connection WHERE id=1').get();if(!current)return;if(billingVersions.get(month)===version)db.prepare("UPDATE billing_sync SET status='sending',error=NULL WHERE month=?").run(month);try{await (options.googleBilling||sharing.googleBilling)({credentials:JSON.parse(secretStore.open(current.secret)),spreadsheetId:current.spreadsheet_id,month,bill:billForMonth(month)});if(billingVersions.get(month)===version)db.prepare("UPDATE billing_sync SET status='done',error=NULL,updated_at=? WHERE month=?").run(new Date().toISOString(),month)}catch(e){if(billingVersions.get(month)===version)db.prepare("UPDATE billing_sync SET status='error',error=?,updated_at=? WHERE month=?").run(String(e.message||'Không đồng bộ được').slice(0,400),new Date().toISOString(),month)}});billingTail=run.catch(()=>{});return run}
  for(const row of db.prepare("SELECT month FROM billing_sync WHERE status IN ('queued','sending')").all())scheduleBilling(row.month);
  const balanceAlerts=createAotuBalance(db,{secretStore,send:options.aotuBalanceSend,updates:options.aotuBalanceUpdates,answer:options.aotuBalanceAnswer,history:options.aotuBalanceHistory});
  const recovery=createAlertEngine(db,{secretStore,profileCheck:options.profileCheck||checkProfile,now:options.now,alertSend:options.alertSend,alertHistory:options.alertHistory,updates:options.alertUpdates,answer:options.answerCallback,externalCallback:balanceAlerts.callback});
  let liveRunning=null,liveLast=null,livePausedUntil=0,liveChecked=0,liveTotal=0,liveRevision=0;
  async function runCheckLive(){
    if(liveRunning)return liveRunning;
    liveRunning=(async()=>{const started=Date.now(),all=[];for(const kind of ['scan','via'])for(const row of (await dispatch('/api/checklive-list',{kind})).items)if(row.enabled&&row.profileId)all.push({...row,kind});let cursor=0,checked=0,limited=false;liveChecked=0;liveTotal=all.length;
      async function worker(){while(cursor<all.length&&!limited){const row=all[cursor++];let result;try{result=await (options.profileCheck||checkProfile)(row.profileId)}catch{result={status:'UNKNOWN',reason:'Không thể kiểm tra'}}const at=new Date().toISOString();if(!['LIVE','DIE','UNKNOWN'].includes(result?.status))result={status:'UNKNOWN',reason:'Kết quả không hợp lệ'};if(result.rateLimited){limited=true;livePausedUntil=Date.now()+300000}const current=db.prepare('SELECT enabled,observed FROM checklive_tracking WHERE kind=? AND item_id=?').get(row.kind,row.id);if(current&&!current.enabled)continue;if(!itemById.get(row.id))continue;if(row.kind==='scan'&&scanProfileByItem.get(row.id)?.profile_id!==row.profileId)continue;const old=current?.observed||(row.kind==='scan'?'DIE':'LIVE');db.prepare('INSERT INTO checklive_tracking(kind,item_id,enabled,observed,checked_at,error,last_result) VALUES(?,?,1,?,?,?,?) ON CONFLICT(kind,item_id) DO UPDATE SET observed=CASE WHEN excluded.observed IS NULL THEN checklive_tracking.observed ELSE excluded.observed END,checked_at=excluded.checked_at,error=excluded.error,last_result=excluded.last_result').run(row.kind,row.id,result.status==='UNKNOWN'?null:result.status,at,result.reason||'',result.status);if(result.status!=='UNKNOWN'&&result.status!==old&&((row.kind==='scan'&&result.status==='LIVE')||(row.kind==='via'&&result.status==='DIE')))db.prepare('INSERT INTO checklive_history(id,kind,item_id,profile_id,old_status,new_status,created_at) VALUES(?,?,?,?,?,?,?)').run(randomUUID(),row.kind,row.id,row.profileId,old,result.status,at);checked++;liveChecked=checked;liveRevision++}}
      await Promise.all(Array.from({length:Math.min(4,all.length)},worker));liveLast={total:all.length,checked,limited,startedAt:new Date(started).toISOString(),durationMs:Date.now()-started};await sendLiveAlerts();return liveLast;
    })().finally(()=>{liveRunning=null});return liveRunning;
  }
  const liveScanTemplate='ID tài khoản quảng cáo: {id_tkqc}\nID via tạo: {id_via_tao}\nĐã chuyển trạng thái:\nGốc đã sống lại\nVia giữ: {via_giu}\n\nVui lòng kiểm tra';
  const liveViaTemplate='ID via die: {id_via}\nTên hồ sơ: {ten_ho_so}\nĐã chuyển trạng thái:\n{trang_thai_cu} --> {trang_thai_moi}\nTên khách hàng: {ten_khach_hang}\n\nVui lòng kiểm tra';
  function liveMessageTemplate(value){const text=String(value||'').trim();return !text||text==='Thay đổi trạng thái:'?liveScanTemplate:text.replace('Đã chuyển trạng thái:\n{trang_thai_cu} --> {trang_thai_moi}','Đã chuyển trạng thái:\nGốc đã sống lại')}
  function renderLiveMessage(x,config,item){
      const via=item?String(JSON.parse(item.data).via||'—'):'—',pretty=v=>v==='LIVE'?'Live':v==='DIE'?'Die':String(v||'—');
      let template=liveMessageTemplate(config.message),text;
      if(x.kind==='scan'){
        if(!/\{(?:id_tkqc|id_via_tao|trang_thai_cu|trang_thai_moi|via_giu)\}/.test(template))template+='\n\n'+liveScanTemplate;
        const values={id_tkqc:x.item_id,id_via_tao:x.profile_id,trang_thai_cu:pretty(x.old_status),trang_thai_moi:pretty(x.new_status),via_giu:via};
        text=template.replace(/\{(id_tkqc|id_via_tao|trang_thai_cu|trang_thai_moi|via_giu)\}/g,(_,key)=>values[key]);
      }else {const values={id_via:x.profile_id,ten_ho_so:'',trang_thai_cu:pretty(x.old_status),trang_thai_moi:pretty(x.new_status),ten_khach_hang:item?.employee||''};text=String(config.via_message||liveViaTemplate).replace(/\{(id_via|ten_ho_so|trang_thai_cu|trang_thai_moi|ten_khach_hang)\}/g,(_,key)=>values[key]);}
    return text;
  }
  function formatScanHtml(text){return text.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/Gốc đã sống lại/g,'<b>Gốc đã sống lại</b>')}
  async function sendLiveAlerts(){
    const config=db.prepare('SELECT * FROM checklive_config WHERE id=1').get();if(!config)return;
    const alerts=db.prepare("SELECT * FROM checklive_history WHERE delivery='pending' ORDER BY rowid LIMIT 30").all();
    for(const x of alerts){
      const item=itemById.get(x.item_id);let text=renderLiveMessage(x,config,item);
      db.prepare("UPDATE checklive_history SET delivery='sending' WHERE id=? AND delivery='pending'").run(x.id);
      try{if(x.kind==='scan'){text=formatScanHtml(text)}const handled=x.kind==='scan'&&await recovery.initial(x,{text},item);if(!handled)await (options.telegramSend||sharing.telegramSend)(secretStore.open(config.secret),config.chat_id,config.topic,text,undefined,x.kind==='scan'?'HTML':undefined);db.prepare("UPDATE checklive_history SET delivery=? WHERE id=?").run(handled&&!handled.sent?'unknown':'sent',x.id)}catch{db.prepare("UPDATE checklive_history SET delivery='unknown' WHERE id=?").run(x.id)}
    }
  }
  const aotuRunning=new Map();
  const aotuTrackingWrites=new Set();
  async function refreshAotu(name){
    if(aotuTrackingWrites.has(name))throw Error('Đang lưu theo dõi số dư');
    if(aotuRunning.has(name))return aotuRunning.get(name);
    const work=(async()=>{const employee=db.prepare('SELECT * FROM aotu_employees WHERE name=?').get(name);if(!employee)throw Error('Không tìm thấy nhân viên AOTU');const connection=db.prepare('SELECT secret FROM aotu_connection WHERE id=1').get();if(!connection)throw Error('Hãy cấu hình tài khoản Google riêng cho Check tiền AOTU');const result=await (options.googleAotuRead||sharing.googleAotuRead)({credentials:JSON.parse(secretStore.open(connection.secret)),spreadsheetId:employee.spreadsheet_id,sheetName:employee.sheet_name});if(!Array.isArray(result.values)||!result.values.length)throw Error('Trang tính không có dữ liệu');const current=db.prepare('SELECT * FROM aotu_employees WHERE name=?').get(name);if(!current||current.spreadsheet_id!==employee.spreadsheet_id||current.sheet_name!==employee.sheet_name)throw Error('Cấu hình đã thay đổi trong khi cập nhật');const updatedAt=new Date().toISOString();db.prepare('INSERT INTO aotu_snapshots(name,spreadsheet_id,sheet_name,values_json,updated_at) VALUES(?,?,?,?,?) ON CONFLICT(name) DO UPDATE SET previous_total=CASE WHEN aotu_snapshots.spreadsheet_id=excluded.spreadsheet_id AND aotu_snapshots.sheet_name=excluded.sheet_name THEN json_extract(aotu_snapshots.values_json, \'$[1][1]\') END,spreadsheet_id=excluded.spreadsheet_id,sheet_name=excluded.sheet_name,values_json=excluded.values_json,updated_at=excluded.updated_at').run(name,employee.spreadsheet_id,employee.sheet_name,JSON.stringify(result.values),updatedAt);return {values:result.values,updatedAt}})();aotuRunning.set(name,work);try{const result=await work;await observeAotuBalance(name);return result}finally{aotuRunning.delete(name)}
  }
  async function refreshAllAotu(){for(const e of db.prepare('SELECT name FROM aotu_employees').all())try{await refreshAotu(e.name)}catch(e){console.error('Không cập nhật được AOTU:',String(e.message||e))}}
  async function observeAotuBalance(name){
    const snapshot=db.prepare('SELECT * FROM aotu_snapshots WHERE name=?').get(name);
    if(snapshot)balanceAlerts.observe(snapshot,Date.now());
    await balanceAlerts.tick();
  }
  async function sendAotuScheduled(now=new Date()){
    const slot=now.toISOString().slice(0,16);
    const rows=db.prepare('SELECT t.*,s.values_json,s.updated_at,s.previous_total FROM aotu_telegram t JOIN aotu_employees e ON e.name=t.name JOIN aotu_snapshots s ON s.name=e.name AND s.spreadsheet_id=e.spreadsheet_id AND s.sheet_name=e.sheet_name').all();
    for(const cfg of rows){
      const age=now.getTime()-Date.parse(cfg.updated_at);
      if(age<0||age>5*60*1000)continue;
      if(!db.prepare("INSERT OR IGNORE INTO aotu_telegram_log VALUES(?,?,'sending')").run(cfg.name,slot).changes)continue;
      try{
        await (options.telegramSend||sharing.telegramSend)(secretStore.open(cfg.secret),cfg.chat_id,cfg.topic||undefined,formatAotuReport(cfg.name,JSON.parse(cfg.values_json),now,cfg.previous_total));
        db.prepare("UPDATE aotu_telegram_log SET status='sent' WHERE name=? AND slot=?").run(cfg.name,slot);
      }catch{db.prepare("UPDATE aotu_telegram_log SET status='unknown' WHERE name=? AND slot=?").run(cfg.name,slot)}
    }
  }
  async function dispatch(route,body={}) {
    if(route==='/api/telegram-control/list') return telegramControl.list(body);
    if(route==='/api/telegram-control/save') return telegramControl.save(body);
    if(route==='/api/telegram-control/bot-disconnect') return telegramControl.disconnectBot();
    if(route==='/api/telegram-control/bot-status') return telegramControl.botStatus();
    if(route==='/api/telegram-control/reader-save') return telegramControl.saveReader(body);
    if(route==='/api/telegram-control/account') return telegramControl.account.status();
    if(route==='/api/telegram-control/account-qr') return telegramControl.account.startQr();
    if(route==='/api/telegram-control/account-password') return telegramControl.account.password(body);
    if(route==='/api/telegram-control/account-reset') return telegramControl.account.reset();
    if(route==='/api/telegram-control/change') return telegramControl.change(body);
    if(route.startsWith('/api/telegram-admin/')) return telegramControl.admin(route.slice('/api/telegram-admin/'.length),body);
    try {
      if(route==='/api/app-version')return {version:'checklive-v1',stockSyncProfiles:true,stockSyncConfigs:true,stockSyncByEmployee:true};
      if(route==='/api/aotu-employees'){
        if(!body.action)return {employees:db.prepare('SELECT name,spreadsheet_id AS spreadsheetId,sheet_name AS sheetName FROM aotu_employees ORDER BY name').all()};
        const name=String(body.name||'').trim();if(!name||name.length>100)throw Error('Tên nhân viên không hợp lệ');
        if(body.action==='delete'){db.prepare('DELETE FROM aotu_employees WHERE name=?').run(name);db.prepare('DELETE FROM aotu_snapshots WHERE name=?').run(name);db.prepare('DELETE FROM aotu_telegram WHERE name=?').run(name);db.prepare('DELETE FROM aotu_balance_telegram WHERE name=?').run(name);balanceAlerts.clear(name);return {ok:true}}
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');
        let id=String(body.spreadsheetId||'').trim();if(id.includes('/')){let url;try{url=new URL(id)}catch{throw Error('Link Google Sheets không hợp lệ')}if(url.hostname!=='docs.google.com'||url.protocol!=='https:')throw Error('Hãy dùng link Google Sheets');id=url.pathname.match(/^\/spreadsheets\/d\/([\w-]+)/)?.[1]||''}
        const sheetName=String(body.sheetName||'').trim();if(!/^[\w-]{10,}$/.test(id)||!sheetName||sheetName.length>100)throw Error('Hãy nhập link và tên trang tính hợp lệ');
        db.prepare('INSERT INTO aotu_employees VALUES(?,?,?) ON CONFLICT(name) DO UPDATE SET spreadsheet_id=excluded.spreadsheet_id,sheet_name=excluded.sheet_name').run(name,id,sheetName);return {ok:true};
      }
      if(route==='/api/aotu-connection'){
        if(!body.credentials)return {configured:!!db.prepare('SELECT 1 FROM aotu_connection WHERE id=1').get()};
        const c=body.credentials;if(c.type!=='service_account'||!c.client_email||!c.private_key)throw Error('JSON tài khoản dịch vụ Google không hợp lệ');
        db.prepare('INSERT INTO aotu_connection VALUES(1,?) ON CONFLICT(id) DO UPDATE SET secret=excluded.secret').run(secretStore.seal(JSON.stringify(c)));return {ok:true};
      }
      if(route==='/api/aotu-report'){
        const employee=db.prepare('SELECT * FROM aotu_employees WHERE name=?').get(String(body.name||''));if(!employee)throw Error('Không tìm thấy nhân viên AOTU');
        const snapshot=db.prepare('SELECT * FROM aotu_snapshots WHERE name=? AND spreadsheet_id=? AND sheet_name=?').get(employee.name,employee.spreadsheet_id,employee.sheet_name);return {values:snapshot?JSON.parse(snapshot.values_json):null,updatedAt:snapshot?.updated_at||null};
      }
      if(route==='/api/aotu-tracking'){
        const {name,row,customer,follow,limit}=body;
        if(typeof name!=='string'||!Number.isInteger(row)||row<3||row>150||typeof customer!=='string'||!customer.trim()||typeof follow!=='boolean'||(follow&&!Number.isFinite(limit)))throw Error('Thông tin theo dõi số dư không hợp lệ');
        if(aotuRunning.has(name)||aotuTrackingWrites.has(name))throw Error('Đang đồng bộ hoặc lưu. Hãy thử lại.');
        const snapshot=db.prepare('SELECT s.* FROM aotu_snapshots s JOIN aotu_employees e USING(name,spreadsheet_id,sheet_name) WHERE s.name=?').get(name);
        const rows=snapshot&&JSON.parse(snapshot.values_json);
        if(rows?.[row-1]?.[0]!==customer)throw Error('Dòng khách hàng đã thay đổi. Hãy tải lại bảng.');
        const connection=db.prepare('SELECT secret FROM aotu_connection WHERE id=1').get();
        if(!connection)throw Error('Chưa cấu hình kết nối Google AOTU');
        aotuTrackingWrites.add(name);
        try{
          await (options.googleAotuTracking||sharing.googleAotuTracking)({credentials:JSON.parse(secretStore.open(connection.secret)),spreadsheetId:snapshot.spreadsheet_id,sheetName:snapshot.sheet_name,row,customer,follow,limit});
          rows[row-1][7]=follow?'follow':'unfollow';
          rows[row-1][8]=follow?limit:'-';
          db.prepare('UPDATE aotu_snapshots SET values_json=? WHERE name=? AND spreadsheet_id=? AND sheet_name=?').run(JSON.stringify(rows),name,snapshot.spreadsheet_id,snapshot.sheet_name);
          await observeAotuBalance(name);
          return {ok:true};
        }finally{aotuTrackingWrites.delete(name)}
      }
      if(route==='/api/aotu-refresh')return await refreshAotu(String(body.name||''));
      if(route==='/api/aotu-balance-test')return balanceAlerts.sendTest(String(body.name||''));
      if(route==='/api/aotu-balance-test-status')return balanceAlerts.testStatus(String(body.name||''),String(body.id||''));
      if(route==='/api/aotu-balance-telegram'){
        const name=String(body.name||'');
        if(!db.prepare('SELECT 1 FROM aotu_employees WHERE name=?').get(name))throw Error('Hãy chọn nhân viên đã lưu');
        const old=db.prepare('SELECT * FROM aotu_balance_telegram WHERE name=?').get(name);
        if(!body.action)return {chatId:old?.chat_id||'',topic:old?.topic||'',threshold:old?.threshold??''};
        if(body.action==='disable'){db.prepare('DELETE FROM aotu_balance_telegram WHERE name=?').run(name);balanceAlerts.clear(name);return {ok:true}}
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');
        const {chatId,topic,token}=body;
        if(!token&&!old)throw Error('Hãy nhập token bot cảnh báo');
        sharing.validateTelegram(token||secretStore.open(old.secret),chatId,topic);
        const secret=token?secretStore.seal(token):old.secret;
        db.prepare('INSERT OR REPLACE INTO aotu_balance_telegram VALUES(?,?,?,?,?)').run(name,secret,chatId,topic||'',0);
        return {ok:true};
      }
      if(route==='/api/aotu-telegram'){
        const name=String(body.name||'').trim();if(!db.prepare('SELECT 1 FROM aotu_employees WHERE name=?').get(name))throw Error('Không tìm thấy nhân viên');
        const old=db.prepare('SELECT * FROM aotu_telegram WHERE name=?').get(name);
        if(!body.action)return {configured:!!old,chatId:old?.chat_id||'',topic:old?.topic||''};
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');
        const chatId=String(body.chatId||'').trim(),topic=String(body.topic||'').trim(),token=String(body.token||'').trim();if(!/^-?\d+$/.test(chatId)||topic&&!/^\d+$/.test(topic))throw Error('Chat ID hoặc mã topic không hợp lệ');if(token&&!/^\d+:[A-Za-z0-9_-]+$/.test(token))throw Error('Token bot không hợp lệ');const secret=token?secretStore.seal(token):old?.secret;if(!secret)throw Error('Hãy nhập token bot');db.prepare('INSERT INTO aotu_telegram VALUES(?,?,?,?) ON CONFLICT(name) DO UPDATE SET secret=excluded.secret,chat_id=excluded.chat_id,topic=excluded.topic').run(name,secret,chatId,topic);return {ok:true};
      }
      if(route==='/api/aotu-telegram-preview'){const name=String(body.name||'');const s=db.prepare('SELECT s.* FROM aotu_snapshots s JOIN aotu_employees e ON e.name=s.name AND e.spreadsheet_id=s.spreadsheet_id AND e.sheet_name=s.sheet_name WHERE s.name=?').get(name);if(!s)throw Error('Chưa có dữ liệu đã lưu');return {text:formatAotuReport(name,JSON.parse(s.values_json),new Date(),s.previous_total),updatedAt:s.updated_at}}
      if(route==='/api/aotu-telegram-test'){
        const name=String(body.name||'');const cfg=db.prepare('SELECT * FROM aotu_telegram WHERE name=?').get(name);if(!cfg)throw Error('Chưa lưu cấu hình Telegram cho nhân viên này');
        const snapshot=db.prepare('SELECT s.* FROM aotu_snapshots s JOIN aotu_employees e ON e.name=s.name AND e.spreadsheet_id=s.spreadsheet_id AND e.sheet_name=s.sheet_name WHERE s.name=?').get(name);if(!snapshot)throw Error('Chưa có dữ liệu đã lưu để gửi thử');
        const text='🧪 THÔNG BÁO GỬI THỬ\nDữ liệu lưu lúc: '+new Date(snapshot.updated_at).toLocaleString('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit',second:'2-digit',hour12:false}).replace(',','')+'\n\n'+formatAotuReport(name,JSON.parse(snapshot.values_json),new Date(),snapshot.previous_total);
        let token;
        try{token=secretStore.open(cfg.secret)}catch{throw Error('Không đọc được token đã lưu. Hãy nhập lại token và lưu cấu hình.')}
        try{await (options.telegramSend||sharing.telegramSend)(token,cfg.chat_id,cfg.topic||undefined,text)}catch(e){
          const detail=String(e.message||'Lỗi kết nối').split(token).join('[ẩn token]').slice(0,250);
          const hint=/chat not found/i.test(detail)?' Kiểm tra bot có trong nhóm và nhập nguyên Chat ID, gồm cả dấu trừ nếu có.':'';
          throw Error('Không gửi được hoặc chưa xác nhận kết quả Telegram: '+detail+hint);
        }
        return {ok:true};
      }
      if(route==='/api/checklive-list'){
        const kind=String(body.kind||'');if(!['scan','via'].includes(kind))throw Error('Nhóm theo dõi không hợp lệ');const maps=new Map(db.prepare('SELECT * FROM scan_profile_ids').all().map(x=>[x.item_id,x.profile_id])),tracking=new Map(db.prepare('SELECT * FROM checklive_tracking WHERE kind=?').all(kind).map(x=>[x.item_id,x]));const list=items().filter(x=>String(x.type||'').trim().toUpperCase()===(kind==='scan'?'SCAN':'VIA')).map(x=>{const t=tracking.get(x.id);return {id:x.id,profileId:kind==='scan'?(maps.get(x.id)||''):x.id,stockStatus:x.status,employee:x.employee||'',enabled:t?!!t.enabled:true,observed:t?.observed||null,lastResult:t?.last_result||(t?.checked_at?(t.error?'UNKNOWN':t.observed||'UNKNOWN'):null),initial:kind==='scan'?'DIE':'LIVE',checkedAt:t?.checked_at||null,error:t?.error||''}});return {items:list,configured:!!db.prepare('SELECT 1 FROM checklive_config WHERE id=1').get()};
      }
      if(route==='/api/recovery-config'){
        const old=db.prepare('SELECT * FROM recovery_config WHERE id=1').get();if(!body.action)return {configured:!!old,chatId:old?.chat_id||'',topic:old?.topic||'',sheetProfileId:old?.sheet_profile_id||'',hasAlertToken:!!old?.alert_secret,telegramName:old?.telegram_name&&old.telegram_name!=='undefined'?old.telegram_name:'',telegramActiveId:old?.telegram_profile_id||'',telegramProfiles:db.prepare('SELECT id,name,chat_id,topic,secret IS NOT NULL AS has_token FROM recovery_telegram_profiles ORDER BY rowid').all().map(x=>({id:x.id,name:x.name,chatId:x.chat_id,topic:x.topic,hasToken:!!x.has_token}))};
        if(body.action==='disable'){db.prepare('DELETE FROM recovery_config WHERE id=1').run();return {ok:true}}
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');const chatId=String(body.chatId||'').trim(),topic=String(body.topic||'').trim();if(!/^-\d+$/.test(chatId)||!/^\d+$/.test(topic)||!Number.isSafeInteger(Number(topic)))throw Error('ID nhóm hoặc topic không hợp lệ');if(!db.prepare('SELECT 1 FROM checklive_config WHERE id=1').get())throw Error('Hãy lưu cấu hình topic thông báo trước');
        const existing=body.telegramCreate?null:(body.telegramId?db.prepare('SELECT * FROM recovery_telegram_profiles WHERE id=?').get(String(body.telegramId)):old?.telegram_profile_id?db.prepare('SELECT * FROM recovery_telegram_profiles WHERE id=?').get(old.telegram_profile_id):null);if(body.telegramId&&!existing)throw Error('Không tìm thấy cấu hình Telegram cảnh báo');const telegramId=existing?.id||randomUUID(),telegramName=String(body.telegramName??existing?.name??'Telegram cảnh báo').trim();if(!telegramName||telegramName.length>100)throw Error('Tên cấu hình Telegram không hợp lệ');let alertSecret=existing?.secret||null;if(body.alertToken){if(!/^\d+:[A-Za-z0-9_-]+$/.test(body.alertToken))throw Error('Token bot cảnh báo không hợp lệ');alertSecret=secretStore.seal(body.alertToken)}
        if(old&&db.prepare("SELECT 1 FROM recovery_incidents WHERE status='active' LIMIT 1").get()){const notice=db.prepare('SELECT secret FROM checklive_config WHERE id=1').get(),before=secretStore.open(old.alert_secret||notice.secret),after=secretStore.open(alertSecret||notice.secret);if(old.chat_id!==chatId||old.topic!==topic||before!==after)throw Error('Đang có cảnh báo chưa xử lý; hãy xác nhận hoặc kết thúc trước khi đổi bot hay topic cảnh báo')}let sheetId=String(body.sheetProfileId||'');let newSheet=null;if(body.newSheet){const n=body.newSheet,name=String(n.name||'').trim();let spreadsheetId=String(n.spreadsheetId||'').trim();if(spreadsheetId.includes('/')){let u;try{u=new URL(spreadsheetId)}catch{throw Error('Link Google Sheets không hợp lệ')}if(u.hostname!=='docs.google.com')throw Error('Hãy dùng link Google Sheets');spreadsheetId=u.pathname.match(/^\/spreadsheets\/d\/([\w-]+)/)?.[1]||''}if(!name||!/^[_\w-]{10,}$/.test(spreadsheetId))throw Error('Hãy nhập tên và link Google Sheets hợp lệ');const c=n.credentials;if(!c||c.type!=='service_account'||!c.client_email||!c.private_key)throw Error('JSON tài khoản dịch vụ Google không hợp lệ');sheetId=randomUUID();newSheet={name,spreadsheetId,secret:secretStore.seal(JSON.stringify(c))}}
        else if(!db.prepare('SELECT 1 FROM sheet_profiles WHERE id=? AND scope=?').get(sheetId,'issued'))throw Error('Hãy chọn cấu hình Google Sheets đã lưu');
        db.exec('BEGIN IMMEDIATE');try{db.prepare('INSERT INTO recovery_telegram_profiles(id,name,chat_id,topic,secret) VALUES(?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,chat_id=excluded.chat_id,topic=excluded.topic,secret=excluded.secret').run(telegramId,telegramName,chatId,topic,alertSecret);if(newSheet)db.prepare('INSERT INTO sheet_profiles(id,name,type,spreadsheet_id,sheet_name,fields,secret,auto) VALUES(?,?,?,?,?,?,?,0)').run(sheetId,newSheet.name,'Cảnh báo',newSheet.spreadsheetId,'Lịch sử cảnh báo',JSON.stringify(['id']),newSheet.secret);db.prepare('INSERT INTO recovery_config(id,chat_id,topic,sheet_profile_id,alert_secret,telegram_name,telegram_profile_id) VALUES(1,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET chat_id=excluded.chat_id,topic=excluded.topic,sheet_profile_id=excluded.sheet_profile_id,alert_offset=CASE WHEN recovery_config.alert_secret IS NOT excluded.alert_secret THEN 0 ELSE recovery_config.alert_offset END,alert_secret=excluded.alert_secret,telegram_name=excluded.telegram_name,telegram_profile_id=excluded.telegram_profile_id').run(chatId,topic,sheetId,alertSecret,telegramName,telegramId);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}return {ok:true};
      }
      if(route==='/api/recovery-test'){const c=recovery.config();if(!c)throw Error('Hãy lưu cấu hình thông báo và cảnh báo trước');try{await (options.telegramSend||sharing.telegramSend)(c.alertToken,c.chat_id,c.topic,'THÔNG BÁO TEST\n\nID tài khoản quảng cáo: 123456789\nID via tạo: 987654321\nGốc đã sống lại\n\nHãy khóa thẻ ngay lập tức')}catch{throw Error('Không gửi được hoặc chưa xác nhận; hãy kiểm tra bot và topic cảnh báo')}return {ok:true}}
      if(route==='/api/recovery-retry-history'){const count=db.prepare("UPDATE recovery_events SET sync_status='pending' WHERE sync_status='unknown'").run().changes;return {count}}
      if(route==='/api/recovery-status'){return {error:recovery.getError(),incidents:db.prepare('SELECT id FROM recovery_incidents ORDER BY start_ms DESC LIMIT 100').all().map(x=>recovery.store.get(x.id)),events:db.prepare('SELECT * FROM recovery_events ORDER BY rowid DESC LIMIT 100').all()}}
      if(route==='/api/checklive-history')return {history:db.prepare('SELECT kind,item_id AS itemId,profile_id AS profileId,old_status AS oldStatus,new_status AS newStatus,created_at AS createdAt,delivery FROM checklive_history ORDER BY rowid DESC LIMIT 100').all().reverse()};
      if(route==='/api/checklive-status')return {running:!!liveRunning,last:liveLast,checked:liveChecked,total:liveTotal,revision:liveRevision,pausedUntil:livePausedUntil||null};
      if(route==='/api/checklive-run'){if(Date.now()<livePausedUntil)throw Error('Đang tạm dừng do giới hạn; thử lại sau');if(!liveRunning)runCheckLive().catch(()=>{});return {started:true}};
      if(route==='/api/checklive-config'){
        const active=db.prepare('SELECT * FROM checklive_profiles WHERE active=1 LIMIT 1').get(),legacy=db.prepare('SELECT * FROM checklive_config WHERE id=1').get();
        if(!body.action){const profiles=db.prepare('SELECT id,name,chat_id,topic,message,via_message,active FROM checklive_profiles ORDER BY rowid').all().map(p=>({id:p.id,name:p.name,chatId:p.chat_id,topic:p.topic,message:liveMessageTemplate(p.message),viaMessage:p.via_message||liveViaTemplate,active:!!p.active}));return {configured:!!legacy,activeId:active?.id||'',profiles,chatId:legacy?.chat_id||'',topic:legacy?.topic||'',message:liveMessageTemplate(legacy?.message),viaMessage:legacy?.via_message||liveViaTemplate}}
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');
        const old=body.create?null:(body.id?db.prepare('SELECT * FROM checklive_profiles WHERE id=?').get(String(body.id)):active);if(body.id&&!old)throw Error('Không tìm thấy cấu hình');
        const name=String(body.name??old?.name??'Cấu hình Live/Die').trim(),chatId=String(body.chatId||'').trim(),topic=String(body.topic||'').trim();if(!name||name.length>100)throw Error('Hãy nhập tên cấu hình (tối đa 100 ký tự)');if(!/^-\d+$/.test(chatId)||!/^\d+$/.test(topic)||!Number.isSafeInteger(Number(topic)))throw Error('ID nhóm hoặc topic không hợp lệ');
        let secret=old?.secret;if(body.profileId){const p=db.prepare('SELECT secret FROM telegram_profiles WHERE id=? AND scope=?').get(String(body.profileId),'issued');if(!p)throw Error('Không tìm thấy cấu hình Telegram');secret=p.secret}if(body.token){if(!/^\d+:[A-Za-z0-9_-]+$/.test(body.token))throw Error('Token bot không hợp lệ');secret=secretStore.seal(body.token)}if(!secret)throw Error('Hãy chọn nguồn token hoặc nhập token bot');const message=String(body.message??old?.message??liveScanTemplate).trim();if(!message||message.length>1000)throw Error('Nội dung thông báo phải từ 1 đến 1000 ký tự');const viaMessage=String(body.viaMessage??old?.via_message??liveViaTemplate).trim()||liveViaTemplate;if(viaMessage.length>1000)throw Error('Mẫu Via tối đa 1000 ký tự');
        const id=old?.id||randomUUID();db.exec('BEGIN IMMEDIATE');try{db.prepare('UPDATE checklive_profiles SET active=0').run();db.prepare('INSERT INTO checklive_profiles(id,name,secret,chat_id,topic,message,active,via_message) VALUES(?,?,?,?,?,?,1,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,secret=excluded.secret,chat_id=excluded.chat_id,topic=excluded.topic,message=excluded.message,via_message=excluded.via_message,active=1').run(id,name,secret,chatId,topic,message,viaMessage);db.prepare('INSERT INTO checklive_config(id,secret,chat_id,topic,message,via_message) VALUES(1,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET secret=excluded.secret,chat_id=excluded.chat_id,topic=excluded.topic,message=excluded.message,via_message=excluded.via_message').run(secret,chatId,topic,message,viaMessage);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}return {ok:true,id};
      }
      if(route==='/api/checklive-test'){
        const config=db.prepare('SELECT * FROM checklive_config WHERE id=1').get();if(!config)throw Error('Hãy lưu cấu hình Telegram trước khi gửi thử');
        let message,html=false;if(body.kind!==undefined){if(!['scan','via'].includes(body.kind))throw Error('Loại thử không hợp lệ');const template=String(body.template||'').trim();if(!template||template.length>1000)throw Error('Mẫu thông báo phải từ 1 đến 1000 ký tự');const scan=body.kind==='scan',sample={kind:body.kind,item_id:'123456789',profile_id:'987654321',old_status:scan?'DIE':'LIVE',new_status:scan?'LIVE':'DIE'},demoConfig={message:scan?template:config.message,via_message:scan?config.via_message:template},item={data:JSON.stringify({via:'Via giữ mẫu'}),employee:'Dương'};message='THÔNG BÁO TEST\n\n'+renderLiveMessage(sample,demoConfig,item);if(scan){message=formatScanHtml(message);html=true}}
        else{message=String(body.text||'').trim();if(!message||message.length>1000)throw Error('Nội dung gửi thử phải từ 1 đến 1000 ký tự')}
        try{await (options.telegramSend||sharing.telegramSend)(secretStore.open(config.secret),config.chat_id,config.topic,message,undefined,html?'HTML':undefined)}catch{throw Error('Không gửi được hoặc chưa xác nhận; hãy kiểm tra cấu hình và topic Telegram')}return {ok:true};
      }
      if(route==='/api/checklive-link'){
        if(!Array.isArray(body.pairs)||!body.pairs.length||body.pairs.length>1000)throw Error('Hãy nhập danh sách ID');const seen=new Set(),ads=new Set();for(const p of body.pairs){if(typeof p.id!=='string'||typeof p.profileId!=='string'||!/^\d{1,32}$/.test(p.profileId))throw Error('ID trang cá nhân phải là số');if(seen.has(p.profileId)||ads.has(p.id))throw Error('ID bị trùng trong danh sách');seen.add(p.profileId);ads.add(p.id);const item=itemById.get(p.id);if(!item||String(JSON.parse(item.data).type).toUpperCase()!=='SCAN')throw Error('Không tìm thấy Scan: '+p.id);const existing=db.prepare('SELECT item_id FROM scan_profile_ids WHERE profile_id=?').get(p.profileId);if(existing&&existing.item_id!==p.id)throw Error('ID trang cá nhân bị trùng: '+p.profileId)}db.exec('BEGIN IMMEDIATE');try{for(const p of body.pairs){const previous=db.prepare('SELECT profile_id FROM scan_profile_ids WHERE item_id=?').get(p.id)?.profile_id;db.prepare('INSERT INTO scan_profile_ids VALUES(?,?) ON CONFLICT(item_id) DO UPDATE SET profile_id=excluded.profile_id').run(p.id,p.profileId);if(previous!==p.profileId){db.prepare("UPDATE checklive_tracking SET observed=NULL,checked_at=NULL,error=NULL,last_result=NULL WHERE kind='scan' AND item_id=?").run(p.id);db.prepare("UPDATE checklive_history SET delivery='cancelled' WHERE kind='scan' AND item_id=? AND delivery='pending'").run(p.id)}}db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}return {count:body.pairs.length};
      }
      if(route==='/api/checklive-follow'){
        if(!['scan','via'].includes(body.kind)||!Array.isArray(body.ids)||!body.ids.length||typeof body.enabled!=='boolean')throw Error('Lựa chọn không hợp lệ');const available=new Set((await dispatch('/api/checklive-list',{kind:body.kind})).items.map(x=>x.id));if(body.ids.some(id=>!available.has(id)))throw Error('Không tìm thấy tài nguyên');for(const id of body.ids){db.prepare('INSERT INTO checklive_tracking(kind,item_id,enabled) VALUES(?,?,?) ON CONFLICT(kind,item_id) DO UPDATE SET enabled=excluded.enabled').run(body.kind,id,body.enabled?1:0);if(!body.enabled)db.prepare("UPDATE checklive_history SET delivery='cancelled' WHERE kind=? AND item_id=? AND delivery='pending'").run(body.kind,id)}return {count:body.ids.length};
      }
      if(route==='/api/billing'){
        const month=String(body.month||billing.monthOf(new Date().toISOString()));if(!/^(0[1-9]|1[0-2])\.\d{4}$/.test(month))throw Error('Tháng không hợp lệ');
        return {...billForMonth(month),sync:db.prepare('SELECT status,error,updated_at FROM billing_sync WHERE month=?').get(month)||null};
      }
      if(route==='/api/billing-config'){
        const old=db.prepare('SELECT * FROM billing_connection WHERE id=1').get();if(!body.action)return {connected:!!old,spreadsheetId:old?.spreadsheet_id||''};if(body.action!=='save')throw Error('Thao tác không hợp lệ');let id=String(body.spreadsheetId||'').trim();if(id.includes('/')){let u;try{u=new URL(id)}catch{throw Error('Link Google Sheets không hợp lệ')}if(u.hostname!=='docs.google.com')throw Error('Hãy dùng link Google Sheets');id=u.pathname.match(/^\/spreadsheets\/d\/([\w-]+)/)?.[1]||''}if(!/^[\w-]{10,}$/.test(id))throw Error('Link Google Sheets không hợp lệ');let secret=old?.secret;if(body.profileId){const p=db.prepare('SELECT secret FROM sheet_profiles WHERE id=? AND scope=?').get(String(body.profileId),'issued');if(!p)throw Error('Không tìm thấy cấu hình Google');secret=p.secret}if(body.credentials){const c=body.credentials;if(c.type!=='service_account'||!c.client_email||!c.private_key)throw Error('JSON tài khoản dịch vụ không hợp lệ');secret=secretStore.seal(JSON.stringify(c))}if(!secret)throw Error('Hãy chọn cấu hình Google hoặc nhập JSON');db.prepare('INSERT INTO billing_connection VALUES(1,?,?) ON CONFLICT(id) DO UPDATE SET spreadsheet_id=excluded.spreadsheet_id,secret=excluded.secret').run(id,secret);scheduleBilling(billing.monthOf(new Date().toISOString()));return {ok:true};
      }
      if(route==='/api/billing-sync'){const month=String(body.month||'');if(!/^(0[1-9]|1[0-2])\.\d{4}$/.test(month))throw Error('Tháng không hợp lệ');if(!db.prepare('SELECT 1 FROM billing_connection').get())throw Error('Hãy cấu hình Google Sheets');scheduleBilling(month);return {ok:true}}
      if(route==='/api/billing-expense'){
        const month=String(body.month||'');if(!/^(0[1-9]|1[0-2])\.\d{4}$/.test(month))throw Error('Tháng không hợp lệ');
        if(body.action==='delete'){if(!db.prepare('DELETE FROM billing_expenses WHERE id=? AND month=?').run(String(body.id||''),month).changes)throw Error('Không tìm thấy khoản phát sinh');scheduleBilling(month);return {ok:true}}
        const name=String(body.name||'').trim(),cents=Number(body.cents);if(!name||name.length>200||!Number.isSafeInteger(cents)||cents<0)throw Error('Tên hoặc số tiền không hợp lệ');const id=String(body.id||randomUUID());if(body.id){if(!db.prepare('UPDATE billing_expenses SET name=?,cents=? WHERE id=? AND month=?').run(name,cents,id,month).changes)throw Error('Không tìm thấy khoản phát sinh')}else db.prepare('INSERT INTO billing_expenses(id,month,name,cents,date) VALUES(?,?,?,?,?)').run(id,month,name,cents,billing.dateOf(new Date().toISOString()));scheduleBilling(month);return {id};
      }
      if(route==='/api/backup-config'){
        const active=activeBackup.get();
        if(!body.action){
          const profiles=db.prepare('SELECT id,name,targets FROM backup_profiles ORDER BY rowid').all().map(profile=>({
            id:profile.id,
            name:profile.name,
            targets:JSON.parse(profile.targets).map(target=>({...target,url:'https://docs.google.com/spreadsheets/d/'+encodeURIComponent(target.spreadsheetId)+'/edit'}))
          }));
          return {configured:!!active,targets:active?JSON.parse(active.targets):[],activeId:active?.id||'',profiles};
        }
        const requestedId=String(body.id||'');
        const legacySave=body.action==='save'&&!requestedId&&body.name===undefined;
        const old=requestedId?backupById.get(requestedId):legacySave?active:null;
        if(requestedId&&!old)throw Error('Không tìm thấy cấu hình Backup');
        if(body.action==='delete'){
          if(!old)throw Error('Hãy chọn cấu hình Backup để xóa');
          db.prepare('DELETE FROM backup_profiles WHERE id=?').run(old.id);
          return {ok:true};
        }
        if(body.action!=='save'&&body.action!=='activate')throw Error('Thao tác không hợp lệ');
        let profile=old;
        const activating=body.action==='activate';
        if(activating){
          if(!old)throw Error('Hãy chọn cấu hình Backup để sử dụng');
          if(old.active)return {ok:true,id:old.id,count:0};
        }else{
          const name=String(body.name??old?.name??(legacySave?'Cấu hình Backup':'')).trim();
          if(!name||name.length>100)throw Error('Hãy nhập tên cấu hình Backup tối đa 100 ký tự');
          if(!Array.isArray(body.targets)||body.targets.length!==2)throw Error('Cần hai tệp Google Sheets');
          const targets=body.targets.map(target=>{
            let id=String(target?.spreadsheetId||'').trim();
            if(id.includes('/')){
              let url;
              try{url=new URL(id)}catch{throw Error('Link Google Sheets không hợp lệ')}
              if(url.origin!=='https://docs.google.com')throw Error('Hãy dùng link Google Sheets');
              id=url.pathname.match(/^\/spreadsheets\/d\/([\w-]+)/)?.[1]||'';
            }
            if(!/^[\w-]{10,}$/.test(id))throw Error('ID hoặc link Google Sheets không hợp lệ');
            return {spreadsheetId:id,sheetName:'Backup'};
          });
          if(targets[0].spreadsheetId===targets[1].spreadsheetId)throw Error('Hãy chọn hai tệp Google Sheets khác nhau');
          let secret=old?.secret;
          if(body.credentials){
            const c=body.credentials;
            if(c.type!=='service_account'||!c.client_email||!c.private_key)throw Error('JSON tài khoản dịch vụ không hợp lệ');
            secret=secretStore.seal(JSON.stringify(c));
          }
          if(!secret)throw Error('Hãy nhập JSON tài khoản dịch vụ cho cấu hình Backup này');
          profile={id:old?.id||randomUUID(),name,secret,targets:JSON.stringify(targets),active:old?.active||Number(legacySave)};
        }
        const shouldEnqueue=activating||legacySave||(profile.active&&profile.targets!==old?.targets);
        const snapshot=shouldEnqueue?db.prepare('SELECT * FROM items ORDER BY rowid').all().map(itemFromRow):[];
        let jobIds;
        db.exec('BEGIN IMMEDIATE');
        try{
          if(activating){
            db.prepare('UPDATE backup_profiles SET active=0 WHERE active=1').run();
            db.prepare('UPDATE backup_profiles SET active=1 WHERE id=?').run(profile.id);
          }else{
            db.prepare('INSERT INTO backup_profiles(id,name,secret,targets,active) VALUES(?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,secret=excluded.secret,targets=excluded.targets').run(profile.id,profile.name,profile.secret,profile.targets,profile.active);
          }
          jobIds=enqueueBackupSnapshot(profile,snapshot);
          db.exec('COMMIT');
        }catch(e){db.exec('ROLLBACK');throw e}
        for(const id of jobIds)scheduleBackup(id).catch(()=>{});
        return {ok:true,id:profile.id,count:snapshot.length};
      }
      if(route==='/api/backup-jobs')return {jobs:db.prepare('SELECT id,target,spreadsheet_id,sheet_name,status,error,count,created_at FROM backup_jobs ORDER BY rowid DESC LIMIT 100').all()};
      if(route==='/api/backup-now'){
        const conn=activeBackup.get();if(!conn)throw Error('Hãy chọn cấu hình Backup đang dùng');
        const snapshot=db.prepare('SELECT * FROM items ORDER BY rowid').all().map(itemFromRow);
        let jobIds;
        db.exec('BEGIN IMMEDIATE');
        try{jobIds=enqueueBackupSnapshot(conn,snapshot);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}
        for(const id of jobIds)scheduleBackup(id).catch(()=>{});
        return {count:snapshot.length,jobIds};
      }
      if(route==='/api/backup-retry'){const id=String(body.id||'');if(!db.prepare("SELECT 1 FROM backup_jobs WHERE id=? AND status='unknown'").get(id))throw Error('Lần sao lưu không thể gửi lại');db.prepare("UPDATE backup_jobs SET status='queued',error=NULL WHERE id=?").run(id);await scheduleBackup(id);return {ok:true}}
      if(route==='/api/backup-test'){const c=body.id?backupById.get(String(body.id)):activeBackup.get();if(!c)throw Error('Hãy chọn cấu hình Backup đã lưu');const credentials=JSON.parse(secretStore.open(c.secret)),results=[];for(const target of JSON.parse(c.targets)){try{results.push({ok:true,...await (options.googleCheck||sharing.googleCheck)({...target,credentials})})}catch(e){results.push({ok:false,error:String(e.message||'Không kết nối được').slice(0,300)})}}return {results}}
      if(route==='/api/data') return {items:items(),employees:db.prepare('SELECT * FROM employees ORDER BY name').all(),types:db.prepare('SELECT name FROM account_types ORDER BY name').all().map(x=>x.name),pageTypes:db.prepare('SELECT name FROM page_types ORDER BY name').all().map(x=>x.name),bmAccountTypes:db.prepare('SELECT name FROM bm_account_types ORDER BY name').all().map(x=>x.name),scanAccountTypes:db.prepare('SELECT name FROM scan_account_types ORDER BY name').all().map(x=>x.name)};
      if(route==='/api/stock-sync-configs'){
        if(!body.action){
          const selection=db.prepare('SELECT config_id,employee_mode FROM stock_sync_selection WHERE id=1').get();
          const configs=db.prepare('SELECT * FROM stock_sync_configs ORDER BY rowid').all().map(config=>({
            id:config.id,name:config.name,employee:config.employee||'',sheetId:config.sheet_id||'',telegramId:config.telegram_id||'',
            syncSheets:!!(config.sheet_id&&config.sync_sheets),syncTelegram:!!(config.telegram_id&&config.sync_telegram)
          }));
          return {configs,activeId:selection?.config_id||'',legacyAuto:!selection,employeeMode:!!selection?.employee_mode};
        }
        const id=String(body.id||'');
        if((body.action==='activate'||body.action==='deactivate')&&db.prepare('SELECT employee_mode FROM stock_sync_selection WHERE id=1').get()?.employee_mode)throw Error('Hãy gắn cấu hình với nhân viên để dùng khi xuất');
        if(body.action==='deactivate'){
          db.prepare('INSERT INTO stock_sync_selection(id,config_id) VALUES(1,NULL) ON CONFLICT(id) DO UPDATE SET config_id=NULL').run();
          return {ok:true};
        }
        const existing=id?db.prepare('SELECT * FROM stock_sync_configs WHERE id=?').get(id):null;
        if((id||body.action!=='save')&&!existing)throw Error('Không tìm thấy cấu hình Tồn kho');
        if(body.action==='test-telegram'){
          const employee=existing.employee;
          if(!employee||!db.prepare('SELECT 1 FROM employees WHERE name=? AND active=1').get(employee))throw Error('Hãy gắn và lưu một nhân viên đang sử dụng');
          const profile=db.prepare("SELECT chat_id,topics,secret FROM telegram_profiles WHERE id=? AND scope='stock'").get(existing.telegram_id);
          if(!profile)throw Error('Hãy chọn và lưu kết nối Telegram của Tồn kho');
          const topic=String(JSON.parse(profile.topics)[employee]||'');
          if(!/^\d+$/.test(topic))throw Error(employee+' chưa có topic trong cấu hình Telegram đã chọn');
          const message='THÔNG BÁO THỬ · Đồng bộ Tồn kho\nNhân viên: '+employee+'\nĐây là tin nhắn thử kết nối Telegram.';
          try{await (options.telegramSend||sharing.telegramSend)(secretStore.open(profile.secret),profile.chat_id,topic,message)}
          catch{throw Error('Chưa xác nhận được tin thử. Hãy kiểm tra quyền của bot và topic Telegram.')}
          return {ok:true};
        }
        if(body.action==='activate'){
          db.prepare('INSERT INTO stock_sync_selection(id,config_id) VALUES(1,?) ON CONFLICT(id) DO UPDATE SET config_id=excluded.config_id').run(id);
          return {ok:true};
        }
        if(body.action==='delete'){
          db.prepare('DELETE FROM stock_sync_configs WHERE id=?').run(id);
          return {ok:true};
        }
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');
        const name=String(body.name||'').trim(),sheetId=String(body.sheetId||'')||null,telegramId=String(body.telegramId||'')||null;
        if(!name||name.length>100)throw Error('Hãy nhập tên cấu hình tối đa 100 ký tự');
        if(sheetId&&!db.prepare("SELECT 1 FROM sheet_profiles WHERE id=? AND scope='stock'").get(sheetId))throw Error('Không tìm thấy Google Sheets thuộc Tồn kho');
        if(telegramId&&!db.prepare("SELECT 1 FROM telegram_profiles WHERE id=? AND scope='stock'").get(telegramId))throw Error('Không tìm thấy Telegram thuộc Tồn kho');
        if((body.syncSheets===true&&!sheetId)||(body.syncTelegram===true&&!telegramId))throw Error('Hãy chọn cấu hình cho kênh sẽ dùng khi xuất');
        const employee=body.employee===undefined?existing?.employee||null:String(body.employee||'').trim()||null;
        if(employee&&employee!==existing?.employee&&!db.prepare('SELECT 1 FROM employees WHERE name=? AND active=1').get(employee))throw Error('Hãy chọn nhân viên đang sử dụng');
        const configId=id||randomUUID();
        db.exec('BEGIN IMMEDIATE');
        try{
          if(employee&&db.prepare('SELECT 1 FROM stock_sync_configs WHERE employee=? AND id<>?').get(employee,configId))throw Error(employee+' đã có cấu hình đồng bộ');
          db.prepare('INSERT INTO stock_sync_configs(id,name,sheet_id,telegram_id,sync_sheets,sync_telegram,employee) VALUES(?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,sheet_id=excluded.sheet_id,telegram_id=excluded.telegram_id,sync_sheets=excluded.sync_sheets,sync_telegram=excluded.sync_telegram,employee=excluded.employee').run(configId,name,sheetId,telegramId,Number(body.syncSheets===true),Number(body.syncTelegram===true),employee);
          if(employee)db.prepare('INSERT INTO stock_sync_selection(id,config_id,employee_mode) VALUES(1,NULL,1) ON CONFLICT(id) DO UPDATE SET config_id=NULL,employee_mode=1').run();
          db.exec('COMMIT');
        }catch(error){db.exec('ROLLBACK');throw error}
        return {id:configId};
      }
      if(route==='/api/telegram-profiles'){
        const scope=syncProfileScope(body);
        if(!body.action)return {scope,profiles:db.prepare('SELECT id,name,type,chat_id,topics,fields,auto FROM telegram_profiles WHERE scope=? ORDER BY rowid').all(scope).map(x=>({id:x.id,name:x.name,type:x.type,chatId:x.chat_id,topics:JSON.parse(x.topics),fields:JSON.parse(x.fields),auto:!!x.auto}))};
        if(body.action==='delete'){if(!db.prepare('DELETE FROM telegram_profiles WHERE id=? AND scope=?').run(String(body.id||''),scope).changes)throw Error('Không tìm thấy cấu hình Telegram');return {ok:true}}
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');const id=String(body.id||randomUUID()),old=db.prepare('SELECT * FROM telegram_profiles WHERE id=? AND scope=?').get(id,scope),name=String(body.name||'').trim(),type=String(body.type||'').trim(),chatId=String(body.chatId||'').trim();if(body.id&&!old)throw Error('Không tìm thấy cấu hình');if(!name||!type)throw Error('Hãy nhập tên cấu hình và nhóm tài nguyên');if(!/^-[0-9]+$/.test(chatId))throw Error('ID nhóm phải có dấu trừ ở đầu, ví dụ -1001234567890');sharing.selectedFields(body.fields);
        const topics=body.topics;if(!topics||Array.isArray(topics)||typeof topics!=='object')throw Error('Danh sách topic không hợp lệ');for(const [employee,topic] of Object.entries(topics))if(!employee.trim()||(topic&&!/^\d+$/.test(String(topic))))throw Error('Mã topic phải là số');let secret=old?.secret;if(body.token){if(!/^\d+:[A-Za-z0-9_-]+$/.test(body.token))throw Error('Token bot không hợp lệ');secret=secretStore.seal(body.token)}if(!secret)throw Error('Hãy nhập token bot lần đầu');
        db.prepare('INSERT INTO telegram_profiles(id,name,type,chat_id,topics,fields,secret,auto,scope) VALUES(?,?,?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,type=excluded.type,chat_id=excluded.chat_id,topics=excluded.topics,fields=excluded.fields,secret=excluded.secret,auto=excluded.auto').run(id,name,type,chatId,JSON.stringify(topics),JSON.stringify(body.fields),secret,body.auto?1:0,scope);return {id};
      }
      if(route==='/api/telegram-confirm'){const id=String(body.id||'');if(!db.prepare("SELECT 1 FROM telegram_jobs WHERE id=? AND status='conflict'").get(id))throw Error('Không có lần gửi đang chờ xác nhận');return await scheduleTelegram(id,true)}
      if(route==='/api/telegram-history'){const id=String(body.id||'').trim();if(!id)throw Error('Hãy chọn tài nguyên');return {history:db.prepare('SELECT h.chat_id,h.topic,h.status,h.created_at,j.profile_name FROM telegram_history h JOIN telegram_jobs j ON j.id=h.job_id WHERE h.item_id=? ORDER BY h.created_at DESC,h.rowid DESC').all(id).map(x=>({chatId:x.chat_id,topic:x.topic,status:x.status,createdAt:x.created_at,profileName:x.profile_name}))}}
      if(route==='/api/telegram-profile-send'){
        const p=db.prepare('SELECT * FROM telegram_profiles WHERE id=? AND scope=?').get(String(body.profileId||''),'issued');if(!p)throw Error('Không tìm thấy cấu hình Telegram');const rows=selected(body.ids);if(rows.some(x=>!telegramProfileMatches(p.type,x.type)||x.status!=='Đã xuất'))throw Error('Hãy chọn tài nguyên đã xuất thuộc cùng nhóm với cấu hình.');const names=[...new Set(rows.map(x=>x.employee))];if(names.length!==1||!names[0])throw Error('Hãy chọn tài nguyên của cùng một nhân viên.');const topic=JSON.parse(p.topics)[names[0]];if(!topic)throw Error(`Chưa có topic cho ${names[0]} trong cấu hình.`);const id=randomUUID(),payload=secretStore.seal(JSON.stringify({token:secretStore.open(p.secret),chatId:p.chat_id,topic:String(topic),fields:JSON.parse(p.fields),items:rows}));db.prepare('INSERT INTO telegram_jobs(id,profile_name,payload,status,created_at) VALUES(?,?,?,?,?)').run(id,p.name,payload,'queued',new Date().toISOString());return await scheduleTelegram(id);
      }
      if(route==='/api/sheet-profiles'){
        const scope=syncProfileScope(body);
        if(!body.action)return {scope,profiles:db.prepare('SELECT id,name,type,spreadsheet_id,sheet_name,fields,auto FROM sheet_profiles WHERE scope=? ORDER BY rowid').all(scope).map(x=>({id:x.id,name:x.name,type:x.type,spreadsheetId:x.spreadsheet_id,sheetName:x.sheet_name,fields:JSON.parse(x.fields),auto:!!x.auto}))};
        if(body.action==='delete'){if(!db.prepare('DELETE FROM sheet_profiles WHERE id=? AND scope=?').run(String(body.id||''),scope).changes)throw Error('Không tìm thấy cấu hình');return {ok:true}}
        if(body.action==='test'){const p=db.prepare('SELECT * FROM sheet_profiles WHERE id=? AND scope=?').get(String(body.id||''),scope);if(!p)throw Error('Không tìm thấy cấu hình');return await (options.googleCheck||sharing.googleCheck)({credentials:JSON.parse(secretStore.open(p.secret)),spreadsheetId:p.spreadsheet_id,sheetName:p.sheet_name})}
        if(body.action!=='save')throw Error('Thao tác không hợp lệ');
        const id=String(body.id||randomUUID()),old=db.prepare('SELECT * FROM sheet_profiles WHERE id=? AND scope=?').get(id,scope),name=String(body.name||'').trim(),type=String(body.type||'').trim(),spreadsheetId=String(body.spreadsheetId||'').trim(),sheetName=String(body.sheetName||'').trim();
        if(body.id&&!old)throw Error('Không tìm thấy cấu hình');if(!name||!type||!sheetName||!/^[\w-]{10,}$/.test(spreadsheetId))throw Error('Hãy nhập tên cấu hình, loại, ID Sheet và tên tab hợp lệ');sharing.selectedFields(body.fields);
        let secret=old?.secret;if(body.credentials){const c=body.credentials;if(c.type!=='service_account'||!c.client_email||!c.private_key)throw Error('JSON tài khoản dịch vụ không hợp lệ');secret=secretStore.seal(JSON.stringify(c))}if(!secret)throw Error('Hãy nhập JSON khóa cho cấu hình này');
        db.prepare('INSERT INTO sheet_profiles(id,name,type,spreadsheet_id,sheet_name,fields,secret,auto,scope) VALUES(?,?,?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET name=excluded.name,type=excluded.type,spreadsheet_id=excluded.spreadsheet_id,sheet_name=excluded.sheet_name,fields=excluded.fields,secret=excluded.secret,auto=excluded.auto').run(id,name,type,spreadsheetId,sheetName,JSON.stringify(body.fields),secret,body.auto?1:0,scope);return {id};
      }
      if(route==='/api/sync-config'){
        if(body.action==='disconnect'){db.exec('BEGIN');try{db.prepare('DELETE FROM sync_configs').run();db.prepare('DELETE FROM sync_connection WHERE id=1').run();db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}return {ok:true}}
        if(!body.type){const conn=db.prepare('SELECT spreadsheet_id FROM sync_connection WHERE id=1').get();return {connected:!!conn,spreadsheetId:conn?.spreadsheet_id||'',configs:db.prepare('SELECT type,sheet_name,fields FROM sync_configs ORDER BY type').all().map(x=>({type:x.type,sheetName:x.sheet_name,fields:JSON.parse(x.fields)}))}}
        if(body.action==='disable'){db.prepare('DELETE FROM sync_configs WHERE type=?').run(String(body.type));return {ok:true}}
        const type=String(body.type).trim(),sheetName=String(body.sheetName||'').trim(),spreadsheetId=String(body.spreadsheetId||'').trim();if(!type||!sheetName||!/^[\w-]{10,}$/.test(spreadsheetId))throw Error('Hãy nhập loại tài nguyên, tên tab và ID Google Sheet hợp lệ');sharing.selectedFields(body.fields);
        let secret;if(body.credentials){const c=body.credentials;if(c.type!=='service_account'||!c.client_email||!c.private_key)throw Error('JSON tài khoản dịch vụ Google không hợp lệ');secret=secretStore.seal(JSON.stringify(c))}else{secret=db.prepare('SELECT secret FROM sync_connection WHERE id=1').get()?.secret;if(!secret)throw Error('Hãy dán JSON khóa tài khoản dịch vụ lần đầu')}
        db.exec('BEGIN');try{db.prepare('INSERT INTO sync_connection(id,secret,spreadsheet_id) VALUES(1,?,?) ON CONFLICT(id) DO UPDATE SET secret=excluded.secret,spreadsheet_id=excluded.spreadsheet_id').run(secret,spreadsheetId);db.prepare('INSERT INTO sync_configs(type,sheet_name,fields) VALUES(?,?,?) ON CONFLICT(type) DO UPDATE SET sheet_name=excluded.sheet_name,fields=excluded.fields').run(type,sheetName,JSON.stringify(body.fields));db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}return {ok:true};
      }
      if(route==='/api/sync-jobs')return {jobs:db.prepare('SELECT id,type,sheet_name,status,error,created_at FROM sync_jobs ORDER BY created_at DESC,rowid DESC LIMIT 100').all().map(job=>({...job,ids:db.prepare('SELECT item_id FROM sync_job_items WHERE job_id=? ORDER BY rowid').all(job.id).map(row=>row.item_id)}))};
      if(route==='/api/sheet-replace'){
        const p=db.prepare('SELECT * FROM sheet_profiles WHERE id=? AND scope=?').get(String(body.profileId||''),'issued');if(!p)throw Error('Không tìm thấy cấu hình');if(body.confirmSheetName!==p.sheet_name||body.confirmSpreadsheetId!==p.spreadsheet_id)throw Error('Thông tin xác nhận tab hoặc tệp không khớp');
        const rows=items().filter(x=>x.status==='Đã xuất'&&x.type===p.type).sort((a,b)=>String(a.issued_at||'').localeCompare(String(b.issued_at||''))||String(a.id).localeCompare(String(b.id))),id=randomUUID();if(!Array.isArray(body.expectedIds)||JSON.stringify([...body.expectedIds].sort())!==JSON.stringify(rows.map(x=>x.id).sort()))throw Error('Danh sách tài nguyên đã thay đổi; hãy mở lại và xác nhận.');
        const payload=secretStore.seal(JSON.stringify({operation:'replace',credentials:JSON.parse(secretStore.open(p.secret)),spreadsheetId:p.spreadsheet_id,sheetName:p.sheet_name,profileName:p.name,keys:JSON.parse(p.fields),items:rows}));
        db.exec('BEGIN');try{db.prepare('INSERT INTO sync_jobs(id,type,sheet_name,payload,status,created_at) VALUES(?,?,?,?,?,?)').run(id,p.type,p.sheet_name,payload,'queued',new Date().toISOString());const add=db.prepare('INSERT INTO sync_job_items(job_id,item_id) VALUES(?,?)');for(const row of rows)add.run(id,row.id);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}const result=await scheduleSyncJob(id);if(result.status!=='done')return {...result,count:rows.length};return {status:'done',count:rows.length};
      }
      if(route==='/api/sheet-history'){
        const id=String(body.id||'').trim();if(!id)throw Error('Hãy chọn tài nguyên');
        const jobs=db.prepare('SELECT j.* FROM sync_jobs j JOIN sync_job_items i ON i.job_id=j.id WHERE i.item_id=? ORDER BY j.created_at DESC,j.rowid DESC').all(id);
        return {history:jobs.map(job=>{let payload={};try{payload=JSON.parse(secretStore.open(job.payload))}catch(e){}return {sheetName:job.sheet_name,spreadsheetId:payload.spreadsheetId||'',profileName:payload.profileName||'',status:job.status,createdAt:job.created_at}})};
      }
      if(route==='/api/sync-test'){const conn=db.prepare('SELECT * FROM sync_connection WHERE id=1').get(),config=db.prepare('SELECT * FROM sync_configs WHERE type=?').get(String(body.type||''));if(!conn||!config)throw Error('Hãy lưu kết nối và cấu hình cho loại tài nguyên trước');const credentials=JSON.parse(secretStore.open(conn.secret));return await (options.googleCheck||sharing.googleCheck)({credentials,spreadsheetId:conn.spreadsheet_id,sheetName:config.sheet_name})}
      if(route==='/api/sync-retry')return await scheduleSyncJob(body.id);
      if(route==='/api/sync-overwrite'){if(!db.prepare("SELECT 1 FROM sync_jobs WHERE id=? AND status='conflict'").get(String(body.id||'')))throw Error('Không có yêu cầu ghi đè đang chờ xác nhận');return await scheduleSyncJob(body.id,true)}
      if(route==='/api/sync-confirmed'){const result=db.prepare("UPDATE sync_jobs SET status='confirmed',error=NULL WHERE id=? AND status='unknown'").run(body.id);if(!result.changes)throw Error('Chỉ có thể xác nhận lần gửi chưa rõ kết quả');return {ok:true}}
      if(route==='/api/batch') {
        if(!Array.isArray(body.ids) || !body.ids.length || body.ids.length>1000 || body.ids.some(id=>typeof id!=='string' || !id.trim() || /[\r\n]/.test(id))) throw Error('Nhập từ 1 đến 1000 ID, mỗi ID trên một dòng');
        const obj=body.item || {}, kind=String(obj.type||'').trim().toUpperCase(), isBM=kind==='BM', isPage=kind==='PAGE', isVia=['VIA','VIA IG'].includes(kind), isViaIG=kind==='VIA IG';
        const rows=body.ids.map((line,index)=>{const parts=line.trim().split('|').map(part=>part.trim());if(isVia){if(parts.length<4)throw Error(`Dòng ${index+1} thiếu thông tin; cần ít nhất ID|Mật khẩu|2FA|Email (giữ dấu | nếu 2FA trống).`);if(parts.length>7)throw Error(`Dòng ${index+1} có hơn 7 trường. Kiểm tra dấu | trong dữ liệu.`);const missing=[[0,'ID'],[1,'Mật khẩu'],[3,'Email']].filter(([i])=>!parts[i]).map(([,label])=>label);if(missing.length)throw Error(`Dòng ${index+1} thiếu: ${missing.join(', ')}.`);while(parts.length<7)parts.push('');const [id,via_password,via_2fa,email,email_password,email_backup,via_cookie]=parts;return {id,via_password,via_2fa,email,email_password,email_backup,via_cookie}}if(isPage){if(parts.length!==2||!parts[0]||!parts[1])throw Error(`Dòng ${index+1} thiếu thông tin hoặc không hợp lệ. Dùng ID BM giữ Page|ID Page`);return {bm_id:parts[0],id:parts[1]}}const profileId=kind==='SCAN'&&parts.length===4?parts.pop():'';if(profileId&&!/^\d{1,32}$/.test(profileId))throw Error(`Dòng ${index+1}: ID trang cá nhân phải là số`);const offset=isBM?1:0, match=parts.length===3+offset && parts[1+offset].match(/^(\S+)\s+([+-]\d{1,2}(?::\d{2}|\.\d+)?)$/);if(!match||!parts[0]||!parts[offset]||!parts[2+offset]) throw Error(`Dòng ${index+1} thiếu thông tin hoặc không hợp lệ. Dùng ${isBM?'ID BM|':''}ID|PEN -7|PE`);return {...(isBM?{bm_id:parts[0]}:{}),...(profileId?{profileId}:{}),id:parts[offset],currency:match[1],timezone:match[2],country:parts[2+offset]};});
        const ids=rows.map(row=>row.id), seen=new Set(), duplicates=new Set();
        const exists=db.prepare('SELECT 1 FROM items WHERE id=?');
        for(const id of ids) { if(seen.has(id)||exists.get(id)) duplicates.add(id); seen.add(id); }
        if(duplicates.size) throw Error('ID bị trùng: '+[...duplicates].join(', '));
        const profileIds=rows.filter(x=>x.profileId).map(x=>x.profileId);if(new Set(profileIds).size!==profileIds.length||profileIds.some(x=>db.prepare('SELECT 1 FROM scan_profile_ids WHERE profile_id=?').get(x)))throw Error('ID trang cá nhân bị trùng');
        validateItem({...obj,id:ids[0]}); validateBatch(obj);
        const insert=db.prepare('INSERT INTO items(id,data) VALUES (?,?)'), created_at=new Date().toISOString(), batch_id=randomUUID();
        const conn=activeBackup.get(),backupIds=[];let backupError='';
        db.exec('BEGIN'); try { for(const row of rows){const {profileId,...fields}=row;insert.run(row.id,JSON.stringify({...obj,...fields,cost:Number(obj.cost),created_at,batch_id}));if(profileId)db.prepare('INSERT INTO scan_profile_ids VALUES(?,?)').run(row.id,profileId)} if(conn){db.exec('SAVEPOINT backup_enqueue');try{const credentials=JSON.parse(secretStore.open(conn.secret)),snapshot=selected(ids);for(const [index,target] of JSON.parse(conn.targets).entries()){const id=randomUUID(),payload=secretStore.seal(JSON.stringify({...target,credentials,items:snapshot}));db.prepare('INSERT INTO backup_jobs VALUES(?,?,?,?,?,?,?,?,?)').run(id,index+1,target.spreadsheetId,target.sheetName,payload,'queued',null,ids.length,created_at);backupIds.push(id)}db.exec('RELEASE backup_enqueue')}catch(e){db.exec('ROLLBACK TO backup_enqueue');db.exec('RELEASE backup_enqueue');backupIds.length=0;backupError=String(e.message||'Không tạo được bản sao').slice(0,300)}} db.exec('COMMIT'); } catch(e) { db.exec('ROLLBACK'); throw e; }
        for(const id of backupIds)scheduleBackup(id).catch(()=>{});return {count:ids.length,backup:{status:backupError?'error':conn?'queued':'unconfigured',error:backupError}};
      } else if(route==='/api/item' || route==='/api/edit') {
        const obj=route==='/api/edit'?body.item:body; validateItem(obj); if(!String(obj.type||'').trim()) throw Error('Cần chọn loại tài khoản');
        const id=String(obj.id).trim();
        if(['VIA','VIA IG'].includes(String(obj.type).trim().toUpperCase())) for(const [key,label] of Object.entries({via_password:'Mật khẩu',email:'Email'})) if((route==='/api/item'||Object.hasOwn(obj,key))&&!String(obj[key]||'').trim()) throw Error(`Cần nhập ${label}`);
        if(route==='/api/item') {if(['BM','PAGE'].includes(String(obj.type).trim().toUpperCase()) && !String(obj.bm_id||'').trim()) throw Error('Cần nhập ID BM');if(String(obj.type).trim().toUpperCase()==='PAGE'&&!String(obj.page_type||'').trim())throw Error('Cần chọn loại Page');db.prepare('INSERT INTO items(id,data) VALUES (?,?)').run(id,JSON.stringify({...obj,id,cost:Number(obj.cost),created_at:new Date().toISOString(),batch_id:randomUUID()}));}
        else { const previous=db.prepare('SELECT data FROM items WHERE id=?').get(body.originalId); if(!previous) throw Error('Không tìm thấy ID cần sửa'); const old=JSON.parse(previous.data),kind=String(obj.type).trim().toUpperCase(),oldKind=String(old.type||'').trim().toUpperCase(); if(['BM','PAGE'].includes(kind) && (Object.hasOwn(obj,'bm_id') || !['BM','PAGE'].includes(oldKind)) && !String(obj.bm_id||'').trim()) throw Error('Cần nhập ID BM');if(kind==='PAGE' && (Object.hasOwn(obj,'page_type') || oldKind!=='PAGE') && !String(obj.page_type||'').trim())throw Error('Cần chọn loại Page'); const data=JSON.stringify({...old,...obj,id,cost:Number(obj.cost),created_at:old.created_at,batch_id:old.batch_id}); db.exec('BEGIN');try{db.prepare('UPDATE items SET id=?, data=? WHERE id=?').run(id,data,body.originalId);db.prepare('UPDATE sync_job_items SET item_id=? WHERE item_id=?').run(id,body.originalId);db.prepare('UPDATE billing_entries SET item_id=? WHERE item_id=?').run(id,body.originalId);db.prepare('UPDATE scan_profile_ids SET item_id=? WHERE item_id=?').run(id,body.originalId);db.prepare('UPDATE checklive_tracking SET item_id=? WHERE item_id=?').run(id,body.originalId);if(kind!==oldKind){db.prepare('DELETE FROM scan_profile_ids WHERE item_id=?').run(id);db.prepare('DELETE FROM checklive_tracking WHERE item_id=?').run(id)}db.prepare('UPDATE telegram_history SET item_id=? WHERE item_id=?').run(id,body.originalId);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e} }
      } else if(route==='/api/bm-account-type') {
        const name=String(body.name||'').trim();if(!name||name.length>100)throw Error('Tên loại tài khoản không hợp lệ');
        if(body.action==='add')db.prepare('INSERT OR IGNORE INTO bm_account_types(name) VALUES (?)').run(name);
        else if(body.action==='remove')db.prepare('DELETE FROM bm_account_types WHERE name=?').run(name);
        else throw Error('Thao tác không hợp lệ');
      } else if(route==='/api/scan-account-type') {
        const name=String(body.name||'').trim();if(!name||name.length>100)throw Error('Tên loại tài khoản không hợp lệ');
        if(body.action==='add')db.prepare('INSERT OR IGNORE INTO scan_account_types(name) VALUES (?)').run(name);
        else if(body.action==='remove')db.prepare('DELETE FROM scan_account_types WHERE name=?').run(name);
        else throw Error('Thao tác không hợp lệ');
      } else if(route==='/api/page-type') {
        const name=String(body.name||'').trim(); if(!name||name.length>100) throw Error('Tên loại Page không hợp lệ');
        if(body.action==='add') db.prepare('INSERT OR IGNORE INTO page_types(name) VALUES (?)').run(name);
        else if(body.action==='remove') db.prepare('DELETE FROM page_types WHERE name=?').run(name);
        else throw Error('Thao tác không hợp lệ');
      } else if(route==='/api/type') {
        const name=String(body.name||'').trim(); if(!name||name.length>100) throw Error('Tên loại tài khoản không hợp lệ');
        if(body.action==='add') db.prepare('INSERT OR IGNORE INTO account_types(name) VALUES (?)').run(name);
        else if(body.action==='remove') db.prepare('DELETE FROM account_types WHERE name=?').run(name);
        else throw Error('Thao tác không hợp lệ');
      } else if(route==='/api/delete-group') {
        if(typeof body.key!=='string' || !Array.isArray(body.ids) || !body.ids.length || body.ids.some(id=>typeof id!=='string') || new Set(body.ids).size!==body.ids.length) throw Error('Danh sách nhóm không hợp lệ');
        db.exec('BEGIN IMMEDIATE');
        try {
          const group=items().filter(item=>(item.batch_id?'batch:'+item.batch_id:item.created_at?'time:'+item.created_at:'unknown')===body.key);
          const expected=new Set(body.ids);
          if(group.length!==expected.size || group.some(item=>!expected.has(item.id))) throw Error('Danh sách nhóm đã thay đổi. Hãy tải lại trước khi xóa.');
          const remove=db.prepare('DELETE FROM items WHERE id=?'); for(const item of group){remove.run(item.id);db.prepare('DELETE FROM scan_profile_ids WHERE item_id=?').run(item.id);db.prepare('DELETE FROM checklive_tracking WHERE item_id=?').run(item.id)}
          db.exec('COMMIT'); return {count:group.length};
        } catch(e) {db.exec('ROLLBACK'); throw e;}
      } else if(route==='/api/delete') {
        if(typeof body.id!=='string' || !body.id.trim()) throw Error('ID không hợp lệ');
        db.exec('BEGIN IMMEDIATE');try{const result=db.prepare('DELETE FROM items WHERE id=?').run(body.id);if(!result.changes)throw Error('Không tìm thấy ID cần xóa');db.prepare('DELETE FROM scan_profile_ids WHERE item_id=?').run(body.id);db.prepare('DELETE FROM checklive_tracking WHERE item_id=?').run(body.id);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}
      } else if(route==='/api/issue' || route==='/api/issue-batch' || route==='/api/transfer' || route==='/api/return') {
        const ids=route==='/api/issue-batch'?body.ids:[body.id], rows=selected(ids), isIssue=route==='/api/issue'||route==='/api/issue-batch';
        const scope=isIssue?syncProfileScope(body):'issued';
        if(route!=='/api/return'&&!db.prepare('SELECT 1 FROM employees WHERE name=? AND active=1').get(body.employee)) throw Error('Nhân viên không hợp lệ');
        if(isIssue && new Set(rows.map(x=>x.type)).size!==1) throw Error('Chỉ được xuất một loại tài nguyên mỗi lần');
        if(isIssue && rows.some(x=>x.status!=='Còn hàng')) throw Error('ID không tồn tại hoặc đã xuất');
        if(!isIssue && rows.some(x=>x.status!=='Đã xuất')) throw Error('Tài nguyên chưa được xuất');
        if(route==='/api/transfer' && rows[0].employee===body.employee) throw Error('Hãy chọn nhân viên khác');
        const at=new Date().toISOString(), update=db.prepare('UPDATE items SET data=?, status=?, employee=?, issued_at=? WHERE id=?');
        const syncIds=[],telegramIds=[],telegramMissing=[];
        let stockSelection,sendSheets=body.syncSheets!==false,sendTelegram=body.syncTelegram===true;
        db.exec('BEGIN IMMEDIATE'); try {for(const row of rows){const event=isIssue?{action:'issue',to:body.employee,at}:route==='/api/transfer'?{action:'transfer',from:row.employee,to:body.employee,at}:{action:'return',from:row.employee,at};const stored=JSON.parse(db.prepare('SELECT data FROM items WHERE id=?').get(row.id).data);stored.history=[...row.history,event];update.run(JSON.stringify(stored),route==='/api/return'?'Còn hàng':'Đã xuất',route==='/api/return'?null:body.employee,route==='/api/return'?null:at,row.id);
          let entry;if(isIssue){const entryId=randomUUID(),cents=Math.round(row.sale*100),month=billing.monthOf(at);db.prepare('INSERT INTO billing_entries VALUES(?,?,?,?,?,?,?,0)').run(entryId,row.id,row.type,body.employee,cents,month,at);entry={id:entryId,cents,month}}else{entry=db.prepare('SELECT * FROM billing_entries WHERE item_id=? AND returned=0 ORDER BY rowid DESC LIMIT 1').get(row.id);if(entry&&entry.month===billing.monthOf(at)){if(route==='/api/return')db.prepare('UPDATE billing_entries SET returned=1 WHERE id=?').run(entry.id);else db.prepare('UPDATE billing_entries SET employee=? WHERE id=?').run(body.employee,entry.id)}else entry=null}if(entry)db.prepare('INSERT INTO billing_history VALUES(?,?,?,?,?,?,?,?,?,?)').run(randomUUID(),entry.id,row.id,row.type,event.action,event.from||null,event.to||null,entry.cents,entry.month,at);
        }
          if(isIssue&&scope==='stock'){
            stockSelection=db.prepare('SELECT c.* FROM stock_sync_selection s LEFT JOIN stock_sync_configs c ON (s.employee_mode=1 AND c.employee=?) OR (s.employee_mode=0 AND c.id=s.config_id) WHERE s.id=1').get(body.employee);
            if(stockSelection){
              sendSheets=!!(stockSelection.sheet_id&&stockSelection.sync_sheets);
              sendTelegram=!!(stockSelection.telegram_id&&stockSelection.sync_telegram);
            }
          }
          const profiles=!isIssue||!sendSheets?[]:stockSelection?
            db.prepare('SELECT * FROM sheet_profiles WHERE type=? AND id=? AND scope=?').all(rows[0].type,stockSelection.sheet_id,scope):
            db.prepare('SELECT * FROM sheet_profiles WHERE type=? AND auto=1 AND scope=? ORDER BY rowid').all(rows[0].type,scope);
          const legacy=isIssue&&scope==='issued'&&body.syncSheets===undefined&&!db.prepare('SELECT 1 FROM sheet_profiles LIMIT 1').get()?db.prepare('SELECT * FROM sync_configs WHERE type=?').get(rows[0].type):null,conn=legacy?db.prepare('SELECT spreadsheet_id FROM sync_connection WHERE id=1').get():null;
          if(legacy&&conn)profiles.push({...legacy,spreadsheet_id:conn.spreadsheet_id});
          for(const config of profiles){const syncId=randomUUID(),payload=secretStore.seal(JSON.stringify({spreadsheetId:config.spreadsheet_id,sheetName:config.sheet_name,profileName:config.name||'',keys:JSON.parse(config.fields),items:selected(ids),...(config.secret?{credentials:JSON.parse(secretStore.open(config.secret))}:{})}));db.prepare('INSERT INTO sync_jobs(id,type,sheet_name,payload,status,created_at) VALUES(?,?,?,?,?,?)').run(syncId,rows[0].type,config.sheet_name,payload,'queued',at);const saveItem=db.prepare('INSERT INTO sync_job_items(job_id,item_id) VALUES(?,?)');for(const id of ids)saveItem.run(syncId,id);syncIds.push(syncId)}
          const telegramProfiles=!isIssue||!sendTelegram?[]:stockSelection?
            db.prepare('SELECT * FROM telegram_profiles WHERE id=? AND scope=?').all(stockSelection.telegram_id,scope):
            db.prepare('SELECT * FROM telegram_profiles WHERE auto=1 AND scope=? ORDER BY rowid').all(scope);
          for(const p of telegramProfiles.filter(p=>telegramProfileMatches(p.type,rows[0].type))){const topic=JSON.parse(p.topics)[body.employee];if(!topic){telegramMissing.push(p.name);continue}const id=randomUUID(),payload=secretStore.seal(JSON.stringify({token:secretStore.open(p.secret),chatId:p.chat_id,topic:String(topic),fields:JSON.parse(p.fields),items:selected(ids)}));db.prepare('INSERT INTO telegram_jobs(id,profile_name,payload,status,created_at) VALUES(?,?,?,?,?)').run(id,p.name,payload,'queued',at);telegramIds.push(id)}
          db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}scheduleBilling(billing.monthOf(at));const results=[];for(const id of syncIds)results.push(await scheduleSyncJob(id));const sync=results.length===1?results[0]:results.length?{status:results.some(x=>x.status==='conflict')?'conflict':results.every(x=>x.status==='done')?'done':'unknown',results}:{status:'unconfigured'};const telegramResults=[];for(const id of telegramIds)telegramResults.push(await scheduleTelegram(id));const telegram=telegramResults.length===1&&!telegramMissing.length?telegramResults[0]:telegramResults.length||telegramMissing.length?{status:telegramMissing.length?'missing':telegramResults.some(x=>x.status==='conflict')?'conflict':telegramResults.every(x=>x.status==='done')?'done':'unknown',results:telegramResults,missing:telegramMissing}:{status:sendTelegram?'unconfigured':'skipped'};return {count:rows.length,sync,telegram,...(stockSelection?{syncRequested:{sheets:sendSheets,telegram:sendTelegram}}:{})};
      } else if(route==='/api/employee') {
        const name=String(body.name||'').trim(); if(!name||name.length>100) throw Error('Tên nhân viên không hợp lệ');
        if(body.action==='add') db.prepare('INSERT INTO employees(name,active) VALUES (?,1) ON CONFLICT(name) DO UPDATE SET active=1').run(name);
        else if(body.action==='disable') db.prepare('UPDATE employees SET active=0 WHERE name=?').run(name);
        else throw Error('Thao tác không hợp lệ');
      } else if(route==='/api/sheets') {
        const rows=selected(body.ids); sharing.selectedFields(body.fields);
        if(body.resourceType && (typeof body.resourceType!=='string'||rows.some(row=>row.type!==body.resourceType))) throw Error('Các dòng đã chọn phải thuộc cùng loại tài nguyên đã chọn.');
        let credentials=body.credentials,spreadsheetId=body.spreadsheetId,sheetName=body.sheetName,keys=body.fields,profileName='';if(body.profileId){const profile=db.prepare('SELECT * FROM sheet_profiles WHERE id=? AND scope=?').get(String(body.profileId),syncProfileScope(body));if(!profile)throw Error('Không tìm thấy cấu hình');if(rows.some(row=>row.type!==profile.type))throw Error('Loại tài nguyên không phù hợp với cấu hình');credentials=JSON.parse(secretStore.open(profile.secret));spreadsheetId=profile.spreadsheet_id;sheetName=profile.sheet_name;keys=JSON.parse(profile.fields);profileName=profile.name} else if(body.useSavedConnection===true){const conn=db.prepare('SELECT secret FROM sync_connection WHERE id=1').get();if(!conn)throw Error('Chưa lưu kết nối Google Sheets');credentials=JSON.parse(secretStore.open(conn.secret))}
        const id=randomUUID(),payload=secretStore.seal(JSON.stringify({credentials,spreadsheetId,sheetName,keys,items:rows,profileName,createIfMissing:body.createIfMissing===true||!!body.profileId}));db.exec('BEGIN');try{db.prepare('INSERT INTO sync_jobs(id,type,sheet_name,payload,status,created_at) VALUES(?,?,?,?,?,?)').run(id,rows[0].type,String(sheetName||''),payload,'queued',new Date().toISOString());const save=db.prepare('INSERT INTO sync_job_items(job_id,item_id) VALUES(?,?)');for(const row of rows)save.run(id,row.id);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}const result=await scheduleSyncJob(id);if(result.status==='conflict')return result;if(result.status!=='done')throw Error(result.error||'Chưa xác nhận được kết quả');return {count:rows.length,status:'done'};
      } else if(route==='/api/telegram') {
        const rows=selected(body.ids), keys=sharing.selectedFields(body.fields);
        const jobs=rows.map(row=>{ if(!row.employee || !body.topics?.[row.employee]) throw Error(`Thiếu nhân viên hoặc mã topic cho ID ${row.id}`); const topic=body.topics[row.employee]; sharing.validateTelegram(body.token,body.chatId,topic); const text=keys.map(k=>`${sharing.fields[k]}: ${sharing.fieldValue(row,k)}`).join('\n'); if(text.length>4096) throw Error(`Nội dung ID ${row.id} vượt 4096 ký tự`); return {topic,text}; });
        let count=0; for(const job of jobs) { try { await (options.telegramSend||sharing.telegramSend)(body.token,body.chatId,job.topic,job.text); count++; } catch(e) { throw Error(`Đã gửi ${count}/${jobs.length} dòng. ${e.message}`); } } return {count};
      } else throw Error('Không tìm thấy chức năng');
      return {ok:true};
    } catch(e) { if(e.message.includes('UNIQUE constraint')) throw Error('ID đã tồn tại'); throw e; }
  }
  return {dispatch,telegramAccount:telegramControl.account,pollTelegramControl:telegramControl.poll,refreshAllAotu,sendAotuScheduled,balanceAlerts,pollBalance:()=>{const c=recovery.config();return balanceAlerts.poll(c?[c.token,c.alertToken]:[])},runCheckLive,runRecovery:()=>recovery.tick(),handleRecoveryCallback:(q,source)=>recovery.callback(q,source),pollRecovery:()=>recovery.poll(),waitBackups:()=>backupTail,waitBilling:()=>billingTail,ensureBillingMonth:()=>scheduleBilling(billing.monthOf(new Date().toISOString())),close:()=>db.close()};
}
function start() {
  const port=Number(process.env.WAREHOUSE_PORT || 8765);
  const origin=`http://127.0.0.1:${port}`;
  const allowedOrigins=new Set([origin]);
  if(process.env.WAREHOUSE_WEB_ORIGIN){
    const webOrigin=new URL(process.env.WAREHOUSE_WEB_ORIGIN);
    if(webOrigin.protocol!=='https:'||webOrigin.origin!==process.env.WAREHOUSE_WEB_ORIGIN){
      throw Error('WAREHOUSE_WEB_ORIGIN phải là địa chỉ gốc HTTPS, không có đường dẫn hoặc dấu / cuối.');
    }
    allowedOrigins.add(webOrigin.origin);
  }
  const secretStore=process.env.WAREHOUSE_SECRET_KEY
    ?require('./portable-secret-store').createPortableStore(process.env.WAREHOUSE_SECRET_KEY)
    :undefined;
  if(process.platform!=='win32'&&!secretStore)throw Error('Máy chủ cần WAREHOUSE_SECRET_KEY để mở dữ liệu kết nối.');
  const app=createApp({database:process.env.WAREHOUSE_DB,secretStore});
  function scheduleAotu(){const now=new Date(),next=new Date(now);next.setSeconds(0,0);do{next.setMinutes(next.getMinutes()+1)}while(![4,19,34,49].includes(next.getMinutes()));setTimeout(()=>{scheduleAotu();app.refreshAllAotu().catch(()=>{})},next.getTime()-Date.now()).unref()}
  scheduleAotu();
  setInterval(()=>{Promise.resolve(app.pollTelegramControl()).catch(()=>{})},8000).unref();
  function scheduleAotuTelegram(){const next=new Date();next.setSeconds(0,0);do{next.setMinutes(next.getMinutes()+1)}while(![5,20,35,50].includes(next.getMinutes()));setTimeout(()=>{scheduleAotuTelegram();app.sendAotuScheduled(next).catch(()=>{})},next.getTime()-Date.now()).unref()}
  scheduleAotuTelegram();
  let billingMonth=billing.monthOf(new Date().toISOString());app.ensureBillingMonth();setInterval(()=>{const now=billing.monthOf(new Date().toISOString());if(now!==billingMonth){billingMonth=now;app.ensureBillingMonth()}},60000).unref();
  setInterval(async()=>{const status=await app.dispatch('/api/checklive-status');if(!status.running&&(!status.pausedUntil||Date.now()>=status.pausedUntil))app.runCheckLive().catch(()=>{})},60000).unref();
  let recoveryCycleRunning=false;setInterval(async()=>{if(recoveryCycleRunning)return;recoveryCycleRunning=true;try{if(await app.pollRecovery())await app.runRecovery();await Promise.all([app.pollBalance(),app.balanceAlerts.tick()])}catch{}finally{recoveryCycleRunning=false}},5000).unref();
  const server=http.createServer(async(req,res)=>{
    const send=(status,data)=>{res.writeHead(status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store','X-Content-Type-Options':'nosniff'});res.end(JSON.stringify(data));};
    try {
      const url=new URL(req.url,origin);
      if(req.method==='GET' && url.pathname==='/') {res.writeHead(200,{'Content-Type':'text/html; charset=utf-8','Content-Security-Policy':"default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; connect-src 'self'"});return res.end(fs.readFileSync(path.join(__dirname,'index.html')));}
      if(req.method==='GET' && url.pathname==='/api/data') return send(200,await app.dispatch(url.pathname));
      if(req.method!=='POST'||!allowedOrigins.has(req.headers.origin)||req.headers['content-type']!=='application/json') return send(403,{error:'Yêu cầu không hợp lệ'});
      let text=''; for await(const chunk of req) {text+=chunk; if(text.length>1e6) throw Error('Dữ liệu quá lớn');}
      return send(200,await app.dispatch(url.pathname,JSON.parse(text||'{}')));
    } catch(e) {return send(400,{error:e.message});}
  });
  server.listen(port,'127.0.0.1',()=>console.log(`Mở ${origin}`));
}
if(require.main===module) start();
module.exports={createApp};
