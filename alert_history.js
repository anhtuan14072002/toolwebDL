const {googleSend}=require('./sharing');

// Each event has its own stable ID; googleSend reports conflicts instead of
// appending a second copy when a previous delivery may already have succeeded.
async function writeAlertHistory({credentials,spreadsheetId,sheetName,event},send=googleSend){
  if(!event?.id||!event.accountId||!event.profileId||!event.action||!event.at)throw Error('Sự kiện lịch sử không hợp lệ');
  return send({
    credentials,spreadsheetId,sheetName,createIfMissing:true,
    keys:['id','type','note','employee','issued_at'],
    items:[{id:event.id,type:event.action,note:`ID tài khoản quảng cáo: ${event.accountId} | ID via tạo: ${event.profileId}`,employee:event.actor||'',issued_at:event.at}]
  });
}
module.exports={writeAlertHistory};
