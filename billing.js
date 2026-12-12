const categories=['Scan','BM','Via','Page','Via IG'];
const splitPeople=['Dương','Kiều','Hiếu'];
function monthOf(iso){const parts=Object.fromEntries(new Intl.DateTimeFormat('en-GB',{timeZone:'Asia/Ho_Chi_Minh',month:'2-digit',year:'numeric'}).formatToParts(new Date(iso)).map(x=>[x.type,x.value]));return `${parts.month}.${parts.year}`}
function calculateBill(entries,expenses){
 const totals=new Map();const person=name=>{if(!totals.has(name))totals.set(name,{name,total:0,risk:0,...Object.fromEntries(categories.map(k=>[k,0]))});return totals.get(name)};for(const name of splitPeople)person(name);
 let totalRisk=expenses.reduce((sum,x)=>sum+x.cents,0);for(const entry of entries){if(entry.returned)continue;if(entry.employee==='Lương'){totalRisk+=entry.cents;continue}const category=categories.find(x=>x.toLocaleLowerCase('vi')===String(entry.type).toLocaleLowerCase('vi'));if(!category)continue;person(entry.employee)[category]+=entry.cents}
 const base=Math.floor(totalRisk/3),remainder=totalRisk%3;splitPeople.forEach((name,i)=>person(name).risk=base+(i<remainder?1:0));for(const row of totals.values())row.total=row.risk+categories.reduce((sum,k)=>sum+row[k],0);
 return {employees:[...totals.values()],totalRisk,entries,expenses};
}
function dateOf(iso){const p=Object.fromEntries(new Intl.DateTimeFormat('en-GB',{timeZone:'Asia/Ho_Chi_Minh',day:'2-digit',month:'2-digit',year:'numeric'}).formatToParts(new Date(iso)).map(x=>[x.type,x.value]));return `${p.year}-${p.month}-${p.day}`}
function dailyBill(month,entries,expenses){
 const [m,y]=month.split('.').map(Number),days=new Date(Date.UTC(y,m,0)).getUTCDate(),whole=calculateBill(entries,expenses),names=whole.employees.map(x=>x.name),keys=Array.from({length:days},(_,i)=>`${y}-${String(m).padStart(2,'0')}-${String(i+1).padStart(2,'0')}`);for(const date of [...new Set(expenses.map(x=>x.date).filter(Boolean))].sort())if(!keys.includes(date))keys.push(date);if(expenses.some(x=>!x.date))keys.push('');let prior=0;
 return keys.map(key=>{const group=entries.filter(x=>x.issuedAt&&dateOf(x.issuedAt)===key),costs=expenses.filter(x=>(x.date||'')===key),part=calculateBill(group,costs),risk=part.totalRisk,before=prior;prior+=risk;const share=(sum,i)=>Math.floor(sum/3)+(i<sum%3?1:0),lookup=new Map(part.employees.map(x=>[x.name,x]));const employees=names.map(name=>{const row=lookup.get(name)||{name,...Object.fromEntries(categories.map(c=>[c,0]))},idx=splitPeople.indexOf(name),r=idx<0?0:share(prior,idx)-share(before,idx);return {...row,risk:r,total:r+categories.reduce((s,c)=>s+row[c],0)}});return {date:key,day:key?`${key.slice(8,10)}/${key.slice(5,7)}/${key.slice(0,4)}`:'Chưa có ngày',employees,expenses:costs}});
}
module.exports={monthOf,dateOf,dailyBill,calculateBill,categories,splitPeople};
