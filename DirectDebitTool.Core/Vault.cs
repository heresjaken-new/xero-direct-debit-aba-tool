using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DirectDebitTool.Core;

public sealed class WrongPassphraseException() : Exception("Incorrect passphrase (or the file is damaged).");

/// <summary>
/// Encrypted vault file format:
/// "DDTV" | version (1 byte) | PBKDF2 iterations (int32 LE) | salt (16) | nonce (12) | tag (16) | ciphertext.
/// Key = PBKDF2-SHA256(passphrase, salt, iterations) → 32 bytes; cipher = AES-256-GCM with the
/// header (magic..salt) as associated data so it can't be altered undetected.
/// </summary>
internal static class VaultFormat
{
    private static readonly byte[] Magic = "DDTV"u8.ToArray();
    private const byte FormatVersion = 1;
    public const int DefaultIterations = 600_000;
    public const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = 4 + 1 + 4 + SaltLength;

    public static byte[] DeriveKey(string passphrase, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Header(byte[] salt, int iterations)
    {
        var h = new byte[HeaderLength];
        Magic.CopyTo(h, 0);
        h[4] = FormatVersion;
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(5), iterations);
        salt.CopyTo(h, 9);
        return h;
    }

    public static (byte[] Salt, int Iterations) ReadHeader(byte[] file)
    {
        if (file.Length < HeaderLength + NonceLength + TagLength || !file.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("This isn't a client store file.");
        if (file[4] != FormatVersion)
            throw new InvalidDataException($"Client store version {file[4]} isn't supported by this version of the app.");
        int iterations = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(5));
        if (iterations is < 10_000 or > 10_000_000) throw new InvalidDataException("Client store header is damaged.");
        return (file.AsSpan(9, SaltLength).ToArray(), iterations);
    }

    public static byte[] Encrypt(byte[] key, byte[] salt, int iterations, byte[] plaintext)
    {
        var header = Header(salt, iterations);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var tag = new byte[TagLength];
        var cipher = new byte[plaintext.Length];
        using (var aes = new AesGcm(key, TagLength))
            aes.Encrypt(nonce, plaintext, cipher, tag, header);

        var output = new byte[header.Length + NonceLength + TagLength + cipher.Length];
        header.CopyTo(output, 0);
        nonce.CopyTo(output, HeaderLength);
        tag.CopyTo(output, HeaderLength + NonceLength);
        cipher.CopyTo(output, HeaderLength + NonceLength + TagLength);
        return output;
    }

    public static byte[] Decrypt(byte[] key, byte[] file)
    {
        var header = file.AsSpan(0, HeaderLength);
        var nonce = file.AsSpan(HeaderLength, NonceLength);
        var tag = file.AsSpan(HeaderLength + NonceLength, TagLength);
        var cipher = file.AsSpan(HeaderLength + NonceLength + TagLength);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, cipher, tag, plain, header);
        }
        catch (CryptographicException)
        {
            throw new WrongPassphraseException();
        }
        return plain;
    }
}

/// <summary>An unlocked vault. Holds the derived key (not the passphrase) until disposed.</summary>
public sealed class VaultSession : IDisposable
{
    private byte[] _key;
    private byte[] _salt;
    private int _iterations;

    public string FilePath { get; }
    public VaultData Data { get; }
    public const int BackupCount = 5;
    public const int MinPassphraseLength = 8;

    private VaultSession(string path, VaultData data, byte[] key, byte[] salt, int iterations)
    {
        FilePath = path; Data = data; _key = key; _salt = salt; _iterations = iterations;
    }

    public static VaultSession Create(string path, string passphrase, int iterations = VaultFormat.DefaultIterations)
    {
        if (File.Exists(path)) throw new IOException("A client store already exists.");
        CheckPassphrase(passphrase);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var salt = RandomNumberGenerator.GetBytes(VaultFormat.SaltLength);
        var session = new VaultSession(path, new VaultData(), VaultFormat.DeriveKey(passphrase, salt, iterations), salt, iterations);
        session.Save();
        return session;
    }

    public static VaultSession Open(string path, string passphrase)
    {
        var bytes = File.ReadAllBytes(path);
        var (salt, iterations) = VaultFormat.ReadHeader(bytes);
        var key = VaultFormat.DeriveKey(passphrase, salt, iterations);
        var plain = VaultFormat.Decrypt(key, bytes);
        try
        {
            var data = JsonSerializer.Deserialize<VaultData>(plain, SettingsStore.Json)
                ?? throw new InvalidDataException("Client store is empty.");
            return new VaultSession(path, data, key, salt, iterations);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void Save()
    {
        ObjectDisposedException.ThrowIf(_key.Length == 0, this);
        var plain = JsonSerializer.SerializeToUtf8Bytes(Data, SettingsStore.Json);
        try
        {
            FileUtil.WriteAtomic(FilePath, VaultFormat.Encrypt(_key, _salt, _iterations, plain), BackupCount);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public bool CheckCurrentPassphrase(string passphrase)
    {
        var k = VaultFormat.DeriveKey(passphrase, _salt, _iterations);
        try { return CryptographicOperations.FixedTimeEquals(k, _key); }
        finally { CryptographicOperations.ZeroMemory(k); }
    }

    /// <summary>
    /// Re-encrypts with a new passphrase. Older backups (.bak1–5) stay encrypted with the old passphrase.
    /// </summary>
    public void ChangePassphrase(string current, string newPassphrase)
    {
        if (!CheckCurrentPassphrase(current)) throw new WrongPassphraseException();
        CheckPassphrase(newPassphrase);
        var oldKey = _key; var oldSalt = _salt; var oldIterations = _iterations;
        _salt = RandomNumberGenerator.GetBytes(VaultFormat.SaltLength);
        _iterations = VaultFormat.DefaultIterations;
        _key = VaultFormat.DeriveKey(newPassphrase, _salt, _iterations);
        try
        {
            Save();
            CryptographicOperations.ZeroMemory(oldKey);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(_key);
            _key = oldKey; _salt = oldSalt; _iterations = oldIterations;
            throw;
        }
    }

    public static void CheckPassphrase(string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < MinPassphraseLength)
            throw new ArgumentException($"Passphrase must be at least {MinPassphraseLength} characters.");
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_key);
        _key = [];
    }
}

public sealed record LockInfo(string Machine, string User, int ProcessId, DateTime OpenedAtUtc);

/// <summary>
/// A plain "who has it open" marker beside the vault. It only warns — OneDrive can't give real locking —
/// so two PCs editing at once would otherwise create a OneDrive conflict copy.
/// </summary>
public sealed class VaultLock : IDisposable
{
    private readonly string _path;
    private readonly LockInfo _mine;

    private VaultLock(string path, LockInfo mine) { _path = path; _mine = mine; }

    /// <summary>Someone else's lock, or null if there's none (or it's a leftover from a crashed run on this PC).</summary>
    public static LockInfo? ReadOther(string path)
    {
        if (!File.Exists(path)) return null;
        LockInfo? info;
        try { info = JsonSerializer.Deserialize<LockInfo>(File.ReadAllText(path)); }
        catch { return null; }
        if (info == null) return null;

        if (string.Equals(info.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            if (info.ProcessId == Environment.ProcessId) return null;
            if (!ProcessIsRunning(info.ProcessId)) return null; // stale
        }
        return info;
    }

    private static bool ProcessIsRunning(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    public static VaultLock Acquire(string path)
    {
        var mine = new LockInfo(Environment.MachineName, Environment.UserName, Environment.ProcessId, DateTime.UtcNow);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(mine));
        return new VaultLock(path, mine);
    }

    public void Dispose()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var info = JsonSerializer.Deserialize<LockInfo>(File.ReadAllText(_path));
            if (info != null && info.Machine == _mine.Machine && info.ProcessId == _mine.ProcessId)
                File.Delete(_path);
        }
        catch
        {
            // Best effort: a leftover lock is detected as stale next time.
        }
    }
}
