using System.Globalization;

namespace TelegramControl.Client;

public static class SpendReport
{
    internal const string Divider="━━━━━━━━━━━━━━";
    internal static string Money(decimal amount)=>"$"+decimal.Round(amount,0,MidpointRounding.AwayFromZero).ToString("#,0",CultureInfo.InvariantCulture);
    internal static string Timestamp(DateTimeOffset time)=>time.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm:ss",CultureInfo.InvariantCulture);

    public static DateTimeOffset? PendingSlot(DateTimeOffset now,DateTimeOffset? lastAttempt)
    {
        var local=now.ToOffset(TimeSpan.FromHours(7));
        var minutesLate=(local.Minute+10)%15;
        if(minutesLate>=10)return null;
        var slot=new DateTimeOffset(local.Year,local.Month,local.Day,local.Hour,local.Minute,0,local.Offset).AddMinutes(-minutesLate);
        return lastAttempt>=slot?null:slot;
    }

    public static string Build(IEnumerable<(string Name,Personal.SheetBalance[] Rows)> sources,DateTimeOffset checkedAt)
    {
        var totals=sources.Select(source=>(
            source.Name,
            Today:source.Rows.Sum(row=>row.TodaySpend),
            Balance:source.Rows.Sum(row=>row.Balance??0),
            Month:source.Rows.Sum(row=>row.MonthSpend),
            Top:source.Rows.Where(row=>row.TodaySpend>500).OrderByDescending(row=>row.TodaySpend).Take(10).ToArray()
        )).ToArray();
        var lines=new List<string>
        {
            "📊 Báo cáo chi tiêu hôm nay · Tất cả",
            "🕐 "+Timestamp(checkedAt),
            "Team Wayne - TM",
            Divider,
            "🗓️ Chi tiêu hôm nay: "+Money(totals.Sum(source=>source.Today)),
            "💰 Số dư còn lại: "+Money(totals.Sum(source=>source.Balance)),
            "🧾 Tổng chi tiêu tháng: "+Money(totals.Sum(source=>source.Month)),
            Divider,
            "👥 CHI TIÊU THEO TỪNG NGƯỜI"
        };
        foreach(var source in totals)
        {
            lines.Add("");
            lines.Add("👤 "+source.Name);
            lines.Add($"🗓️ Hôm nay: {Money(source.Today)} | 💰 Số dư: {Money(source.Balance)}");
            lines.Add("🧾 Tổng tháng: "+Money(source.Month));
        }
        lines.Add(Divider);
        lines.Add("🔥 KHÁCH ĐÃ CHI TIÊU TRÊN $500 HÔM NAY");
        foreach(var source in totals)
        {
            lines.Add("");
            lines.Add("👤 "+source.Name);
            lines.Add($"🔥 Chi tiêu > $500 · Top {source.Top.Length}");
            if(source.Top.Length==0)lines.Add("Không có");
            for(var i=0;i<source.Top.Length;i++)
            {
                var customer=source.Top[i];
                lines.Add($"{i+1}. {customer.Customer}");
                lines.Add("📆 Chi tiêu hôm nay: "+Money(customer.TodaySpend));
                lines.Add("💰 Số dư: "+Money(customer.Balance??0));
                if(i+1<source.Top.Length)lines.Add("");
            }
        }
        return string.Join('\n',lines);
    }

    public static string[] Split(string report)
    {
        var parts=new List<string>();
        while(report.Length>4096)
        {
            var end=report.LastIndexOf('\n',4096);
            if(end<=0)throw new ArgumentException("Tên khách hoặc nguồn quá dài để gửi Telegram.");
            parts.Add(report[..end]);
            report=report[(end+1)..];
        }
        if(!string.IsNullOrWhiteSpace(report))parts.Add(report);
        return parts.ToArray();
    }
}
