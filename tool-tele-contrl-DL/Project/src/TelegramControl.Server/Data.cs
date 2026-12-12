using Microsoft.EntityFrameworkCore;
using TelegramControl.Contracts;

namespace TelegramControl.Server;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool IsAdmin { get; set; }
    public bool Locked { get; set; }
    public bool MustChangePassword { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTime? LockoutUntil { get; set; }
    public string AccessJson { get; set; } = "{\"SourceIds\":[],\"Permissions\":[],\"Overrides\":[]}";
    public AccessDto Access => System.Text.Json.JsonSerializer.Deserialize<AccessDto>(AccessJson)!;
    public UserDto Dto() => new(Id, Username, DisplayName, IsAdmin, Locked, MustChangePassword, Access);
}
public class Session
{
    public string Hash { get; set; } = "";
    public int UserId { get; set; }
    public DateTime ExpiresAt { get; set; }
}
public class Source
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}
public class ReplyTask
{
    public int Id { get; set; }
    public int SourceId { get; set; }
    public string Customer { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Preview { get; set; } = "";
    public string Status { get; set; } = "new";
    public string? Link { get; set; }
    public long? ChatId { get; set; }
    public int? MessageId { get; set; }
    public int? TopicId { get; set; }
    public string? PeerType { get; set; }
    public string? Username { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SnoozedUntil { get; set; }
    public int? AssignedTo { get; set; }
    public TaskDto Dto(string source) => new(Id, SourceId, source, Customer, Topic, Preview, Status, CreatedAt, SnoozedUntil, AssignedTo);
}
public class Audit
{
    public int Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Device { get; set; } = "";
}
public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<ReplyTask> Tasks => Set<ReplyTask>();
    public DbSet<Audit> Audits => Set<Audit>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>().HasIndex(x => x.Username).IsUnique();
        model.Entity<User>().Ignore(x => x.Access);
        model.Entity<Session>().HasKey(x => x.Hash);
        model.Entity<Session>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<ReplyTask>().HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
        model.Entity<ReplyTask>().HasOne<User>().WithMany().HasForeignKey(x => x.AssignedTo);
        model.Entity<ReplyTask>().HasIndex(x => new { x.SourceId, x.Status, x.CreatedAt });
        model.Entity<ReplyTask>().HasIndex(x => new { x.Status, x.SnoozedUntil });
        model.Entity<Audit>().HasIndex(x => x.At);
    }
}

