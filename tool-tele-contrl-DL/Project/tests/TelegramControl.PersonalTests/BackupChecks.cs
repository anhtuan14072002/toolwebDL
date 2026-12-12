using System.IO;
using Microsoft.Data.Sqlite;
using TelegramControl.Personal;

internal static class BackupChecks
{
    internal static void RoundTrip(string directory, Action<bool, string> check)
    {
        var source = Path.Combine(directory, "source");
        var target = Path.Combine(directory, "target");
        var admin = new PrivateFiles(Path.Combine(source, "AdminV3"));
        var reader = new PrivateFiles(Path.Combine(source, "AdminV3", "reader"));
        var personal = new PrivateFiles(Path.Combine(source, "Personal"));
        admin.WriteJson("appearance.bin", true);
        reader.Write("telegram.session", [1, 2, 3]);
        personal.WriteJson("settings.bin", "personal settings");
        const string password = "synthetic-test-password";
        var backup = Path.Combine(directory, "app.tcbackup");

        var adminDb = Path.Combine(admin.DirectoryPath, "admin-v3.db");
        using (var connection = new SqliteConnection($"Data Source={adminDb};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE sample(value INTEGER); INSERT INTO sample VALUES (42);";
            command.ExecuteNonQuery();
            DataBackup.Export(source, backup, password);
        }

        var existing = new PrivateFiles(Path.Combine(target, "AdminV3"));
        existing.WriteJson("notification-bot.bin", "old token");
        try
        {
            DataBackup.StageImport(target, backup, "incorrect password");
            throw new Exception("Accepted a wrong backup password");
        }
        catch (InvalidDataException)
        {
            check(!Directory.Exists(target + ".restore"), "wrong password leaves no pending restore");
        }

        DataBackup.StageImport(target, backup, password);
        check(existing.ReadJson<string>("notification-bot.bin") == "old token", "staging preserves active data");
        var previous = DataBackup.ApplyPending(target);
        check(previous != null && File.Exists(Path.Combine(previous, "AdminV3", "notification-bot.bin")), "restore retains previous profile");
        check(existing.Read("notification-bot.bin") == null && existing.ReadJson<bool>("appearance.bin"), "restore replaces existing Admin data");
        check(new PrivateFiles(Path.Combine(target, "AdminV3", "reader")).Read("telegram.session")!.SequenceEqual(new byte[] { 1, 2, 3 }), "restores Reader session");
        check(new PrivateFiles(Path.Combine(target, "Personal")).ReadJson<string>("settings.bin") == "personal settings", "restores Personal settings");
        using var restored = new SqliteConnection($"Data Source={Path.Combine(target, "AdminV3", "admin-v3.db")};Pooling=False");
        restored.Open();
        using var read = restored.CreateCommand();
        read.CommandText = "SELECT value FROM sample";
        check(Equals(read.ExecuteScalar(), 42L), "backup includes recent SQLite WAL writes");
    }
}
