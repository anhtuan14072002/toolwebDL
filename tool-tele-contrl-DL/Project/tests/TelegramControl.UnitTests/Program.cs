using TelegramControl.Contracts;

var count = 0;
void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); count++; }
foreach (var link in new[] { "https://t.me/examplegroup/123", "https://t.me/examplegroup/12/123", "https://t.me/c/123456/123", "https://t.me/c/123456/12/123",
    "https://t.me/c/123456/123?thread=12", "tg://resolve?domain=examplegroup&post=123&topic=12", "tg://privatepost?channel=123456&post=123&thread=12" })
    Check(TelegramLinks.IsValid(link), "valid " + link);
foreach (var link in new string?[] { null, "", "javascript:alert(1)", "file:///C:/Windows/notepad.exe", "http://t.me/examplegroup/123", "https://t.me.evil.com/examplegroup/123",
    "https://t.me@evil.com/examplegroup/123", "https://evil.com", "https://t.me/examplegroup", "https://t.me/share/url?url=evil", "https://t.me/examplegroup/0",
    "https://t.me/c/0/123", "https://t.me/c/123/-1", "https://t.me/c/123/456#evil", "https://t.me/c/123/456?url=evil", "https://t.me:8443/c/123/456",
    "https://t.me\\evil.com/123", "tg://proxy?server=evil", "tg://resolve?domain=examplegroup", "tg://resolve?domain=examplegroup&post=1&post=2",
    "tg://privatepost?channel=-1&post=123", "tg://resolve?domain=examplegroup&post=123&url=evil", "tg://resolve?domain=examplegroup&post=123&thread=abc" })
    Check(!TelegramLinks.IsValid(link), "reject " + link);
var user = new UserDto(1, "duong", "Dương", false, false, false, new AccessDto([1], ["ai.notification.view", "ai.resolve"], []));
Check(user.Can(1, "ai.resolve"), "global grant");
Check(!user.Can(2, "ai.resolve"), "no source");
Check(!user.Can(1, "ai.snooze"), "no action");
user = user with { Access = new AccessDto([1], ["ai.resolve"], [new OverrideDto(1, "ai.resolve", false), new OverrideDto(1, "ai.snooze", true), new OverrideDto(2, "ai.resolve", true)]) };
Check(!user.Can(1, "ai.resolve"), "override deny");
Check(user.Can(1, "ai.snooze"), "override allow");
Check(!user.Can(2, "ai.resolve"), "override cannot grant source");
Check((user with { IsAdmin = true }).Can(999, "system.manage"), "super admin");
Console.WriteLine($"PASS: {count} unit checks (links + effective access).");
