const {validateTelegram}=require('./sharing');

async function request(token,method,payload,fetcher){
  if(!/^\d+:[A-Za-z0-9_-]+$/.test(token||''))throw Error('Token bot không hợp lệ');
  const response=await fetcher(`https://api.telegram.org/bot${token}/${method}`,{
    method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(payload),
    signal:AbortSignal.timeout(15000)
  });
  let data;try{data=await response.json()}catch{throw Error('Telegram trả về dữ liệu không hợp lệ')}
  if(!response.ok||!data.ok)throw Error('Telegram không xác nhận yêu cầu');
  return data.result;
}
async function sendAlert({token,chatId,topic,text,eventId,confirmButton=true},fetcher=fetch){
  validateTelegram(token,chatId,topic);
  if(!/^[a-zA-Z0-9-]{1,48}$/.test(eventId||''))throw Error('Mã cảnh báo không hợp lệ');
  return request(token,'sendMessage',{chat_id:chatId,message_thread_id:Number(topic),text,
    parse_mode:'HTML',...(confirmButton?{reply_markup:{inline_keyboard:[[{text:'Đã kiểm tra và xử lí thẻ',callback_data:'liveack:'+eventId}]]}}:{})},fetcher);
}
async function getCallbacks(token,offset,fetcher=fetch){
  if(!Number.isSafeInteger(offset)||offset<0)throw Error('Vị trí cập nhật không hợp lệ');
  return request(token,'getUpdates',{offset,allowed_updates:['callback_query'],timeout:0},fetcher);
}
async function answerCallback(token,id,text,fetcher=fetch){
  if(!id)throw Error('Thiếu mã xác nhận');
  return request(token,'answerCallbackQuery',{callback_query_id:id,text},fetcher);
}
function sendBalanceAlert({token,chatId,topic,text,eventId},fetcher=fetch){
  validateTelegram(token,chatId,topic);
  return request(token,'sendMessage',{chat_id:chatId,...(topic?{message_thread_id:Number(topic)}:{}),text,
    ...(eventId?{reply_markup:{inline_keyboard:[[{text:'Xác nhận',callback_data:'aotuack:'+eventId}]]}}:{})},fetcher);
}
module.exports={sendAlert,sendBalanceAlert,getCallbacks,answerCallback};
