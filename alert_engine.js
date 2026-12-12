const {randomUUID}=require('node:crypto');
const {createAlertStore}=require('./alert_store');
const {nextActions}=require('./alert_schedule');
const telegram=require('./alert_telegram');
const {writeAlertHistory}=require('./alert_history');

function createAlertEngine(db,{secretStore,profileCheck,now=Date.now,alertSend=telegram.sendAlert,alertHistory=writeAlertHistory,updates=telegram.getCallbacks,answer=telegram.answerCallback,externalCallback=async()=>false}){
 const store=createAlertStore(db),retry=new Map();let busy=false,polling=false,lastError='';
 db.exec(`CREATE TABLE IF NOT EXISTS recovery_config(id INTEGER PRIMARY KEY CHECK(id=1),chat_id TEXT NOT NULL,topic TEXT NOT NULL,sheet_profile_id TEXT NOT NULL,offset INTEGER NOT NULL DEFAULT 0);
 UPDATE recovery_events SET sync_status='unknown' WHERE sync_status='sending';
 UPDATE recovery_replies SET status='unknown' WHERE status='sending';`);
 for(const [name,definition] of [['alert_secret','TEXT'],['alert_offset','INTEGER NOT NULL DEFAULT 0'],['telegram_name',"TEXT NOT NULL DEFAULT 'Telegram cảnh báo'"]])if(!db.prepare('PRAGMA table_info(recovery_config)').all().some(x=>x.name===name))db.exec('ALTER TABLE recovery_config ADD COLUMN '+name+' '+definition);
 db.exec("CREATE TABLE IF NOT EXISTS recovery_telegram_profiles(id TEXT PRIMARY KEY,name TEXT NOT NULL,chat_id TEXT NOT NULL,topic TEXT NOT NULL,secret TEXT)");
 if(!db.prepare('PRAGMA table_info(recovery_config)').all().some(x=>x.name==='telegram_profile_id'))db.exec('ALTER TABLE recovery_config ADD COLUMN telegram_profile_id TEXT');
 const legacy=db.prepare('SELECT * FROM recovery_config WHERE id=1').get();if(legacy&&!legacy.telegram_profile_id){const id=randomUUID(),name=legacy.telegram_name&&legacy.telegram_name!=='undefined'?legacy.telegram_name:'Telegram cảnh báo';db.exec('BEGIN IMMEDIATE');try{db.prepare('INSERT INTO recovery_telegram_profiles VALUES(?,?,?,?,?)').run(id,name,legacy.chat_id,legacy.topic,legacy.alert_secret);db.prepare('UPDATE recovery_config SET telegram_profile_id=?,telegram_name=? WHERE id=1').run(id,name);db.exec('COMMIT')}catch(e){db.exec('ROLLBACK');throw e}}
 function config(){const r=db.prepare('SELECT * FROM recovery_config WHERE id=1').get(),t=db.prepare('SELECT * FROM checklive_config WHERE id=1').get(),s=r&&db.prepare('SELECT * FROM sheet_profiles WHERE id=?').get(r.sheet_profile_id);return r&&t&&s?{...r,token:secretStore.open(t.secret),alertToken:r.alert_secret?secretStore.open(r.alert_secret):secretStore.open(t.secret),noticeChat:t.chat_id,noticeTopic:t.topic,sheet:s}:null}
 function record(i,action,actor=''){store.addEvent({id:randomUUID(),incidentId:i.id,action,actor,at:now()})}
 const esc=x=>String(x??'').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
 async function send(i,c,chat,topic,text,action){record(i,action+' · đang gửi');try{const token=(action==='Thông báo ban đầu'||action.startsWith('Kiểm tra lại'))?c.token:(chat===c.chat_id&&topic===c.topic?c.alertToken:c.token);await alertSend({token,chatId:chat,topic,text,eventId:i.id,confirmButton:action!=='Phản hồi xác nhận'});record(i,action+' · đã gửi');return true}catch{record(i,action+' · chưa xác nhận');return false}}
 async function initial(x,configData,item){const c=config();if(!c)return false;
  let i=store.get(x.id);if(!i){store.create({id:x.id,accountId:x.item_id,profileId:x.profile_id,startMs:now()});i=store.get(x.id);record(i,'Gốc sống lại')}
  const via=item?JSON.parse(item.data).via||'—':'—';const text=configData?.text||'ID tài khoản quảng cáo: '+esc(i.accountId)+'\nID via tạo: '+esc(i.profileId)+'\nĐã chuyển trạng thái:\n<b>Gốc đã sống lại</b>\nVia giữ: '+esc(via)+'\n\nVui lòng kiểm tra';
  const sent=await send(i,c,c.noticeChat,c.noticeTopic,text,'Thông báo ban đầu');return {sent};
 }
 async function sync(c){for(const e of store.pendingEvents().slice(0,20)){const i=store.get(e.incident_id);if(!i){store.eventStatus(e.id,'unknown');continue}if(!store.claimEvent(e.id))continue;try{const result=await alertHistory({credentials:JSON.parse(secretStore.open(c.sheet.secret)),spreadsheetId:c.sheet.spreadsheet_id,sheetName:'Lịch sử cảnh báo',event:{id:e.id,accountId:i.accountId,profileId:i.profileId,action:e.action,actor:e.actor,at:new Date(e.at).toISOString()}});store.eventStatus(e.id,result?.status==='conflict'?'sent':'sent')}catch{store.eventStatus(e.id,'unknown')}}}
 async function drainReplies(c){for(const r of db.prepare("SELECT * FROM recovery_replies WHERE status='pending' ORDER BY rowid LIMIT 20").all()){const i=store.get(r.incident_id);if(!i||i.status!=='acknowledged')continue;if(!db.prepare("UPDATE recovery_replies SET status='sending' WHERE incident_id=? AND chat_id=? AND topic=? AND status='pending'").run(r.incident_id,r.chat_id,r.topic).changes)continue;const when=new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',dateStyle:'short',timeStyle:'medium'}).format(new Date(i.ackAt)),text='ID tài khoản quảng cáo: '+esc(i.accountId)+'\nĐã kiểm tra và xử lí thẻ\nNgười xác nhận: '+esc(i.actorName)+'\nThời gian: '+esc(when);const sent=await send(i,c,r.chat_id,r.topic,text,'Phản hồi xác nhận');db.prepare('UPDATE recovery_replies SET status=? WHERE incident_id=? AND chat_id=? AND topic=?').run(sent?'sent':'unknown',r.incident_id,r.chat_id,r.topic)}}
 async function tick(){if(busy)return;const c=config();if(!c)return;busy=true;try{
  for(let i of store.active()){
   const actions=nextActions(i,now());
   for(const action of actions){i=store.get(i.id);if(!i||i.status!=='active')break;
    if(action.startsWith('recheck')){
     if(now()<(retry.get(i.id+action)||0))continue;let result;try{result=await profileCheck(i.profileId)}catch{result={status:'UNKNOWN'}}
     i=store.get(i.id);if(!i||i.status!=='active')break;
     if(!['LIVE','DIE'].includes(result?.status)){retry.set(i.id+action,now()+(result?.rateLimited?300000:30000));record(i,'Kiểm tra lại '+action.slice(7)+' phút · chưa xác định');continue}
     const minutes=Number(action.slice(7));store.recheck(i.id,minutes,result.status);record(i,'Kiểm tra lại '+minutes+' phút · '+result.status);
     const text='ID tài khoản quảng cáo: '+esc(i.accountId)+'\nID via tạo: '+esc(i.profileId)+'\n'+(result.status==='LIVE'?'Đã kiểm tra lại sau '+minutes+' phút: trạng thái không thay đổi.':'Gốc không còn truy cập được. Đã dừng cảnh báo.');
     await send(i,c,c.noticeChat,c.noticeTopic,text,'Kiểm tra lại '+minutes+' phút');
    }else if(action==='alert'){
     const interval=i.alertsSent<3?60000:600000;if(i.lastAlertAt&&now()-i.lastAlertAt<interval)continue;
     if(!store.markAlert(i.id,i.alertsSent,now()))continue;
     const text='ID tài khoản quảng cáo: '+esc(i.accountId)+'\nID via tạo: '+esc(i.profileId)+'\n<b>Gốc đã sống lại</b>\n\nHãy khóa thẻ ngay lập tức';
     await send(i,c,c.chat_id,c.topic,text,'Cảnh báo '+(i.alertsSent+1));
    }
   }
  }await drainReplies(c);await sync(c);
 }finally{busy=false}}
 async function callback(q,source){const c=config(),id=String(q?.data||'').match(/^liveack:([a-zA-Z0-9-]{1,48})$/)?.[1],chat=String(q?.message?.chat?.id||''),topic=String(q?.message?.message_thread_id||'');if(!c||!id||!((chat===c.noticeChat&&topic===c.noticeTopic)||(chat===c.chat_id&&topic===c.topic)))return false;if(c.alertToken!==c.token&&source==='notice'&&(chat!==c.noticeChat||topic!==c.noticeTopic))return false;if(c.alertToken!==c.token&&source==='alert'&&(chat!==c.chat_id||topic!==c.topic))return false;
  const i=store.get(id),u=q.from;if(!i||!u?.id)return false;const name=[u.first_name,u.last_name].filter(Boolean).join(' ')||u.username||String(u.id),at=now();const changed=store.acknowledgeAndEvent(id,{id:String(u.id),name,at},randomUUID(),[{chat:c.noticeChat,topic:c.noticeTopic},{chat:c.chat_id,topic:c.topic}]);try{await answer(source==='alert'?c.alertToken:c.token,q.id,changed?'Đã xác nhận':'Đã được xử lý')}catch{}
  if(!changed)return false;
  await drainReplies(c);await sync(c);return true;
 }
 async function poll(){if(polling)return false;const c=config();if(!c)return false;polling=true;try{const bots=[{token:c.token,offset:c.offset,column:'offset',source:'notice'}];if(c.alertToken!==c.token)bots.push({token:c.alertToken,offset:c.alert_offset,column:'alert_offset',source:'alert'});for(const bot of bots){const list=await updates(bot.token,bot.offset);if(!Array.isArray(list))throw Error('Dữ liệu Telegram không hợp lệ');for(const u of list){if(u.callback_query&&!await externalCallback(u.callback_query,bot.token))await callback(u.callback_query,bot.source);db.prepare('UPDATE recovery_config SET '+bot.column+'=? WHERE id=1').run(u.update_id+1)}}lastError='';return true}catch{lastError='Không nhận được xác nhận Telegram. Kiểm tra kết nối, token và webhook của bot; tạm dừng cảnh báo để tránh bỏ sót xác nhận.';return false}finally{polling=false}}
 return {store,config,initial,tick,callback,poll,getError:()=>lastError};
}
module.exports={createAlertEngine};
