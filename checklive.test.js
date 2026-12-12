const {test}=require('node:test');const assert=require('node:assert/strict');
const {checkProfile}=require('./checklive');
test('phân loại địa chỉ chuyển hướng theo 100x100 và giữ UNKNOWN khi lỗi',async()=>{
 const ok=url=>async()=>({ok:true,status:200,url});assert.equal((await checkProfile('12345',ok('https://cdn.example/a_s100x100.jpg'))).status,'LIVE');assert.equal((await checkProfile('12345',ok('https://static.xx.fbcdn.net/rsrc.php/a.jpg'))).status,'DIE');assert.equal((await checkProfile('12345',async()=>{throw Error('timeout')})).status,'UNKNOWN');assert.equal((await checkProfile('12345',async()=>({ok:false,status:429,url:'https://graph.facebook.com/'}))).status,'UNKNOWN');assert.equal((await checkProfile('12345',async()=>({ok:false,status:403,url:'https://graph.facebook.com/'}))).status,'UNKNOWN');await assert.rejects(checkProfile('abc',ok('https://a/')),/ID/);
});
test('ghi ID trang cá nhân cùng Scan và từ chối gắn trùng',async()=>{
 const {createApp}=require('./server'),app=createApp({database:':memory:'}),item={type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'};
 await app.dispatch('/api/batch',{ids:['A|USD -7|US|12345','B|USD +1|GB'],item});let data=await app.dispatch('/api/checklive-list',{kind:'scan'});assert.equal(data.items.find(x=>x.id==='A').profileId,'12345');assert.equal(data.items.find(x=>x.id==='B').profileId,'');await assert.rejects(app.dispatch('/api/checklive-link',{pairs:[{id:'B',profileId:'12345'}]}),/trùng/i);await app.dispatch('/api/checklive-link',{pairs:[{id:'B',profileId:'98765'}]});data=await app.dispatch('/api/checklive-list',{kind:'scan'});assert.equal(data.items.find(x=>x.id==='B').profileId,'98765');app.close();
});
test('chỉ thông báo khi chuyển trạng thái đích; UNKNOWN không thay đổi trạng thái',async()=>{
 const {createApp}=require('./server');let status='UNKNOWN';const app=createApp({database:':memory:',profileCheck:async()=>({status})}),item={type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'};
 await app.dispatch('/api/batch',{ids:['A|USD -7|US|12345'],item});await app.runCheckLive();let data=await app.dispatch('/api/checklive-list',{kind:'scan'});assert.equal(data.items[0].observed,null);status='LIVE';await app.runCheckLive();data=await app.dispatch('/api/checklive-list',{kind:'scan'});assert.equal(data.items[0].observed,'LIVE');assert.equal((await app.dispatch('/api/checklive-history')).history.length,1);await app.runCheckLive();assert.equal((await app.dispatch('/api/checklive-history')).history.length,1);await app.dispatch('/api/checklive-follow',{kind:'scan',ids:['A'],enabled:false});status='DIE';await app.runCheckLive();data=await app.dispatch('/api/checklive-list',{kind:'scan'});assert.equal(data.items[0].observed,'LIVE');app.close();
});
test('kết quả mới nhất phân biệt UNKNOWN với trạng thái ổn định trước đó',async()=>{
 const {createApp}=require('./server');let status='LIVE';const app=createApp({database:':memory:',profileCheck:async()=>({status})}),item={type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'};
 await app.dispatch('/api/batch',{ids:['A|USD -7|US|12345','B|USD -7|US'],item});let rows=(await app.dispatch('/api/checklive-list',{kind:'scan'})).items;assert.equal(rows.find(x=>x.id==='A').lastResult,null);
 await app.runCheckLive();status='UNKNOWN';await app.runCheckLive();rows=(await app.dispatch('/api/checklive-list',{kind:'scan'})).items;assert.equal(rows.find(x=>x.id==='A').observed,'LIVE');assert.equal(rows.find(x=>x.id==='A').lastResult,'UNKNOWN');assert.equal(rows.find(x=>x.id==='B').lastResult,null);app.close();
});
test('Via mặc định LIVE, chỉ báo khi thành DIE và không lặp khi kết quả không đổi',async()=>{
 const {createApp}=require('./server'),app=createApp({database:':memory:',profileCheck:async()=>({status:'DIE'})}),item={type:'Via',cost:1,link:'Nguồn',purchased:'2026-12-01'};await app.dispatch('/api/batch',{ids:['12345|password||mail@example.com'],item});await app.runCheckLive();await app.runCheckLive();const h=(await app.dispatch('/api/checklive-history')).history;assert.equal(h.length,1);assert.equal(h[0].oldStatus,'LIVE');assert.equal(h[0].newStatus,'DIE');app.close();
});
test('gửi thông báo đến topic đã lưu và không gửi lại trong lượt kế',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'LIVE'}),telegramSend:async(...args)=>sent.push(args)}),item={type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'};await app.dispatch('/api/batch',{ids:['A|USD -7|US|12345'],item});await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc'});await app.runCheckLive();await app.runCheckLive();assert.equal(sent.length,1);assert.equal(sent[0][1],'-123');assert.equal(sent[0][2],'3');assert.match(sent[0][3],/12345/);assert.equal((await app.dispatch('/api/checklive-history')).history[0].delivery,'sent');app.close();
});
test('các lượt yêu cầu đồng thời không chạy chồng lên nhau',async()=>{
 const {createApp}=require('./server');let calls=0,release;const gate=new Promise(resolve=>release=resolve),app=createApp({database:':memory:',profileCheck:async()=>{calls++;await gate;return {status:'LIVE'}}}),item={type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'};await app.dispatch('/api/batch',{ids:['A|USD -7|US|12345'],item});const one=app.runCheckLive(),two=app.runCheckLive();release();await Promise.all([one,two]);assert.equal(calls,1);app.close();
});
test('lưu nội dung thông báo và gửi thử qua cấu hình đã lưu',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'LIVE'}),telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc',message:'Cảnh báo mới'});
 assert.equal((await app.dispatch('/api/checklive-config')).message,'Cảnh báo mới');
 await app.dispatch('/api/checklive-test',{text:'Tin thử'});assert.equal(sent[0][3],'Tin thử');
 await app.dispatch('/api/batch',{ids:['A|USD -7|US|12345'],item:{type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});await app.runCheckLive();assert.match(sent[1][3],/^Cảnh báo mới/);app.close();
});
test('tiến độ cho biết đã có kết quả mới trước khi cả lượt kết thúc',async()=>{
 const {createApp}=require('./server');let release;const gate=new Promise(r=>release=r);const app=createApp({database:':memory:',profileCheck:async id=>{if(id==='222')await gate;return {status:'LIVE'}}});await app.dispatch('/api/batch',{ids:['A|USD -7|US|111','B|USD -7|US|222'],item:{type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});const run=app.runCheckLive();await new Promise(r=>setImmediate(r));const status=await app.dispatch('/api/checklive-status');assert.equal(status.running,true);assert.equal(status.checked,1);assert.equal((await app.dispatch('/api/checklive-list',{kind:'scan'})).items.find(x=>x.id==='A').observed,'LIVE');release();await run;app.close();
});
test('thông báo Scan có ID tài khoản, ID Via tạo, chuyển trạng thái và Via giữ',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'LIVE'}),telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc'});
 await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'Via giữ A',link:'Nguồn',purchased:'2026-12-01'}});
 await app.runCheckLive();assert.match(sent[0][3],/ID tài khoản quảng cáo: 123/);assert.match(sent[0][3],/ID via tạo: 456/);assert.match(sent[0][3],/<b>Gốc đã sống lại<\/b>/);assert.equal(sent[0][5],'HTML');assert.match(sent[0][3],/Via giữ: Via giữ A/);assert.match(sent[0][3],/Vui lòng kiểm tra/);app.close();
});
test('mẫu Scan do người dùng chỉnh sửa được điền thông tin tương ứng',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'LIVE'}),telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc',message:'TK {id_tkqc} / Via {id_via_tao} / {via_giu} / {trang_thai_cu} → {trang_thai_moi}'});
 await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'Via A',link:'Nguồn',purchased:'2026-12-01'}});await app.runCheckLive();assert.equal(sent[0][3],'TK 123 / Via 456 / Via A / Die → Live');app.close();
});
test('tạo nhiều cấu hình Live/Die, đổi tên và chọn cấu hình đang dùng',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});
 const a=await app.dispatch('/api/checklive-config',{action:'save',name:'Nhóm một',create:true,chatId:'-123',topic:'1',token:'123:abc'});
 const b=await app.dispatch('/api/checklive-config',{action:'save',name:'Nhóm hai',create:true,chatId:'-456',topic:'2',token:'123:abc'});
 assert.notEqual(a.id,b.id);let list=await app.dispatch('/api/checklive-config');assert.equal(list.profiles.length,2);assert.equal(list.activeId,b.id);
 await app.dispatch('/api/checklive-config',{action:'save',id:a.id,name:'Đã đổi tên',chatId:'-123',topic:'1',message:'Thông báo'});
 list=await app.dispatch('/api/checklive-config');assert.equal(list.activeId,a.id);assert.equal(list.profiles.find(x=>x.id===a.id).name,'Đã đổi tên');assert.equal(list.profiles.find(x=>x.id===b.id).topic,'2');
 await app.dispatch('/api/checklive-test',{text:'Thử'});assert.equal(sent[0][1],'-123');assert.equal(sent[0][2],'1');app.close();
});
test('thông báo Via die hiển thị tên người được cấp và để trống tên hồ sơ',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'DIE'}),telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc'});
 await app.dispatch('/api/batch',{ids:['12345|password||mail@example.com','23456|password||mail@example.com'],item:{type:'Via',cost:1,link:'Nguồn',purchased:'2026-12-01'}});
 await app.dispatch('/api/issue',{id:'12345',employee:'Dương',syncSheets:false,syncTelegram:false});
 await app.runCheckLive();const issued=sent.map(x=>x[3]).find(x=>x.includes('12345')),stock=sent.map(x=>x[3]).find(x=>x.includes('23456'));
 assert.equal(issued,'ID via die: 12345\nTên hồ sơ: \nĐã chuyển trạng thái:\nLive --> Die\nTên khách hàng: Dương\n\nVui lòng kiểm tra');
 assert.match(stock,/Tên khách hàng: \n/);app.close();
});
test('mẫu Via riêng được lưu theo cấu hình và dùng khi gửi thông báo',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'DIE'}),telegramSend:async(...args)=>sent.push(args)});
 const initial=await app.dispatch('/api/checklive-config');assert.match(initial.viaMessage,/ID via die: \{id_via\}/);
 const saved=await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc',message:'Mẫu Scan',viaMessage:'Via {id_via} của {ten_khach_hang}: {trang_thai_cu} --> {trang_thai_moi}'});
 const c=await app.dispatch('/api/checklive-config');assert.equal(c.profiles.find(x=>x.id===saved.id).viaMessage,'Via {id_via} của {ten_khach_hang}: {trang_thai_cu} --> {trang_thai_moi}');
 await app.dispatch('/api/batch',{ids:['12345|password||mail@example.com'],item:{type:'Via',cost:1,link:'Nguồn',purchased:'2026-12-01'}});await app.dispatch('/api/issue',{id:'12345',employee:'Dương',syncSheets:false,syncTelegram:false});await app.runCheckLive();assert.equal(sent[0][3],'Via 12345 của Dương: Live --> Die');app.close();
});
test('mẫu cũ hiển thị trạng thái mới và ký tự Via giữ được thoát an toàn',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,profileCheck:async()=>({status:'LIVE'}),telegramSend:async(...args)=>sent.push(args)});
 const old='ID tài khoản quảng cáo: {id_tkqc}\nID via tạo: {id_via_tao}\nĐã chuyển trạng thái:\n{trang_thai_cu} --> {trang_thai_moi}\nVia giữ: {via_giu}\n\nVui lòng kiểm tra';await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc',message:old});
 assert.match((await app.dispatch('/api/checklive-config')).message,/Gốc đã sống lại/);await app.dispatch('/api/batch',{ids:['123|USD -7|US|456'],item:{type:'Scan',cost:1,limit:'$50',via:'A & <B>',link:'Nguồn',purchased:'2026-12-01'}});await app.runCheckLive();assert.match(sent[0][3],/<b>Gốc đã sống lại<\/b>/);assert.match(sent[0][3],/A &amp; &lt;B&gt;/);app.close();
});
test('gửi thử dùng mẫu đang chỉnh sửa, có đánh dấu test và định dạng giống thông báo thật',async()=>{
 const {createApp}=require('./server'),sent=[],store={seal:x=>x,open:x=>x},app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/checklive-config',{action:'save',chatId:'-123',topic:'3',token:'123:abc'});
 await app.dispatch('/api/checklive-test',{kind:'scan',template:'TK {id_tkqc}\nGốc đã sống lại\nVia {via_giu}'});
 assert.match(sent[0][3],/THÔNG BÁO TEST/);assert.match(sent[0][3],/TK 123456789/);assert.match(sent[0][3],/<b>Gốc đã sống lại<\/b>/);assert.equal(sent[0][5],'HTML');
 await app.dispatch('/api/checklive-test',{kind:'via',template:'ID via die: {id_via}\nTên khách hàng: {ten_khach_hang}'});assert.match(sent[1][3],/THÔNG BÁO TEST/);assert.match(sent[1][3],/ID via die: 987654321/);assert.match(sent[1][3],/Tên khách hàng: Dương/);app.close();
});
