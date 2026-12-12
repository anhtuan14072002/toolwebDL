using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TelegramControl.Personal;

public sealed record SheetsBridgeSettings(string Url,string Token)
{
    public SheetsBridgeSettings Validate()
    {
        var result=this with{Url=Url.Trim(),Token=Token.Trim()};
        if(!Uri.TryCreate(result.Url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="script.google.com"||!uri.IsDefaultPort||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0||!Regex.IsMatch(uri.AbsolutePath,"^/macros/s/[A-Za-z0-9_-]+/exec$"))throw new ArgumentException("Dán URL Apps Script dạng https://script.google.com/macros/s/…/exec.");
        if(!Regex.IsMatch(result.Token,"^[a-f0-9]{64}$"))throw new ArgumentException("Khóa cần đúng 64 ký tự từ TC_BRIDGE_TOKEN trong Script properties.");
        return result;
    }
}
public sealed class SheetsBridgeConnection : IDisposable
{
    public const string Protocol="telegram-control-sheets-v1";
    private readonly HttpClient http;
    private readonly PrivateFiles files;
    public SheetsBridgeSettings? Settings {get;private set;}
    public bool Configured=>Settings!=null;
    public SheetsBridgeConnection(PrivateFiles files,HttpMessageHandler? handler=null)
    {
        this.files=files;http=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(90)};Settings=files.ReadJson<SheetsBridgeSettings>("sheets-bridge.bin");
    }
    public void Save(SheetsBridgeSettings settings){settings=settings.Validate();files.WriteJson("sheets-bridge.bin",settings);Settings=settings;}
    private async Task<JsonDocument> Request(object body,CancellationToken token)
    {
        var settings=(Settings??throw new InvalidOperationException("Thiết lập Apps Script một lần trước khi đồng bộ.")).Validate();
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,settings.Url){Content=JsonContent.Create(body)};
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if(response.StatusCode is HttpStatusCode.Found or HttpStatusCode.SeeOther)
            {
                var redirect=response.Headers.Location;
                if(redirect is not {IsAbsoluteUri:true}||redirect.Scheme!="https"||redirect.Host!="script.googleusercontent.com"||!redirect.IsDefaultPort||redirect.UserInfo.Length>0)throw new InvalidOperationException("Chuyển hướng Apps Script không hợp lệ. Kiểm tra Web app: Execute as Me, quyền Anyone.");
                // ContentService redirects to a one-time GET; never forward the secret POST body.
                using var result=await http.GetAsync(redirect,HttpCompletionOption.ResponseHeadersRead,token);return await ReadResponse(result,token);
            }
            return await ReadResponse(response,token);
        }
        catch(HttpRequestException){throw new InvalidOperationException("Không nhận được phản hồi Apps Script. Kiểm tra mạng/URL; lần sau đối chiếu mã dòng trước khi ghi lại.");}
    }
    private static async Task<JsonDocument> ReadResponse(HttpResponseMessage response,CancellationToken token)
    {
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"Apps Script trả mã {(int)response.StatusCode}. Kiểm tra triển khai và thử lại.");
        await response.Content.LoadIntoBufferAsync(8*1024*1024,token);
        JsonDocument doc;try{doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));}catch(JsonException){throw new InvalidOperationException("Apps Script không trả JSON. Kiểm tra URL /exec, quyền Anyone và phiên bản triển khai.");}
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("protocol",out var protocol)||protocol.GetString()!=Protocol||!root.TryGetProperty("ok",out var ok)||ok.ValueKind is not (JsonValueKind.True or JsonValueKind.False)){doc.Dispose();throw new InvalidOperationException("Mã Apps Script chưa đúng phiên bản Telegram Control.");}
        if(!ok.GetBoolean())
        {
            var code=root.TryGetProperty("error",out var error)?error.GetString():"";doc.Dispose();
            throw new InvalidOperationException(code switch
            {
                "UNAUTHORIZED"=>"Khóa Apps Script không đúng hoặc đã đổi. Cập nhật TC_BRIDGE_TOKEN.",
                "NOT_CONFIGURED"=>"Chủ tool cần chạy configureBridge trong Apps Script một lần.",
                "WRONG_TARGET"=>"Link/gid không hợp lệ hoặc đích Log/Thông báo không khớp cấu hình Apps Script. Nếu thêm Balance, cập nhật cầu nối lên bản nhận link động một lần.",
                "WRONG_TEMPLATE"=>"Một bảng chưa đúng mẫu Balance/Log/Thông báo. Kiểm tra đúng tab và tiêu đề.",
                "CONFLICT"=>"Mã dòng trùng nhưng nội dung khác. Kiểm tra ghi chú/dữ liệu Log, không tự ghi đè.",
                "BUSY"=>"Apps Script đang xử lý yêu cầu khác. Chờ rồi đồng bộ lại.",
                "ROW_LIMIT"=>"Bảng vượt 50.000 dòng. Lưu trữ log cũ trước khi tiếp tục.",
                "BAD_REQUEST"=>"Dữ liệu gửi Apps Script không đúng mẫu hoặc quá lớn.",
                _=>"Apps Script chưa xử lý được bảng. Kiểm tra tài khoản chủ script có quyền xem Balance, quyền ghi Log/Thông báo và dịch vụ Google Sheets API."
            });
        }
        return doc;
    }
    private static object Target(SheetsSetup setup)
    {
        setup=setup.Normalize();if(!setup.Enabled||!setup.FixedTemplate)throw new ArgumentException("Dán và lưu đủ ba link trước khi đồng bộ.");
        return new{role=setup.Role,spreadsheetId=setup.SpreadsheetId,sheetId=setup.WorksheetId};
    }
    public async Task<SheetsSetup[]> Sources(SheetsSetup registry,CancellationToken token)
    {
        using var doc=await Request(new{protocol=Protocol,token=Settings?.Token,operation="sources",target=Target(registry)},token);
        var rows=doc.RootElement.GetProperty("result").GetProperty("sources");
        if(rows.GetArrayLength()>50000)throw new ArgumentException("Danh sách nguồn vượt 50.000 dòng.");
        var result=rows.EnumerateArray().Select(row=>new SheetsSetup{Role="balance",SourceName=row.TryGetProperty("name",out var name)?name.GetString()?.Trim()??"":"",SourceOwnerId=row.TryGetProperty("ownerUserId",out var owner)&&long.TryParse(owner.ToString(),out var ownerId)&&ownerId>0?ownerId:null,SpreadsheetId=row.GetProperty("spreadsheetId").GetString()!,WorksheetId=row.GetProperty("sheetId").GetInt32(),FixedTemplate=true,Enabled=true}.Normalize()).ToArray();
        if(result.Select(s=>(s.SpreadsheetId,s.WorksheetId)).Distinct().Count()!=result.Length)throw new ArgumentException("BOT-CONTROL có nguồn Balance bị lặp.");
        return result;
    }
    public async Task<SheetsSnapshot> Inspect(SheetsSetup[] setups,CancellationToken token,bool readSpend=false)
    {
        if(setups.Length!=3||setups.Select(s=>s.Role).Distinct().Count()!=3||setups.Select(s=>(s.SpreadsheetId,s.WorksheetId)).Distinct().Count()!=3)throw new ArgumentException("Cần ba loại bảng với ba tab khác nhau.");
        using var doc=await Request(new{protocol=Protocol,token=Settings?.Token,operation="inspect",targets=setups.Select(Target).ToArray()},token);var result=doc.RootElement.GetProperty("result");
        HashSet<string> Keys(string name)
        {
            var values=result.GetProperty(name);if(values.GetArrayLength()>50000)throw new ArgumentException("Số dòng log vượt giới hạn.");var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var value in values.EnumerateArray()){var key=value.GetString()??"";if(key.Length>160||!key.StartsWith("TelegramControl:",StringComparison.Ordinal))throw new ArgumentException("Apps Script trả mã dòng không hợp lệ.");keys.Add(key);}return keys;
        }
        return new(result.GetProperty("balanceTitle").GetString()!,GoogleSheetsConnection.ParseBalance(result.GetProperty("balanceValues"),readSpend),Keys("activityKeys"),Keys("notificationKeys"));
    }
    public async Task<int> Append(SheetsSetup setup,SheetLogRow[] rows,CancellationToken token)
    {
        if(setup.Role is not ("activity" or "notifications"))throw new ArgumentException("Không được ghi vào Balance.");var target=Target(setup);if(rows.Length==0)return 0;
        if(rows.Length>100||rows.Any(r=>r.Cells.Length!=6||r.Cells.Any(c=>c.Length>8192)||!r.Key.StartsWith("TelegramControl:",StringComparison.Ordinal)))throw new ArgumentException("Mỗi lần tối đa 100 dòng, 6 cột, ô tối đa 8192 ký tự.");
        using var doc=await Request(new{protocol=Protocol,token=Settings?.Token,operation="append",target,rows},token);var added=doc.RootElement.GetProperty("result").GetProperty("added").GetInt32();
        if(added<0||added>rows.Length)throw new InvalidOperationException("Apps Script trả số dòng ghi không hợp lệ.");return added;
    }
    public void Dispose()=>http.Dispose();
}
