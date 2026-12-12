const {randomUUID}=require('node:crypto');
const {parseAmount}=require('./aotu_telegram');
const telegram=require('./alert_telegram');
const {googleSend}=require('./sharing');

function formatBalanceWarning(customer,row,balance,limit,now){
  const time=new Intl.DateTimeFormat('en-GB',{timeZone:'Asia/Ho_Chi_Minh',dateStyle:'short',timeStyle:'medium'}).format(now).replace(',','');
  const usd=new Intl.NumberFormat('en-US',{style:'currency',currency:'USD',minimumFractionDigits:0,maximumFractionDigits:2});
  return [
    '⚠️ SỐ DƯ KHÁCH HÀNG DƯỚI GIỚI HẠN',
    '━━━━━━━━━━━━━━',
    '👤 Khách hàng: '+customer,
    '🔢 Dòng dữ liệu: '+row,
    '💰 Số dư còn lại: '+usd.format(balance),
    '🎯 Limit: '+usd.format(limit),
    '━━━━━━━━━━━━━━',
    '🕐 Thời gian kiểm tra: '+time
  ].join('\n');
}

function createAotuBalance(db,{secretStore,send=telegram.sendBalanceAlert,updates=telegram.getCallbacks,answer=telegram.answerCallback,history=googleSend}){
 db.exec(`CREATE TABLE IF NOT EXISTS aotu_balance_events (
   id TEXT PRIMARY KEY, name TEXT NOT NULL, customer TEXT NOT NULL, source TEXT NOT NULL,
   sheet TEXT NOT NULL, balance TEXT NOT NULL, limit_usd REAL NOT NULL,
   state TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0, due INTEGER NOT NULL,
   actor TEXT, actor_id TEXT, ack_at TEXT, history_at TEXT, notice_at TEXT);
 CREATE UNIQUE INDEX IF NOT EXISTS aotu_balance_open ON aotu_balance_events(name,customer) WHERE state IN ('low','acked');
 CREATE TABLE IF NOT EXISTS aotu_balance_offsets(token_key TEXT PRIMARY KEY, offset INTEGER NOT NULL);`);
 const configs=()=>db.prepare('SELECT * FROM aotu_balance_telegram').all();
 const config=name=>db.prepare('SELECT * FROM aotu_balance_telegram WHERE name=?').get(name);
 const route=c=>({token:secretStore.open(c.secret),chatId:c.chat_id,topic:c.topic});
 async function sendTest(name){
   const c=config(name);
   if(!c)throw Error('Hãy lưu cấu hình Telegram cảnh báo số dư trước.');
   const employee=db.prepare('SELECT * FROM aotu_employees WHERE name=?').get(name);
   if(!employee)throw Error('Không tìm thấy nhân viên.');
   const id=randomUUID();
   db.prepare("INSERT INTO aotu_balance_events(id,name,customer,source,sheet,balance,limit_usd,state,due) VALUES(?,?,?,?,?,?,?,'test',?)")
     .run(id,name,'Khách mẫu',employee.spreadsheet_id,employee.sheet_name,'$400',500,Date.now());
   try{
     await send({...route(c),eventId:id,text:'🧪 GỬI THỬ\n'+formatBalanceWarning('Khách mẫu',22,400,500,Date.now())});
   }catch{throw Error('Telegram chưa xác nhận gửi tin thử. Hãy kiểm tra nhóm, topic và quyền của bot.')}
   return {id};
 }
 function testStatus(name,id){
   const event=db.prepare("SELECT actor,ack_at,history_at FROM aotu_balance_events WHERE name=? AND id=? AND state IN ('test','test_acked')").get(name,id);
   if(!event)throw Error('Không tìm thấy tin gửi thử.');
   return event;
 }
 function observe(snapshot,now){
   const rows=JSON.parse(snapshot.values_json);
   const total=parseAmount(rows[1]?.[1]),previous=parseAmount(snapshot.previous_total);
   const eligible=total!==null&&previous!==null&&total>=previous;
   const customers=new Map(rows.slice(2).filter(r=>r[0]).map(r=>[r[0],r]));
   const events=db.prepare("SELECT * FROM aotu_balance_events WHERE name=? AND state IN ('low','acked')").all(snapshot.name);
   const active=new Map();
   for(const event of events){
     const row=customers.get(event.customer),limit=parseAmount(row?.[8]),balance=parseAmount(row?.[2]);
     if(event.source!==snapshot.spreadsheet_id||event.sheet!==snapshot.sheet_name||String(row?.[7]).trim().toLowerCase()!=='follow'||limit===null){
       db.prepare("UPDATE aotu_balance_events SET state='closed' WHERE id=?").run(event.id);
     }else if(balance!==null&&balance>limit&&eligible){
       db.prepare("UPDATE aotu_balance_events SET state='recovered',balance=?,limit_usd=?,due=? WHERE id=?").run(String(row[2]),limit,now,event.id);
     }else{
       active.set(event.customer,event.id);
       if(balance!==null)db.prepare('UPDATE aotu_balance_events SET balance=?,limit_usd=? WHERE id=?').run(String(row[2]),limit,event.id);
     }
   }
   if(!eligible||!config(snapshot.name))return;
   for(const [customer,row] of customers){
     const balance=parseAmount(row[2]),limit=parseAmount(row[8]);
     if(active.has(customer)||String(row[7]).trim().toLowerCase()!=='follow'||balance===null||limit===null||balance>=limit)continue;
     db.prepare("INSERT INTO aotu_balance_events(id,name,customer,source,sheet,balance,limit_usd,state,due) VALUES(?,?,?,?,?,?,?,'low',?)")
       .run(randomUUID(),snapshot.name,customer,snapshot.spreadsheet_id,snapshot.sheet_name,String(row[2]),limit,now);
   }
 }
 async function callback(query,token){
   const id=String(query?.data||'').match(/^aotuack:([a-f0-9-]{36})$/)?.[1];
   if(!id)return false;
   const event=db.prepare('SELECT * FROM aotu_balance_events WHERE id=?').get(id);
   const c=event&&config(event.name);
   if(!c||secretStore.open(c.secret)!==token||String(query.message?.chat?.id)!==c.chat_id||(c.topic&&String(query.message?.message_thread_id)!==c.topic)||!query.from?.id)return false;
   const person=query.from;
   const actor=[person.first_name,person.last_name].filter(Boolean).join(' ')+(person.username?' (@'+person.username+')':'');
   const changed=db.prepare("UPDATE aotu_balance_events SET state=CASE WHEN state='test' THEN 'test_acked' ELSE 'acked' END,actor=?,actor_id=?,ack_at=? WHERE id=? AND state IN ('low','test')")
     .run(actor||String(person.id),String(person.id),new Date().toISOString(),id).changes;
   await answer(token,query.id,changed?'Đã ghi nhận xác nhận.':'Cảnh báo đã được xác nhận hoặc kết thúc.').catch(()=>{});
   return true;
 }
 let busy=false;
 async function tick(now=Date.now()){
   if(busy)return;
   busy=true;
   try{
     for(const event of db.prepare("SELECT * FROM aotu_balance_events WHERE (state='low' AND attempts<13 AND due<=?) OR state='recovered' OR (ack_at IS NOT NULL AND (history_at IS NULL OR notice_at IS NULL))").all(now)){
       const c=config(event.name);
       if(event.ack_at&&!event.history_at){
         try{
           const connection=db.prepare('SELECT secret FROM aotu_connection WHERE id=1').get();
           const result=await history({credentials:JSON.parse(secretStore.open(connection.secret)),spreadsheetId:event.source,sheetName:'Lịch sử cảnh báo số dư',createIfMissing:true,keys:['id','type','note','employee','issued_at'],items:[{id:event.id,type:event.state==='test_acked'?'GỬI THỬ · Xác nhận cảnh báo số dư':'Xác nhận cảnh báo số dư',note:event.customer+' · ID Telegram '+event.actor_id,employee:event.actor,issued_at:event.ack_at}]});
           if(!result?.status||result.status==='conflict'||result.status==='done')db.prepare('UPDATE aotu_balance_events SET history_at=? WHERE id=?').run(new Date(now).toISOString(),event.id);
         }catch{}
       }
       if(!c)continue;
       const destination=route(c);
       if(event.ack_at&&!event.notice_at){
         try{await send({...destination,text:'✅ '+(event.state==='test_acked'?'GỬI THỬ · ':'')+event.actor+' đã xác nhận cảnh báo số dư của '+event.customer+'.'});
           db.prepare('UPDATE aotu_balance_events SET notice_at=? WHERE id=?').run(new Date(now).toISOString(),event.id);
         }catch{}
       }
       if(event.state==='recovered'){
         try{await send({...destination,text:'✅ Số dư khách đã vượt lại mốc set limit\n'+event.customer+' · '+event.balance+' (limit $'+event.limit_usd+')'});
           db.prepare("UPDATE aotu_balance_events SET state='closed' WHERE id=?").run(event.id);
         }catch{}
       }
       if(event.state!=='low')continue;
       const latest=db.prepare('SELECT s.values_json,s.previous_total FROM aotu_snapshots s JOIN aotu_employees e USING(name,spreadsheet_id,sheet_name) WHERE s.name=?').get(event.name);
       const rows=latest&&JSON.parse(latest.values_json);
       const total=parseAmount(rows?.[1]?.[1]),previous=parseAmount(latest?.previous_total);
       const rowIndex=rows?.findIndex((row,index)=>index>=2&&row[0]===event.customer)??-1;
       const row=rows?.[rowIndex];
       const balance=parseAmount(row?.[2]),limit=parseAmount(row?.[8]);
       if(total===null||previous===null||total<previous||balance===null||limit===null||balance>=limit||String(row[7]).trim().toLowerCase()!=='follow')continue;
       const attempt=event.attempts+1;
       if(!db.prepare("UPDATE aotu_balance_events SET attempts=?,due=? WHERE id=? AND state='low' AND attempts=?").run(attempt,now+(attempt<3?5:10)*60000,event.id,event.attempts).changes)continue;
       try{await send({...destination,eventId:event.id,text:formatBalanceWarning(event.customer,rowIndex+1,balance,limit,now)});}catch{}
     }
   }finally{busy=false}
 }
 async function poll(excluded){
   const {createHash}=require('node:crypto');
   for(const token of new Set(configs().map(c=>secretStore.open(c.secret)))){
     if(excluded.includes(token))continue;
     const key=createHash('sha256').update(token).digest('hex');
     const offset=db.prepare('SELECT offset FROM aotu_balance_offsets WHERE token_key=?').get(key)?.offset||0;
     try{
       for(const update of await updates(token,offset)){
         if(update.callback_query)await callback(update.callback_query,token);
         db.prepare('INSERT OR REPLACE INTO aotu_balance_offsets VALUES(?,?)').run(key,update.update_id+1);
       }
     }catch{}
   }
 }
 function clear(name){db.prepare("UPDATE aotu_balance_events SET state='closed' WHERE name=? AND state IN ('low','acked','recovered')").run(name)}
 return {observe,tick,poll,callback,clear,sendTest,testStatus};
}
module.exports={createAotuBalance};
