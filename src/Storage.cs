using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace QuotaRail;

internal static class Storage
{
    public static string DirectoryPath => AppContext.BaseDirectory;
    public static string PreferencesPath => Path.Combine(DirectoryPath, "QuotaRail.settings.qrail");
    public static string CachePath => Path.Combine(DirectoryPath, "QuotaRail.cache.qrail");
    public static string ClaudePath => Path.Combine(DirectoryPath, "QuotaRail.claude.qrail");
    private static readonly byte[] Header = "QUOTARAIL-DPAPI1\n"u8.ToArray();
    private static readonly JsonSerializerOptions Options = new()
    {
        IgnoreReadOnlyProperties = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static Preferences LoadPreferences()
    {
        var path = LocalPath(PreferencesPath);
        if (File.Exists(path)) return Read<Preferences>(path)?.Validate() ?? throw new JsonException();

        // Read the 5.x settings once. The new application writes only in its own folder.
        var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuotaRail", "Data", "settings.json");
        var old = ReadFile(legacy, 1_048_576);
        Preferences preferences = new();
        if (old is not null)
        {
            try { preferences = (JsonSerializer.Deserialize<Preferences>(old, Options) ?? new()).Validate(); }
            finally { CryptographicOperations.ZeroMemory(old); }
        }
        Write(path, preferences);
        return preferences;
    }

    public static T? Read<T>(string path)
    {
        var payload = ReadFile(path, 1_064_960);
        if (payload is null) return default;
        if (!payload.AsSpan().StartsWith(Header)) throw new CryptographicException("Invalid QuotaRail data header.");
        var plain = Protect(payload[Header.Length..], decrypt: true);
        try { return JsonSerializer.Deserialize<T>(plain, Options); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public static void Write<T>(string path, T value)
    {
        path = LocalPath(path);
        var plain = JsonSerializer.SerializeToUtf8Bytes(value, Options);
        if (plain.Length > 1_048_576)
        {
            CryptographicOperations.ZeroMemory(plain);
            throw new IOException("QuotaRail storage limit reached.");
        }
        byte[] protectedBytes;
        try { protectedBytes = Protect(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(Header);
                file.Write(protectedBytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static byte[]? ReadFile(string path, int maximum)
    {
        try
        {
            using var file = OpenLocal(path);
            if (file.Length > maximum) throw new InvalidDataException("File exceeds read limit.");
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public static FileStream OpenLocal(string path) =>
        File.Open(LocalPath(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static string LocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('\\') || path.StartsWith('/') ||
            (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path))) throw new IOException("A local path is required.");
        string full = Path.GetFullPath(path, DirectoryPath);
        string root = Path.GetPathRoot(full) ?? "";
        if (root.Length != 3 || root[1] != ':' ||
            new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram or DriveType.CDRom) ||
            full.AsSpan(root.Length).Contains(':')) throw new IOException("A local disk is required.");
        string part = root;
        foreach (string segment in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            part = Path.Combine(part, segment);
            try
            {
                if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Symbolic paths are not supported.");
            }
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
        }
        return full;
    }

    private static byte[] Protect(byte[] bytes, bool decrypt = false)
    {
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var input = new Blob(bytes.Length, pin.AddrOfPinnedObject());
            const uint noPrompt = 1;
            var success = decrypt ? CryptUnprotectData(ref input, 0, 0, 0, 0, noPrompt, out var output) :
                CryptProtectData(ref input, null, 0, 0, 0, noPrompt, out output);
            if (!success) throw new CryptographicException("Windows DPAPI could not read or write this data.",
                new Win32Exception(Marshal.GetLastWin32Error()));
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                if (decrypt && output.Size > 0) Marshal.Copy(new byte[output.Size], 0, output.Data, output.Size);
                LocalFree(output.Data);
            }
        }
        finally { pin.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Blob(int Size, nint Data);
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(ref Blob source, string? description, nint entropy, nint reserved, nint prompt, uint flags, out Blob result);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob source, nint description, nint entropy, nint reserved, nint prompt, uint flags, out Blob result);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "QuotaRail";
    private static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, false);
    }
}

internal static class ClaudeBridge
{
    public static string Command => "'" + Environment.ProcessPath!.Replace('\\', '/').Replace("'", "'\"'\"'") + "' --claude-status";

    public static int Capture()
    {
        try
        {
            using var stream = Console.OpenStandardInput();
            using var payload = new MemoryStream();
            var buffer = new byte[4096];
            int count;
            while ((count = stream.Read(buffer)) > 0)
            {
                if (payload.Length + count > 256 * 1024) return 2;
                payload.Write(buffer, 0, count);
            }
            payload.Position = 0;
            using var json = JsonDocument.Parse(payload);
            var windows = UsageParser.Claude(json.RootElement);
            if (windows.Length > 0)
            {
                Storage.Write(Storage.ClaudePath, new QuotaReading(DateTimeOffset.UtcNow, windows));
                Console.Write(string.Join(" · ", windows.Select(window => $"{window.Label} {window.Value(false)}")));
            }
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { return 2; }
    }
}
