const crypto = require('node:crypto');
const billing = require('./billing');
const fields = {currency_timezone:'Tiền tệ - Múi giờ',scan_account_type:'Loại tài khoản Scan',bm_account_type:'Loại tài khoản BM',via_password:'Mật khẩu Via',via_2fa:'2FA Via',email:'Email',email_password:'Mật khẩu email',email_backup:'Email Backup',via_cookie:'Cookie Via',page_bm_id:'ID BM giữ Page',bm_id:'ID BM',id:'ID',type:'Loại tài khoản',page_type:'Loại Page',cost:'Giá gốc',sale:'Giá bán',country:'Quốc gia',timezone:'Múi giờ',currency:'Tiền tệ',limit:'Limit',account_status:'Trạng thái TKQC',via:'Via giữ',link:'Link mua',purchased:'Ngày mua',payment:'Thanh toán',note:'Ghi chú',status:'Trạng thái kho',employee:'Nhân viên',issued_at:'Ngày giờ lấy'};
function displayValue(key,value){if(value==null||value==='')return '';if(key==='purchased'){const m=String(value).match(/^(\d{4})-(\d{2})-(\d{2})$/);return m?`${m[3]}/${m[2]}/${m[1]}`:value}if(key==='issued_at'){const date=new Date(value);if(!Number.isFinite(date.getTime()))return value;const parts=Object.fromEntries(new Intl.DateTimeFormat('en-GB',{timeZone:'Asia/Ho_Chi_Minh',day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit',hourCycle:'h23'}).formatToParts(date).map(p=>[p.type,p.value]));return `${parts.day}/${parts.month}/${parts.year} ${parts.hour}:${parts.minute}`}return value}
function fieldValue(item,key){return key==='currency_timezone'?[item.currency,item.timezone].filter(v=>v!=null&&String(v).trim()).map(v=>String(v).trim()).join(' '):displayValue(key,item[key])}
function selectedFields(keys) {
  if (!Array.isArray(keys) || !keys.length || new Set(keys).size !== keys.length || keys.some(k=>!Object.hasOwn(fields,k))) throw Error('Hãy chọn các trường hợp lệ');
  return keys;
}
function sheetRows(header, keys, items) {
  selectedFields(keys);
  const matches=(key,label)=>fields[key]===label || (key==='type' && label==='Loại sản phẩm');
  if (new Set(header).size !== header.length || keys.some(k=>header.filter(label=>matches(k,label)).length!==1)) throw Error('Tiêu đề Sheet không chứa đầy đủ các trường được chọn; hãy dùng Sheet phù hợp.');
  return items.map(item=>header.map(label=>{ const key=keys.find(k=>matches(k,label)); return key ? fieldValue(item,key) : ''; }));
}
async function jsonRequest(fetcher,url,options={}) {
  const response=await fetcher(url,{...options,signal:AbortSignal.timeout(20000)});
  let data; try { data=await response.json(); } catch { throw Error('Dịch vụ trả về dữ liệu không hợp lệ'); }
  if (!response.ok || data.ok===false || data.error) throw Error(data.description || data.error?.message || 'Dịch vụ từ chối yêu cầu');
  return data;
}
async function googleAccess(credentials, fetcher) {
  if (!credentials || credentials.type!=='service_account' || !credentials.client_email || !credentials.private_key) throw Error('JSON tài khoản dịch vụ Google không hợp lệ');
  const encode=x=>Buffer.from(JSON.stringify(x)).toString('base64url'); const now=Math.floor(Date.now()/1000);
  const unsigned=encode({alg:'RS256',typ:'JWT'})+'.'+encode({iss:credentials.client_email,scope:'https://www.googleapis.com/auth/spreadsheets',aud:'https://oauth2.googleapis.com/token',iat:now,exp:now+3600});
  let signature;try{signature=crypto.sign('RSA-SHA256',Buffer.from(unsigned),credentials.private_key).toString('base64url')}catch(e){throw Error('Khóa riêng trong JSON Google không hợp lệ; hãy kiểm tra lại tệp JSON.')}
  const assertion=unsigned+'.'+signature;
  const result=await jsonRequest(fetcher,'https://oauth2.googleapis.com/token',{method:'POST',headers:{'Content-Type':'application/x-www-form-urlencoded'},body:new URLSearchParams({grant_type:'urn:ietf:params:oauth:grant-type:jwt-bearer',assertion}).toString()});
  if (!result.access_token) throw Error('Không nhận được quyền truy cập Google'); return result.access_token;
}
async function googleCheck({credentials,spreadsheetId,sheetName},fetcher=fetch){if(!/^[\w-]{10,}$/.test(spreadsheetId||'')||!String(sheetName||'').trim())throw Error('ID hoặc tên tab không hợp lệ');const access=await googleAccess(credentials,fetcher),url=`https://sheets.googleapis.com/v4/spreadsheets/${encodeURIComponent(spreadsheetId)}?fields=sheets(properties(title))`,metadata=await jsonRequest(fetcher,url,{headers:{Authorization:`Bearer ${access}`}});if(!Array.isArray(metadata.sheets))throw Error('Không đọc được danh sách trang tính');return {tabExists:metadata.sheets.some(sheet=>sheet.properties?.title===sheetName)}}
async function googleSend({credentials, spreadsheetId, sheetName, keys, items, createIfMissing=false,overwrite=false,approvedDuplicates=[]},fetcher=fetch) {
  if (!/^[\w-]{10,}$/.test(spreadsheetId || '') || !String(sheetName||'').trim()) throw Error('Cần nhập ID và tên trang Sheet hợp lệ');
  selectedFields(keys);if(!keys.includes('id'))throw Error('Cần chọn trường ID trong cấu hình để kiểm tra trùng trước khi gửi.'); const access=await googleAccess(credentials,fetcher); const range=`'${sheetName.replace(/'/g,"''")}'!A1:ZZ`;
  const base=`https://sheets.googleapis.com/v4/spreadsheets/${encodeURIComponent(spreadsheetId)}/values/`;
  const headers={'Authorization':`Bearer ${access}`,'Content-Type':'application/json'};
  if(createIfMissing){const spreadsheet=`https://sheets.googleapis.com/v4/spreadsheets/${encodeURIComponent(spreadsheetId)}`;const metadata=await jsonRequest(fetcher,spreadsheet+'?fields=sheets(properties(title))',{headers});if(!Array.isArray(metadata.sheets))throw Error('Không đọc được danh sách trang tính');if(!metadata.sheets.some(sheet=>sheet.properties?.title===sheetName))await jsonRequest(fetcher,spreadsheet+':batchUpdate',{method:'POST',headers,body:JSON.stringify({requests:[{addSheet:{properties:{title:sheetName}}}]})})}
  const read=await jsonRequest(fetcher,base+encodeURIComponent(range),{headers}); const existing=read.values||[];let header=existing[0] || []; let rows;
  if (!header.length) { header=keys.map(k=>fields[k]); rows=[header,...sheetRows(header,keys,items)]; }
  else {rows=sheetRows(header,keys,items);const idCol=header.indexOf(fields.id),locations=new Map();for(let i=1;i<existing.length;i++){const id=String(existing[i][idCol]??'').trim();if(id){if(!locations.has(id))locations.set(id,[]);locations.get(id).push(i+1)}}const duplicates=items.map(x=>({id:String(x.id),rows:locations.get(String(x.id))||[]})).filter(x=>x.rows.length);if(duplicates.some(x=>x.rows.length>1))throw Error('Có ID xuất hiện nhiều dòng trong Sheet: '+duplicates.filter(x=>x.rows.length>1).map(x=>`${x.id} (dòng ${x.rows.join(', ')})`).join('; ')+'. Hãy xử lý các dòng trùng trong Sheet trước.');if(duplicates.length&&(!overwrite||JSON.stringify(duplicates)!==JSON.stringify(approvedDuplicates)))return {status:'conflict',duplicates};if(duplicates.length){const updates=[];const column=i=>{let n=i+1,s='';while(n){n--;s=String.fromCharCode(65+n%26)+s;n=Math.floor(n/26)}return s};for(let i=0;i<items.length;i++){const match=locations.get(String(items[i].id));if(!match)continue;for(let c=0;c<header.length;c++){const key=keys.find(k=>fields[k]===header[c]||(k==='type'&&header[c]==='Loại sản phẩm'));if(key)updates.push({range:`'${sheetName.replace(/'/g,"''")}'!${column(c)}${match[0]}`,values:[[fieldValue(items[i],key)]]})}}await jsonRequest(fetcher,base.slice(0,-1)+':batchUpdate',{method:'POST',headers,body:JSON.stringify({valueInputOption:'RAW',data:updates})});rows=rows.filter((_,i)=>!locations.has(String(items[i].id)));if(!rows.length)return {count:items.length}}}
  const appendRange=`'${sheetName.replace(/'/g,"''")}'!A1`;
  await jsonRequest(fetcher,base+encodeURIComponent(appendRange)+':append?valueInputOption=RAW&insertDataOption=INSERT_ROWS',{method:'POST',headers,body:JSON.stringify({majorDimension:'ROWS',values:rows})});
  return {count:items.length};
}
async function telegramSend(token,chatId,topic,text,fetcher=fetch,format,copyText) {
  validateTelegram(token,chatId,topic);
  const copy=typeof copyText==='string'&&copyText.length>0&&copyText.length<=256?{reply_markup:{inline_keyboard:[[{text:'Sao chép danh sách ID',copy_text:{text:copyText}}]]}}:{};
  return jsonRequest(fetcher,`https://api.telegram.org/bot${token}/sendMessage`,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({chat_id:chatId,...(topic?{message_thread_id:Number(topic)}:{}),text,...(format==='HTML'?{parse_mode:'HTML'}:{}),...copy})});
}
async function googleReplace({credentials,spreadsheetId,sheetName,keys,items},fetcher=fetch){
  if(!/^[\w-]{10,}$/.test(spreadsheetId||'')||!String(sheetName||'').trim())throw Error('ID hoặc tên tab không hợp lệ');
  selectedFields(keys);if(!keys.includes('id'))throw Error('Cần chọn trường ID trong cấu hình.');
  const access=await googleAccess(credentials,fetcher),url=`https://sheets.googleapis.com/v4/spreadsheets/${encodeURIComponent(spreadsheetId)}`,headers={'Authorization':`Bearer ${access}`,'Content-Type':'application/json'};
  const metadata=await jsonRequest(fetcher,url+'?fields=sheets(properties(sheetId,title,gridProperties(rowCount,columnCount)))',{headers});const sheet=metadata.sheets?.find(x=>x.properties?.title===sheetName)?.properties;if(!sheet||!Number.isInteger(sheet.sheetId))throw Error('Không tìm thấy tab; hãy tạo tab trước khi đồng bộ toàn bộ.');
  const values=[keys.map(k=>fields[k]),...items.map(item=>keys.map(k=>fieldValue(item,k)))],rows=values.map(row=>({values:row.map(value=>({userEnteredValue:typeof value==='number'&&Number.isFinite(value)?{numberValue:value}:{stringValue:String(value??'')}}))}));
  const requests=[];const grid=sheet.gridProperties||{};if(values.length>(grid.rowCount||0))requests.push({appendDimension:{sheetId:sheet.sheetId,dimension:'ROWS',length:values.length-(grid.rowCount||0)}});if(keys.length>(grid.columnCount||0))requests.push({appendDimension:{sheetId:sheet.sheetId,dimension:'COLUMNS',length:keys.length-(grid.columnCount||0)}});
  requests.push({updateCells:{range:{sheetId:sheet.sheetId},fields:'userEnteredValue'}},{updateCells:{start:{sheetId:sheet.sheetId,rowIndex:0,columnIndex:0},rows,fields:'userEnteredValue'}});
  await jsonRequest(fetcher,url+':batchUpdate',{method:'POST',headers,body:JSON.stringify({requests})});return {count:items.length};
}
const backupColumns=[['id','ID'],['type','Loại tài nguyên'],['bm_id','ID BM'],['page_type','Loại Page'],['scan_account_type','Loại tài khoản Scan'],['bm_account_type','Loại tài khoản BM'],['currency','Tiền tệ'],['timezone','Múi giờ'],['country','Quốc gia'],['limit','Limit'],['via','Via giữ'],['via_password','Mật khẩu Via'],['via_2fa','2FA Via'],['email','Email'],['email_password','Mật khẩu email'],['email_backup','Email Backup'],['via_cookie','Cookie'],['cost','Giá gốc'],['sale','Giá bán'],['link','Nguồn mua'],['purchased','Ngày mua'],['created_at','Thời gian thêm'],['batch_id','Mã lô']];
const backupHeaders=[...backupColumns.map(x=>x[1]),'Dữ liệu đầy đủ (JSON)'];
async function googleBackup({credentials,spreadsheetId,sheetName,items},fetcher=fetch){
 if(!/^[\w-]{10,}$/.test(spreadsheetId||'')||!String(sheetName||'').trim()||!Array.isArray(items)||!items.length)throw Error('Thông tin bản sao không hợp lệ');
 const rows=items.map(item=>[...backupColumns.map(([key])=>item[key]??''),JSON.stringify(item)]);if(rows.some(row=>row.some(x=>String(x).length>50000)))throw Error('Dữ liệu vượt giới hạn một ô Google Sheets');
 const access=await googleAccess(credentials,fetcher),base=`https://sheets.googleapis.com/v4/spreadsheets/${encodeURIComponent(spreadsheetId)}`,headers={Authorization:`Bearer ${access}`,'Content-Type':'application/json'};
 const metadata=await jsonRequest(fetcher,base+'?fields=sheets(properties(title))',{headers});if(!Array.isArray(metadata.sheets))throw Error('Không đọc được danh sách trang tính');
 if(!metadata.sheets.some(x=>x.properties?.title===sheetName))await jsonRequest(fetcher,base+':batchUpdate',{method:'POST',headers,body:JSON.stringify({requests:[{addSheet:{properties:{title:sheetName}}}]})});
 const range=`'${sheetName.replace(/'/g,"''")}'!A1:ZZ`,valuesUrl=base+'/values/',existing=(await jsonRequest(fetcher,valuesUrl+encodeURIComponent(range),{headers})).values||[],head=existing[0]||[];
 if(head.length&&JSON.stringify(head)!==JSON.stringify(backupHeaders))throw Error('Tiêu đề tab Backup không khớp; hãy kiểm tra tab trước khi sao lưu');
 if(!head.length&&existing.some(row=>row.some(value=>String(value).trim())))throw Error('Tab Backup có dữ liệu nhưng không có tiêu đề hợp lệ');
 const known=new Set(existing.slice(1).map(row=>String(row[0]??'').trim()).filter(Boolean));const pending=[];for(const row of rows){const id=String(row[0]??'').trim();if(!id)throw Error('Tài nguyên thiếu ID');if(!known.has(id)){pending.push(row);known.add(id)}}
 const append=values=>jsonRequest(fetcher,valuesUrl+encodeURIComponent(`'${sheetName.replace(/'/g,"''")}'!A1`)+':append?valueInputOption=RAW&insertDataOption=INSERT_ROWS',{method:'POST',headers,body:JSON.stringify({majorDimension:'ROWS',values})});
 let chunk=head.length?[]:[backupHeaders],size=JSON.stringify(chunk).length;for(const row of pending){const n=Buffer.byteLength(JSON.stringify(row));if(chunk.length&&(chunk.length>=200||size+n>1000000)){await append(chunk);chunk=[];size=0}chunk.push(row);size+=n}if(chunk.length)await append(chunk);return {count:pending.length,skipped:items.length-pending.length};
}
async function googleBilling({credentials,spreadsheetId,month,bill},fetcher=fetch){
 if(!/^[\w-]{10,}$/.test(spreadsheetId||'')||!/^(0[1-9]|1[0-2])\.\d{4}$/.test(month))throw Error('Tệp hoặc tháng không hợp lệ');
 const access=await googleAccess(credentials,fetcher),base=`https://sheets.googleapis.com/v4/spreadsheets/${encodeURIComponent(spreadsheetId)}`,headers={Authorization:`Bearer ${access}`,'Content-Type':'application/json'},marker='QUẢN LÝ HÀNG HÓA — TÍNH TIỀN '+month;
 const meta=await jsonRequest(fetcher,base+'?fields=sheets(properties(title,sheetId,gridProperties))',{headers});let sheet=meta.sheets?.find(x=>x.properties?.title===month)?.properties;
 if(sheet){const read=await jsonRequest(fetcher,base+'/values/'+encodeURIComponent(`'${month}'!A1`),{headers});if(read.values?.[0]?.[0]!==marker)throw Error('Tab tháng đã tồn tại và không thuộc bảng tính tiền của ứng dụng; hãy chọn tệp khác hoặc đổi tên tab.')}
 else{const sheetId=crypto.randomInt(1,2147483647),created=await jsonRequest(fetcher,base+':batchUpdate',{method:'POST',headers,body:JSON.stringify({requests:[{addSheet:{properties:{title:month,sheetId}}},{updateCells:{start:{sheetId,rowIndex:0,columnIndex:0},rows:[{values:[{userEnteredValue:{stringValue:marker}}]}],fields:'userEnteredValue'}}]})});sheet=created.replies?.[0]?.addSheet?.properties;if(!Number.isInteger(sheet?.sheetId))throw Error('Không xác nhận được tab tháng vừa tạo')}
 const dollars=c=>c/100,groups=[['Tổng','total'],...billing.categories.map(x=>[x,x]),['Rủi ro chia 3','risk']],names=bill.employees.map(x=>x.name),daily=bill.daily||billing.dailyBill(month,bill.entries,bill.expenses),separate=blocks=>blocks.flatMap((block,i)=>i?['',...block]:block),values=(people,expenses=[])=>separate(groups.map(([,key])=>names.flatMap(name=>{const amount=dollars(people.find(x=>x.name===name)?.[key]||0);if(key!=='risk')return [amount];const note=billing.splitPeople.includes(name)?expenses.map(x=>x.name+': $'+(x.cents/100).toFixed(2)).join('\n'):'';return [amount,note]}))),headings=['Ngày',...separate(groups.map(([name,key])=>names.flatMap((_,i)=>key==='risk'?[i===0?name:'','']:[i===0?name:''])))],subhead=['',...separate(groups.map(([,key])=>names.flatMap(name=>key==='risk'?[name,'Ghi chú']:[name])))],rows=[[marker],headings,subhead,['Tổng tháng',...values(bill.employees)],...daily.map(x=>[x.day,...values(x.employees,x.expenses||[])]),[],['Chi tiết tài nguyên'],['ID','Loại','Nhân viên','Giá bán','Ngày cấp','Trạng thái'],...bill.entries.map(x=>[x.id,x.type,x.employee,dollars(x.cents),displayValue('issued_at',x.issuedAt),x.returned?'Đã hoàn':'Đang tính']),[],['Khoản phát sinh'],['Nội dung','Số tiền','Ngày nhập'],...bill.expenses.map(x=>[x.name,dollars(x.cents),x.date||'Chưa có ngày']),[],['Lịch sử cấp, chuyển, hoàn'],['Thời gian','ID','Loại','Thao tác','Từ','Đến','Giá bán'],...bill.history.map(x=>[displayValue('issued_at',x.at),x.itemId,x.type,x.action,x.fromEmployee||'',x.toEmployee||'',dollars(x.cents)])];
 const data=rows.map(row=>({values:row.map(value=>({userEnteredValue:typeof value==='number'?{numberValue:value}:{stringValue:String(value??'')}}))})),requests=[],columns=headings.length;if(rows.length>(sheet.gridProperties?.rowCount||1000))requests.push({appendDimension:{sheetId:sheet.sheetId,dimension:'ROWS',length:rows.length-(sheet.gridProperties?.rowCount||1000)}});if(columns>(sheet.gridProperties?.columnCount||26))requests.push({appendDimension:{sheetId:sheet.sheetId,dimension:'COLUMNS',length:columns-(sheet.gridProperties?.columnCount||26)}});requests.push({updateCells:{range:{sheetId:sheet.sheetId},fields:'userEnteredValue'}},{updateCells:{start:{sheetId:sheet.sheetId,rowIndex:0,columnIndex:0},rows:data,fields:'userEnteredValue'}},{repeatCell:{range:{sheetId:sheet.sheetId,startRowIndex:3,endRowIndex:4+daily.length,startColumnIndex:1,endColumnIndex:columns},cell:{userEnteredFormat:{numberFormat:{type:'CURRENCY',pattern:'$#,##0.00'}}},fields:'userEnteredFormat.numberFormat'}});for(let i=0;i<names.length;i++){const col=1+(groups.length-1)*(names.length+1)+2*i+1;requests.push({updateDimensionProperties:{range:{sheetId:sheet.sheetId,dimension:'COLUMNS',startIndex:col,endIndex:col+1},properties:{pixelSize:200},fields:'pixelSize'}},{repeatCell:{range:{sheetId:sheet.sheetId,startRowIndex:4,endRowIndex:4+daily.length,startColumnIndex:col,endColumnIndex:col+1},cell:{userEnteredFormat:{wrapStrategy:'WRAP'}},fields:'userEnteredFormat.wrapStrategy'}})}await jsonRequest(fetcher,base+':batchUpdate',{method:'POST',headers,body:JSON.stringify({requests})});return {count:bill.entries.length};
}
function validateTelegram(token,chatId,topic) {
  if (!/^\d+:[A-Za-z0-9_-]+$/.test(token||'') || !/^-?\d+$/.test(String(chatId||'')) || (topic!=null&&topic!==''&&(!/^\d+$/.test(String(topic))||!Number.isSafeInteger(Number(topic))||Number(topic)<1))) throw Error('Token, mã nhóm hoặc mã topic không hợp lệ');
}
async function googleAotuRead({credentials,spreadsheetId,sheetName},fetcher=fetch){
  if(!/^[\w-]{10,}$/.test(spreadsheetId)||!sheetName||sheetName.length>100)throw Error('Thông tin bảng không hợp lệ');
  const access=await googleAccess(credentials,fetcher);
  const range="'"+sheetName.replace(/'/g,"''")+"'!A1:J150";
  const url='https://sheets.googleapis.com/v4/spreadsheets/'+encodeURIComponent(spreadsheetId)+'/values/'+encodeURIComponent(range)+'?valueRenderOption=FORMATTED_VALUE';
  const result=await jsonRequest(fetcher,url,{headers:{Authorization:'Bearer '+access}});
  return {values:result.values||[]};
}
async function googleAotuTracking({credentials,spreadsheetId,sheetName,row,customer,follow,limit},fetcher=fetch){
  const access=await googleAccess(credentials,fetcher);
  const sheet="'"+sheetName.replace(/'/g,"''")+"'";
  const base='https://sheets.googleapis.com/v4/spreadsheets/'+encodeURIComponent(spreadsheetId)+'/values/';
  const headers={Authorization:'Bearer '+access,'Content-Type':'application/json'};
  const current=await jsonRequest(fetcher,base+encodeURIComponent(sheet+'!A'+row),{headers});
  if(current.values?.[0]?.[0]!==customer)throw Error('Dòng khách hàng đã thay đổi trên Google Sheets. Hãy cập nhật bảng rồi thử lại.');
  await jsonRequest(fetcher,base+encodeURIComponent(sheet+'!H'+row+':I'+row)+'?valueInputOption=RAW',{
    method:'PUT',headers,body:JSON.stringify({values:[[follow?'follow':'unfollow',follow?limit:'-']]})
  });
}
module.exports={googleAotuTracking,googleAotuRead,googleBilling,googleBackup,backupHeaders,fields, displayValue, fieldValue, selectedFields, sheetRows, googleCheck, googleSend, googleReplace, telegramSend, validateTelegram};
