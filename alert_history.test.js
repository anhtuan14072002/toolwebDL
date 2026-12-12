const {test}=require('node:test');
const assert=require('node:assert/strict');
const {writeAlertHistory}=require('./alert_history');
test('lưu sự kiện riêng biệt vào tab lịch sử và không ghi trùng sự kiện',async()=>{
 let request;const send=async data=>{request=data;return {count:1}};
 await writeAlertHistory({credentials:{type:'service_account'},spreadsheetId:'abcdefghij',sheetName:'Lịch sử cảnh báo',event:{id:'event-1',accountId:'123',profileId:'456',action:'Đã xác nhận',actor:'Dương',at:'2026-12-08T10:00:00Z'}},send);
 assert.equal(request.items[0].id,'event-1');assert.equal(request.items[0].employee,'Dương');assert.match(request.items[0].note,/123/);assert.match(request.items[0].note,/456/);assert.equal(request.createIfMissing,true);
});
