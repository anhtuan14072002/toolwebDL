using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TelegramControl.Personal;

public sealed record GoogleDesktopConfig(string ClientId,string ClientSecret)
{
    public static GoogleDesktopConfig Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        if(!doc.RootElement.TryGetProperty("installed",out var value)||!value.TryGetProperty("client_id",out var id)||!value.TryGetProperty("client_secret",out var secret)||id.ValueKind!=JsonValueKind.String||secret.ValueKind!=JsonValueKind.String)throw new ArgumentException("Chọn JSON OAuth loại Desktop app tải từ Google Cloud.");
        var result=new GoogleDesktopConfig(id.GetString()!,secret.GetString()!);
        if(!result.ClientId.EndsWith(".apps.googleusercontent.com",StringComparison.Ordinal)||result.ClientId.Length>256||result.ClientSecret.Length is <1 or >256)throw new ArgumentException("Cấu hình OAuth Desktop app không hợp lệ.");
        return result;
    }
}
public sealed record GoogleSession(string AccessToken,string RefreshToken,DateTime ExpiresUtc);
public sealed record SheetBalance(string Customer,decimal? Balance,bool Follow,decimal? Limit,int SourceRow)
{
    public string SourceSheet {get;init;}="";
    public decimal TodaySpend {get;init;}
    public decimal MonthSpend {get;init;}
}
public sealed record SheetLogRow(string Key,string[] Cells);
public sealed record SheetTarget(string SpreadsheetId,int SheetId,string Title);
public sealed record SheetsSnapshot(string BalanceTitle,SheetBalance[] Balances,HashSet<string> ActivityKeys,HashSet<string> NotificationKeys);

public sealed class GoogleSheetsConnection : IDisposable
{
    private const string Scope="https://www.googleapis.com/auth/spreadsheets";
    private readonly HttpClient http;
    private readonly PrivateFiles files;
    private GoogleSession? session;
    public bool HasSession=>session!=null;
    public GoogleSheetsConnection(PrivateFiles files,HttpMessageHandler? handler=null)
    {
        this.files=files;http=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(40)};
        session=files.ReadJson<GoogleSession>("google-session.bin");
    }
    public async Task Login(GoogleDesktopConfig config,Action<string> openBrowser,CancellationToken cancellationToken)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);timeout.CancelAfter(TimeSpan.FromMinutes(3));timeout.Token.ThrowIfCancellationRequested();
        var verifier=Base64Url(RandomNumberGenerator.GetBytes(32));var state=Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge=Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        // A loopback socket needs no Http.sys URL reservation or administrator rights.
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();var redirect=$"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var args=new Dictionary<string,string>{{"client_id",config.ClientId},{"redirect_uri",redirect},{"response_type","code"},{"scope",Scope},{"access_type","offline"},{"prompt","consent"},{"state",state},{"code_challenge",challenge},{"code_challenge_method","S256"}};
        openBrowser("https://accounts.google.com/o/oauth2/v2/auth?"+string.Join('&',args.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value))));
        using var client=await listener.AcceptTcpClientAsync(timeout.Token);await using var stream=client.GetStream();
        var buffer=new byte[8192];var count=0;var headers="";
        while(count<buffer.Length)
        {
            var read=await stream.ReadAsync(buffer.AsMemory(count),timeout.Token);if(read==0)break;count+=read;
            headers=Encoding.ASCII.GetString(buffer,0,count);if(headers.Contains("\r\n\r\n",StringComparison.Ordinal))break;
        }
        var first=headers.Split("\r\n",2)[0].Split(' ');var query=new Dictionary<string,string>();
        var valid=headers.Contains("\r\n\r\n",StringComparison.Ordinal)&&first.Length==3&&first[0]=="GET"&&first[1].StartsWith("/?",StringComparison.Ordinal);
        if(valid)foreach(var part in first[1][2..].Split('&'))
        {
            var pair=part.Split('=',2);
            if(pair.Length!=2||!query.TryAdd(Uri.UnescapeDataString(pair[0]),Uri.UnescapeDataString(pair[1].Replace('+',' ')))){valid=false;break;}
        }
        valid=valid&&query.GetValueOrDefault("state")==state&&!string.IsNullOrEmpty(query.GetValueOrDefault("code"));
        var message=Encoding.UTF8.GetBytes(valid?"Da nhan phan hoi Google. Quay lai Telegram Control de xem ket qua.":"Khong the xac minh dang nhap. Quay lai app va ket noi lai.");
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(valid?"200 OK":"400 Bad Request")}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {message.Length}\r\nConnection: close\r\n\r\n"),timeout.Token);await stream.WriteAsync(message,timeout.Token);
        if(!valid)throw new InvalidOperationException("Google chưa cấp quyền hoặc phản hồi đăng nhập không hợp lệ. Bấm Kết nối Google để thử lại.");
        await Exchange(config,new(){{"grant_type","authorization_code"},{"code",query["code"]},{"redirect_uri",redirect},{"code_verifier",verifier}},timeout.Token);
    }
    private static string Base64Url(byte[] bytes)=>Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    private async Task Exchange(GoogleDesktopConfig config,Dictionary<string,string> args,CancellationToken token)
    {
        args["client_id"]=config.ClientId;args["client_secret"]=config.ClientSecret;
        using var response=await http.PostAsync("https://oauth2.googleapis.com/token",new FormUrlEncodedContent(args),token);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Google không cấp/gia hạn phiên. Kiểm tra cấu hình OAuth và kết nối Google lại.");
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));var root=doc.RootElement;
        if(root.TryGetProperty("scope",out var scope)&&!scope.GetString()!.Split(' ').Contains(Scope))throw new InvalidOperationException("Chưa cấp quyền Google Sheets. Kết nối lại và cấp quyền đọc/ghi bảng.");
        var refresh=root.TryGetProperty("refresh_token",out var r)?r.GetString()!:args["grant_type"]=="refresh_token"?session?.RefreshToken??"":"";
        if(refresh.Length==0)throw new InvalidOperationException("Google chưa cấp phiên ngoại tuyến. Kết nối Google lại và cấp quyền.");
        var candidate=new GoogleSession(root.GetProperty("access_token").GetString()!,refresh,DateTime.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32()-60));
        files.WriteJson("google-session.bin",candidate);session=candidate;
    }
    public void Logout(){files.Delete("google-session.bin");session=null;}
    private async Task<JsonDocument> Request(HttpMethod method,string path,object? body,GoogleDesktopConfig config,CancellationToken token)
    {
        if(session==null)throw new InvalidOperationException("Bấm Kết nối Google một lần trước khi đồng bộ.");
        try
        {
            if(session.ExpiresUtc<=DateTime.UtcNow)await Exchange(config,new(){{"grant_type","refresh_token"},{"refresh_token",session.RefreshToken}},token);
            using var request=new HttpRequestMessage(method,"https://sheets.googleapis.com/v4/spreadsheets/"+path);
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",session!.AccessToken);if(body!=null)request.Content=JsonContent.Create(body);
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized=>"Phiên Google hết hiệu lực. Kết nối Google lại.",
                HttpStatusCode.Forbidden=>"Google từ chối quyền. Kiểm tra tài khoản có quyền xem Balance, chỉnh sửa Log/Thông báo và Sheets API đã bật.",
                HttpStatusCode.NotFound=>"Không tìm thấy bảng hoặc tài khoản Google chưa được chia sẻ bảng.",
                _=>$"Google Sheets trả mã {(int)response.StatusCode}. Chưa xác nhận ghi thành công; đồng bộ sau sẽ đối chiếu trước khi ghi lại."
            });
            await response.Content.LoadIntoBufferAsync(8*1024*1024,token);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        }
        catch(HttpRequestException){throw new InvalidOperationException("Không nhận được phản hồi Google. Kiểm tra mạng; không tự gửi lại lần ghi chưa rõ kết quả.");}
    }
    private async Task<SheetTarget> Resolve(SheetsSetup setup,GoogleDesktopConfig config,CancellationToken token)
    {
        setup=setup.Normalize();if(!setup.Enabled||!setup.FixedTemplate)throw new ArgumentException("Dán và lưu đủ ba link trước khi đồng bộ.");
        using var doc=await Request(HttpMethod.Get,setup.SpreadsheetId+"?fields=sheets.properties",null,config,token);
        foreach(var sheet in doc.RootElement.GetProperty("sheets").EnumerateArray())
        {
            var p=sheet.GetProperty("properties");if(p.GetProperty("sheetId").GetInt32()!=setup.WorksheetId)continue;
            if(p.GetProperty("sheetType").GetString()!="GRID")throw new ArgumentException("Tab được chọn không phải bảng ô thông thường.");
            return new(setup.SpreadsheetId,setup.WorksheetId!.Value,p.GetProperty("title").GetString()!);
        }
        throw new ArgumentException("Tab trong link không tồn tại. Mở đúng tab rồi sao chép lại link.");
    }
    private async Task<JsonDocument> Values(SheetTarget target,string range,GoogleDesktopConfig config,CancellationToken token)
        =>await Request(HttpMethod.Get,target.SpreadsheetId+"/values/"+Uri.EscapeDataString("'"+target.Title.Replace("'","''")+"'!"+range)+"?valueRenderOption=UNFORMATTED_VALUE",null,config,token);
    private static string[] Headers(string role)=>role switch
    {
        "activity"=>["Thời gian","Nhân viên","Khách hàng","Hành động","Trạng thái","Ghi chú"],
        "notifications"=>["Thời gian","Nhân viên","Khách hàng","Nội dung thông báo","Trạng thái","Ghi chú"],
        _=>throw new ArgumentException("Không được ghi vào bảng Balance.")
    };
    private async Task<HashSet<string>> LogKeys(SheetTarget target,string role,GoogleDesktopConfig config,CancellationToken token)
    {
        using(var header=await Values(target,"A1:F1",config,token))
        {
            var expected=Headers(role);
            if(!header.RootElement.TryGetProperty("values",out var rows)||rows.GetArrayLength()!=1||!Enumerable.Range(0,6).All(i=>Cell(rows[0],i)==expected[i]))throw new ArgumentException("Bảng Log/Thông báo chưa đúng mẫu 6 cột. Kiểm tra đúng tab và tiêu đề.");
        }
        var range=Uri.EscapeDataString("'"+target.Title.Replace("'","''")+"'!A2:A");
        using var notes=await Request(HttpMethod.Get,target.SpreadsheetId+"?ranges="+range+"&fields=sheets.data.rowData.values.note",null,config,token);
        var keys=new HashSet<string>(StringComparer.Ordinal);
        if(notes.RootElement.TryGetProperty("sheets",out var sheets))foreach(var sheet in sheets.EnumerateArray())
            if(sheet.TryGetProperty("data",out var data))foreach(var grid in data.EnumerateArray())
                if(grid.TryGetProperty("rowData",out var rows))foreach(var row in rows.EnumerateArray())
                    if(row.TryGetProperty("values",out var cells)&&cells.GetArrayLength()>0&&cells[0].TryGetProperty("note",out var note)&&note.GetString() is {} key&&key.StartsWith("TelegramControl:",StringComparison.Ordinal))keys.Add(key);
        return keys;
    }
    public async Task<SheetsSnapshot> Inspect(SheetsSetup[] setups,GoogleDesktopConfig config,CancellationToken token)
    {
        if(setups.Length!=3||setups.Select(s=>s.Role).Distinct().Count()!=3||setups.Select(s=>(s.SpreadsheetId,s.WorksheetId)).Distinct().Count()!=3)throw new ArgumentException("Cần đủ ba loại bảng với ba tab khác nhau.");
        var targets=new Dictionary<string,SheetTarget>();foreach(var setup in setups)targets.Add(setup.Role,await Resolve(setup,config,token));
        using var values=await Values(targets["balance"],"A1:I",config,token);
        if(!values.RootElement.TryGetProperty("values",out var rows))throw new ArgumentException("Balance đang trống.");
        var balances=ParseBalance(rows);
        return new(targets["balance"].Title,balances,await LogKeys(targets["activity"],"activity",config,token),await LogKeys(targets["notifications"],"notifications",config,token));
    }
    public async Task<int> Append(SheetsSetup setup,SheetLogRow[] rows,GoogleDesktopConfig config,CancellationToken token)
    {
        if(setup.Role is not ("activity" or "notifications"))throw new ArgumentException("Không được ghi vào bảng Balance.");
        if(rows.Length==0)return 0;
        if(rows.Length>100||rows.Any(r=>r.Cells.Length!=6||r.Cells.Any(c=>c.Length>8192)||!r.Key.StartsWith("TelegramControl:",StringComparison.Ordinal))||rows.Select(r=>r.Key).Distinct().Count()!=rows.Length)throw new ArgumentException("Mỗi lần ghi tối đa 100 dòng khác nhau, đúng 6 cột; ô tối đa 8192 ký tự.");
        var target=await Resolve(setup,config,token);var keys=await LogKeys(target,setup.Role,config,token);var pending=rows.Where(r=>!keys.Contains(r.Key)).ToArray();if(pending.Length==0)return 0;
        var data=pending.Select(r=>new {values=r.Cells.Select((cell,i)=>new {userEnteredValue=new {stringValue=cell},note=i==0?r.Key:""}).ToArray()}).ToArray();
        // Ponytail: one writer per local database. Atomic values+notes recover response loss; no distributed lock between independent OAuth clients.
        using var response=await Request(HttpMethod.Post,target.SpreadsheetId+":batchUpdate",new {requests=new[]{new {appendCells=new {sheetId=target.SheetId,rows=data,fields="userEnteredValue,note"}}}},config,token);
        return pending.Length;
    }
    public static SheetBalance[] ParseBalance(JsonElement values,bool readSpend=false)
    {
        var rows=values.EnumerateArray().ToArray();
        if(rows.Length>50000)throw new ArgumentException("Balance vượt 50.000 dòng.");
        string Header(int row,int column)=>string.Join(" ",Cell(rows[row],column).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        bool Matches(int column,string expected)=>Header(1,column).Equals(expected,StringComparison.OrdinalIgnoreCase)||(Header(0,column).Length==0&&Header(1,column).Length==0);
        if(rows.Length<2)throw new ArgumentException("Balance cần hai hàng tiêu đề.");
        var balanceHeader=Header(0,2).Contains("Số dư còn lại",StringComparison.OrdinalIgnoreCase)||Header(0,2).Equals("Balance",StringComparison.OrdinalIgnoreCase)&&Header(0,1).Equals("Total spend",StringComparison.OrdinalIgnoreCase);
        if(!balanceHeader||!Matches(7,"Theo dõi số dư")||!Matches(8,"Đã set limit"))throw new ArgumentException("Balance chưa đúng mẫu: C1 Số dư còn lại hoặc B1 Total spend/C1 Balance; H/I để trống hoặc Theo dõi số dư/Đã set limit; dữ liệu từ hàng 3.");
        var result=new List<SheetBalance>();
        for(var i=2;i<rows.Length;i++)
        {
            var name=Cell(rows[i],0).Trim();if(name.Length==0)continue;
            var follow=Cell(rows[i],7).Trim();
            var normalized=string.Join(" ",ReplyRules.Normalize(follow).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
            var watching=normalized is "follow" or "theo doi" or "theo doi so du" or "dang theo doi";
            if(normalized.Length>0&&!watching&&normalized!="unfollow")throw new ArgumentException($"Balance H{i+1}: cần follow/unfollow, theo dõi hoặc để trống.");
            var row=new SheetBalance(name,Number(rows[i],2,i+1),watching,Number(rows[i],8,i+1),i+1);
            if(readSpend)row=row with{TodaySpend=Number(rows[i],6,i+1)??0,MonthSpend=Number(rows[i],1,i+1)??0};
            result.Add(row);
        }
        return result.ToArray();
    }
    private static decimal? Number(JsonElement row,int index,int rowNumber)
    {
        var text=Cell(row,index).Trim();if(text.Length==0)return null;
        if(decimal.TryParse(text,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint|NumberStyles.AllowExponent,CultureInfo.InvariantCulture,out var number))return number;
        throw new ArgumentException($"Balance {"ABCDEFGHI"[index]}{rowNumber}: cần giá trị số thật; kiểm tra lỗi công thức/ô văn bản.");
    }
    private static string Cell(JsonElement row,int index)=>row.GetArrayLength()>index?row[index].ToString():"";
    public void Dispose()=>http.Dispose();
}
