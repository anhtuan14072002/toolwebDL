using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using TelegramControl.Personal;

internal static class SheetsChecks
{
    private sealed class FakeGoogle:HttpMessageHandler
    {
        public List<(string Method,string Url,string Body)> Calls {get;}=[];
        public Dictionary<string,HashSet<string>> Keys {get;}=[];
        public bool LoseResponse;
        public bool WrongHeader;
        public HttpStatusCode Status=HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var body=request.Content==null?"":await request.Content.ReadAsStringAsync(cancellationToken);
            var url=request.RequestUri!.ToString();Calls.Add((request.Method.Method,url,body));
            object result;
            if(request.RequestUri.Host=="oauth2.googleapis.com")result=new{access_token="synthetic-access",refresh_token="synthetic-refresh",expires_in=3600,scope="https://www.googleapis.com/auth/spreadsheets"};
            else
            {
                if(Status!=HttpStatusCode.OK)return new(Status){Content=new StringContent("{}")};
                if(request.Headers.Authorization?.Parameter!="synthetic-access")throw new Exception("Missing API authorization");
                var book=request.RequestUri.AbsolutePath.Split('/')[3].Split(':')[0];if(!Keys.TryGetValue(book,out var keys))Keys[book]=keys=[];
                if(request.Method==HttpMethod.Post)
                {
                    using var json=JsonDocument.Parse(body);var append=json.RootElement.GetProperty("requests")[0].GetProperty("appendCells");
                    foreach(var row in append.GetProperty("rows").EnumerateArray())keys.Add(row.GetProperty("values")[0].GetProperty("note").GetString()!);
                    if(LoseResponse){LoseResponse=false;throw new HttpRequestException("Synthetic response loss; synthetic-refresh");}
                    result=new{replies=Array.Empty<object>()};
                }
                else if(url.Contains("/values/"))
                {
                    var range=Uri.UnescapeDataString(request.RequestUri.AbsolutePath);
                    result=range.EndsWith("A1:I",StringComparison.Ordinal)?new{values=BalanceValues()}:new{values=new object[][]{new object[]{"Thời gian","Nhân viên","Khách hàng",WrongHeader?"Wrong":book=="notifications_test"?"Nội dung thông báo":"Hành động","Trạng thái","Ghi chú"}}};
                }
                else if(url.Contains("ranges="))result=new{sheets=new[]{new{data=new[]{new{rowData=keys.Select(key=>new{values=new[]{new{note=key}}}).ToArray()}}}}};
                else result=new{sheets=new[]{new{properties=new{sheetId=42,title="Khách ' A",sheetType="GRID"}},new{properties=new{sheetId=7,title="Log",sheetType="GRID"}},new{properties=new{sheetId=9,title="Thông báo",sheetType="GRID"}}}};
            }
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(result))};
        }
    }
    private static object[][] BalanceValues()=>[
        ["","Tổng chi tiêu","Số dư còn lại của khách hàng"],
        ["Tổng",999999,888888,"","","","","Theo dõi số dư","Đã set limit"],
        ["Khách A",0,-12.75,"","","","","follow",100.5],
        ["Khách B",0,0,"","","","","unfollow"],
        ["Khách A",0,23.125,"","","","","follow",0]
    ];
    private sealed class FakeScript(FakeGoogle api):HttpMessageHandler
    {
        public List<(string Method,string Url,string Body)> Calls {get;}=[];
        public bool EvilRedirect;
        public string? Error;
        private string reply="";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var body=request.Content==null?"":await request.Content.ReadAsStringAsync(token);Calls.Add((request.Method.Method,request.RequestUri!.ToString(),body));
            if(request.Method==HttpMethod.Post)
            {
                using var doc=JsonDocument.Parse(body);var root=doc.RootElement;
                if(root.GetProperty("token").GetString()!=new string('a',64))throw new Exception("Wrong script token");
                object result;
                if(root.GetProperty("operation").GetString()=="sources")result=new{sources=new[]{new{spreadsheetId="registry_balance",sheetId=42}}};
                else if(root.GetProperty("operation").GetString()=="inspect")result=new{balanceTitle="Khách ' A",balanceValues=BalanceValues(),activityKeys=api.Keys["log_test"].ToArray(),notificationKeys=Array.Empty<string>()};
                else
                {
                    var target=root.GetProperty("target");if(target.GetProperty("role").GetString()=="balance")throw new Exception("Script Balance write");
                    var book=target.GetProperty("spreadsheetId").GetString()!;if(!api.Keys.TryGetValue(book,out var keys))api.Keys[book]=keys=[];
                    var count=0;foreach(var row in root.GetProperty("rows").EnumerateArray())if(keys.Add(row.GetProperty("key").GetString()!))count++;result=new{added=count};
                }
                reply=Error==null?JsonSerializer.Serialize(new{protocol=SheetsBridgeConnection.Protocol,ok=true,result}):JsonSerializer.Serialize(new{protocol=SheetsBridgeConnection.Protocol,ok=false,error=Error});
                var response=new HttpResponseMessage(HttpStatusCode.Found);response.Headers.Location=new Uri(EvilRedirect?"https://evil.invalid/steal":"https://script.googleusercontent.com/macros/echo?synthetic=1");return response;
            }
            return new(HttpStatusCode.OK){Content=new StringContent(reply)};
        }
    }
    public static async Task Run(string directory,Action<bool,string> check)
    {
        var link="https://docs.google.com/spreadsheets/d/sheet_test/edit?gid=1#gid=42";
        var setup=SheetsSetup.FromLink("balance",link);
        check(setup.SpreadsheetId=="sheet_test"&&setup.WorksheetId==42&&setup.FixedTemplate&&setup.CustomerIdColumn==""&&setup.BalanceColumn=="C","link-only mapping keeps exact gid, uses fixed balance columns and never invents customer IDs");
        check(SheetsSetup.FromLink("activity","https://docs.google.com/spreadsheets/d/sheet_test/edit").WorksheetId==0,"link without gid selects actual default tab zero");
        foreach(var invalid in new[]{"sheet_test","http://docs.google.com/spreadsheets/d/x/edit","https://docs.google.com.evil.test/spreadsheets/d/x/edit","https://docs.google.com/spreadsheets/d/x/edit#gid=-1","https://docs.google.com/spreadsheets/d/x/edit#gid=oops"})
        {
            try{SheetsSetup.FromLink("activity",invalid);throw new Exception("Invalid URL accepted");}catch(ArgumentException){check(true,"link validation rejects "+invalid);}
        }
        using var store=new AdminStore(Path.Combine(directory,"sheets.db"));store.SaveSheets([setup,SheetsSetup.FromLink("activity",link),SheetsSetup.FromLink("notifications",link)]);
        try{store.SaveSheets([setup with{SpreadsheetId="changed"},setup with{Role="wrong"}]);throw new Exception("Bad transaction accepted");}catch(ArgumentException){check(store.Sheet("balance").SpreadsheetId=="sheet_test","three-link save validates all roles before changing existing configuration");}
        var logRows=store.SheetRows("activity","test-source",[]);
        check(logRows.Length==3&&logRows.All(r=>r.Cells.Length==6)&&store.SheetRows("activity","test-source",logRows.Select(r=>r.Key).ToHashSet()).Length==0,"export uses stable local source/event keys and six visible columns");
        var employee=store.SaveEmployee(new AdminEmployee{Name="Nhân viên thử"});store.SaveGroup(new(-77,"Nhóm thử",false));store.SaveAssignment(new(employee,-77,0,"Thủ công",true));
        var delivery=Guid.NewGuid().ToString();store.PrepareTestDelivery(delivery,123,employee,-77,0,"Nội dung thực sự đã gửi");store.CompleteTestDelivery(delivery,"sent",17);
        var notificationRows=store.SheetRows("notifications","test-source",[]);
        check(notificationRows.Length==2&&notificationRows.All(r=>r.Cells[1]=="Nhân viên thử"&&r.Cells[3]=="Nội dung thực sự đã gửi")&&notificationRows.Select(r=>r.Cells[4]).SequenceEqual(new[]{"Đang gửi","Đã gửi"}),"notification history exports persisted content/employee and distinct pending/sent evidence without inventing customer names");
        using var balanceDoc=JsonDocument.Parse(JsonSerializer.Serialize(BalanceValues()));var balance=GoogleSheetsConnection.ParseBalance(balanceDoc.RootElement);
        check(balance.Length==3&&balance[0].Balance==-12.75m&&balance[0].Limit==100.5m&&balance[0].SourceRow==3,"Balance starts at row three and preserves signed unformatted decimals instead of totals");
        check(balance[1].Balance==0&&balance[1].Limit==null&&!balance[1].Follow&&balance[2].Customer==balance[0].Customer,"blank limits stay unknown, zero stays zero and duplicate customer names are not merged");
        var blankHeaders=BalanceValues();blankHeaders[0][2]="Số dư còn lại\ncủa khách hàng";blankHeaders[1][7]="";blankHeaders[1][8]="";
        using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(blankHeaders)))check(GoogleSheetsConnection.ParseBalance(doc.RootElement).Length==3,"actual imported Balance permits empty H/I header cells and wrapped C1");
        var englishHeaders=BalanceValues();englishHeaders[0][1]="Total spend";englishHeaders[0][2]="Balance";
        using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(englishHeaders)))check(GoogleSheetsConnection.ParseBalance(doc.RootElement).Length==3,"actual Kieu/Hieu English Balance layout parses with identical column semantics");
        englishHeaders[0][1]="Other";
        using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(englishHeaders))){try{GoogleSheetsConnection.ParseBalance(doc.RootElement);throw new Exception("Arbitrary English layout allowed");}catch(ArgumentException){check(true,"English Balance header requires the confirmed Total spend layout");}}
        blankHeaders[1][7]="Wrong column";using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(blankHeaders))){try{GoogleSheetsConnection.ParseBalance(doc.RootElement);throw new Exception("Wrong header allowed");}catch(ArgumentException){check(true,"nonempty mismatched optional header still rejected");}}
        foreach(var cell in new[]{"#REF!","$12.30","12,30"})
        {
            var invalid=BalanceValues();invalid[2][2]=cell;using var doc=JsonDocument.Parse(JsonSerializer.Serialize(invalid));
            try{GoogleSheetsConnection.ParseBalance(doc.RootElement);throw new Exception("Bad number accepted");}catch(ArgumentException){check(true,"Balance rejects text/formula error instead of manufacturing a value: "+cell);}
        }
        var config=GoogleDesktopConfig.Parse("{\"installed\":{\"client_id\":\"synthetic.apps.googleusercontent.com\",\"client_secret\":\"synthetic-secret\"}}");
        try{GoogleDesktopConfig.Parse("{\"web\":{}}");throw new Exception("Web OAuth accepted");}catch(ArgumentException){check(true,"OAuth setup only accepts Google Desktop app configuration");}
        var setups=new[]{setup,SheetsSetup.FromLink("activity","https://docs.google.com/spreadsheets/d/log_test/edit#gid=7"),SheetsSetup.FromLink("notifications","https://docs.google.com/spreadsheets/d/notifications_test/edit#gid=9")};
        var files=new PrivateFiles(Path.Combine(directory,"google"));var fake=new FakeGoogle();
        using(var empty=new GoogleSheetsConnection(files,fake))
            try{await empty.Inspect(setups,config,default);throw new Exception("Missing login ignored");}catch(InvalidOperationException){check(fake.Calls.Count==0,"missing Google login stops before network requests");}
        files.WriteJson("google-session.bin",new GoogleSession("expired-access","synthetic-refresh",DateTime.UtcNow.AddHours(-1)));
        using var google=new GoogleSheetsConnection(files,fake);var snapshot=await google.Inspect(setups,config,default);
        check(snapshot.Balances.Length==3&&snapshot.BalanceTitle=="Khách ' A"&&fake.Calls[0].Url=="https://oauth2.googleapis.com/token"&&fake.Calls[0].Body.Contains("grant_type=refresh_token"),"Google restores DPAPI session and refreshes it without opening browser");
        check(fake.Calls.Any(c=>c.Url.Contains("UNFORMATTED_VALUE")&&Uri.UnescapeDataString(c.Url).Contains("'Khách '' A'!A1:I")),"direct Sheets API reads raw numbers and escapes worksheet names");
        var row=new SheetLogRow("TelegramControl:test:activity:1",["2026-11-16T00:00:00Z","Windows:test","=malicious()","Cập nhật","local",""]);
        check(await google.Append(setups[1],[row],config,default)==1&&await google.Append(setups[1],[row],config,default)==0,"append rereads event markers and skips rows already stored");
        using(var sent=JsonDocument.Parse(fake.Calls.Single(c=>c.Method=="POST"&&c.Url.Contains("batchUpdate")).Body))
        {
            var append=sent.RootElement.GetProperty("requests")[0].GetProperty("appendCells");
            check(append.GetProperty("sheetId").GetInt32()==7&&append.GetProperty("rows")[0].GetProperty("values")[2].GetProperty("userEnteredValue").GetProperty("stringValue").GetString()=="=malicious()","atomic append targets exact gid, stores literal text and dedup note in one request");
        }
        var before=fake.Calls.Count;
        try{await google.Append(setups[0],[row],config,default);throw new Exception("Balance write allowed");}catch(ArgumentException){check(fake.Calls.Count==before,"Balance remains read-only before network access");}
        fake.LoseResponse=true;var writes=fake.Calls.Count(c=>c.Method=="POST"&&c.Url.Contains("batchUpdate"));
        try{await google.Append(setups[1],[row with{Key="TelegramControl:test:activity:2"}],config,default);throw new Exception("Response loss ignored");}catch(InvalidOperationException ex){check(!ex.Message.Contains("synthetic-refresh")&&fake.Calls.Count(c=>c.Method=="POST"&&c.Url.Contains("batchUpdate"))==writes+1,"transport failure is redacted and never blindly retries a write");}
        snapshot=await google.Inspect(setups,config,default);check(snapshot.ActivityKeys.Contains("TelegramControl:test:activity:2"),"next inspection recovers write committed before response loss");
        fake.WrongHeader=true;writes=fake.Calls.Count(c=>c.Method=="POST");
        try{await google.Append(setups[1],[row],config,default);throw new Exception("Wrong template ignored");}catch(ArgumentException){check(fake.Calls.Count(c=>c.Method=="POST")==writes,"wrong six-column template stops before any write");}fake.WrongHeader=false;
        fake.Status=HttpStatusCode.Forbidden;
        try{await google.Inspect(setups,config,default);throw new Exception("403 ignored");}catch(InvalidOperationException ex){check(ex.Message.Contains("quyền"),"direct API permission failure explains required account access");}fake.Status=HttpStatusCode.OK;
        check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(files.DirectoryPath,"google-session.bin"))).Contains("synthetic-refresh"),"refresh token is encrypted with Windows DPAPI");
        using(var reopened=new GoogleSheetsConnection(files,new FakeGoogle()))check(reopened.HasSession,"Google login session survives app restart");
        google.Logout();check(!google.HasSession&&files.Read("google-session.bin")==null,"Google logout removes stored session");
        var auth=new FakeGoogle();using var login=new GoogleSheetsConnection(files,auth);Task<HttpResponseMessage>? callback=null;Dictionary<string,string>? authorize=null;
        using var browser=new HttpClient();
        await login.Login(config,url=>
        {
            authorize=Args(new Uri(url).Query.TrimStart('?'));
            callback=browser.GetAsync(authorize["redirect_uri"]+"?code=synthetic-code&state="+authorize["state"]);
        },default);
        using var callbackResponse=await callback!;
        var tokenArgs=Args(auth.Calls.Single().Body);var challenge=Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(tokenArgs["code_verifier"]))).TrimEnd('=').Replace('+','-').Replace('/','_');
        check(login.HasSession&&callbackResponse.IsSuccessStatusCode&&authorize!["code_challenge"]==challenge&&authorize["code_challenge_method"]=="S256"&&authorize["state"].Length>30,"Google browser login uses loopback callback, random state and matching PKCE S256");
        check(tokenArgs["grant_type"]=="authorization_code"&&tokenArgs["code"]=="synthetic-code"&&tokenArgs["redirect_uri"].StartsWith("http://127.0.0.1:",StringComparison.Ordinal),"authorization code exchanged with exact redirect and no login secrets collected by app");
        var badStateHttp=new FakeGoogle();using var badState=new GoogleSheetsConnection(new PrivateFiles(Path.Combine(directory,"google-bad-state")),badStateHttp);
        try
        {
            await badState.Login(config,url=>{var args=Args(new Uri(url).Query.TrimStart('?'));callback=browser.GetAsync(args["redirect_uri"]+"?code=synthetic-code&state=wrong");},default);
            throw new Exception("Wrong state accepted");
        }
        catch(InvalidOperationException){using var rejected=await callback!;check(!badState.HasSession&&rejected.StatusCode==HttpStatusCode.BadRequest&&badStateHttp.Calls.Count==0,"mismatched OAuth state is rejected before token exchange");}
        using var canceled=new CancellationTokenSource();canceled.Cancel();
        try{await badState.Login(config,_=>throw new Exception("Canceled login opened browser"),canceled.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){check(true,"canceled Google login never opens browser or stores a session");}
        var scriptCode=TelegramControl.Client.AdminWindow.BuildBridgeScript(setups);
        check(!scriptCode.Contains("sheet_test")&&scriptCode.Contains("log_test")&&!scriptCode.Contains("__ACTIVITY_")&&!scriptCode.Contains("__NOTIFICATIONS_"),"EXE fixes only Log/Notification destinations; Balance and registry stay dynamic");
        var scriptHttp=new FakeScript(fake);using var bridge=new SheetsBridgeConnection(files,scriptHttp);
        try{await bridge.Inspect(setups,default);throw new Exception("Missing bridge setup ignored");}catch(InvalidOperationException){check(scriptHttp.Calls.Count==0,"Apps Script requires only its own setup and never attempts Google login");}
        bridge.Save(new("https://script.google.com/macros/s/synthetic/exec",new string('a',64)));
        check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(files.DirectoryPath,"sheets-bridge.bin"))).Contains(new string('a',64)),"Apps Script key is DPAPI protected independently of Google session");
        var scriptSnapshot=await bridge.Inspect(setups,default);
        check(scriptSnapshot.ActivityKeys.Contains(row.Key)&&await bridge.Append(setups[1],[row],default)==0,"switching Google to Apps Script recognizes previously written log markers");
        var third=row with{Key="TelegramControl:test:activity:3"};check(await bridge.Append(setups[1],[third],default)==1,"Apps Script records a new event through its selected endpoint");
        using var googleAgain=new GoogleSheetsConnection(files,fake);
        check((await googleAgain.Inspect(setups,config,default)).ActivityKeys.Contains(third.Key)&&await googleAgain.Append(setups[1],[third],config,default)==0,"switching Apps Script back to Google recognizes same markers and skips duplicate rows");
        check(scriptHttp.Calls.Where(c=>c.Method=="GET").All(c=>c.Body.Length==0&&!c.Url.Contains(new string('a',64))),"ContentService redirects do not receive the script secret in body or URL");
        scriptHttp.EvilRedirect=true;var calls=scriptHttp.Calls.Count;
        try{await bridge.Inspect(setups,default);throw new Exception("Unsafe script redirect followed");}catch(InvalidOperationException){check(scriptHttp.Calls.Count==calls+1,"Apps Script blocks redirect outside ContentService without forwarding secret");}scriptHttp.EvilRedirect=false;
        var dynamicBalance=SheetsSetup.FromLink("balance","https://docs.google.com/spreadsheets/d/unconfigured_balance/edit#gid=777");
        var registrySources=await bridge.Sources(SheetsSetup.FromLink("balance","https://docs.google.com/spreadsheets/d/registry/edit#gid=99"),default);
        check(registrySources.Length==1&&registrySources[0].Role=="balance"&&registrySources[0].SpreadsheetId=="registry_balance"&&registrySources[0].WorksheetId==42,"bridge converts registry results into validated Balance targets");
        var dynamicStart=scriptHttp.Calls.Count;await bridge.Inspect([dynamicBalance,setups[1],setups[2]],default);
        using(var payload=JsonDocument.Parse(scriptHttp.Calls[dynamicStart].Body))check(payload.RootElement.GetProperty("targets")[0].GetProperty("spreadsheetId").GetString()=="unconfigured_balance"&&payload.RootElement.GetProperty("targets")[0].GetProperty("sheetId").GetInt32()==777,"new Balance ID and exact gid go directly from saved link to existing bridge");
        scriptHttp.Error="UNAUTHORIZED";
        try{await bridge.Inspect(setups,default);throw new Exception("Wrong script token ignored");}catch(InvalidOperationException ex){check(ex.Message.Contains("Khóa"),"script authorization error is distinct from Google login failure");}
        var extra=SheetsSetup.FromLink("balance","https://docs.google.com/spreadsheets/d/extra_balance/edit#gid=99");
        check(TelegramControl.Client.AdminWindow.BuildBridgeScript([..setups,extra])==scriptCode&&!scriptCode.Contains("extra_balance"),"adding Balance needs no script source or deployment change");
        try{TelegramControl.Client.AdminWindow.BuildBridgeScript([..setups,setup]);throw new Exception("Duplicate target accepted");}catch(ArgumentException){check(true,"duplicate Balance targets rejected before deployment");}

    }
    private static Dictionary<string,string> Args(string text)=>text.Split('&').Select(p=>p.Split('=',2)).ToDictionary(p=>Uri.UnescapeDataString(p[0]),p=>Uri.UnescapeDataString(p[1].Replace('+',' ')));
}
