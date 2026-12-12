function createAlertStore(db){
 db.exec(`CREATE TABLE IF NOT EXISTS recovery_incidents(
  id TEXT PRIMARY KEY,account_id TEXT NOT NULL,profile_id TEXT NOT NULL,start_ms INTEGER NOT NULL,
  status TEXT NOT NULL DEFAULT 'active',alerts_sent INTEGER NOT NULL DEFAULT 0,
  recheck2 INTEGER NOT NULL DEFAULT 0,recheck5 INTEGER NOT NULL DEFAULT 0,
  actor_id TEXT,actor_name TEXT,ack_at INTEGER,last_alert_at INTEGER);
 CREATE TABLE IF NOT EXISTS recovery_events(
  id TEXT PRIMARY KEY,incident_id TEXT NOT NULL,action TEXT NOT NULL,at INTEGER NOT NULL,
  actor TEXT NOT NULL DEFAULT '',sync_status TEXT NOT NULL DEFAULT 'pending');
 CREATE TABLE IF NOT EXISTS recovery_replies(incident_id TEXT NOT NULL,chat_id TEXT NOT NULL,topic TEXT NOT NULL,status TEXT NOT NULL DEFAULT 'pending',PRIMARY KEY(incident_id,chat_id,topic));`);
 function get(id){const r=db.prepare('SELECT * FROM recovery_incidents WHERE id=?').get(id);return r&&{id:r.id,accountId:r.account_id,profileId:r.profile_id,startMs:r.start_ms,status:r.status,alertsSent:r.alerts_sent,recheck2:!!r.recheck2,recheck5:!!r.recheck5,actorId:r.actor_id,actorName:r.actor_name,ackAt:r.ack_at,lastAlertAt:r.last_alert_at}}
 return {
  create(x){db.prepare('INSERT INTO recovery_incidents(id,account_id,profile_id,start_ms) VALUES(?,?,?,?)').run(x.id,x.accountId,x.profileId,x.startMs)},
  get,
  active(){return db.prepare("SELECT id FROM recovery_incidents WHERE status='active' ORDER BY start_ms").all().map(x=>get(x.id))},
  markAlert(id,index,at){return !!db.prepare("UPDATE recovery_incidents SET alerts_sent=alerts_sent+1,last_alert_at=? WHERE id=? AND status='active' AND alerts_sent=? AND alerts_sent<23").run(at,id,index).changes},
  acknowledge(id,actor){return !!db.prepare("UPDATE recovery_incidents SET status='acknowledged',actor_id=?,actor_name=?,ack_at=? WHERE id=? AND status='active'").run(actor.id,actor.name,actor.at,id).changes},
  acknowledgeAndEvent(id,actor,eventId,destinations=[]){db.exec('BEGIN IMMEDIATE');try{const changed=db.prepare("UPDATE recovery_incidents SET status='acknowledged',actor_id=?,actor_name=?,ack_at=? WHERE id=? AND status='active'").run(actor.id,actor.name,actor.at,id).changes;if(changed){db.prepare('INSERT INTO recovery_events(id,incident_id,action,at,actor) VALUES(?,?,?,?,?)').run(eventId,id,'Đã kiểm tra và xử lí thẻ',actor.at,actor.name);for(const dest of destinations)db.prepare('INSERT OR IGNORE INTO recovery_replies(incident_id,chat_id,topic) VALUES(?,?,?)').run(id,dest.chat,dest.topic)}db.exec('COMMIT');return !!changed}catch(e){db.exec('ROLLBACK');throw e}},
  recheck(id,minutes,result){if(![2,5].includes(minutes)||!['LIVE','DIE'].includes(result))throw Error('Kết quả kiểm tra không hợp lệ');return !!db.prepare(`UPDATE recovery_incidents SET recheck${minutes}=1,status=CASE WHEN ?='DIE' THEN 'unreachable' ELSE status END WHERE id=? AND status='active' AND recheck${minutes}=0`).run(result,id).changes},
  addEvent(x){db.prepare('INSERT OR IGNORE INTO recovery_events(id,incident_id,action,at,actor) VALUES(?,?,?,?,?)').run(x.id,x.incidentId,x.action,x.at,x.actor||'')},
  pendingEvents(){return db.prepare("SELECT * FROM recovery_events WHERE sync_status='pending' ORDER BY rowid").all()},
  claimEvent(id){return !!db.prepare("UPDATE recovery_events SET sync_status='sending' WHERE id=? AND sync_status='pending'").run(id).changes},
  eventStatus(id,status){if(!['pending','sending','sent','unknown'].includes(status))throw Error('Trạng thái không hợp lệ');db.prepare('UPDATE recovery_events SET sync_status=? WHERE id=?').run(status,id)}
 };
}
module.exports={createAlertStore};
