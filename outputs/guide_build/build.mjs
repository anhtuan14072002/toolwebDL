import fs from 'node:fs/promises';
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';
const require=createRequire('C:/Program Files/WindowsApps/OpenAI.CodexPrimaryRuntime.v26-1205-1369-0_26.1205.1369.0_x64__3k8sg7r9htsxt/dependencies/node/node_modules/resolve.cjs');
const {Workbook,SpreadsheetFile}=await import(pathToFileURL(require.resolve('@oai/artifact-tool')).href);
const source=await fs.readFile('HUONG-DAN-SU-DUNG-v1.md','utf8');
const blocks=source.split(/\r?\n(?=## \d+\.)/).slice(1).map(block=>{const m=block.match(/^## (\d+)\. ([^\r\n]+)\r?\n([\s\S]*)$/);if(!m)throw Error('Mục hướng dẫn không hợp lệ');return {n:Number(m[1]),title:m[2].trim(),body:m[3]}});
if(blocks.length!==10)throw Error('Không đọc đủ 10 phần hướng dẫn');
const groups=[
 {tab:'Bắt đầu',title:'Bắt đầu sử dụng',nums:[1,2]},
 {tab:'Nhập hàng',title:'Nhập và quản lý tài nguyên',nums:[3]},
 {tab:'Tồn kho',title:'Xem tồn kho và xuất tài nguyên',nums:[4]},
 {tab:'Đã xuất',title:'Quản lý tài nguyên đã xuất',nums:[5]},
 {tab:'Google Sheets',title:'Đồng bộ Google Sheets',nums:[6]},
 {tab:'Telegram',title:'Kết nối và gửi Telegram',nums:[7]},
 {tab:'Sao lưu và lỗi',title:'Sao lưu và xử lý vấn đề',nums:[8,9,10]}
];
const clean=t=>t.replace(/\*\*/g,'').replace(/`/g,'').replace(/\[([^\]]+)\]\(([^)]+)\)/g,'$1 ($2)').trim();
function sectionRows(sec){
 const out=[['PHẦN '+sec.n,clean(sec.title)]],lines=sec.body.split(/\r?\n/);let inCode=false,code=[];
 for(const ln of lines){const t=ln.trim();if(t.startsWith('```')){if(inCode){out.push(['Mẫu',code.join('\n')]);code=[]}inCode=!inCode;continue}if(inCode){code.push(ln);continue}if(!t)continue;if(t.startsWith('### ')){out.push(['MỤC',clean(t.slice(4))]);continue}const m=t.match(/^(\d+)\.\s+(.+)$/);if(m){out.push(['Bước '+m[1],clean(m[2])]);continue}if(t.startsWith('- ')){out.push(['Thao tác',clean(t.slice(2))]);continue}if(/^\*\*[^*]+\*\*:?$/.test(t)){out.push(['MỤC',clean(t)]);continue}out.push(['Hướng dẫn',clean(t)])}return out;
}
const wb=Workbook.create(),built=[];
for(const group of groups){
 const sh=wb.worksheets.add(group.tab);sh.showGridLines=false;
 sh.getRange('A1:A200').format.columnWidth=2.83203125;sh.getRange('B1:B200').format.columnWidth=21;sh.getRange('C1:C200').format.columnWidth=100;
 sh.getRange('B2:C150').format.font={name:'Helvetica Neue',size:10,color:'#182B32'};
 sh.getRange('B2').values=[[group.title]];sh.getRange('B2').format.font={name:'Helvetica Neue',size:14,bold:true,color:'#233B50'};
 sh.getRange('B2:C2').format.borders={bottom:{style:'thin',color:'#B8C7D1'}};
 sh.getRange('B3').values=[[group.tab]];sh.getRange('B3').format.font={name:'Helvetica Neue',size:10,color:'#697982'};
 sh.getRange('B5:C5').values=[['Mục','Hướng dẫn']];sh.getRange('B5:C5').format.fill='#F2F2F2';sh.getRange('B5:C5').format.font={name:'Helvetica Neue',size:10,bold:true,color:'#233B50'};
 const rows=blocks.filter(x=>group.nums.includes(x.n)).flatMap(sectionRows);sh.getRange('B6').write(rows);const area=sh.getRange('B5:C'+(rows.length+5));area.format.wrapText=true;area.format.verticalAlignment='center';
 for(let i=0;i<rows.length;i++){const r=i+6,text=rows[i][1]||'',lines=text.split('\n').reduce((n,x)=>n+Math.max(1,Math.ceil(x.length/87)),0);sh.getRange('B'+r+':C'+r).format.rowHeight=Math.max(18,Math.min(150,lines*16+8));if(rows[i][0].startsWith('PHẦN')||rows[i][0]==='MỤC'){sh.getRange('B'+r+':C'+r).format.fill='#F2F2F2';sh.getRange('B'+r+':C'+r).format.font={name:'Helvetica Neue',size:10,bold:true,color:'#233B50'}}}
 sh.freezePanes.freezeRows(5);built.push({name:group.tab,rows:rows.length});
}
wb.recalculate();
const out='outputs/guide_build/Huong-dan-su-dung-v1.xlsx';await (await SpreadsheetFile.exportXlsx(wb)).save(out);
for(let i=0;i<groups.length;i++){const img=await wb.render({sheetName:groups[i].tab,range:'A1:C15',scale:1,format:'png'});await fs.writeFile(`outputs/guide_build/preview-${i}.png`,new Uint8Array(await img.arrayBuffer()))}
console.log(JSON.stringify({path:out,sheets:built}));
