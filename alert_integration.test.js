const {test}=require('node:test');const assert=require('node:assert/strict');
test('luồng cảnh báo gửi, kiểm tra lại, xác nhận và ghi lịch sử',async()=>{
 const {createApp}=require('./server');let now=1000000,status='LIVE';const sent=[],history=[],store={seal:x=>x,open:x=>x};
 const app=createApp({database:':memory:',secretStore:store,now:()=>now,profileCheck:async()=>({status}),alertSend:async p=>sent.push(p),alertHistory:async p=>{history.push(p);return {count:1}},answerCallback:async()=>{}});
 await app.dispatch('/api/sheet-profiles',{action:'save',name:'Lịch sử',type:'Scan',spreadsheetId:'abcdefghij',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});
 const sheet=(await app.dispatch('/api/sheet-profiles')).profiles[0];
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:abc'});
 await app.dispatch('/api/recovery-config',{action:'save',chatId:'-100',topic:'4',sheetProfileId:sheet.id});
 await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'Via A',link:'Nguồn',purchased:'2026-12-01'}});
 await app.runCheckLive();await app.runRecovery();
 assert.ok(sent.some(x=>x.topic==='3'));assert.ok(sent.some(x=>x.topic==='4'));assert.ok(history.length);
 const incident=(await app.dispatch('/api/recovery-status')).incidents[0];now+=120000;await app.runRecovery();assert.ok(sent.some(x=>x.topic==='3'&&x.text.includes('không thay đổi')));
 await app.handleRecoveryCallback({id:'q',data:'liveack:'+incident.id,from:{id:11,first_name:'Dương'},message:{chat:{id:-100},message_thread_id:4}});
 const replies=sent.filter(x=>x.text.includes('Người xác nhận: Dương'));assert.deepEqual(replies.map(x=>x.topic).sort(),['3','4']);assert.ok(replies.every(x=>x.confirmButton===false));
 const count=sent.length;await app.handleRecoveryCallback({id:'q2',data:'liveack:'+incident.id,from:{id:12,first_name:'Hiếu'},message:{chat:{id:-100},message_thread_id:3}});now+=600000;await app.runRecovery();assert.equal((await app.dispatch('/api/recovery-status')).incidents[0].status,'acknowledged');assert.equal(sent.length,count);app.close();
});
test('kiểm tra lại DIE dừng cảnh báo và gửi thông báo; UNKNOWN không dừng',async()=>{
 const {createApp}=require('./server');let now=1000000,status='LIVE';const sent=[],store={seal:x=>x,open:x=>x};
 const app=createApp({database:':memory:',secretStore:store,now:()=>now,profileCheck:async()=>({status}),alertSend:async p=>sent.push(p),alertHistory:async()=>({count:1})});
 await app.dispatch('/api/sheet-profiles',{action:'save',name:'Lịch sử',type:'Scan',spreadsheetId:'abcdefghij',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});
 const sheet=(await app.dispatch('/api/sheet-profiles')).profiles[0];await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:abc'});await app.dispatch('/api/recovery-config',{action:'save',chatId:'-100',topic:'4',sheetProfileId:sheet.id});
 await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'Via A',link:'Nguồn',purchased:'2026-12-01'}});await app.runCheckLive();await app.runRecovery();now+=120000;status='UNKNOWN';await app.runRecovery();assert.equal((await app.dispatch('/api/recovery-status')).incidents[0].status,'active');
 now+=30000;status='DIE';await app.runRecovery();assert.equal((await app.dispatch('/api/recovery-status')).incidents[0].status,'unreachable');assert.ok(sent.some(x=>x.text.includes('không còn truy cập')));const count=sent.length;now+=1000000;await app.runRecovery();assert.equal(sent.length,count);app.close();
});
test('lịch cảnh báo được giữ khi đóng và mở lại cơ sở dữ liệu',async()=>{
 const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),{createApp}=require('./server');const dir=fs.mkdtempSync(path.join(os.tmpdir(),'recovery-test-')),database=path.join(dir,'inventory.sqlite');
 let now=1000000;const sent=[],store={seal:x=>x,open:x=>x},opts={database,secretStore:store,now:()=>now,profileCheck:async()=>({status:'LIVE'}),alertSend:async p=>sent.push(p),alertHistory:async()=>({count:1})};
 let app=createApp(opts);await app.dispatch('/api/sheet-profiles',{action:'save',name:'Lịch sử',type:'Scan',spreadsheetId:'abcdefghij',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});
 const sheet=(await app.dispatch('/api/sheet-profiles')).profiles[0];await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:abc'});await app.dispatch('/api/recovery-config',{action:'save',chatId:'-100',topic:'4',sheetProfileId:sheet.id});
 await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'Via A',link:'Nguồn',purchased:'2026-12-01'}});await app.runCheckLive();await app.runRecovery();app.close();
 now+=60000;app=createApp(opts);await app.runRecovery();const incident=(await app.dispatch('/api/recovery-status')).incidents[0];assert.equal(incident.alertsSent,2);assert.equal(sent.filter(x=>x.topic==='4').length,2);app.close();if(path.resolve(path.dirname(dir))!==path.resolve(os.tmpdir())||!path.basename(dir).startsWith('recovery-test-'))throw Error('Thư mục thử không hợp lệ');fs.rmSync(dir,{recursive:true,force:true});
});
test('lỗi nhận xác nhận Telegram được hiển thị và không coi là kết nối thành công',async()=>{
 const {createApp}=require('./server'),store={seal:x=>x,open:x=>x};const app=createApp({database:':memory:',secretStore:store,alertUpdates:async()=>{throw Error('offline')}});
 await app.dispatch('/api/sheet-profiles',{action:'save',name:'Lịch sử',type:'Scan',spreadsheetId:'abcdefghij',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});
 const sheet=(await app.dispatch('/api/sheet-profiles')).profiles[0];await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:abc'});await app.dispatch('/api/recovery-config',{action:'save',chatId:'-100',topic:'4',sheetProfileId:sheet.id});
 assert.equal(await app.pollRecovery(),false);assert.match((await app.dispatch('/api/recovery-status')).error,/tạm dừng cảnh báo/);app.close();
});
test('tạo kết nối Sheet mới và bot cảnh báo riêng, nhận xác nhận của cả hai bot',async()=>{
 const {createApp}=require('./server');let now=1000000;const sent=[],polls=[],answers=[],store={seal:x=>x,open:x=>x};
 const app=createApp({database:':memory:',secretStore:store,now:()=>now,profileCheck:async()=>({status:'LIVE'}),alertSend:async p=>sent.push(p),alertHistory:async()=>({count:1}),alertUpdates:async(token)=>{polls.push(token);return []},answerCallback:async(token)=>answers.push(token)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:notice'});
 await app.dispatch('/api/recovery-config',{action:'save',chatId:'-200',topic:'4',alertToken:'456:alert',newSheet:{name:'Sheet mới',spreadsheetId:'abcdefghij',credentials:{type:'service_account',client_email:'x',private_key:'test'}}});
 assert.equal((await app.dispatch('/api/recovery-config')).hasAlertToken,true);await app.pollRecovery();assert.deepEqual(polls.sort(),['123:notice','456:alert']);
 await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'Via A',link:'Nguồn',purchased:'2026-12-01'}});await app.runCheckLive();await app.runRecovery();
 assert.equal(sent.find(x=>x.topic==='3').token,'123:notice');assert.equal(sent.find(x=>x.topic==='4').token,'456:alert');
 const incident=(await app.dispatch('/api/recovery-status')).incidents[0];await app.handleRecoveryCallback({id:'q',data:'liveack:'+incident.id,from:{id:11,first_name:'Dương'},message:{chat:{id:-200},message_thread_id:4}},'alert');assert.equal(answers[0],'456:alert');
 assert.ok(sent.filter(x=>x.text.includes('Người xác nhận')).some(x=>x.topic==='3'&&x.token==='123:notice'));assert.ok(sent.filter(x=>x.text.includes('Người xác nhận')).some(x=>x.topic==='4'&&x.token==='456:alert'));app.close();
});
test('gửi thử bot cảnh báo dùng token và topic cảnh báo đã lưu',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:notice'});
 await app.dispatch('/api/recovery-config',{action:'save',chatId:'-200',topic:'4',alertToken:'456:alert',newSheet:{name:'Sheet mới',spreadsheetId:'abcdefghij',credentials:{type:'service_account',client_email:'x',private_key:'test'}}});
 await app.dispatch('/api/recovery-test');assert.equal(sent[0][0],'456:alert');assert.equal(sent[0][1],'-200');assert.equal(sent[0][2],'4');assert.match(sent[0][3],/TEST/);app.close();
});
test('không lưu cấu hình hay tạo Sheet khi JSON mới không hợp lệ',async()=>{
 const {createApp}=require('./server'),store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:notice'});
 await assert.rejects(app.dispatch('/api/recovery-config',{action:'save',chatId:'-200',topic:'4',alertToken:'456:alert',newSheet:{name:'Sheet mới',spreadsheetId:'https://docs.google.com/spreadsheets/d/abcdefghij/edit',credentials:{type:'service_account'}}}),/JSON/);
 assert.equal((await app.dispatch('/api/recovery-config')).configured,false);assert.equal((await app.dispatch('/api/sheet-profiles')).profiles.length,0);app.close();
});
test('lưu và đổi tên cấu hình Telegram cảnh báo',async()=>{
 const {createApp}=require('./server'),store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:notice'});
 await app.dispatch('/api/recovery-config',{action:'save',telegramName:'Bot cảnh báo mới',chatId:'-200',topic:'4',alertToken:'456:alert',newSheet:{name:'Sheet mới',spreadsheetId:'abcdefghij',credentials:{type:'service_account',client_email:'x',private_key:'test'}}});
 let c=await app.dispatch('/api/recovery-config');assert.equal(c.telegramName,'Bot cảnh báo mới');
 await app.dispatch('/api/recovery-config',{action:'save',telegramName:'Bot hồi gốc',chatId:'-200',topic:'4',sheetProfileId:c.sheetProfileId});c=await app.dispatch('/api/recovery-config');assert.equal(c.telegramName,'Bot hồi gốc');assert.equal(c.hasAlertToken,true);app.close();
});
test('tạo, chọn và đổi tên nhiều cấu hình Telegram cảnh báo mà không lộ token',async()=>{
 const {createApp}=require('./server'),store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-100',topic:'3',token:'123:notice'});
 await app.dispatch('/api/recovery-config',{action:'save',telegramCreate:true,telegramName:'Một',chatId:'-200',topic:'4',alertToken:'456:alert',newSheet:{name:'Sheet',spreadsheetId:'abcdefghij',credentials:{type:'service_account',client_email:'x',private_key:'test'}}});
 let c=await app.dispatch('/api/recovery-config'),first=c.telegramActiveId;assert.equal(c.telegramProfiles.length,1);
 await app.dispatch('/api/recovery-config',{action:'save',telegramCreate:true,telegramName:'Hai',chatId:'-300',topic:'5',alertToken:'789:other',sheetProfileId:c.sheetProfileId});
 c=await app.dispatch('/api/recovery-config');assert.equal(c.telegramProfiles.length,2);assert.notEqual(c.telegramActiveId,first);assert.ok(!JSON.stringify(c).includes('456:alert'));
 await app.dispatch('/api/recovery-config',{action:'save',telegramId:first,telegramName:'Một đổi tên',chatId:'-200',topic:'4',sheetProfileId:c.sheetProfileId});c=await app.dispatch('/api/recovery-config');
 assert.equal(c.telegramActiveId,first);assert.equal(c.telegramProfiles.find(x=>x.id===first).name,'Một đổi tên');assert.equal(c.telegramProfiles.find(x=>x.name==='Hai').topic,'5');app.close();
});
