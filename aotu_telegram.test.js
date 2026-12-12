const {test}=require('node:test');
const assert=require('node:assert/strict');
const {formatReport}=require('./aotu_telegram');
test('tin thử xác nhận và ghi lịch sử có nhãn thử mà không tạo lượt nhắc',async()=>{
 const {createApp}=require('./server');
 const sent=[],history=[];
 const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},aotuBalanceSend:async msg=>sent.push(msg),aotuBalanceHistory:async entry=>history.push(entry),aotuBalanceAnswer:async()=>{}});
 try{
   await app.dispatch('/api/aotu-connection',{credentials:{type:'service_account',client_email:'x',private_key:'x'}});
   await app.dispatch('/api/aotu-balance-telegram',{action:'save',name:'Dương',token:'123:token',chatId:'-100',topic:'220'});
   const {id}=await app.dispatch('/api/aotu-balance-test',{name:'Dương'});
   assert.equal(sent[0].eventId,id);
   await app.balanceAlerts.tick(Date.now()+10*60000);
   assert.equal(sent.length,1);
   await app.balanceAlerts.callback({id:'q',data:'aotuack:'+id,from:{id:1,first_name:'Lan'},message:{chat:{id:-100},message_thread_id:220}},'123:token');
   await app.balanceAlerts.tick();
   assert.match(history[0].items[0].type,/GỬI THỬ/);
   assert.match(sent[1].text,/Lan đã xác nhận/);
   assert.ok((await app.dispatch('/api/aotu-balance-test-status',{name:'Dương',id})).history_at);
 }finally{app.close()}
});
test('cảnh báo số dư tuân theo tổng chi tiêu, lịch nhắc và xác nhận',async()=>{
 const {createApp}=require('./server');
 const sent=[],writes=[],history=[];let total=100,balance=-25;
 const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},
   aotuBalanceSend:async message=>sent.push(message),aotuBalanceAnswer:async()=>{},aotuBalanceHistory:async entry=>history.push(entry),googleAotuTracking:async change=>writes.push(change),
   googleAotuRead:async()=>({values:[['Dương'],['',total],['Khách thấp','',balance,'','','','','follow',100],['Khách bằng','','$100','','','','','follow',100],['Khách bỏ qua','','0','','','','','unfollow',100],['Khách thiếu','','']]})});
 try{
   await app.dispatch('/api/aotu-connection',{credentials:{type:'service_account',client_email:'x',private_key:'x'}});
   await app.dispatch('/api/aotu-balance-telegram',{action:'save',name:'Dương',token:'123:token',chatId:'-100',topic:'220',threshold:100});
   await app.dispatch('/api/aotu-refresh',{name:'Dương'});
   total=90;await app.dispatch('/api/aotu-refresh',{name:'Dương'});assert.equal(sent.length,0);
   await app.dispatch('/api/aotu-refresh',{name:'Dương'});
   const now=Date.now()+100;
   assert.equal(sent.length,1);assert.equal(sent[0].topic,'220');
   assert.match(sent[0].text,/Khách thấp/);assert.doesNotMatch(sent[0].text,/Khách bằng|Khách thiếu|Khách bỏ qua/);
   for(const minute of [5,10,20,30,40,50,60,70,80,90,100,110,120])await app.balanceAlerts.tick(now+minute*60000);
   assert.equal(sent.length,13);
   await app.balanceAlerts.callback({id:'query',data:'aotuack:'+sent[0].eventId,from:{id:42,first_name:'Lan'},message:{chat:{id:-100},message_thread_id:220}},'123:token');
   await app.balanceAlerts.tick();
   assert.match(sent.at(-1).text,/Lan đã xác nhận/);
   assert.equal(history[0].sheetName,'Lịch sử cảnh báo số dư');
   balance=101;await app.dispatch('/api/aotu-refresh',{name:'Dương'});
   assert.match(sent.at(-1).text,/vượt lại mốc set limit/);
   await app.dispatch('/api/aotu-tracking',{name:'Dương',row:3,customer:'Khách thấp',follow:false,limit:null});
   assert.equal(writes[0].row,3);
   assert.deepEqual((await app.dispatch('/api/aotu-report',{name:'Dương'})).values[2].slice(7),['unfollow','-']);
   assert.equal(sent.length,15);
 }finally{app.close()}
});
test('tổng không tăng dùng thông báo chờ, tổng tăng dùng báo cáo',()=>{
 const rows=[['Dương'],['','$1,200']];
 for(const previous of ['$1,200','$1,300'])assert.match(formatReport('Dương',rows,new Date(),previous),/Tôi sẽ chờ lần update mới/);
 assert.match(formatReport('Dương',rows,new Date(),'$1,100'),/Báo cáo chi tiêu hôm nay/);
});
test('báo cáo lấy tổng và xếp khách có chi tiêu hôm nay trên 500',()=>{
 const rows=[['Dương'],['','$13,121','$17,596','','','','$2,456'],['Khách B','','-$5,344','','','','$650'],['Khách A','','-$582','','','','$1,070'],['Khách C','','0','','','','$500']];
 const text=formatReport('Dương',rows,new Date('2026-12-09T08:05:00Z'));
 assert.match(text,/Chi tiêu hôm nay: \$2,456/);
 assert.ok(text.indexOf('Khách A')<text.indexOf('Khách B'));
 assert.doesNotMatch(text,/Khách C/);
});
test('báo cáo chỉ chọn 5 khách chi tiêu cao nhất',()=>{
 const rows=[['Dương'],[],...[700,900,600,1200,800,1000].map((n,i)=>['Khách '+i,'','$1','','','','$'+n])];
 const text=formatReport('Dương',rows,new Date());
 assert.match(text,/Top 5/);assert.match(text,/Khách 4/);assert.doesNotMatch(text,/Khách 2/);
});
test('lịch Telegram gửi một lần cho dữ liệu mới và không gửi dữ liệu cũ',async()=>{
 const {createApp}=require('./server');let sent=[];const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},telegramSend:async(...args)=>sent.push(args),googleAotuRead:async()=>({values:[['Dương'],['','$10','$20','','','','$4']]})});
 await app.dispatch('/api/aotu-connection',{credentials:{type:'service_account',client_email:'x',private_key:'x'}});
 await app.dispatch('/api/aotu-telegram',{action:'save',name:'Dương',token:'123:token',chatId:'-100',topic:''});
 await app.dispatch('/api/aotu-refresh',{name:'Dương'});
 const now=new Date(Date.now()+1000);await app.sendAotuScheduled(now);await app.sendAotuScheduled(now);
 assert.equal(sent.length,1);assert.match(sent[0][3],/Dương/);
 await app.sendAotuScheduled(new Date(Date.now()+360000));assert.equal(sent.length,1);
 app.close();
});
test('gửi thử dùng cấu hình đã lưu và dữ liệu đã lưu',async()=>{
 const {createApp}=require('./server');const sent=[];const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},telegramSend:async(...args)=>sent.push(args),googleAotuRead:async()=>({values:[['Dương'],['','$10','$20','','','','$4']]})});
 await assert.rejects(app.dispatch('/api/aotu-telegram-test',{name:'Dương'}),/cấu hình/i);
 await app.dispatch('/api/aotu-connection',{credentials:{type:'service_account',client_email:'x',private_key:'x'}});
 await app.dispatch('/api/aotu-telegram',{action:'save',name:'Dương',token:'123:token',chatId:'-100',topic:'220'});
 await assert.rejects(app.dispatch('/api/aotu-telegram-test',{name:'Dương'}),/dữ liệu/i);
 await app.dispatch('/api/aotu-refresh',{name:'Dương'});
 await app.dispatch('/api/aotu-telegram-test',{name:'Dương'});
 assert.equal(sent.length,1);assert.equal(sent[0][1],'-100');assert.equal(sent[0][2],'220');assert.match(sent[0][3],/Dương/);
 app.close();
});
