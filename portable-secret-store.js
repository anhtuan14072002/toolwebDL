const {createCipheriv,createDecipheriv,randomBytes}=require('node:crypto');

function createPortableStore(keyHex){
  if(!/^[a-f0-9]{64}$/i.test(keyHex||''))throw Error('Khóa máy chủ phải gồm 64 ký tự hex.');
  const key=Buffer.from(keyHex,'hex');
  return {
    seal(value){
      const iv=randomBytes(12);
      const cipher=createCipheriv('aes-256-gcm',key,iv);
      const body=Buffer.concat([cipher.update(value,'utf8'),cipher.final()]);
      return 'v1:'+Buffer.concat([iv,cipher.getAuthTag(),body]).toString('base64');
    },
    open(value){
      if(!value.startsWith('v1:'))throw Error('Dữ liệu kết nối chưa được chuyển từ Windows.');
      const bytes=Buffer.from(value.slice(3),'base64');
      const decipher=createDecipheriv('aes-256-gcm',key,bytes.subarray(0,12));
      decipher.setAuthTag(bytes.subarray(12,28));
      return Buffer.concat([decipher.update(bytes.subarray(28)),decipher.final()]).toString('utf8');
    }
  };
}
module.exports={createPortableStore};
