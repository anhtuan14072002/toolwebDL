function parseAmount(value){const s=String(value??'').trim().replace(/[$,\s]/g,'');return /^-?\d+(\.\d+)?$/.test(s)?Number(s):null}
function formatReport(name,rows,date,previousTotal){
 if(!Array.isArray(rows)||rows.length<2)throw Error('Chưa có dữ liệu báo cáo');
 const total=rows[1]||[], format=v=>v===undefined||v===null||v===''?'Chưa có dữ liệu':String(v);
 const current=parseAmount(total[1]),previous=parseAmount(previousTotal);
 if(current!==null&&previous!==null&&current<=previous)return 'Lần update chi tiêu này có tổng chi tiêu = hoặc nhỏ hơn\nTôi sẽ chờ lần update mới và thông báo lại';
 const clients=rows.slice(2).map(row=>({name:String(row[0]||'').trim(),spent:parseAmount(row[6]),spentText:format(row[6]),balance:format(row[2])})).filter(x=>x.name&&x.spent!==null&&x.spent>500).sort((a,b)=>b.spent-a.spent).slice(0,5);
 const time=new Intl.DateTimeFormat('vi-VN',{timeZone:'Asia/Ho_Chi_Minh',year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',second:'2-digit',hour12:false}).format(date).replace(',','');
 return ['📊 Báo cáo chi tiêu hôm nay','🕐 '+time,'━━━━━━━━━━━━━━','👤 '+name,'🗓️ Chi tiêu hôm nay: '+format(total[6]),'💰 Số dư còn lại: '+format(total[2]),'🧾 Tổng chi tiêu tháng: '+format(total[1]),'','🔥 Chi tiêu > $500 · Top '+clients.length,...clients.flatMap((x,i)=>[(i+1)+'. '+x.name,'📆 Chi tiêu hôm nay: '+x.spentText,'💰 Số dư: '+x.balance,''])].join('\n').trim();
}
module.exports={formatReport,parseAmount};
