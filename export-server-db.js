const fs=require('node:fs');
const path=require('node:path');
const {DatabaseSync,backup}=require('node:sqlite');
const {createPortableStore}=require('./portable-secret-store');

async function exportDatabase(source,destination,legacyStore,targetStore){
  const payloadTables=new Set(['backup_jobs','sync_jobs','telegram_jobs']);
  // Reserve a new file so the export cannot replace a live database.
  fs.closeSync(fs.openSync(destination,'wx',0o600));
  let sourceDb,copy,success=false;
  try{
    sourceDb=new DatabaseSync(source,{readOnly:true});
    await backup(sourceDb,destination);
    copy=new DatabaseSync(destination);
    copy.exec('PRAGMA journal_mode=DELETE; BEGIN IMMEDIATE');
    const tables=copy.prepare("SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%'").all();
    let converted=0;
    for(const {name} of tables){
      if(!/^\w+$/.test(name))throw Error('Tên bảng không hợp lệ.');
      for(const {name:column} of copy.prepare('PRAGMA table_info('+name+')').all()){
        if(column!=='secret'&&column!=='alert_secret'&&!(column==='payload'&&payloadTables.has(name)))continue;
        const read=copy.prepare('SELECT rowid AS record_id,'+column+' AS value FROM '+name+' WHERE '+column+" IS NOT NULL AND "+column+"<>''");
        const update=copy.prepare('UPDATE '+name+' SET '+column+'=? WHERE rowid=?');
        const translated=new Map();
        for(const {record_id,value} of read.all()){
          if(!translated.has(value)){
            try{translated.set(value,targetStore.seal(legacyStore.open(value)))}
            catch{throw Error('Không mở được cấu hình Windows trong '+name+'.'+column+'.')}
          }
          update.run(translated.get(value),record_id);
          converted++;
        }
      }
    }
    copy.exec('COMMIT; VACUUM');
    if(copy.prepare('PRAGMA integrity_check').get().integrity_check!=='ok')throw Error('Bản sao SQLite không vượt qua kiểm tra.');
    success=true;
    return {converted};
  }finally{
    copy?.close();
    sourceDb?.close();
    if(!success)fs.rmSync(destination,{force:true});
  }
}
if(require.main===module){
  const [source,destination]=process.argv.slice(2);
  if(!source||!destination)throw Error('Cách dùng: node export-server-db.js <tệp nguồn> <tệp mới>');
  const targetStore=createPortableStore(process.env.WAREHOUSE_SECRET_KEY);
  exportDatabase(path.resolve(source),path.resolve(destination),require('./secure-store'),targetStore)
    .then(({converted})=>console.log('Đã tạo bản sao SQLite và chuyển '+converted+' trường bảo mật.'))
    .catch(error=>{console.error(error.message);process.exitCode=1});
}
module.exports={exportDatabase};
