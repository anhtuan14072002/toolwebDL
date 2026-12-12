// Persist startMs, alertsSent, recheck2, recheck5 and status with every change.
function alertDue(startMs, sentCount) {
  if (!Number.isFinite(startMs) || !Number.isInteger(sentCount) || sentCount < 0) throw new Error('Lịch cảnh báo không hợp lệ');
  if (sentCount >= 23) return null;
  return startMs + (sentCount < 3 ? sentCount * 60000 : 120000 + (sentCount - 2) * 600000);
}
function nextActions(state, now) {
  if (state.status !== 'active') return [];
  const actions = [];
  if (!state.recheck2 && now >= state.startMs + 120000) actions.push('recheck2');
  if (!state.recheck5 && now >= state.startMs + 300000) actions.push('recheck5');
  const due = alertDue(state.startMs, state.alertsSent);
  if (due !== null && now >= due) actions.push('alert');
  return actions;
}
function recordRecheck(state, minutes, status) {
  if (state.status !== 'active' || status === 'UNKNOWN') return state;
  if (![2,5].includes(minutes) || !['LIVE','DIE'].includes(status)) throw new Error('Kết quả kiểm tra không hợp lệ');
  return {...state, ['recheck'+minutes]:true, status:status==='DIE'?'unreachable':'active'};
}
function acknowledge(state, actor) {
  if (state.status !== 'active') return state;
  if (!actor?.id || !actor?.name || !Number.isFinite(actor.at)) throw new Error('Thông tin xác nhận không hợp lệ');
  return {...state, status:'acknowledged', ack:actor};
}
module.exports = { alertDue, nextActions, recordRecheck, acknowledge };
