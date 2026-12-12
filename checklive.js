async function checkProfile(id,fetcher=fetch){
 if(typeof id!=='string'||!/^\d{1,32}$/.test(id))throw Error('ID trang cá nhân không hợp lệ');
 try{const response=await fetcher(`https://graph.facebook.com/${id}/picture?type=normal`,{redirect:'follow',signal:AbortSignal.timeout(15000)});const url=String(response.url||'');if(response.status===429||response.status===403)return {status:'UNKNOWN',reason:'Bị hạn chế truy cập hoặc giới hạn',rateLimited:true};if(response.status===401||response.status>=500||!url)return {status:'UNKNOWN',reason:'Dịch vụ không phản hồi hoặc yêu cầu xác thực'};return {status:url.includes('100x100')?'LIVE':'DIE'};}catch{return {status:'UNKNOWN',reason:'Lỗi mạng hoặc quá thời gian'}}
}
module.exports={checkProfile};
