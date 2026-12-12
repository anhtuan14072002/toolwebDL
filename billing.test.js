const {test}=require('node:test');
const assert=require('node:assert/strict');
const {calculateBill,monthOf}=require('./billing');
test('máy chủ công bố phiên bản để giao diện phát hiện chương trình cũ',async()=>{const {createApp}=require('./server'),app=createApp({database:':memory:'});assert.equal((await app.dispatch('/api/app-version')).version,'checklive-v1');app.close()});
test('ghi chú từng khoản phát sinh xuất hiện cạnh rủi ro theo đúng ngày',()=>{
 const {dailyBill}=require('./billing'),expenses=[{name:'Google',cents:8400,date:'2026-12-07'},{name:'TRX',cents:15000,date:'2026-12-07'},{name:'Khác',cents:100,date:'2026-12-08'}],days=dailyBill('12.2026',[],expenses);
 assert.deepEqual(days[6].expenses.map(x=>x.name),['Google','TRX']);assert.equal(days[7].expenses[0].name,'Khác');assert.equal(days[5].expenses.length,0);
});
test('Google Sheets xuất ba cột ghi chú cạnh phần rủi ro và giữ nội dung thuần',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleBilling}=require('./sharing'),private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});let request;
 const fetcher=async(url,options={})=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:[{properties:{title:'12.2026',sheetId:1,gridProperties:{rowCount:1000,columnCount:26}}}]})};if(!options.method)return {ok:true,json:async()=>({values:[['QUẢN LÝ HÀNG HÓA — TÍNH TIỀN 12.2026']]})};request=JSON.parse(options.body);return {ok:true,json:async()=>({})}};
 const expenses=[{name:'Google',cents:8400,date:'2026-12-07'},{name:'TRX',cents:15000,date:'2026-12-07'}],bill={...calculateBill([],expenses),history:[]};await googleBilling({credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1111111111',month:'12.2026',bill},fetcher);const rows=request.requests.find(x=>x.updateCells?.rows).updateCells.rows,day=rows.find(x=>x.values?.[0]?.userEnteredValue?.stringValue==='07/12/2026');for(const i of [26,28,30])assert.equal(day.values[i].userEnteredValue.stringValue,'Google: $84.00\nTRX: $150.00');assert.equal(rows[2].values[26].userEnteredValue.stringValue,'Ghi chú');assert.equal(rows[1].values[4].userEnteredValue.stringValue,'');
});
test('trạng thái đồng bộ được làm mới mà không tải lại biểu mẫu đang nhập',async()=>{
 const fs=require('node:fs'),vm=require('node:vm'),source=fs.readFileSync(require('node:path').join(__dirname,'index.html'),'utf8'),match=source.match(/^async function refreshBillingStatus\(\).*$/m);assert.ok(match);
 const fields={'#billMonth':{value:'12.2026'},'#billSyncStatus':{textContent:''}},ctx=vm.createContext({activeView:'billing',$:selector=>fields[selector],post:async()=>({sync:{status:'error',error:'Không có quyền'}})});await vm.runInContext(match[0]+';refreshBillingStatus()',ctx);assert.match(fields['#billSyncStatus'].textContent,/Không có quyền/);
});
test('chi tiết theo ngày và từng loại khớp tổng tháng, kể cả khoản cũ chưa có ngày',()=>{
 const {dailyBill}=require('./billing'),entries=[{id:'1',type:'Scan',employee:'Kiều',cents:17000,issuedAt:'2026-12-06T17:10:00Z'},{id:'2',type:'BM',employee:'Lương',cents:100,issuedAt:'2026-12-07T02:00:00Z'},{id:'3',type:'Via',employee:'Dương',cents:500,issuedAt:'2026-12-08T02:00:00Z',returned:1}],expenses=[{name:'Phí',cents:100,date:'2026-12-08'},{name:'Cũ',cents:100,date:null}],bill=calculateBill(entries,expenses),daily=dailyBill('12.2026',entries,expenses);
 assert.equal(daily.length,32);assert.equal(daily[6].day,'07/12/2026');assert.equal(daily[6].employees.find(x=>x.name==='Kiều').Scan,17000);assert.equal(daily[7].employees.find(x=>x.name==='Dương').Via,0);assert.equal(daily.at(-1).day,'Chưa có ngày');for(const e of bill.employees)assert.equal(daily.reduce((n,d)=>n+d.employees.find(x=>x.name===e.name).total,0),e.total);
});
test('tổng hợp tài nguyên, chia tiền Lương và phát sinh chính xác đến cent',()=>{
 const bill=calculateBill([{id:'A',type:'Scan',employee:'Dương',cents:3000},{id:'B',type:'Via',employee:'Lương',cents:1000}],[{id:'e',name:'Phí',cents:500}]);
 assert.equal(bill.totalRisk,1500);assert.equal(bill.employees.find(x=>x.name==='Dương').total,3500);assert.equal(bill.employees.find(x=>x.name==='Kiều').total,500);assert.equal(bill.employees.find(x=>x.name==='Hiếu').total,500);assert.equal(bill.employees.some(x=>x.name==='Lương'),false);
});
test('chia phần cent lẻ theo thứ tự Dương, Kiều, Hiếu, không làm thất thoát',()=>{
 const b=calculateBill([],[{name:'Phí',cents:1000}]);assert.deepEqual(b.employees.map(x=>x.risk),[334,333,333]);
});
test('tháng được xác định theo giờ Việt Nam',()=>{assert.equal(monthOf('2026-12-31T17:00:00.000Z'),'01.2027')});
test('ghi nhận cấp, chuyển, hoàn và giữ nguyên giá tại thời điểm cấp',async()=>{
 const {createApp}=require('./server'),app=createApp({database:':memory:'});
 await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});
 await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});const month=monthOf(new Date().toISOString());let bill=await app.dispatch('/api/billing',{month});assert.equal(bill.entries[0].cents,1100);
 await app.dispatch('/api/transfer',{id:'A',employee:'Kiều'});bill=await app.dispatch('/api/billing',{month});assert.equal(bill.employees.find(x=>x.name==='Kiều').total,1100);assert.equal(bill.employees.find(x=>x.name==='Dương').total,0);
 await app.dispatch('/api/return',{id:'A'});bill=await app.dispatch('/api/billing',{month});assert.equal(bill.employees.find(x=>x.name==='Kiều').total,0);assert.deepEqual(bill.history.map(x=>x.action),['issue','transfer','return']);app.close();
});
test('không ghi đè lên tab tháng có nội dung không do ứng dụng tạo',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleBilling}=require('./sharing'),private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'});let writes=0;
 const fetcher=async(url,options={})=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:[{properties:{title:'12.2026',sheetId:4}}]})};if(!options.method)return {ok:true,json:async()=>({values:[['Dữ liệu khác']]})};writes++;return {ok:true,json:async()=>({})}};
 await assert.rejects(googleBilling({credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1111111111',month:'12.2026',bill:calculateBill([],[])},fetcher),/tab/i);assert.equal(writes,0);
});
test('tự cập nhật tháng khi cấp, chuyển, hoàn và thay đổi khoản phát sinh',async()=>{
 const {createApp}=require('./server'),calls=[],store={seal:x=>Buffer.from(x).toString('base64'),open:x=>Buffer.from(x,'base64').toString()},app=createApp({database:':memory:',secretStore:store,googleBilling:async x=>calls.push(x)}),month=monthOf(new Date().toISOString());
 await app.dispatch('/api/billing-config',{action:'save',spreadsheetId:'1111111111',credentials:{type:'service_account',client_email:'x',private_key:'fake'}});await app.waitBilling();
 await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});await app.dispatch('/api/issue',{id:'A',employee:'Lương',syncSheets:false});await app.waitBilling();assert.equal(calls.at(-1).bill.totalRisk,1100);
 await app.dispatch('/api/transfer',{id:'A',employee:'Dương'});await app.waitBilling();assert.equal(calls.at(-1).bill.employees.find(x=>x.name==='Dương').total,1100);
 await app.dispatch('/api/return',{id:'A'});await app.waitBilling();assert.equal(calls.at(-1).bill.employees.find(x=>x.name==='Dương').total,0);
 const x=await app.dispatch('/api/billing-expense',{month,name:'Phí',cents:1000});await app.waitBilling();assert.equal(calls.at(-1).bill.totalRisk,1000);await app.dispatch('/api/billing-expense',{month,action:'delete',id:x.id});await app.waitBilling();assert.equal(calls.at(-1).bill.totalRisk,0);app.close();
});
test('tạo tab mới có dấu nhận diện rồi ghi báo cáo tháng',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleBilling}=require('./sharing'),private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),requests=[];
 const fetcher=async(url,options={})=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:[]})};const body=JSON.parse(options.body);requests.push(body);if(body.requests[0].addSheet)return {ok:true,json:async()=>({replies:[{addSheet:{properties:{sheetId:body.requests[0].addSheet.properties.sheetId}}}]})};return {ok:true,json:async()=>({})}};
 await googleBilling({credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1111111111',month:'12.2026',bill:{...calculateBill([],[]),history:[]}},fetcher);assert.equal(requests.length,2);assert.equal(requests[0].requests[1].updateCells.rows[0].values[0].userEnteredValue.stringValue,'QUẢN LÝ HÀNG HÓA — TÍNH TIỀN 12.2026');assert.ok(requests[1].requests.some(x=>x.updateCells?.rows));
});
test('bảng Google ghi số tiền theo ngày, loại và nhân viên',async()=>{
 const {generateKeyPairSync}=require('node:crypto'),{googleBilling}=require('./sharing'),private_key=generateKeyPairSync('rsa',{modulusLength:2048}).privateKey.export({type:'pkcs8',format:'pem'}),requests=[];
 const fetcher=async(url,options={})=>{if(url.includes('oauth2'))return {ok:true,json:async()=>({access_token:'fake'})};if(url.includes('?fields=sheets'))return {ok:true,json:async()=>({sheets:[{properties:{title:'12.2026',sheetId:1,gridProperties:{rowCount:1000,columnCount:26}}}]})};if(!options.method)return {ok:true,json:async()=>({values:[['QUẢN LÝ HÀNG HÓA — TÍNH TIỀN 12.2026']]})};requests.push(JSON.parse(options.body));return {ok:true,json:async()=>({})}};
 const entries=[{id:'A',type:'Scan',employee:'Kiều',cents:17000,issuedAt:'2026-12-07T03:00:00Z'}],bill={...calculateBill(entries,[]),history:[]};await googleBilling({credentials:{type:'service_account',client_email:'x',private_key},spreadsheetId:'1111111111',month:'12.2026',bill},fetcher);const update=requests[0].requests.find(x=>x.updateCells?.rows).updateCells.rows,day=update.find(x=>x.values?.[0]?.userEnteredValue?.stringValue==='07/12/2026');assert.equal(day.values[6].userEnteredValue.numberValue,170);assert.equal(update[1].values[5].userEnteredValue.stringValue,'Scan');
});
test('thay đổi giá sau khi cấp không làm đổi tiền đã tính',async()=>{
 const {createApp}=require('./server'),app=createApp({database:':memory:'}),month=monthOf(new Date().toISOString());await app.dispatch('/api/batch',{ids:['A|USD -7|US'],item:{type:'Scan',cost:10,limit:'$50',via:'Via',link:'Nguồn',purchased:'2026-12-01'}});await app.dispatch('/api/issue',{id:'A',employee:'Dương',syncSheets:false});await app.dispatch('/api/edit',{originalId:'A',item:{id:'A',type:'Scan',cost:20}});const b=await app.dispatch('/api/billing',{month});assert.equal(b.entries[0].cents,1100);assert.equal(b.employees.find(x=>x.name==='Dương').total,1100);app.close();
});
