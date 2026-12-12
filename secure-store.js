const {spawnSync}=require('node:child_process');

// Windows DPAPI protects saved data for the current Windows user account.
function transform(value, decrypt) {
  if(process.platform!=='win32') throw Error('Lưu kết nối tự động yêu cầu Windows.');
  const action=decrypt?'Unprotect':'Protect';
  const script=`[Console]::InputEncoding=[System.Text.Encoding]::UTF8;[Console]::OutputEncoding=[System.Text.Encoding]::UTF8;Add-Type -AssemblyName System.Security;$v=[Console]::In.ReadToEnd();$b=[Convert]::FromBase64String($v);$o=[System.Security.Cryptography.ProtectedData]::${action}($b,$null,[System.Security.Cryptography.DataProtectionScope]::CurrentUser);[Console]::Out.Write([Convert]::ToBase64String($o))`;
  const input=decrypt?value:Buffer.from(value,'utf8').toString('base64');
  const result=spawnSync('powershell.exe',['-NoProfile','-NonInteractive','-EncodedCommand',Buffer.from(script,'utf16le').toString('base64')],{input,encoding:'utf8',windowsHide:true,maxBuffer:8*1024*1024});
  if(result.error||result.status!==0||!result.stdout.trim())throw Error('Không thể bảo vệ hoặc mở dữ liệu bằng tài khoản Windows hiện tại.');
  return decrypt?Buffer.from(result.stdout.trim(),'base64').toString('utf8'):result.stdout.trim();
}
module.exports={seal:value=>transform(value,false),open:value=>transform(value,true)};
