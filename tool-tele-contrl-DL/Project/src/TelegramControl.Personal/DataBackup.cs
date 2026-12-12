using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace TelegramControl.Personal;

public static class DataBackup
{
    private static readonly string[] Profiles = ["AdminV3", "AdminV3/reader", "Personal"];
    private static readonly byte[] Header = "TCBACKUP1"u8.ToArray();
    private static readonly Regex FileName = new(@"\A(?:[a-z][a-z0-9-]*\.bin|telegram\.session|admin-v3\.db|account-[0-9]+\.db)\z", RegexOptions.CultureInvariant);
    // ponytail: encryption buffers the archive in memory. Use chunked authenticated encryption if backups grow beyond 256 MiB.
    private const int MaxPayload = 256 * 1024 * 1024;
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16;

    public static void Export(string root, string destination, string password)
    {
        var relative = Path.GetRelativePath(root, destination);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Chọn nơi lưu bên ngoài thư mục dữ liệu của app.");

        using var payload = new MemoryStream();
        long total = 0;
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var profile in Profiles)
            {
                var directory = Path.Combine(root, profile);
                if (!Directory.Exists(directory)) continue;
                var files = new PrivateFiles(directory);
                foreach (var path in Directory.EnumerateFiles(directory))
                {
                    var name = Path.GetFileName(path);
                    if (!IsDataFile(name)) continue;
                    if (name.EndsWith(".db", StringComparison.Ordinal))
                    {
                        var temporary = Path.GetTempFileName();
                        try
                        {
                            using (var source = OpenDatabase(path, SqliteOpenMode.ReadOnly))
                            using (var snapshot = OpenDatabase(temporary, SqliteOpenMode.ReadWrite))
                                source.BackupDatabase(snapshot);
                            using var snapshotFile = File.OpenRead(temporary);
                            AddSize(ref total, snapshotFile.Length);
                            using var entry = archive.CreateEntry(profile + "/" + name).Open();
                            snapshotFile.CopyTo(entry);
                        }
                        finally { File.Delete(temporary); }
                    }
                    else if (files.Read(name) is { } bytes)
                    {
                        AddSize(ref total, bytes.Length);
                        using var entry = archive.CreateEntry(profile + "/" + name).Open();
                        entry.Write(bytes);
                    }
                }
            }
        }

        if (payload.Length > MaxPayload) throw new InvalidDataException("Bản sao lưu vượt quá 256 MiB.");
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var plaintext = payload.GetBuffer().AsSpan(0, (int)payload.Length);
        var ciphertext = new byte[plaintext.Length];
        using (var aes = CreateCipher(password, salt))
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Header);
        CryptographicOperations.ZeroMemory(plaintext);

        var output = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Open(output, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(Header);
                file.Write(salt);
                file.Write(nonce);
                file.Write(tag);
                file.Write(ciphertext);
                file.Flush(flushToDisk: true);
            }
            File.Move(output, destination, overwrite: true);
        }
        finally { File.Delete(output); }
    }

    public static void StageImport(string root, string source, string password)
    {
        using var file = File.OpenRead(source);
        var prefix = new byte[Header.Length + SaltSize + NonceSize + TagSize];
        if (file.Length <= prefix.Length || file.Length > prefix.Length + MaxPayload)
            throw new InvalidDataException("Kích thước file sao lưu không hợp lệ.");
        file.ReadExactly(prefix);
        if (!prefix.AsSpan(0, Header.Length).SequenceEqual(Header))
            throw new InvalidDataException("File không đúng định dạng sao lưu Telegram Control.");

        var ciphertext = new byte[(int)(file.Length - prefix.Length)];
        var plaintext = new byte[ciphertext.Length];
        file.ReadExactly(ciphertext);
        using (var aes = CreateCipher(password, prefix.AsSpan(Header.Length, SaltSize)))
        {
            try
            {
                aes.Decrypt(prefix.AsSpan(Header.Length + SaltSize, NonceSize), ciphertext,
                    prefix.AsSpan(Header.Length + SaltSize + NonceSize, TagSize), plaintext, Header);
            }
            catch (AuthenticationTagMismatchException)
            {
                throw new InvalidDataException("Sai mật khẩu hoặc file sao lưu đã bị thay đổi.");
            }
        }

        var pending = root + ".restore";
        var staging = pending + "." + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            using var archive = new ZipArchive(new MemoryStream(plaintext), ZipArchiveMode.Read);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in archive.Entries)
            {
                var separator = entry.FullName.LastIndexOf('/');
                if (separator < 0 || !Profiles.Contains(entry.FullName[..separator]) ||
                    !IsDataFile(entry.FullName[(separator + 1)..]) || !seen.Add(entry.FullName))
                    throw new InvalidDataException("Bản sao lưu chứa đường dẫn không hợp lệ hoặc bị trùng.");
                AddSize(ref total, entry.Length);
                var files = new PrivateFiles(Path.Combine(staging, entry.FullName[..separator]));
                var name = entry.FullName[(separator + 1)..];
                using var content = entry.Open();
                if (name.EndsWith(".db", StringComparison.Ordinal))
                {
                    var path = Path.Combine(files.DirectoryPath, name);
                    using (var output = File.Create(path)) content.CopyTo(output);
                    using var database = OpenDatabase(path, SqliteOpenMode.ReadOnly);
                    using var check = database.CreateCommand();
                    check.CommandText = "PRAGMA quick_check";
                    if (!Equals(check.ExecuteScalar(), "ok"))
                        throw new InvalidDataException("Bản sao lưu chứa SQLite bị lỗi.");
                }
                else
                {
                    var bytes = new byte[(int)entry.Length];
                    content.ReadExactly(bytes);
                    files.Write(name, bytes);
                    CryptographicOperations.ZeroMemory(bytes);
                }
            }
            Directory.Move(staging, pending);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    public static string? ApplyPending(string root)
    {
        var pending = root + ".restore";
        if (!Directory.Exists(pending)) return null;
        var previous = Directory.Exists(root) ? root + ".before-import-" + Guid.NewGuid().ToString("N") : null;
        if (previous != null) Directory.Move(root, previous);
        try { Directory.Move(pending, root); }
        catch
        {
            if (previous != null) Directory.Move(previous, root);
            throw;
        }
        return previous;
    }

    private static bool IsDataFile(string name) => FileName.IsMatch(name) &&
        Path.GetFileNameWithoutExtension(name) is not ("con" or "prn" or "aux" or "nul" or "com1" or "com2" or "com3" or
            "com4" or "com5" or "com6" or "com7" or "com8" or "com9" or "lpt1" or "lpt2" or "lpt3" or "lpt4" or "lpt5" or
            "lpt6" or "lpt7" or "lpt8" or "lpt9");

    private static void AddSize(ref long total, long length)
    {
        if (length > MaxPayload - total) throw new InvalidDataException("Bản sao lưu vượt quá 256 MiB.");
        total += length;
    }

    private static AesGcm CreateCipher(string password, ReadOnlySpan<byte> salt)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);
        try { return new AesGcm(key, TagSize); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static SqliteConnection OpenDatabase(string path, SqliteOpenMode mode)
    {
        var database = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        try { database.Open(); return database; }
        catch { database.Dispose(); throw; }
    }
}
