const {test}=require('node:test');
const assert=require('node:assert/strict');
const {mkdtempSync,rmSync,rmdirSync}=require('node:fs');
const {tmpdir}=require('node:os');
const {join}=require('node:path');
const {DatabaseSync}=require('node:sqlite');
const {createPortableStore}=require('./portable-secret-store');
const {exportDatabase}=require('./export-server-db');

test('exports a live WAL snapshot and re-encrypts credentials and queued jobs',async()=>{
  const directory=mkdtempSync(join(tmpdir(),'warehouse-export-'));
  const source=join(directory,'source.sqlite'),destination=join(directory,'export.sqlite');
  const legacy=createPortableStore('a'.repeat(64)),target=createPortableStore('b'.repeat(64));
  const db=new DatabaseSync(source);
  let copy;
  try{
    db.exec('PRAGMA journal_mode=WAL; CREATE TABLE items(data TEXT); CREATE TABLE aotu_connection(secret TEXT); CREATE TABLE telegram_jobs(payload TEXT)');
    db.prepare('INSERT INTO items VALUES(?)').run('existing data');
    db.prepare('INSERT INTO aotu_connection VALUES(?)').run(legacy.seal('google-config'));
    db.prepare('INSERT INTO telegram_jobs VALUES(?)').run(legacy.seal('queued job'));
    assert.equal((await exportDatabase(source,destination,legacy,target)).converted,2);
    copy=new DatabaseSync(destination);
    assert.equal(copy.prepare('SELECT data FROM items').get().data,'existing data');
    const sealed=copy.prepare('SELECT secret FROM aotu_connection').get().secret;
    assert.equal(target.open(sealed),'google-config');
    assert.throws(()=>legacy.open(sealed));
    assert.equal(target.open(copy.prepare('SELECT payload FROM telegram_jobs').get().payload),'queued job');
    assert.equal(legacy.open(db.prepare('SELECT secret FROM aotu_connection').get().secret),'google-config');
    await assert.rejects(exportDatabase(source,destination,legacy,target),{code:'EEXIST'});
  }finally{
    copy?.close();
    db.close();
    for(const file of [source,source+'-wal',source+'-shm',destination])rmSync(file,{force:true});
    rmdirSync(directory);
  }
});
