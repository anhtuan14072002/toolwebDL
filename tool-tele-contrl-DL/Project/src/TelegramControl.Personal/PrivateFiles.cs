using System.Security.Cryptography;
using System.Text.Json;

namespace TelegramControl.Personal;

public sealed class PrivateFiles
{
    private readonly object gate = new();
    public string DirectoryPath { get; }
    public PrivateFiles(string directory) { DirectoryPath = Path.GetFullPath(directory); Directory.CreateDirectory(DirectoryPath); }
    public byte[]? Read(string name)
    {
        lock (gate)
        {
            var path = Path.Combine(DirectoryPath, name);
            return File.Exists(path) ? ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser) : null;
        }
    }
    public void Write(string name, byte[] content)
    {
        lock (gate)
        {
            var path = Path.Combine(DirectoryPath, name);
            var encrypted = ProtectedData.Protect(content, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path + ".tmp", encrypted);
            File.Move(path + ".tmp", path, true);
        }
    }
    public T? ReadJson<T>(string name) => Read(name) is { } bytes ? JsonSerializer.Deserialize<T>(bytes) : default;
    public void WriteJson<T>(string name, T value) => Write(name, JsonSerializer.SerializeToUtf8Bytes(value));
    public void Delete(string name)
    {
        lock (gate)
        {
            var path = Path.Combine(DirectoryPath, name); File.Delete(path); File.Delete(path + ".tmp");
        }
    }
}
