const {test}=require('node:test');const assert=require('node:assert/strict');const {DatabaseSync}=require('node:sqlite');const {createAlertStore}=require('./alert_store');
test('lưu và khôi phục cảnh báo, ghi nhận xác nhận một lần',()=>{
 const db=new DatabaseSync(':memory:'),store=createAlertStore(db);
 store.create({id:'incident1',accountId:'123',profileId:'456',startMs:1000});
 store.markAlert('incident1',0,2000);let a=store.get('incident1');assert.equal(a.alertsSent,1);assert.equal(a.status,'active');
 assert.equal(store.acknowledge('incident1',{id:'55',name:'Dương',at:3000}),true);
 assert.equal(store.acknowledge('incident1',{id:'56',name:'Hiếu',at:4000}),false);
 a=createAlertStore(db).get('incident1');assert.equal(a.status,'acknowledged');assert.equal(a.actorName,'Dương');assert.equal(a.ackAt,3000);db.close();
});
test('ghi lịch sử cục bộ và kiểm tra trạng thái trước khi gửi lại',()=>{
 const db=new DatabaseSync(':memory:'),s=createAlertStore(db);s.create({id:'incident2',accountId:'123',profileId:'456',startMs:1000});
 s.addEvent({id:'e1',incidentId:'incident2',action:'Cảnh báo',at:2000});assert.equal(s.pendingEvents().length,1);s.eventStatus('e1','sent');assert.equal(s.pendingEvents().length,0);
 s.recheck('incident2',2,'DIE');assert.equal(s.get('incident2').status,'unreachable');assert.equal(s.markAlert('incident2',0,3000),false);db.close();
});
test('một sự kiện chỉ được một tiến trình đồng bộ nhận xử lý',()=>{
 const db=new DatabaseSync(':memory:'),s=createAlertStore(db);s.create({id:'i',accountId:'1',profileId:'2',startMs:1000});s.addEvent({id:'event',incidentId:'i',action:'Cảnh báo',at:2000});
 assert.equal(s.claimEvent('event'),true);assert.equal(s.claimEvent('event'),false);db.close();
});
test('cấu hình cảnh báo cũ được đưa vào danh sách và giữ token',()=>{
 const {createAlertEngine}=require('./alert_engine'),db=new DatabaseSync(':memory:');
 db.exec("CREATE TABLE recovery_config(id INTEGER PRIMARY KEY,chat_id TEXT,topic TEXT,sheet_profile_id TEXT,offset INTEGER,alert_secret TEXT,alert_offset INTEGER,telegram_name TEXT);INSERT INTO recovery_config VALUES(1,'-100','2','sheet',0,'token-cu',0,'Tên cũ')");
 createAlertEngine(db,{secretStore:{open:x=>x},profileCheck:async()=>({status:'LIVE'})});
 const old=db.prepare('SELECT telegram_profile_id FROM recovery_config WHERE id=1').get(),p=db.prepare('SELECT * FROM recovery_telegram_profiles WHERE id=?').get(old.telegram_profile_id);
 assert.equal(p.name,'Tên cũ');assert.equal(p.secret,'token-cu');assert.equal(db.prepare('SELECT count(*) AS n FROM recovery_telegram_profiles').get().n,1);createAlertEngine(db,{secretStore:{open:x=>x},profileCheck:async()=>({status:'LIVE'})});assert.equal(db.prepare('SELECT count(*) AS n FROM recovery_telegram_profiles').get().n,1);db.close();
});
