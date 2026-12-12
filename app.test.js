const { test } = require('node:test');
const assert = require('node:assert/strict');
const { createApp } = require('./server');
test('gửi thử cấu hình Tồn kho đến đúng topic nhân viên bằng tin mẫu', async () => {
 const sent=[];
 const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},telegramSend:async(...args)=>sent.push(args)});
 try{
  const {id:telegramId}=await app.dispatch('/api/telegram-profiles',{scope:'stock',action:'save',name:'Bot mẫu',type:'Scan',chatId:'-101',token:'123:dummy',topics:{Dương:'12'},fields:['id']});
  const route='/api/stock-sync-configs';
  const {id}=await app.dispatch(route,{action:'save',name:'Cấu hình mẫu',employee:'Dương',telegramId,syncTelegram:false});
  const {id:missingTopic}=await app.dispatch(route,{action:'save',name:'Thiếu topic',employee:'Kiều',telegramId});
  await assert.rejects(app.dispatch(route,{action:'test-telegram',id:missingTopic}),/chưa có topic/i);
  assert.deepEqual(sent,[]);
  assert.deepEqual(await app.dispatch(route,{action:'test-telegram',id}),{ok:true});
  assert.equal(sent.length,1);
  assert.deepEqual(sent[0].slice(0,3),['123:dummy','-101','12']);
  assert.match(sent[0][3],/THÔNG BÁO THỬ[\s\S]*Dương/);
  assert.deepEqual((await app.dispatch('/api/telegram-history',{id:'A'})).history,[]);
 }finally{app.close()}
});
test('Tồn kho tự chọn cấu hình theo nhân viên nhận tài nguyên', async () => {
 const sheets=[],telegram=[];
 const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},googleSend:async p=>sheets.push(p.spreadsheetId),telegramSend:async(_token,_chat,topic)=>telegram.push(topic)});
 try{
  const fields=['id'],scope='stock',credentials={type:'service_account',client_email:'fixture',private_key:'fake'};
  const createSheet=spreadsheetId=>app.dispatch('/api/sheet-profiles',{scope,action:'save',name:spreadsheetId,type:'Scan',spreadsheetId,sheetName:'Scan',credentials,fields,auto:true});
  const {id:sheetA}=await createSheet('employee_sheet_a');
  const {id:sheetB}=await createSheet('employee_sheet_b');
  const {id:telegramId}=await app.dispatch('/api/telegram-profiles',{scope,action:'save',name:'Bot',type:'Scan',chatId:'-101',token:'123:dummy',topics:{Dương:'1',Kiều:'2'},fields,auto:true});
  const route='/api/stock-sync-configs',a={action:'save',name:'Gửi cho Dương',employee:'Dương',sheetId:sheetA,telegramId,syncSheets:true,syncTelegram:false};
  const {id}=await app.dispatch(route,a);
  await app.dispatch(route,{...a,name:'Gửi cho Kiều',employee:'Kiều',sheetId:sheetB,syncTelegram:true});
  await assert.rejects(app.dispatch(route,a),/đã có cấu hình/i);
  const issue=async (id,employee)=>{await app.dispatch('/api/item',{id,type:'Scan',cost:1});return app.dispatch('/api/issue-batch',{scope,employee,ids:[id],syncSheets:true,syncTelegram:true})};
  assert.equal((await app.dispatch(route)).configs.find(c=>c.id===id).employee,'Dương');
  assert.deepEqual((await issue('A','Dương')).syncRequested,{sheets:true,telegram:false});
  assert.deepEqual((await issue('B','Kiều')).syncRequested,{sheets:true,telegram:true});
  assert.deepEqual((await issue('C','Hiếu')).syncRequested,{sheets:false,telegram:false});
  await app.dispatch(route,{action:'delete',id});
  assert.deepEqual((await issue('D','Dương')).syncRequested,{sheets:false,telegram:false});
  assert.deepEqual(sheets,['employee_sheet_a','employee_sheet_b']);
  assert.deepEqual(telegram,['2']);
 }finally{app.close()}
});
test('cấu hình ghép Tồn kho áp dụng đúng các kênh được bật và không dùng lại cấu hình cũ sau khi xóa', async () => {
 const sentSheets=[],sentTelegram=[];
 const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},googleSend:async data=>sentSheets.push(data.spreadsheetId),telegramSend:async(_token,chat)=>sentTelegram.push(chat)});
 try{
  const fields=['id'],credentials={type:'service_account',client_email:'fixture',private_key:'fake'};
  const sheet=(scope,spreadsheetId,auto)=>app.dispatch('/api/sheet-profiles',{action:'save',scope,name:spreadsheetId,type:'Scan',spreadsheetId,sheetName:'Scan',auto,credentials,fields});
  const route='/api/stock-sync-configs';
  const {id:sheetId}=await sheet('stock','selected_sheet',false);
  const {id:foreignId}=await sheet('issued','foreign_sheet',true);
  await sheet('stock','legacy_sheet',true);
  const {id:telegramId}=await app.dispatch('/api/telegram-profiles',{action:'save',scope:'stock',name:'Nhóm thử',type:'Scan',token:'123:fake',chatId:'-1001',topics:{Dương:'5'},auto:true,fields});
  await assert.rejects(app.dispatch(route,{action:'save',name:'Sai mục',sheetId:foreignId}),/thuộc Tồn kho/);
  assert.equal((await app.dispatch(route)).legacyAuto,true);
  const config={action:'save',name:'Xuất Scan',sheetId,telegramId,syncSheets:true,syncTelegram:false};
  const {id}=await app.dispatch(route,config);
  await app.dispatch(route,{action:'activate',id});
  const issue=async itemId=>{
   await app.dispatch('/api/item',{id:itemId,type:'Scan',cost:1});
   return app.dispatch('/api/issue-batch',{scope:'stock',ids:[itemId],employee:'Dương',syncSheets:true,syncTelegram:true});
  };
  assert.deepEqual((await issue('A')).syncRequested,{sheets:true,telegram:false});
  assert.deepEqual(sentSheets,['selected_sheet']);assert.deepEqual(sentTelegram,[]);
  await app.dispatch(route,{...config,id,name:'Xuất Scan Telegram',syncSheets:false,syncTelegram:true});
  assert.deepEqual((await issue('B')).syncRequested,{sheets:false,telegram:true});
  assert.deepEqual(sentTelegram,['-1001']);
  await app.dispatch('/api/telegram-profiles',{action:'delete',scope:'stock',id:telegramId});
  assert.equal((await app.dispatch(route)).configs[0].telegramId,'');
  await app.dispatch(route,{action:'delete',id});
  assert.equal((await app.dispatch(route)).legacyAuto,false);
  assert.deepEqual((await issue('C')).syncRequested,{sheets:false,telegram:false});
  assert.deepEqual(sentSheets,['selected_sheet']);assert.deepEqual(sentTelegram,['-1001']);
 }finally{app.close()}
});
test('cấu hình đồng bộ Tồn kho và Đã xuất có phạm vi riêng', async () => {
 const sentSheets=[],sentTelegram=[];
 const app=createApp({database:':memory:',secretStore:{seal:x=>x,open:x=>x},googleSend:async data=>sentSheets.push(data.spreadsheetId),telegramSend:async(_token,chat)=>sentTelegram.push(chat)});
 try{
  const fields=['id'],credentials={type:'service_account',client_email:'fixture',private_key:'fake'};
  const sheet=(scope,spreadsheetId)=>app.dispatch('/api/sheet-profiles',{action:'save',scope,name:scope,type:'Scan',spreadsheetId,sheetName:'Scan',auto:true,credentials,fields});
  const telegram=(scope,chatId)=>app.dispatch('/api/telegram-profiles',{action:'save',scope,name:scope,type:'Scan',token:'123:fake',chatId,topics:{Dương:'5'},auto:true,fields});
  const stock=await sheet('stock','stock_sheet_1'),issued=await sheet('issued','issued_sheet_1');
  const stockTelegram=await telegram('stock','-1001'),issuedTelegram=await telegram('issued','-1002');
  assert.deepEqual((await app.dispatch('/api/sheet-profiles',{scope:'stock'})).profiles.map(p=>p.id),[stock.id]);
  assert.deepEqual((await app.dispatch('/api/telegram-profiles')).profiles.map(p=>p.id),[issuedTelegram.id]);
  await assert.rejects(app.dispatch('/api/sheet-profiles',{action:'test',scope:'stock',id:issued.id}),/Không tìm thấy/);
  await assert.rejects(app.dispatch('/api/telegram-profiles',{action:'delete',scope:'stock',id:issuedTelegram.id}),/Không tìm thấy/);
  await app.dispatch('/api/item',{id:'SCAN-STOCK',type:'Scan',cost:1});
  await assert.rejects(app.dispatch('/api/sheets',{scope:'stock',profileId:issued.id,ids:['SCAN-STOCK'],fields}),/Không tìm thấy/);
  await app.dispatch('/api/issue-batch',{scope:'stock',ids:['SCAN-STOCK'],employee:'Dương',syncSheets:true,syncTelegram:true});
  assert.deepEqual(sentSheets,['stock_sheet_1']);
  assert.deepEqual(sentTelegram,['-1001']);
  await app.dispatch('/api/telegram-profiles',{scope:'stock',action:'delete',id:stockTelegram.id});
  assert.equal((await app.dispatch('/api/telegram-profiles',{scope:'stock'})).profiles.length,0);
 }finally{app.close()}
});
test('cấu hình tự động cũ được sao chép cho Tồn kho một lần, giữ nguyên cấu hình Đã xuất', async t => {
 const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),{DatabaseSync}=require('node:sqlite');
 const dir=fs.mkdtempSync(path.join(os.tmpdir(),'warehouse-stock-sync-'));
 t.after(()=>fs.rmSync(dir,{recursive:true,force:true}));
 const database=path.join(dir,'legacy.sqlite'),secretStore={seal:x=>x,open:x=>x};
 const db=new DatabaseSync(database);
 db.exec('CREATE TABLE sheet_profiles (id TEXT PRIMARY KEY,name TEXT,type TEXT,spreadsheet_id TEXT,sheet_name TEXT,fields TEXT,secret TEXT,auto INTEGER); CREATE TABLE telegram_profiles (id TEXT PRIMARY KEY,name TEXT,type TEXT,chat_id TEXT,topics TEXT,fields TEXT,secret TEXT,auto INTEGER)');
 db.prepare('INSERT INTO sheet_profiles VALUES(?,?,?,?,?,?,?,?)').run('old-sheet','Sheet cũ','Scan','old_sheet_1','Scan','["id"]','fixture',1);
 db.prepare('INSERT INTO sheet_profiles VALUES(?,?,?,?,?,?,?,?)').run('manual-sheet','Sheet thủ công','Scan','old_sheet_2','Scan','["id"]','fixture',0);
 db.prepare('INSERT INTO telegram_profiles VALUES(?,?,?,?,?,?,?,?)').run('old-telegram','Bot cũ','Scan','-100','{}','["id"]','fixture',1);
 db.close();
 let app=createApp({database,secretStore});
 let stockId;
 try{
  const {profiles}=await app.dispatch('/api/sheet-profiles',{scope:'stock'});
  assert.equal(profiles.length,1);
  assert.equal(profiles[0].spreadsheetId,'old_sheet_1');
  stockId=profiles[0].id;
  assert.notEqual(stockId,'old-sheet');
  assert.equal((await app.dispatch('/api/telegram-profiles',{scope:'stock'})).profiles[0].chatId,'-100');
  assert.deepEqual((await app.dispatch('/api/sheet-profiles',{scope:'issued'})).profiles.map(p=>p.id),['old-sheet','manual-sheet']);
 }finally{app.close()}
 app=createApp({database,secretStore});
 try{
  assert.deepEqual((await app.dispatch('/api/sheet-profiles',{scope:'stock'})).profiles.map(p=>p.id),[stockId]);
 }finally{app.close()}
});
test('cấu hình Backup được lưu riêng và chỉ cấu hình đang dùng nhận bản sao', async () => {
 const secretStore = {seal: x => x, open: x => x}, sent = [], checked = [];
 const app = createApp({database: ':memory:', secretStore, backupSend: async x => sent.push(x.spreadsheetId), googleCheck: async x => {checked.push(x.spreadsheetId); return {tabExists: true}}});
 try {
  const credentials = {type: 'service_account', client_email: 'x', private_key: 'fake'};
  const targets = (...ids) => ids.map(spreadsheetId => ({spreadsheetId}));
  const save = (name, sheets) => app.dispatch('/api/backup-config', {action: 'save', name, targets: sheets, credentials});
  const a = await save('Bản sao A', targets('1111111111', '2222222222'));
  const b = await save('Bản sao B', targets('https://docs.google.com/spreadsheets/d/3333333333/edit', '4444444444'));
  const config = await app.dispatch('/api/backup-config');
  assert.deepEqual(config.profiles.map(p => p.id), [a.id, b.id]);
  assert.equal(config.activeId, '');
  assert.equal(config.profiles[1].targets[0].url, 'https://docs.google.com/spreadsheets/d/3333333333/edit');
  assert.equal('secret' in config.profiles[0], false);
  await app.dispatch('/api/backup-test', {id: b.id});
  assert.deepEqual(checked, ['3333333333', '4444444444']);
  await app.dispatch('/api/backup-config', {action: 'activate', id: a.id});
  await app.dispatch('/api/batch', {ids: ['A|USD -7|US'], item: {type: 'Scan', cost: 1, limit: '$50', via: 'Via', link: 'Nguồn', purchased: '2026-12-01'}});
  await app.waitBackups();
  assert.deepEqual(sent, ['1111111111', '2222222222']);
  await app.dispatch('/api/backup-config', {action: 'activate', id: b.id});
  await app.waitBackups();
  assert.deepEqual(sent.slice(2), ['3333333333', '4444444444']);
  await app.dispatch('/api/backup-config', {action: 'delete', id: b.id});
  assert.equal((await app.dispatch('/api/backup-config')).activeId, '');
  assert.equal((await app.dispatch('/api/backup-jobs')).jobs.length, 4);
  await assert.rejects(app.dispatch('/api/backup-now'), /cấu hình/i);
 } finally {app.close()}
});
test('cấu hình Backup cũ được chuyển nguyên vẹn và không xuất hiện lại sau khi xóa', async t => {
 const fs = require('node:fs'), os = require('node:os'), path = require('node:path'), {DatabaseSync} = require('node:sqlite');
 const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'warehouse-backup-migration-'));
 t.after(() => fs.rmSync(dir, {recursive: true, force: true}));
 const database = path.join(dir, 'legacy.sqlite');
 const legacy = new DatabaseSync(database);
 const targets = ['1111111111', '2222222222'].map(spreadsheetId => ({spreadsheetId, sheetName: 'Backup'}));
 const credentials = {type: 'service_account', client_email: 'legacy', private_key: 'fixture'};
 legacy.exec('CREATE TABLE backup_connection (id INTEGER PRIMARY KEY, secret TEXT NOT NULL, targets TEXT NOT NULL)');
 legacy.prepare('INSERT INTO backup_connection VALUES(1,?,?)').run(JSON.stringify(credentials), JSON.stringify(targets));
 legacy.close();
 const checked = [], options = {database, secretStore: {seal:x=>x,open:x=>x}, googleCheck: async x => {checked.push(x); return {tabExists:true}}};
 let app = createApp(options);
 try {
  const config = await app.dispatch('/api/backup-config');
  assert.deepEqual(config.targets, targets);
  assert.equal(config.activeId, config.profiles[0].id);
  await app.dispatch('/api/backup-test');
  assert.deepEqual(checked.map(x=>x.credentials), [credentials,credentials]);
  await app.dispatch('/api/backup-config', {action:'delete', id:config.activeId});
 } finally {app.close()}
 app = createApp(options);
 try {assert.deepEqual((await app.dispatch('/api/backup-config')).profiles, [])}
 finally {app.close()}
});
test('sao lưu thủ công dùng cấu hình đã lưu và gửi toàn bộ tài nguyên tới hai tệp',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},calls=[],app=createApp({database:':memory:',secretStore:store,backupSend:async x=>calls.push(x)});
 await assert.rejects(app.dispatch('/api/backup-now'),/cấu hình/i);
 await app.dispatch('/api/backup-config',{action:'save',targets:[{spreadsheetId:'1111111111'},{spreadsheetId:'2222222222'}],credentials:{type:'service_account',client_email:'x',private_key:'fake'}});
 await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});await app.waitBackups();calls.length=0;
 const result=await app.dispatch('/api/backup-now');assert.equal(result.count,1);await app.waitBackups();assert.deepEqual(calls.map(c=>c.spreadsheetId),['1111111111','2222222222']);assert.deepEqual(calls.map(c=>c.items.map(x=>x.id)),[['A'],['A']]);app.close();
});
test('backup bỏ qua ID đã có trong Sheet và chỉ thêm ID mới',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleBackup,backupHeaders}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),writes=[];
 const fetcher=async(url,options)=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:[{properties:{title:'Backup'}}]})};if(!options.method)return {ok:true,json:async()=>({values:[backupHeaders,['001']]})};writes.push(JSON.parse(options.body));return {ok:true,json:async()=>({})}};
 const req={credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1111111111',sheetName:'Backup',items:[{id:'001'},{id:'002'}]};await googleBackup(req,fetcher);assert.equal(writes.length,1);assert.deepEqual(writes[0].values.map(x=>x[0]),['002']);
});
test('lưu cấu hình backup xếp hàng toàn bộ tài nguyên đã có vào cả hai tệp',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},calls=[],app=createApp({database:':memory:',secretStore:store,backupSend:async x=>calls.push(x)});
 await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});await app.dispatch('/api/backup-config',{action:'save',targets:[{spreadsheetId:'1111111111'},{spreadsheetId:'2222222222'}],credentials:{type:'service_account',client_email:'x',private_key:'fake'}});await app.waitBackups();assert.equal(calls.length,2);assert.deepEqual(calls.map(x=>x.items.map(i=>i.id)),[['A'],['A']]);app.close();
});
test('bản sao Google Sheets dùng append RAW và từ chối tab sai tiêu đề',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleBackup,backupHeaders}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),writes=[];let head=[];
 const fetcher=async(url,options)=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:[{properties:{title:'Backup'}}]})};if(!options.method)return {ok:true,json:async()=>({values:head.length?[head]:[]})};writes.push({url,body:JSON.parse(options.body)});return {ok:true,json:async()=>({})}};const req={credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1111111111',sheetName:'Backup',items:[{id:'001',type:'Via',via_password:'secret',cost:1}]};await googleBackup(req,fetcher);assert.equal(writes.length,1);assert.match(writes[0].url,/:append\?valueInputOption=RAW/);assert.deepEqual(writes[0].body.values[0],backupHeaders);assert.equal(writes[0].body.values[1][0],'001');assert.match(writes[0].body.values[1].at(-1),/secret/);head=['Sai tiêu đề'];await assert.rejects(googleBackup(req,fetcher),/tiêu đề/i);assert.equal(writes.length,1);
});
test('nhập hàng tự sao lưu hai tệp độc lập, giữ nguyên thông tin lô',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},calls=[],app=createApp({database:':memory:',secretStore:store,backupSend:async x=>{calls.push(x);return {count:x.items.length}}});
 const credentials={type:'service_account',client_email:'test',private_key:'fake'};await app.dispatch('/api/backup-config',{action:'save',targets:[{spreadsheetId:'1111111111',sheetName:'Backup'},{spreadsheetId:'2222222222',sheetName:'Backup'}],credentials});
 const result=await app.dispatch('/api/batch',{ids:['A|USD -7|US','B|EUR +1|DE'],item:{type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});assert.equal(result.count,2);assert.equal(result.backup.status,'queued');await app.waitBackups();assert.deepEqual(calls.map(x=>x.spreadsheetId),['1111111111','2222222222']);assert.deepEqual(calls[0].items,calls[1].items);assert.deepEqual(calls[0].items.map(x=>x.id),['A','B']);assert.equal((await app.dispatch('/api/backup-jobs')).jobs.filter(x=>x.status==='done').length,2);app.close();
});
test('một bản sao chưa xác nhận không làm mất hàng và không gửi lại tự động',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},calls=[],app=createApp({database:':memory:',secretStore:store,backupSend:async x=>{calls.push(x.spreadsheetId);if(x.spreadsheetId==='1111111111')throw Error('Mất kết nối');return {count:1}}});await app.dispatch('/api/backup-config',{action:'save',targets:[{spreadsheetId:'1111111111',sheetName:'Backup'},{spreadsheetId:'2222222222',sheetName:'Backup'}],credentials:{type:'service_account',client_email:'x',private_key:'fake'}});await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});await app.waitBackups();assert.equal((await app.dispatch('/api/data')).items.length,1);assert.deepEqual((await app.dispatch('/api/backup-jobs')).jobs.map(x=>x.status).sort(),['done','unknown']);assert.equal(calls.length,2);app.close();
});
test('a lista de lotes não é recriada quando a página de entrada está oculta',()=>{
 const fs=require('node:fs'),vm=require('node:vm'),source=fs.readFileSync(require('node:path').join(__dirname,'index.html'),'utf8'),match=source.match(/^function renderBatch\(\)[\s\S]*?(?=^\$\('#toggleSecrets'\))/m);assert.ok(match);const el={hidden:false},ctx=vm.createContext({activeView:'stock',$:()=>el,data:{get items(){throw Error('Não deve carregar lotes ocultos')}},document:{querySelectorAll(){throw Error('Não deve percorrer lotes ocultos')}}});vm.runInContext(match[0]+';renderBatch()',ctx);assert.equal(el.hidden,true);
});
test('lịch sử nhập lọc đúng loại, kể cả các lô cũ có nhiều loại',()=>{
 const fs=require('node:fs'),vm=require('node:vm'),source=fs.readFileSync(require('node:path').join(__dirname,'index.html'),'utf8');
 const elements={'#accountType':{value:''},'#batchFromDate':{value:''},'#batchToDate':{value:''},'#batchResults':{querySelectorAll:()=>[]},'#toggleSecrets':{hidden:false},'#batchGroups':{replaceChildren(){this.innerHTML=''}}};
 const ctx=vm.createContext({activeView:'stock',data:{items:[
  {id:'SCAN-ONLY',type:'Scan',batch_id:'mixed'},
  {id:'VIA-ONLY',type:'Via',batch_id:'mixed',created_at:'08/12/2026 00:15'},
  {id:'VIA-IG-ONLY',type:'Via IG',batch_id:'ig'}
 ]},document:{querySelectorAll:()=>[]},$:key=>elements[key]??={hidden:false,textContent:'',innerHTML:'',value:''},batchKey:x=>x.batch_id,addedTime:x=>x||'',isBMType:()=>false,isScanType:x=>x==='Scan',isPageType:()=>false,isViaType:x=>x.startsWith('Via'),isViaIGType:x=>x==='Via IG',money:x=>String(x??''),esc:x=>String(x??''),dateOnly:x=>x||'',secret:x=>x});
 vm.runInContext(source.match(/^function renderBatch\(\)[\s\S]*?(?=^\$\('#toggleSecrets'\))/m)[0],ctx);
 ctx.renderBatch();
 assert.equal(elements['#batchResults'].hidden,true);
 ctx.activeView='import';ctx.renderBatch();
 assert.equal(elements['#batchResults'].hidden,true);
 assert.equal(elements['#batchGroups'].innerHTML,'');
 assert.equal(elements['#toggleSecrets'].hidden,true);
 elements['#accountType'].value='Via';ctx.renderBatch();
 assert.equal(elements['#batchResults'].hidden,false);
 assert.match(elements['#batchGroups'].innerHTML,/>VIA-ONLY</);
 assert.doesNotMatch(elements['#batchGroups'].innerHTML,/SCAN-ONLY|VIA-IG-ONLY|data-delete-group/);
 assert.equal(elements['#toggleSecrets'].hidden,false);
 elements['#accountType'].value='Via IG';ctx.renderBatch();
 assert.match(elements['#batchGroups'].innerHTML,/>VIA-IG-ONLY</);
 assert.match(elements['#batchGroups'].innerHTML,/data-delete-group="ig"/);
 assert.doesNotMatch(elements['#batchGroups'].innerHTML,/VIA-ONLY|SCAN-ONLY/);
 assert.equal(elements['#toggleSecrets'].hidden,false);
 elements['#accountType'].value='Scan';ctx.renderBatch();
 assert.equal(elements['#toggleSecrets'].hidden,true);
 elements['#accountType'].value='Via';
 elements['#batchFromDate'].value='2026-12-08';elements['#batchToDate'].value='2026-12-08';
 ctx.renderBatch();
 assert.match(elements['#batchGroups'].innerHTML,/>VIA-ONLY</);
 elements['#batchFromDate'].value='2026-12-09';elements['#batchToDate'].value='';ctx.renderBatch();
 assert.equal(elements['#batchGroups'].innerHTML,'');
 elements['#batchFromDate'].value='';elements['#batchToDate'].value='2026-12-08';ctx.renderBatch();
 assert.match(elements['#batchGroups'].innerHTML,/>VIA-ONLY</);
 elements['#accountType'].value='Via IG';ctx.renderBatch();
 assert.equal(elements['#batchGroups'].innerHTML,'');
 elements['#batchFromDate'].value='2026-12-09';ctx.renderBatch();
 assert.match(elements['#batchSummary'].textContent,/ngày bắt đầu/i);
 elements['#batchFromDate'].value='';elements['#batchToDate'].value='';
 ctx.data.items=[];elements['#accountType'].value='Via';ctx.renderBatch();
 assert.equal(elements['#toggleSecrets'].hidden,true);
 assert.equal(elements['#batchResults'].hidden,false);
 assert.match(elements['#batchSummary'].textContent,/chưa có lần nhập/i);
 elements['#accountType'].value='';ctx.renderBatch();
 assert.equal(elements['#batchResults'].hidden,true);
});
test('chọn nhiều ID giữ thứ tự yêu cầu và từ chối ID không tồn tại',async()=>{
 const calls=[],store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore:store,googleSend:async p=>{calls.push(p);return {count:p.items.length}}});for(const id of ['A','B','C'])await app.dispatch('/api/item',{id,type:'Scan',cost:1});await app.dispatch('/api/sheets',{ids:['C','A'],fields:['id'],spreadsheetId:'1234567890',sheetName:'Scan'});assert.deepEqual(calls[0].items.map(x=>x.id),['C','A']);await assert.rejects(app.dispatch('/api/sheets',{ids:['A','không tồn tại'],fields:['id'],spreadsheetId:'1234567890',sheetName:'Scan'}),/không tồn tại/);assert.equal(calls.length,1);app.close();
});
test('gửi thủ công chung Scan và BM cho cùng nhân viên trong cấu hình Tài khoản',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[],app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Dương',type:'Tài khoản',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});
 for(const x of [{id:'S1',type:'Scan',cost:1},{id:'B1',type:'BM',bm_id:'BM',cost:1}]){await app.dispatch('/api/item',x);await app.dispatch('/api/issue',{id:x.id,employee:'Dương',syncSheets:false,syncTelegram:false})}const r=await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['S1','B1']});assert.equal(r.status,'done');assert.equal(sent.length,1);assert.match(sent[0][3],/Scan S1/);assert.match(sent[0][3],/BM B1/);app.close();
});
test('gửi Page và Via chung hiển thị chính xác số lượng từng loại',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[],app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Page Via',type:'Page - Via',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:false});for(const x of [{id:'P1',type:'Page',bm_id:'BM',page_type:'X',cost:1},{id:'V1',type:'Via',via_password:'secret',email:'a@b',cost:1}]){await app.dispatch('/api/item',x);await app.dispatch('/api/issue',{id:x.id,employee:'Dương',syncSheets:false})}const r=await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['P1','V1']});assert.equal(r.status,'done');assert.match(sent[0][3],/Đã cấp 1 Page/);assert.match(sent[0][3],/Đã cấp 1 Via/);assert.doesNotMatch(sent[0][3],/P1|V1|secret/);app.close();
});
test('đổi tên cấu hình Telegram không cần nhập lại token và giữ chế độ tự gửi',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[],app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Tên cũ',type:'Tài khoản',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:false});await app.dispatch('/api/telegram-profiles',{action:'save',id:p.id,name:'Tên mới',type:'Tài khoản',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:false});const saved=(await app.dispatch('/api/telegram-profiles')).profiles[0];assert.equal(saved.name,'Tên mới');assert.equal(saved.auto,false);await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['A']});assert.equal(sent[0][0],'123:fake');app.close();
});
test('thông báo xuất hàng luôn nói rõ khi Telegram chưa gửi',()=>{
 const fs=require('node:fs'),vm=require('node:vm'),source=fs.readFileSync(require('node:path').join(__dirname,'index.html'),'utf8'),match=source.match(/^function telegramDispatchNotice\(.*$/m);assert.ok(match,'Thiếu thông báo Telegram sau khi xuất');const c=vm.createContext({});vm.runInContext(match[0]+';globalThis.notice=telegramDispatchNotice',c);assert.match(c.notice(undefined,true,[]),/mở lại/i);assert.match(c.notice({status:'skipped'},false,[]),/chưa gửi/i);assert.match(c.notice({status:'unconfigured'},true,[{status:'unconfigured'}]),/cấu hình/i);assert.match(c.notice({status:'done'},true,[{status:'done'}]),/thành công/i);
});
test('cấu hình Telegram theo hai nhóm gửi đúng Scan, BM, Page và Via',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[];const app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args)});
 for(const [type,topic] of [['Tài khoản','3'],['Page - Via','4']])await app.dispatch('/api/telegram-profiles',{action:'save',name:type,type,token:'123:fake',chatId:'-100',topics:{Dương:topic},fields:['id'],auto:true});
 for(const item of [{id:'scan1',type:'Scan',cost:1},{id:'bm1',type:'BM',bm_id:'BM',cost:1},{id:'page1',type:'Page',bm_id:'BM',page_type:'X',cost:1},{id:'via1',type:'Via',via_password:'P',email:'E',cost:1},{id:'ig1',type:'Via IG',via_password:'P',email:'E',cost:1}]){await app.dispatch('/api/item',item);const r=await app.dispatch('/api/issue',{id:item.id,employee:'Dương',syncSheets:false,syncTelegram:true});assert.equal(r.telegram.status,'done')}
 assert.deepEqual(sent.map(x=>x[2]),['3','3','4','4','4']);app.close();
});
test('gửi thủ công bằng cấu hình nhóm từ chối loại sai',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore:store,telegramSend:async()=>{}});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'TK',type:'Tài khoản',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:false});await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});assert.equal((await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['A']})).status,'done');await app.dispatch('/api/item',{id:'P',type:'Page',bm_id:'BM',page_type:'X',cost:1});await app.dispatch('/api/issue',{id:'P',employee:'Dương',syncSheets:false});await assert.rejects(app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['P']}),/cùng nhóm/);app.close();
});
test('xuất hai tài nguyên báo rõ Telegram chưa có cấu hình khi Sheet đã gửi',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore:store,googleSend:async x=>({count:x.items.length})});await app.dispatch('/api/sheet-profiles',{action:'save',name:'Scan',type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'},auto:true});for(const id of ['A','B'])await app.dispatch('/api/item',{id,type:'Scan',cost:1});const r=await app.dispatch('/api/issue-batch',{ids:['A','B'],employee:'Dương',syncSheets:true,syncTelegram:true});assert.equal(r.sync.status,'done');assert.equal(r.telegram.status,'unconfigured');app.close();
});
test('Telegram Page và Via chỉ thông báo số lượng và trạng thái Sheet',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[],app=createApp({database:':memory:',secretStore:store,telegramSend:async(...args)=>sent.push(args),googleSend:async()=>({count:1})});
 for(const type of ['Page','Via']){await app.dispatch('/api/telegram-profiles',{action:'save',name:type,type,token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});await app.dispatch('/api/sheet-profiles',{action:'save',name:type,type,spreadsheetId:'1234567890',sheetName:type,fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'fake'},auto:true})}
 await app.dispatch('/api/item',{id:'PAGE-SECRET',type:'Page',bm_id:'M',page_type:'A',cost:1});await app.dispatch('/api/issue',{id:'PAGE-SECRET',employee:'Dương',syncSheets:true,syncTelegram:true});assert.match(sent[0][3],/^Đã cấp 1 Page\.\nĐã đồng bộ lên Google Sheets, hãy kiểm tra\.$/);assert.doesNotMatch(sent[0][3],/PAGE-SECRET/);assert.equal(sent[0][6],undefined);
 await app.dispatch('/api/item',{id:'VIA-SECRET',type:'Via',via_password:'pass',email:'x',cost:1});await app.dispatch('/api/issue',{id:'VIA-SECRET',employee:'Dương',syncSheets:false,syncTelegram:true});assert.match(sent[1][3],/^Đã cấp 1 Via\.\nChưa xác nhận đồng bộ Google Sheets/);assert.doesNotMatch(sent[1][3],/VIA-SECRET|pass/);app.close();
});
test('tin trả đơn có khối sao chép ID và mã hóa ký tự HTML',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[];const app=createApp({database:':memory:',secretStore:store,telegramSend:async(...x)=>sent.push(x)});await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});
 await app.dispatch('/api/item',{id:'A&1',type:'Scan',cost:1,via:'Via <1>'});await app.dispatch('/api/item',{id:'B2',type:'Scan',cost:1});await app.dispatch('/api/issue-batch',{ids:['A&1','B2'],employee:'Dương',syncSheets:false,syncTelegram:true});assert.equal(sent.length,1);assert.match(sent[0][3],/<pre>A&amp;1\nB2<\/pre>/);assert.match(sent[0][3],/Via &lt;1&gt;/);assert.equal(sent[0][5],'HTML');app.close();
});
test('Telegram dùng parse_mode HTML khi gửi khối sao chép',async()=>{
 const {telegramSend}=require('./sharing');let body;await telegramSend('123:fake','-100','3','<pre>A\nB</pre>',async(_url,opts)=>{body=JSON.parse(opts.body);return {ok:true,json:async()=>({ok:true})}},'HTML','A\nB');assert.equal(body.parse_mode,'HTML');assert.equal(body.text,'<pre>A\nB</pre>');assert.equal(body.reply_markup.inline_keyboard[0][0].copy_text.text,'A\nB');
 await telegramSend('123:fake','-100','3','<pre>long</pre>',async(_url,opts)=>{body=JSON.parse(opts.body);return {ok:true,json:async()=>({ok:true})}},'HTML','A'.repeat(257));assert.equal(body.reply_markup,undefined);
});
test('lưu cấu hình Telegram và tự gửi đúng topic khi xuất, có thể tắt theo lần',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[];const app=createApp({database:':memory:',secretStore:store,telegramSend:async(...x)=>sent.push(x)});
 const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100123',topics:{Dương:'3',Kiều:'4'},fields:['id','employee'],auto:true});
 const saved=(await app.dispatch('/api/telegram-profiles')).profiles;assert.equal(saved.length,1);assert.equal(JSON.stringify(saved).includes('123:fake'),false);
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});const r=await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false,syncTelegram:true});assert.equal(r.telegram.status,'done');assert.equal(sent[0][1],'-100123');assert.equal(sent[0][2],'3');assert.match(sent[0][3],/Scan.*A/);
 await app.dispatch('/api/item',{id:'B',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'B',employee:'Kiều',syncSheets:false,syncTelegram:false});assert.equal(sent.length,1);await app.dispatch('/api/telegram-profiles',{action:'delete',id:p.id});app.close();
});
test('trả đơn gộp tài khoản một lần xuất và chỉ báo Sheets khi thực sự đồng bộ',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[];const app=createApp({database:':memory:',secretStore:store,telegramSend:async(...x)=>sent.push(x),googleSend:async()=>({count:2})});
 await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});await app.dispatch('/api/sheet-profiles',{action:'save',name:'Scan',type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'},auto:true});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1,currency:'EUR',timezone:'-7',via:'Via 1'});await app.dispatch('/api/item',{id:'B',type:'Scan',cost:1,currency:'USD',timezone:'+3',via:'Via 2'});await app.dispatch('/api/issue-batch',{ids:['A','B'],employee:'Dương',syncSheets:true,syncTelegram:true});assert.equal(sent.length,1);assert.match(sent[0][3],/^Trả đơn:\nScan EUR -7 A Via 1\nScan USD \+3 B Via 2\n\nDanh sách ID \(bấm để sao chép\):\n<pre>A\nB<\/pre>\n\nNgày giờ: /);assert.match(sent[0][3],/Đã đồng bộ lên Google Sheets/);
 await app.dispatch('/api/item',{id:'C',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'C',employee:'Dương',syncSheets:false,syncTelegram:true});assert.match(sent[1][3],/Chưa xác nhận đồng bộ Google Sheets/);app.close();
});
test('trả đơn dài được chia tin mà vẫn ghi nhận từng tài nguyên',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[];const app=createApp({database:':memory:',secretStore:store,telegramSend:async(...x)=>sent.push(x)});await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});const ids=[];for(let i=0;i<100;i++){const id='ID-'+i;ids.push(id);await app.dispatch('/api/item',{id,type:'Scan',cost:1,via:'V'.repeat(60)})}const r=await app.dispatch('/api/issue-batch',{ids,employee:'Dương',syncSheets:false,syncTelegram:true});assert.equal(r.telegram.status,'done');assert.equal(r.telegram.count,100);assert.ok(sent.length>1);assert.ok(sent.every(x=>x[3].length<=4096));assert.equal((await app.dispatch('/api/telegram-history',{id:'ID-99'})).history[0].status,'sent');app.close();
});
test('Telegram báo trùng và chỉ gửi lại sau khi xác nhận',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},sent=[];const app=createApp({database:':memory:',secretStore:store,telegramSend:async(...x)=>sent.push(x)});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:false});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});assert.equal((await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['A']})).status,'done');const again=await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['A']});assert.equal(again.status,'conflict');assert.deepEqual(again.duplicates,['A']);assert.equal(sent.length,1);assert.equal((await app.dispatch('/api/telegram-confirm',{id:again.id})).status,'done');assert.equal(sent.length,2);app.close();
});
test('lỗi Telegram giữ trạng thái xuất và không tự gửi lại',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};let calls=0;const app=createApp({database:':memory:',secretStore:store,telegramSend:async()=>{calls++;throw Error('Mất kết nối')}});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});const result=await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false,syncTelegram:true});assert.equal(result.telegram.status,'unknown');assert.equal((await app.dispatch('/api/data')).items[0].status,'Đã xuất');assert.equal((await app.dispatch('/api/telegram-history',{id:'A'})).history[0].status,'unknown');const retry=await app.dispatch('/api/telegram-profile-send',{profileId:p.id,ids:['A']});assert.equal(retry.status,'conflict');assert.equal(calls,1);app.close();
});
test('thiếu topic không ngăn xuất kho và được báo rõ',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore:store,telegramSend:async()=>{throw Error('Không được gửi')}});await app.dispatch('/api/telegram-profiles',{action:'save',name:'Scan',type:'Scan',token:'123:fake',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});const r=await app.dispatch('/api/issue',{id:'A',employee:'Kiều',syncSheets:false,syncTelegram:true});assert.equal(r.telegram.status,'missing');assert.deepEqual(r.telegram.missing,['Scan']);assert.equal((await app.dispatch('/api/data')).items[0].status,'Đã xuất');app.close();
});
test('cấu hình Telegram được giữ sau khi mở lại, không trả token ra giao diện',async()=>{
 const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),dir=fs.mkdtempSync(path.join(os.tmpdir(),'telegram-config-')),file=path.join(dir,'db.sqlite'),store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};try{let app=createApp({database:file,secretStore:store});const p=await app.dispatch('/api/telegram-profiles',{action:'save',name:'Dương Scan',type:'Scan',token:'123:secretmarker',chatId:'-100',topics:{Dương:'3'},fields:['employee','id'],auto:true});app.close();assert.equal(fs.readFileSync(file).includes(Buffer.from('secretmarker')),false);app=createApp({database:file,secretStore:store});const result=await app.dispatch('/api/telegram-profiles');assert.equal(JSON.stringify(result).includes('secretmarker'),false);assert.deepEqual(result.profiles[0].fields,['employee','id']);await app.dispatch('/api/telegram-profiles',{action:'save',id:p.id,name:'Đổi tên',type:'Scan',chatId:'-100',topics:{Dương:'3'},fields:['id'],auto:true});app.close()}finally{fs.rmSync(dir,{recursive:true,force:true})}
});
test('thay thế tab trong một yêu cầu nguyên tử, giữ ID dạng chữ',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleReplace}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),writes=[];
 const fetcher=async(url,options)=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(!options.method)return {ok:true,json:async()=>({sheets:[{properties:{title:'Scan',sheetId:42,gridProperties:{rowCount:100,columnCount:20}}}]})};writes.push({url,body:JSON.parse(options.body)});return {ok:true,json:async()=>({})}};
 await googleReplace({credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1234567890',sheetName:'Scan',keys:['id','sale'],items:[{id:'001234567890123456',sale:3.44}]},fetcher);assert.equal(writes.length,1);assert.equal(writes[0].body.requests[0].updateCells.range.sheetId,42);assert.equal(writes[0].body.requests[0].updateCells.fields,'userEnteredValue');assert.equal(writes[0].body.requests[1].updateCells.rows[1].values[0].userEnteredValue.stringValue,'001234567890123456');
});
test('đồng bộ toàn bộ chỉ lấy tài nguyên đã xuất đúng loại và yêu cầu xác nhận tab',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},calls=[];const app=createApp({database:':memory:',secretStore:store,googleReplace:async p=>{calls.push(p);return {count:p.items.length}}});
 const p=await app.dispatch('/api/sheet-profiles',{action:'save',name:'Scan',type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});
 for(const id of ['A','B'])await app.dispatch('/api/item',{id,type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});
 await assert.rejects(app.dispatch('/api/sheet-replace',{profileId:p.id,confirmSheetName:'wrong',confirmSpreadsheetId:'1234567890'}),/xác nhận/i);assert.equal(calls.length,0);
 const r=await app.dispatch('/api/sheet-replace',{profileId:p.id,confirmSheetName:'Scan',confirmSpreadsheetId:'1234567890',expectedIds:['A']});assert.equal(r.count,1);assert.deepEqual(calls[0].items.map(x=>x.id),['A']);assert.equal(calls[0].sheetName,'Scan');app.close();
});
test('Sheet chặn ID trùng trước khi ghi và chỉ cập nhật trường được chọn sau xác nhận',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleSend}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),writes=[];
 const fetcher=async(url,options)=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(!options.method)return {ok:true,json:async()=>({values:[['ID','Nhân viên','Ghi chú'],['A','Dương','giữ nguyên']]})};writes.push({url,body:JSON.parse(options.body)});return {ok:true,json:async()=>({})}};
 const req={credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1234567890',sheetName:'Scan',keys:['id','employee'],items:[{id:'A',employee:'Kiều'}]};
 const conflict=await googleSend(req,fetcher);assert.equal(conflict.status,'conflict');assert.deepEqual(conflict.duplicates.map(x=>x.id),['A']);assert.equal(writes.length,0);
 await googleSend({...req,overwrite:true,approvedDuplicates:conflict.duplicates},fetcher);assert.equal(writes.length,1);assert.match(writes[0].url,/:batchUpdate/);assert.deepEqual(writes[0].body.data.map(x=>x.values),[[['A']],[['Kiều']]]);assert.ok(writes[0].body.data.every(x=>!x.range.includes('C2')));
});
test('chỉ ghi đè sau khi người dùng xác nhận lần gửi bị trùng',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},calls=[];const app=createApp({database:':memory:',secretStore:store,googleSend:async p=>{calls.push(p);return p.overwrite?{count:1}:{status:'conflict',duplicates:[{id:'A',rows:[2]}]}}});
 const p=await app.dispatch('/api/sheet-profiles',{action:'save',name:'Scan',type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});const pending=await app.dispatch('/api/sheets',{ids:['A'],fields:['id'],profileId:p.id});assert.equal(pending.status,'conflict');assert.equal(calls.length,1);assert.equal(calls[0].overwrite,false);const result=await app.dispatch('/api/sync-overwrite',{id:pending.id});assert.equal(result.status,'done');assert.equal(calls[1].overwrite,true);assert.deepEqual(calls[1].approvedDuplicates,[{id:'A',rows:[2]}]);await assert.rejects(app.dispatch('/api/sync-overwrite',{id:pending.id}),/không có/i);app.close();
});
test('không tự ghi đè khi một ID đã nằm trên nhiều dòng Sheet',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleSend}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});let writes=0;
 const fetcher=async(url,options)=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(!options.method)return {ok:true,json:async()=>({values:[['ID'],['A'],['A']]})};writes++;return {ok:true,json:async()=>({})}};
 await assert.rejects(googleSend({credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1234567890',sheetName:'Scan',keys:['id'],items:[{id:'A'}],overwrite:true,approvedDuplicates:[{id:'A',rows:[2]}]},fetcher),/nhiều dòng.*dòng 2, 3/);assert.equal(writes,0);
});
test('lịch sử Sheet theo tài nguyên ghi nhận gửi tự động và thủ công',async()=>{
 const store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};let fail=false;const app=createApp({database:':memory:',secretStore:store,googleSend:async x=>{if(fail)throw Error('Mất kết nối');return {count:x.items.length}}});
 const profile=await app.dispatch('/api/sheet-profiles',{action:'save',name:'Kho chung',type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],auto:true,credentials:{type:'service_account',client_email:'x',private_key:'secret'}});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương'});await app.dispatch('/api/sheets',{ids:['A'],fields:['id'],profileId:profile.id});
 fail=true;await assert.rejects(app.dispatch('/api/sheets',{ids:['A'],fields:['id'],profileId:profile.id}),/Mất kết nối/);
 const history=(await app.dispatch('/api/sheet-history',{id:'A'})).history;assert.equal(history.length,3);assert.equal(history.filter(x=>x.status==='done').length,2);assert.equal(history.filter(x=>x.status==='unknown').length,1);assert.ok(history.every(x=>x.spreadsheetId==='1234567890'&&x.sheetName==='Scan'));assert.equal(JSON.stringify(history).includes('secret'),false);app.close();
});
test('gửi thủ công dùng cấu hình đã lưu và từ chối tài nguyên sai loại',async()=>{
 const sent=[],secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};const app=createApp({database:':memory:',secretStore,googleSend:async payload=>{sent.push(payload);return {count:payload.items.length}}});
 const profile=await app.dispatch('/api/sheet-profiles',{action:'save',name:'BM nhóm',type:'BM',spreadsheetId:'1234567890',sheetName:'BM',fields:['id','employee'],credentials:{type:'service_account',client_email:'x',private_key:'test'}});
 await app.dispatch('/api/item',{id:'bm-1',type:'BM',bm_id:'manager',cost:1});await app.dispatch('/api/issue',{id:'bm-1',employee:'Dương',syncSheets:false});await app.dispatch('/api/item',{id:'scan-1',type:'Scan',cost:1});
 await assert.rejects(app.dispatch('/api/sheets',{ids:['scan-1'],fields:['id'],profileId:profile.id}),/không phù hợp/);assert.equal(sent.length,0);
 const result=await app.dispatch('/api/sheets',{ids:['bm-1'],fields:['id'],profileId:profile.id});assert.equal(result.count,1);assert.equal(sent[0].sheetName,'BM');assert.deepEqual(sent[0].keys,['id','employee']);assert.equal(sent[0].items[0].employee,'Dương');app.close();
});
test('hai lần gửi Sheet đều yêu cầu Google nối các dòng bên dưới bảng',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleSend}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),appends=[];
 const fetcher=async(url,options)=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(!options.method)return {ok:true,json:async()=>({values:[['ID','Nhân viên']]})};appends.push({url,body:JSON.parse(options.body)});return {ok:true,json:async()=>({})}};
 const req={credentials:{type:'service_account',client_email:'x@example.com',private_key},spreadsheetId:'1234567890',sheetName:'BM',keys:['id','employee']};
 await googleSend({...req,items:[{id:'A',employee:'Dương'},{id:'B',employee:'Dương'}]},fetcher);await googleSend({...req,items:[{id:'C',employee:'Kiều'}]},fetcher);
 assert.equal(appends.length,2);for(const x of appends){assert.match(decodeURIComponent(x.url),/'BM'!A1:append\?/);assert.match(x.url,/insertDataOption=INSERT_ROWS/);assert.equal(x.body.majorDimension,'ROWS')}assert.deepEqual(appends.map(x=>x.body.values),[[['A','Dương'],['B','Dương']],[['C','Kiều']]]);
});
test('nhiều cấu hình Sheet và lựa chọn gửi khi xuất',async()=>{
 const calls=[],secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};
 const app=createApp({database:':memory:',secretStore,googleSend:async x=>{calls.push(x);return {count:x.items.length}}});
 const credentials={type:'service_account',client_email:'x',private_key:'test'};
 const a=await app.dispatch('/api/sheet-profiles',{action:'save',name:'Kho A',type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials,auto:true});
 await app.dispatch('/api/sheet-profiles',{action:'save',name:'Kho B',type:'Scan',spreadsheetId:'abcdefghij',sheetName:'Scan',fields:['id','employee'],credentials,auto:true});
 assert.equal((await app.dispatch('/api/sheet-profiles')).profiles.length,2);
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});assert.equal(calls.length,0);
 await app.dispatch('/api/item',{id:'B',type:'Scan',cost:1});const r=await app.dispatch('/api/issue',{id:'B',employee:'Dương',syncSheets:true});assert.equal(r.sync.status,'done');assert.deepEqual(calls.map(x=>x.spreadsheetId),['1234567890','abcdefghij']);
 await app.dispatch('/api/sheet-profiles',{action:'delete',id:a.id});assert.equal((await app.dispatch('/api/sheet-profiles')).profiles.length,1);app.close();
});
test('chuyển cấu hình cũ sang cấu hình đặt tên khi nâng cấp',async()=>{
 const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),dir=fs.mkdtempSync(path.join(os.tmpdir(),'sheet-migrate-')),file=path.join(dir,'test.sqlite'),secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};
 try{let app=createApp({database:file,secretStore});await app.dispatch('/api/sync-config',{type:'BM',spreadsheetId:'1234567890',sheetName:'BM',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'fake'}});app.close();const {DatabaseSync}=require('node:sqlite'),db=new DatabaseSync(file);db.prepare('DELETE FROM app_migrations WHERE name=?').run('sheet-profiles-v1');db.close();app=createApp({database:file,secretStore});const profiles=(await app.dispatch('/api/sheet-profiles')).profiles;assert.equal(profiles.length,1);assert.equal(profiles[0].name,'Cấu hình BM');assert.equal(profiles[0].auto,true);assert.equal(profiles[0].spreadsheetId,'1234567890');app.close()}finally{fs.rmSync(dir,{recursive:true,force:true})}
});
test('khóa Google sai định dạng có thông báo dễ hiểu và không gửi yêu cầu',async()=>{
 const {googleCheck}=require('./sharing');let called=false;
 await assert.rejects(googleCheck({credentials:{type:'service_account',client_email:'x',private_key:'giả'},spreadsheetId:'1234567890',sheetName:'Scan'},async()=>{called=true}),/khóa riêng.*không hợp lệ/i);assert.equal(called,false);
});
test('kiểm tra kết nối đã lưu chỉ đọc thông tin tab',async()=>{
 const secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},checks=[];
 const app=createApp({database:':memory:',secretStore,googleCheck:async args=>{checks.push(args);return {tabExists:false}}});
 await app.dispatch('/api/sync-config',{type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'fake'}});
 const result=await app.dispatch('/api/sync-test',{type:'Scan'});assert.equal(result.tabExists,false);assert.equal(checks[0].sheetName,'Scan');assert.equal(checks[0].spreadsheetId,'1234567890');assert.equal(JSON.stringify(result).includes('fake'),false);app.close();
});
test('cấu hình tự đồng bộ được lưu và xuất hàng gửi đúng ảnh chụp một lần',async()=>{
 const calls=[],secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore,googleSend:async args=>{calls.push(args);return {count:args.items.length}}});
 const credentials={type:'service_account',client_email:'test@example.com',private_key:'test-only'};
 await app.dispatch('/api/sync-config',{type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id','employee'],credentials});
 const config=await app.dispatch('/api/sync-config');assert.equal(config.connected,true);assert.equal(config.configs[0].type,'Scan');assert.equal(JSON.stringify(config).includes('test-only'),false);
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/item',{id:'B',type:'Scan',cost:1});
 const result=await app.dispatch('/api/issue-batch',{ids:['A','B'],employee:'Dương'});assert.equal(result.sync.status,'done');assert.equal(calls.length,1);assert.equal(calls[0].items.length,2);assert.equal(calls[0].items[0].employee,'Dương');assert.deepEqual(calls[0].keys,['id','employee']);
 await assert.rejects(app.dispatch('/api/sync-retry',{id:result.sync.id}),/đã gửi/i);app.close();
});
test('lỗi đồng bộ không hoàn tác xuất kho và được giữ để kiểm tra',async()=>{
 const secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore,googleSend:async()=>{throw Error('Mất kết nối')}});
 await app.dispatch('/api/sync-config',{type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'x'}});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});const result=await app.dispatch('/api/issue-batch',{ids:['A'],employee:'Dương'});
 assert.equal(result.sync.status,'unknown');assert.equal((await app.dispatch('/api/data')).items[0].status,'Đã xuất');assert.equal((await app.dispatch('/api/sync-jobs')).jobs[0].status,'unknown');
 await app.dispatch('/api/sync-confirmed',{id:result.sync.id});assert.equal((await app.dispatch('/api/sync-jobs')).jobs[0].status,'confirmed');await assert.rejects(app.dispatch('/api/sync-retry',{id:result.sync.id}),/đã gửi/i);app.close();
});
test('các lần tự đồng bộ không ghi đồng thời vào Sheet',async()=>{
 const secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};let running=0,peak=0;
 const app=createApp({database:':memory:',secretStore,googleSend:async()=>{running++;peak=Math.max(peak,running);await new Promise(resolve=>setTimeout(resolve,10));running--;return {count:1}}});
 await app.dispatch('/api/sync-config',{type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'x',private_key:'x'}});
 for(const id of ['A','B'])await app.dispatch('/api/item',{id,type:'Scan',cost:1});
 await Promise.all(['A','B'].map(id=>app.dispatch('/api/issue',{id,employee:'Dương'})));assert.equal(peak,1);app.close();
});
test('cấu hình và lần gửi chưa xác nhận được giữ sau khi mở lại',async()=>{
 const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),dir=fs.mkdtempSync(path.join(os.tmpdir(),'warehouse-sync-')),file=path.join(dir,'test.sqlite');
 const secretStore={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()};
 try{let app=createApp({database:file,secretStore,googleSend:async()=>{throw Error('Mất kết nối')}});
 await app.dispatch('/api/sync-config',{type:'Scan',spreadsheetId:'1234567890',sheetName:'Scan',fields:['id'],credentials:{type:'service_account',client_email:'fake',private_key:'secret-marker-test'}});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/issue',{id:'A',employee:'Dương'});app.close();
 assert.equal(fs.readFileSync(file).includes(Buffer.from('secret-marker-test')),false);
 let calls=0;app=createApp({database:file,secretStore,googleSend:async args=>{calls++;assert.equal(args.items[0].id,'A');return {count:1}}});
 const config=await app.dispatch('/api/sync-config');assert.equal(config.connected,true);assert.equal(config.configs[0].type,'Scan');const jobs=(await app.dispatch('/api/sync-jobs')).jobs;assert.equal(jobs[0].status,'unknown');assert.deepEqual(jobs[0].ids,['A']);assert.equal(calls,0);
 const retried=await app.dispatch('/api/sync-retry',{id:jobs[0].id});assert.equal(retried.status,'done');assert.equal(calls,1);
 await app.dispatch('/api/sync-config',{type:'Scan',action:'disable'});await app.dispatch('/api/item',{id:'B',type:'Scan',cost:1});const next=await app.dispatch('/api/issue',{id:'B',employee:'Dương'});assert.equal(next.sync.status,'unconfigured');assert.equal(calls,1);app.close();
 }finally{for(const suffix of ['','-wal','-shm'])try{fs.unlinkSync(file+suffix)}catch(e){if(e.code!=='ENOENT')throw e}fs.rmdirSync(dir)}
});
test('đồng bộ gộp tiền tệ và múi giờ cho Google Sheets và Telegram',async()=>{
 const sharing=require('./sharing'), keys=['currency_timezone'];
 assert.deepEqual(sharing.sheetRows(['Tiền tệ - Múi giờ'],keys,[{currency:'USD',timezone:'-7'},{currency:'EUR'},{timezone:'+6.5'},{}]),[['USD -7'],['EUR'],['+6.5'],['']]);
 const sent=[],app=createApp({database:':memory:',telegramSend:async(...args)=>sent.push(args)});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1,currency:'USD',timezone:'-7'});await app.dispatch('/api/issue',{id:'A',employee:'Dương'});
 await app.dispatch('/api/telegram',{ids:['A'],fields:keys,token:'123:token',chatId:'-100',topics:{Dương:'1'}});
 assert.equal(sent[0][3],'Tiền tệ - Múi giờ: USD -7');app.close();
});
test('Google Sheets tạo cột theo thứ tự đã chọn và giữ tiêu đề cũ',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleSend}=require('./sharing');const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});let header=[];const calls=[];
 const fetcher=async(url,options)=>{calls.push({url,options});if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(!options.method)return {ok:true,json:async()=>({values:header.length?[header]:[]})};return {ok:true,json:async()=>({})}};
 const args={credentials:{type:'service_account',client_email:'test@example.com',private_key},spreadsheetId:'1234567890',sheetName:'Scan',keys:['employee','id','sale'],items:[{id:'A',employee:'Dương',sale:11}]};
 await googleSend(args,fetcher);assert.deepEqual(JSON.parse(calls.at(-1).options.body).values,[['Nhân viên','ID','Giá bán'],['Dương','A',11]]);
 header=['ID','Giá bán','Nhân viên'];await googleSend(args,fetcher);assert.deepEqual(JSON.parse(calls.at(-1).options.body).values,[['A',11,'Dương']]);
});
test('Google Sheets tạo tab còn thiếu trước khi ghi, không tạo lại tab có sẵn',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleSend}=require('./sharing');
 const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});let exists=false;const calls=[];
 const fetcher=async(url,options)=>{calls.push({url,options});if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:exists?[{properties:{title:'Scan'}}]:[]})};if(url.endsWith(':batchUpdate')){exists=true;return {ok:true,json:async()=>({})}};if(!options.method)return {ok:true,json:async()=>({values:[]})};return {ok:true,json:async()=>({})}};
 const req={credentials:{type:'service_account',client_email:'a@b',private_key},spreadsheetId:'1234567890',sheetName:'Scan',keys:['id'],items:[{id:'A'}],createIfMissing:true};
 await googleSend(req,fetcher);await googleSend(req,fetcher);
 assert.equal(calls.filter(c=>c.url.endsWith(':batchUpdate')).length,1);
 assert.deepEqual(JSON.parse(calls.find(c=>c.url.endsWith(':batchUpdate')).options.body).requests,[{addSheet:{properties:{title:'Scan'}}}]);
});
test('gửi Sheet theo đúng một loại tài nguyên và tab được chỉ định',async()=>{
 const calls=[],app=createApp({database:':memory:',googleSend:async args=>{calls.push(args);return {count:args.items.length}}});
 await app.dispatch('/api/item',{id:'A',type:'Scan',cost:1});await app.dispatch('/api/item',{id:'B',type:'Scan',cost:1});await app.dispatch('/api/item',{id:'C',type:'BM',cost:1,bm_id:'BM1'});
 await app.dispatch('/api/issue-batch',{ids:['A','B'],employee:'Dương'});
 const req={ids:['A','B'],fields:['id','employee'],resourceType:'Scan',sheetName:'Scan',spreadsheetId:'file1'};
 await app.dispatch('/api/sheets',req);assert.equal(calls[0].sheetName,'Scan');assert.equal(calls[0].items.length,2);assert.ok(calls[0].items.every(x=>x.employee==='Dương'));
 await assert.rejects(app.dispatch('/api/sheets',{...req,ids:['A','C']}),/loại/i);
 await assert.rejects(app.dispatch('/api/sheets',{...req,resourceType:'BM'}),/loại/i);
 assert.equal(calls.length,1);app.close();
});
test('Via IG chấp nhận ID có chữ và báo rõ dòng thiếu trường',async()=>{
 const app=createApp({database:':memory:'}),item={type:'Via IG',cost:10,link:'Nguồn',purchased:'2026-12-04'};
 await app.dispatch('/api/batch',{ids:['ten.mau_123|matkhau||mau@example.com|||'],item});
 assert.equal((await app.dispatch('/api/data')).items[0].id,'ten.mau_123');
 await app.dispatch('/api/batch',{ids:['ten.khac|matkhau||mau@example.com'],item});assert.equal((await app.dispatch('/api/data')).items.find(x=>x.id==='ten.khac').email_password,'');
 await assert.rejects(app.dispatch('/api/batch',{ids:['ten.moi|matkhau|||||'],item}),/Dòng 1.*Email/i);
 await assert.rejects(app.dispatch('/api/batch',{ids:['ten.moi|matkhau|2fa'],item}),/Dòng 1.*Email.*\|/i);
 await assert.rejects(app.dispatch('/api/batch',{ids:['ten.mau_123|matkhau||mau@example.com|||'],item}),/trùng/i);app.close();
});
test('Via cho phép bỏ trống mật khẩu email khi nhập và sửa',async()=>{
 const app=createApp({database:':memory:'}),item={type:'Via',cost:10,link:'Nguồn',purchased:'2026-12-04'};
 await app.dispatch('/api/batch',{ids:['A|matkhau||a@example.com|||cookie','B|matkhau||b@example.com|mailpass||'],item});
 let rows=(await app.dispatch('/api/data')).items;assert.equal(rows.find(x=>x.id==='A').email_password,'');assert.equal(rows.find(x=>x.id==='A').via_cookie,'cookie');
 await app.dispatch('/api/edit',{originalId:'B',item:{id:'B',type:'Via',cost:10,email_password:''}});
 rows=(await app.dispatch('/api/data')).items;assert.equal(rows.find(x=>x.id==='B').email_password,'');
 await assert.rejects(app.dispatch('/api/batch',{ids:['C|pass|||||'],item}),/dòng 1/i);app.close();
});
test('loại tài khoản Scan tùy chọn và giữ giá trị sau khi xóa lựa chọn',async()=>{
 const app=createApp({database:':memory:'}),item={type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-04'};
 await app.dispatch('/api/scan-account-type',{action:'add',name:'Loại thử'});
 await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{...item,scan_account_type:'Loại thử'}});
 await app.dispatch('/api/batch',{ids:['B|USD -7|US'],item});
 await app.dispatch('/api/scan-account-type',{action:'remove',name:'Loại thử'});
 const data=await app.dispatch('/api/data');assert.deepEqual(data.scanAccountTypes,[]);assert.equal(data.items.find(x=>x.id==='A').scan_account_type,'Loại thử');assert.equal(data.items.find(x=>x.id==='B').scan_account_type,undefined);app.close();
});
test('nhập múi giờ thập phân cho Scan và BM mà vẫn giữ định dạng cũ',async()=>{
 const app=createApp({database:':memory:'}),item={type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-04'};
 await app.dispatch('/api/batch',{ids:['A|USD +6.5|MM','B|USD +5.75|NP','C|USD -3.5|CA','D|USD +5:30|IN','E|USD +6|BD'],item});
 await app.dispatch('/api/batch',{ids:['BM1|F|USD +6.5|MM'],item:{...item,type:'BM'}});
 const rows=(await app.dispatch('/api/data')).items;
 for(const [id,zone] of [['A','+6.5'],['B','+5.75'],['C','-3.5'],['D','+5:30'],['E','+6'],['F','+6.5']])assert.equal(rows.find(x=>x.id===id).timezone,zone);
 await assert.rejects(app.dispatch('/api/batch',{ids:['G|USD +6.5|MM','H|USD +6.|MM'],item}),/dòng 2/i);
 assert.equal((await app.dispatch('/api/data')).items.length,6);app.close();
});
test('chia sẻ định dạng ngày và giờ theo Việt Nam',async()=>{
 const sharing=require('./sharing'), rows=sharing.sheetRows(['Ngày mua','Ngày giờ lấy'],['purchased','issued_at'],[{purchased:'2026-12-04',issued_at:'2026-12-04T09:20:00.000Z'}]);
 assert.deepEqual(rows,[['04/12/2026','04/12/2026 16:20']]);
 assert.equal(sharing.displayValue('purchased',''), '');
});
test('quản lý loại tài khoản BM và giữ giá trị trên tài nguyên đã lưu',async()=>{
 const app=createApp({database:':memory:'});
 await app.dispatch('/api/bm-account-type',{action:'add',name:'Doanh nghiệp'});
 const item={type:'BM',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-04',bm_account_type:'Doanh nghiệp'};
 await app.dispatch('/api/batch',{ids:['BM1|A|USD -7|US'],item});
 await app.dispatch('/api/bm-account-type',{action:'remove',name:'Doanh nghiệp'});
 let data=await app.dispatch('/api/data');assert.deepEqual(data.bmAccountTypes,[]);assert.equal(data.items[0].bm_account_type,'Doanh nghiệp');
 await app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'BM',cost:10,bm_account_type:'Cá nhân'}});
 data=await app.dispatch('/api/data');assert.equal(data.items[0].bm_account_type,'Cá nhân');app.close();
});
test('xuất cùng loại, chuyển và hoàn kho giữ toàn bộ lịch sử', async()=>{
 const app=createApp({database:':memory:'});
 for(const [id,type] of [['A','Scan'],['B','Scan'],['C','BM']]) await app.dispatch('/api/item',{id,type,cost:1,...(type==='BM'?{bm_id:'bm'}:{})});
 await assert.rejects(app.dispatch('/api/issue-batch',{ids:['A','C'],employee:'Dương'}),/loại/i);
 assert.equal((await app.dispatch('/api/data')).items.filter(x=>x.status==='Đã xuất').length,0);
 await app.dispatch('/api/issue-batch',{ids:['A','B'],employee:'Dương'});
 await assert.rejects(app.dispatch('/api/issue-batch',{ids:['A','C'],employee:'Dương'}));
 await app.dispatch('/api/transfer',{id:'A',employee:'Kiều'});
 await assert.rejects(app.dispatch('/api/transfer',{id:'A',employee:'Kiều'}));
 let item=(await app.dispatch('/api/data')).items.find(x=>x.id==='A');
 assert.equal(item.employee,'Kiều');assert.equal(item.history.at(-1).from,'Dương');assert.equal(item.issued_at,item.history.at(-1).at);
 await app.dispatch('/api/return',{id:'A'});item=(await app.dispatch('/api/data')).items.find(x=>x.id==='A');assert.equal(item.status,'Còn hàng');assert.equal(item.employee,null);
 await app.dispatch('/api/issue-batch',{ids:['A'],employee:'Hiếu'});
 await app.dispatch('/api/edit',{originalId:'A',item:{id:'A2',type:'Scan',cost:1}});
 item=(await app.dispatch('/api/data')).items.find(x=>x.id==='A2');assert.deepEqual(item.history.map(x=>x.action),['issue','transfer','return','issue']);assert.equal(item.employee,'Hiếu');app.close();
});
test('Via IG cho phép thiếu mật khẩu email và giữ ID duy nhất', async () => {
  const app=createApp({database:':memory:'});
  const item={type:'Via IG',cost:10,link:'Nguồn',purchased:'2026-12-04'};
  await app.dispatch('/api/batch',{ids:['IG1|pass||email|||','IG2|pass|2fa|email|mailpass|backup|cookie'],item});
  let rows=(await app.dispatch('/api/data')).items;
  assert.deepEqual([rows.find(x=>x.id==='IG1').email_password,rows.find(x=>x.id==='IG1').via_2fa],['','']);
  assert.equal(rows.find(x=>x.id==='IG2').via_cookie,'cookie');
  for(const line of ['IG3||2fa|email|||','IG3|pass|2fa||||','IG3|pass||email||||extra','IG1|pass||email|||']) await assert.rejects(app.dispatch('/api/batch',{ids:[line],item}));
  await assert.rejects(app.dispatch('/api/batch',{ids:['IG3|pass||mail|||','IG4|||mail|||'],item}),/dòng 2/i);
  await app.dispatch('/api/edit',{originalId:'IG1',item:{id:'IG1',type:'Via IG',cost:10,via_password:'updated',email:'email',email_password:''}});
  await assert.rejects(app.dispatch('/api/edit',{originalId:'IG1',item:{id:'IG1',type:'Via IG',cost:10,via_password:''}}),/mật khẩu/i);
  rows=(await app.dispatch('/api/data')).items;assert.equal(rows.length,2);assert.equal(rows.find(x=>x.id==='IG1').via_password,'updated');app.close();
});
test('Via nhập bảy trường, kiểm tra bắt buộc và giữ dữ liệu khi sửa', async () => {
  const app=createApp({database:':memory:'});
  const item={type:'Via',cost:100,link:'Nguồn',purchased:'2026-12-02'};
  await app.dispatch('/api/batch',{ids:['V1|pass1||mail1|mailpass1||','V2|pass2|2fa|mail2|mailpass2|backup|cookie'],item});
  let rows=(await app.dispatch('/api/data')).items;
  const a=rows.find(x=>x.id==='V1'), b=rows.find(x=>x.id==='V2');
  assert.deepEqual([a.via_password,a.via_2fa,a.email,a.email_password,a.email_backup,a.via_cookie],['pass1','','mail1','mailpass1','','']);
  assert.equal(b.via_cookie,'cookie');
  for(const line of ['V3||x|email|pw||','V3|pass|x||pw||','V3|pass|x|email|pw|||extra','V1|pass||email|pw||']) await assert.rejects(app.dispatch('/api/batch',{ids:[line],item}));
  await assert.rejects(app.dispatch('/api/batch',{ids:['V3|pass||mail|pw||','V4||2fa|mail|pw||'],item}),/dòng 2/i);
  assert.equal((await app.dispatch('/api/data')).items.length,2);
  await app.dispatch('/api/edit',{originalId:'V1',item:{id:'V1',type:'Via',cost:100,via_password:'new',email:'mail1',email_password:'mailpass1'}});
  rows=(await app.dispatch('/api/data')).items;assert.equal(rows.find(x=>x.id==='V1').via_password,'new');
  await assert.rejects(app.dispatch('/api/edit',{originalId:'V1',item:{id:'V1',type:'Via',cost:100,via_password:''}}),/mật khẩu/i);
  app.close();
});
function validBatch(ids,item){return {ids:ids.map(line=>line.includes('|')?line:`${line}|${item.currency||'USD'} ${item.timezone||'+0'}|${item.country||'US'}`),item:{limit:'$50',via:'Via thử',link:'Nguồn thử',purchased:'2026-12-02',...item}}}

test('Page nhập BM giữ Page và ID Page, chọn loại Page thay Limit', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/page-type',{action:'add',name:'Loại thử'});
  const item={type:'Page',cost:100,page_type:'Loại thử',via:'Via',link:'Nguồn',purchased:'2026-12-02'};
  await app.dispatch('/api/batch',{ids:['BM1|P1','BM1|P2'],item});
  let rows=(await app.dispatch('/api/data')).items; assert.deepEqual(rows.map(x=>[x.id,x.bm_id,x.page_type]).sort(),[['P1','BM1','Loại thử'],['P2','BM1','Loại thử']]);
  await assert.rejects(app.dispatch('/api/batch',{ids:['BM2|P1'],item}),/trùng/i);
  await assert.rejects(app.dispatch('/api/batch',{ids:['BM2|P3'],item:{...item,page_type:''}}),/Loại Page/i);
  await assert.rejects(app.dispatch('/api/batch',{ids:['BM2|'],item}),/dòng 1/i);
  await assert.rejects(app.dispatch('/api/batch',{ids:['BM2|P3|USD +3|US'],item}),/dòng 1/i);
  await app.dispatch('/api/edit',{originalId:'P1',item:{id:'P1',type:'Page',cost:100,bm_id:'BM2',page_type:'Loại thử'}});
  await app.dispatch('/api/page-type',{action:'remove',name:'Loại thử'});
  const data=await app.dispatch('/api/data'); assert.deepEqual(data.pageTypes,[]); assert.equal(data.items.find(x=>x.id==='P1').bm_id,'BM2'); assert.equal(data.items.find(x=>x.id==='P1').page_type,'Loại thử');
  assert.deepEqual(require('./sharing').sheetRows(['ID BM giữ Page','ID','Loại Page'],['page_bm_id','id','page_type'],[data.items.find(x=>x.id==='P1')]),[['BM2','P1','Loại thử']]);
  app.close();
});

test('BM nhập ID BM có thể trùng nhưng ID tài nguyên phải độc nhất', async () => {
  const app=createApp({database:':memory:'}); const item=validBatch([],{type:'BM',cost:100}).item;
  await app.dispatch('/api/batch',{ids:['BM1|A|USD -7|US','BM1|B|PEN +3|PE'],item});
  let data=await app.dispatch('/api/data'); assert.deepEqual(data.items.map(x=>[x.id,x.bm_id]).sort(),[['A','BM1'],['B','BM1']]);
  await assert.rejects(app.dispatch('/api/batch',{ids:['BM2|A|USD -7|US'],item}),/trùng/i);
  await assert.rejects(app.dispatch('/api/batch',validBatch(['A'],{type:'Scan',cost:100})),/trùng/i);
  await assert.rejects(app.dispatch('/api/batch',{ids:['C|USD -7|US'],item}),/dòng 1/i);
  await assert.rejects(app.dispatch('/api/batch',{ids:['|C|USD -7|US'],item}),/dòng 1/i);
  await app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'BM',cost:100,bm_id:'BM2'}});
  data=await app.dispatch('/api/data'); assert.equal(data.items.find(x=>x.id==='A').bm_id,'BM2');
  assert.deepEqual(require('./sharing').sheetRows(['ID BM','ID'],['bm_id','id'],[data.items.find(x=>x.id==='A')]),[['BM2','A']]);
  await assert.rejects(app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'BM',cost:100,bm_id:'  '}}),/ID BM/i);
  assert.equal((await app.dispatch('/api/data')).items.length,2); app.close();
});

test('chỉ nhập lô khi tất cả thông tin bắt buộc và từng dòng đều đầy đủ', async () => {
  const app=createApp({database:':memory:'});
  const complete={type:'Scan',cost:100,limit:'$50',via:'Via 01',link:'Nguồn 01',purchased:'2026-12-02'};
  for(const key of ['type','cost','limit','via','link','purchased']) {
    await assert.rejects(app.dispatch('/api/batch',{ids:['A|PEN -7|PE'],item:{...complete,[key]:'  '}}));
  }
  await assert.rejects(app.dispatch('/api/batch',{ids:['A|PEN -7|PE','B'],item:complete}),/dòng 2/i);
  await assert.rejects(app.dispatch('/api/batch',{ids:['A|PEN -7|PE'],item:{...complete,purchased:'2026-02-30'}}),/ngày mua/i);
  assert.equal((await app.dispatch('/api/data')).items.length,0);
  await app.dispatch('/api/batch',{ids:['A|PEN -7|PE','B|USD +3|US'],item:complete});
  assert.equal((await app.dispatch('/api/data')).items.length,2); app.close();
});

test('xóa một nhóm chính xác và từ chối nếu danh sách xác nhận đã thay đổi', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch(['A','B'],{type:'Scan',cost:10}));
  await app.dispatch('/api/batch',validBatch(['C'],{type:'Scan',cost:10}));
  let data=await app.dispatch('/api/data'); const key='batch:'+data.items.find(x=>x.id==='A').batch_id;
  await assert.rejects(app.dispatch('/api/delete-group',{key,ids:['A']}),/thay đổi/i);
  assert.equal((await app.dispatch('/api/data')).items.length,3);
  await app.dispatch('/api/delete-group',{key,ids:['A','B']});
  data=await app.dispatch('/api/data'); assert.deepEqual(data.items.map(x=>x.id),['C']); app.close();
});

test('xóa đúng một tài nguyên và báo lỗi nếu ID không tồn tại', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch(['A','B'],{type:'Scan',cost:10}));
  await app.dispatch('/api/delete',{id:'A'});
  const data=await app.dispatch('/api/data'); assert.deepEqual(data.items.map(x=>x.id),['B']);
  await assert.rejects(app.dispatch('/api/delete',{id:'A'}),/không tìm thấy/i);
  assert.equal((await app.dispatch('/api/data')).items[0].id,'B'); app.close();
});

test('sửa thủ công thông tin từng tài nguyên và giữ thời gian nhóm', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch(['A|PEN -7|PE'],{type:'Scan',cost:100,limit:'$50'}));
  const before=(await app.dispatch('/api/data')).items[0];
  await app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'Scan',cost:200,currency:'USD',timezone:'+3',country:'US',limit:'$250'}});
  const after=(await app.dispatch('/api/data')).items[0];
  assert.deepEqual([after.currency,after.timezone,after.country,after.limit,after.sale],['USD','+3','US','$250',220]);
  assert.equal(after.batch_id,before.batch_id); assert.equal(after.created_at,before.created_at);
  app.close();
});

test('lưu thời gian thêm theo lô và giữ nguyên khi sửa', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch(['A','B'],{type:'Scan',cost:100}));
  let items=(await app.dispatch('/api/data')).items;
  const created=items[0].created_at, batchId=items[0].batch_id; assert.ok(Number.isFinite(Date.parse(created))); assert.equal(items[1].created_at,created); assert.ok(batchId); assert.equal(items[1].batch_id,batchId);
  await app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'Scan',cost:200}});
  items=(await app.dispatch('/api/data')).items; assert.equal(items.find(x=>x.id==='A').created_at,created); assert.equal(items.find(x=>x.id==='A').batch_id,batchId);
  await app.dispatch('/api/item',{id:'C',type:'Scan',cost:10}); const c=(await app.dispatch('/api/data')).items.find(x=>x.id==='C'); assert.ok(c.created_at); assert.notEqual(c.batch_id,batchId);
  app.close();
});

test('sửa hàng giữ các trường không còn hiển thị', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch(['A|PEN -7|PE'],{type:'Scan',cost:100,account_status:'Đang hoạt động'}));
  await app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'Scan',cost:200}});
  const item=(await app.dispatch('/api/data')).items[0];
  assert.deepEqual([item.currency,item.timezone,item.country,item.account_status],['PEN','-7','PE','Đang hoạt động']);
  assert.equal(item.cost,200); app.close();
});

test('quản lý loại tài khoản, giữ loại trên hàng cũ khi xóa khỏi danh sách', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/type',{action:'add',name:' Scan '});
  await app.dispatch('/api/batch',validBatch(['A'],{type:'Scan',cost:10}));
  await app.dispatch('/api/type',{action:'add',name:'BM'});
  await app.dispatch('/api/type',{action:'remove',name:'Scan'});
  let data=await app.dispatch('/api/data'); assert.deepEqual(data.types,['BM']); assert.equal(data.items[0].type,'Scan');
  await app.dispatch('/api/type',{action:'add',name:'Scan'}); data=await app.dispatch('/api/data'); assert.ok(data.types.includes('Scan'));
  await assert.rejects(app.dispatch('/api/type',{action:'add',name:'   '}),/loại/i);
  app.close();
});

test('Sheet hỗ trợ tiêu đề loại tài khoản mới và tên cũ', () => {
  const {sheetRows}=require('./sharing');
  for(const label of ['Loại sản phẩm','Loại tài khoản']) assert.deepEqual(sheetRows(['ID',label],['id','type'],[{id:'A',type:'Scan'}]),[['A','Scan']]);
});

test('khôi phục loại cũ khi nâng cấp và không tự thêm lại loại đã xóa', async () => {
  const fs=require('node:fs'), os=require('node:os'), path=require('node:path');
  const {DatabaseSync}=require('node:sqlite');
  const dir=fs.mkdtempSync(path.join(os.tmpdir(),'inventory-types-')), file=path.join(dir,'test.sqlite');
  try {
    const db=new DatabaseSync(file);
    db.exec("CREATE TABLE items (id TEXT PRIMARY KEY, data TEXT NOT NULL, status TEXT NOT NULL DEFAULT 'Còn hàng', employee TEXT, issued_at TEXT)");
    db.prepare('INSERT INTO items(id,data) VALUES (?,?)').run('A',JSON.stringify({id:'A',type:'Scan',cost:1})); db.close();
    let app=createApp({database:file}); assert.deepEqual((await app.dispatch('/api/data')).types,['Scan']);
    await app.dispatch('/api/type',{action:'remove',name:'Scan'}); app.close();
    app=createApp({database:file}); const data=await app.dispatch('/api/data'); assert.deepEqual(data.types,[]); assert.equal(data.items[0].type,'Scan');
    await app.dispatch('/api/delete-group',{key:'unknown',ids:['A']}); assert.equal((await app.dispatch('/api/data')).items.length,0); app.close();
  } finally { for(const suffix of ['','-wal','-shm']) {try{fs.unlinkSync(file+suffix)}catch(e){if(e.code!=='ENOENT')throw e}} fs.rmdirSync(dir); }
});

test('nhập từng ID kèm tiền tệ, múi giờ, quốc gia và limit chung', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch(['6324540434290055|PEN -7|PE','002|USD +3|US','003'],{type:'Scan',cost:100,limit:'50',currency:'VND',timezone:'+7',country:'VN'}));
  const {items}=await app.dispatch('/api/data'); const a=items.find(x=>x.id==='6324540434290055');
  assert.deepEqual([a.currency,a.timezone,a.country,a.limit],['PEN','-7','PE','50']);
  const plain=items.find(x=>x.id==='003'); assert.deepEqual([plain.currency,plain.timezone,plain.country,plain.limit],['VND','+7','VN','50']);
  await assert.rejects(app.dispatch('/api/batch',validBatch(['004|PEN|PE'],{type:'Scan',cost:1})),/dòng 1/i);
  await assert.rejects(app.dispatch('/api/batch',validBatch(['005|USD -7|US','005|PEN -7|PE'],{type:'Scan',cost:1})),/005/);
  assert.equal((await app.dispatch('/api/data')).items.length,3); app.close();
});

test('nhập nhiều ID với thông tin chung, từ chối trùng và không lưu dở dang', async () => {
  const app=createApp({database:':memory:'});
  await app.dispatch('/api/batch',validBatch([' 001 ','002'],{type:'Scan',cost:100,country:'VN'}));
  let {items}=await app.dispatch('/api/data');
  assert.deepEqual(items.map(x=>x.id).sort(),['001','002']);
  assert.ok(items.every(x=>x.sale===110 && x.country==='VN'));
  await assert.rejects(app.dispatch('/api/batch',validBatch(['003','001'],{type:'Scan',cost:1})),/001/);
  await assert.rejects(app.dispatch('/api/batch',validBatch(['004',' 004 '],{type:'Scan',cost:1})),/004/);
  ({items}=await app.dispatch('/api/data')); assert.equal(items.length,2);
  app.close();
});

test('nhập, sửa, xuất và giữ lịch sử nhân viên', async () => {
  const app = createApp({ database: ':memory:' });
  const call = (route, body) => app.dispatch(route, body);
  await call('/api/item', { id:'A', type:'Scan', cost:100 });
  await assert.rejects(call('/api/item', { id:'A', type:'Scan', cost:100 }), /ID đã tồn tại/);
  await call('/api/edit', { originalId:'A', item:{id:'B', type:'Scan', cost:200, note:'đã sửa'} });
  await call('/api/issue', {id:'B', employee:'Dương'});
  await assert.rejects(call('/api/issue', {id:'B', employee:'Dương'}), /đã xuất/);
  await call('/api/employee', {action:'disable', name:'Dương'});
  const {items, employees} = await call('/api/data');
  assert.equal(items[0].sale, 220); assert.equal(items[0].note, 'đã sửa');
  assert.equal(items[0].employee, 'Dương'); assert.equal(items[0].status, 'Đã xuất');
  assert.equal(employees.find(x=>x.name==='Dương').active, 0);
  app.close();
});

test('Telegram phân loại theo nhân viên, chỉ gửi trường được chọn', async () => {
  const sent=[]; const app=createApp({database:':memory:', telegramSend:async (...args)=>sent.push(args)});
  for (const [id, employee] of [['A','Dương'], ['B','Kiều']]) { await app.dispatch('/api/item',{id,type:'Scan',cost:100}); await app.dispatch('/api/issue',{id,employee}); }
  await app.dispatch('/api/telegram',{ids:['A','B'],fields:['id','sale'], token:'123:token', chatId:'-100', topics:{'Dương':'1','Kiều':'2'}});
  assert.equal(sent.length,2); assert.equal(sent[0][2],'1'); assert.match(sent[0][3],/A/); assert.doesNotMatch(sent[0][3],/Giá gốc/);
  app.close();
});

test('Sheets giữ thứ tự tiêu đề, để trống các trường không chọn', async () => {
  const { sheetRows } = require('./sharing');
  assert.deepEqual(sheetRows(['ID','Giá gốc','Giá bán'], ['id','sale'], [{id:'A',cost:100,sale:110}]), [['A','',110]]);
  assert.throws(()=>sheetRows(['ID'], ['sale'], [{id:'A',sale:110}]), /tiêu đề/i);
});

test('Sheets tạo tiêu đề và gửi RAW; lần sau khớp theo tiêu đề có sẵn', async () => {
  const {generateKeyPairSync}=require('node:crypto');
  const {googleSend}=require('./sharing');
  const private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});
  const calls=[]; let header=[];
  const mock=async (url, options)=>{calls.push({url,options});if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'test'})};if(!options.method)return {ok:true,json:async()=>({values:header.length?[header]:[]})};return {ok:true,json:async()=>({updates:{}})};};
  const params={credentials:{type:'service_account',client_email:'x@example.com',private_key},spreadsheetId:'1234567890',sheetName:'Sheet1',keys:['id','sale'],items:[{id:'=A',sale:110}]};
  await googleSend(params,mock); const first=JSON.parse(calls.at(-1).options.body).values;
  assert.deepEqual(first,[['ID','Giá bán'],['=A',110]]); assert.match(calls.at(-1).url,/valueInputOption=RAW/);
  header=['ID','Giá gốc','Giá bán']; await googleSend(params,mock);
  assert.deepEqual(JSON.parse(calls.at(-1).options.body).values,[['=A','',110]]);
});

test('Telegram kiểm tra thiếu topic trước khi gửi và báo số dòng đã gửi nếu lỗi', async () => {
  let calls=0; const app=createApp({database:':memory:',telegramSend:async ()=>{if(++calls===2)throw Error('lỗi giả lập')}});
  for(const id of ['A','B']){await app.dispatch('/api/item',{id,type:'Scan',cost:1});await app.dispatch('/api/issue',{id,employee:'Dương'})}
  const req={ids:['A','B'],fields:['id'],token:'123:token',chatId:'-100',topics:{}};
  await assert.rejects(app.dispatch('/api/telegram',req),/topic/);assert.equal(calls,0);
  req.topics={'Dương':'1'};await assert.rejects(app.dispatch('/api/telegram',req),/Đã gửi 1\/2/);app.close();
});
test('gửi Sheet thủ công phân biệt thiếu cấu hình và chưa chọn dòng',()=>{
 const fs=require('node:fs'),vm=require('node:vm'),source=fs.readFileSync(require('node:path').join(__dirname,'index.html'),'utf8'),line=source.match(/^\$\('#sendSheets'\)\.onclick=.*$/m);assert.ok(line);
 const elements={'#sendSheets':{},'#sheetProfile':{value:'cfg'},'#sheetStatus':{textContent:''}},ctx=vm.createContext({$:key=>elements[key],sheetProfiles:[{id:'cfg',type:'Scan',name:'Scan'}],selected:new Set(),data:{items:[]},confirm:()=>{throw Error('Không được gửi khi chưa chọn')},share:()=>{throw Error('Không được gửi khi chưa chọn')}});
 vm.runInContext(line[0],ctx);elements['#sendSheets'].onclick();assert.match(elements['#sheetStatus'].textContent,/chưa chọn dòng/i);elements['#sheetProfile'].value='';elements['#sendSheets'].onclick();assert.match(elements['#sheetStatus'].textContent,/cấu hình Google Sheets/i);
});
test('nhập hàng bỏ qua cấu hình đồng bộ cũ và vẫn sao lưu vào hai tệp Backup', async t => {
 const fs=require('node:fs'), os=require('node:os'), path=require('node:path'), {DatabaseSync}=require('node:sqlite');
 const dir=fs.mkdtempSync(path.join(os.tmpdir(),'warehouse-import-'));
 t.after(()=>fs.rmSync(dir,{recursive:true,force:true}));
 const database=path.join(dir,'data.sqlite'), secretStore={seal:x=>x,open:x=>x};
 const credentials={type:'service_account',client_email:'fixture',private_key:'fake'};
 const options={database,secretStore}, sends=[], backups=[];
 let app=createApp(options);
 const profile=await app.dispatch('/api/sheet-profiles',{action:'save',name:'Kho Scan',type:'Scan',spreadsheetId:'abcdefghij',sheetName:'Scan',fields:['id'],auto:true,credentials});
 app.close();
 const db=new DatabaseSync(database);
 db.exec('CREATE TABLE IF NOT EXISTS import_sync_configs (type TEXT PRIMARY KEY, profile_id TEXT NOT NULL)');
 db.prepare('INSERT OR REPLACE INTO import_sync_configs VALUES(?,?)').run('Scan',profile.id);
 const stmt=db.prepare("INSERT INTO sync_jobs(id,type,sheet_name,payload,status,created_at) VALUES(?,'Scan','Scan',?,?,'2026-12-01')");
 const payload=JSON.stringify({spreadsheetId:'abcdefghij',sheetName:'Scan',keys:['id'],items:[{id:'OLD'}],credentials});
 stmt.run('import-pending',payload,'queued');
 stmt.run('import-unknown',payload,'unknown');
 db.prepare("INSERT INTO import_sync_jobs VALUES ('import-pending'),('import-unknown')").run();
 db.close();
 app=createApp({...options,googleSend:async data=>{sends.push(data);return {count:1}},backupSend:async data=>backups.push(data)});
 try {
  await app.dispatch('/api/backup-config',{action:'save',targets:[{spreadsheetId:'0123456789'},{spreadsheetId:'9876543210'}],credentials});
  const result=await app.dispatch('/api/batch',{ids:['123|USD -7|US'],item:{type:'Scan',cost:1,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});
  await app.waitBackups();
  assert.equal(result.count,1);
  assert.equal(result.importSync,undefined);
  assert.deepEqual(sends,[]);
  assert.deepEqual(backups.map(x=>x.spreadsheetId),['0123456789','9876543210']);
  assert.equal((await app.dispatch('/api/data')).items[0].id,'123');
  const {jobs}=await app.dispatch('/api/sync-jobs');
  assert.equal(jobs.find(job=>job.id==='import-pending').status,'cancelled');
  assert.equal(jobs.find(job=>job.id==='import-unknown').status,'unknown');
  await assert.rejects(app.dispatch('/api/sync-retry',{id:'import-unknown'}),/đồng bộ khi nhập/i);
 } finally {app.close()}
});
