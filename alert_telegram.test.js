const {test}=require('node:test');
const assert=require('node:assert/strict');
const {sendAlert,answerCallback,getCallbacks}=require('./alert_telegram');
test('gửi cảnh báo có nút xác nhận chứa mã sự kiện',async()=>{
 let body;const fetcher=async(_url,opts)=>{body=JSON.parse(opts.body);return {ok:true,json:async()=>({ok:true,result:{message_id:1}})}};
 await sendAlert({token:'123:abc',chatId:'-100',topic:'3',text:'Cảnh báo',eventId:'abcdef'},fetcher);
 assert.equal(body.message_thread_id,3);assert.equal(body.reply_markup.inline_keyboard[0][0].callback_data,'liveack:abcdef');
});
test('nhận callback đúng offset và phản hồi cho Telegram',async()=>{
 const calls=[];const fetcher=async(url,opts)=>{calls.push({url,body:JSON.parse(opts.body)});return {ok:true,json:async()=>({ok:true,result:[]})}};
 await getCallbacks('123:abc',42,fetcher);await answerCallback('123:abc','query','Đã xác nhận',fetcher);
 assert.equal(calls[0].body.offset,42);assert.deepEqual(calls[0].body.allowed_updates,['callback_query']);assert.equal(calls[1].body.callback_query_id,'query');
});
test('phản hồi sau xác nhận được gửi không kèm nút',async()=>{
 let body;const fetcher=async(_url,opts)=>{body=JSON.parse(opts.body);return {ok:true,json:async()=>({ok:true,result:{message_id:1}})}};
 await sendAlert({token:'123:abc',chatId:'-100',topic:'3',text:'Đã xác nhận',eventId:'abcdef',confirmButton:false},fetcher);
 assert.equal(body.reply_markup,undefined);
});
