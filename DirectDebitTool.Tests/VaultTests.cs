using DirectDebitTool.Core;

namespace DirectDebitTool.Tests;

public class VaultTests : IDisposable
{
    private const int FastIterations = 10_000; // keep tests quick; the app uses 600,000
    private readonly string _dir = TestData.TempDir();
    private string VaultPath => Path.Combine(_dir, "Data", "vault.dat");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Round_trips_clients_and_runs()
    {
        using (var v = VaultSession.Create(VaultPath, "correct horse", FastIterations))
        {
            v.Data.Clients.Add(TestData.Client());
            v.Data.Runs.Add(new RunRecord { Name = "2026-12-15 run 1", ProcessingDate = new DateOnly(2026, 12, 15), TotalCents = 5500 });
            v.Save();
        }

        using var opened = VaultSession.Open(VaultPath, "correct horse");
        var c = Assert.Single(opened.Data.Clients);
        Assert.Equal("12345678", c.AccountNumber);
        Assert.Equal(new DateOnly(2026, 11, 1), c.DdrSignedDate);
        Assert.Equal(5500, Assert.Single(opened.Data.Runs).TotalCents);
    }

    [Fact]
    public void File_does_not_contain_plain_text()
    {
        using (var v = VaultSession.Create(VaultPath, "correct horse", FastIterations))
        {
            v.Data.Clients.Add(TestData.Client());
            v.Save();
        }
        var raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(VaultPath));
        Assert.DoesNotContain("12345678", raw);
        Assert.DoesNotContain("Example", raw);
    }

    [Fact]
    public void Wrong_passphrase_is_rejected()
    {
        VaultSession.Create(VaultPath, "correct horse", FastIterations).Dispose();
        Assert.Throws<WrongPassphraseException>(() => VaultSession.Open(VaultPath, "wrong horse"));
    }

    [Fact]
    public void Tampered_file_is_rejected()
    {
        VaultSession.Create(VaultPath, "correct horse", FastIterations).Dispose();
        var bytes = File.ReadAllBytes(VaultPath);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(VaultPath, bytes);
        Assert.Throws<WrongPassphraseException>(() => VaultSession.Open(VaultPath, "correct horse"));
    }

    [Fact]
    public void Short_passphrase_is_rejected() =>
        Assert.Throws<ArgumentException>(() => VaultSession.Create(VaultPath, "short", FastIterations));

    [Fact]
    public void Saves_keep_rolling_backups()
    {
        using var v = VaultSession.Create(VaultPath, "correct horse", FastIterations);
        for (int i = 0; i < 8; i++) v.Save();
        for (int i = 1; i <= VaultSession.BackupCount; i++) Assert.True(File.Exists($"{VaultPath}.bak{i}"));
        Assert.False(File.Exists($"{VaultPath}.bak{VaultSession.BackupCount + 1}"));
        Assert.False(File.Exists(VaultPath + ".tmp"));
    }

    [Fact]
    public void Passphrase_can_be_changed()
    {
        using (var v = VaultSession.Create(VaultPath, "correct horse", FastIterations))
        {
            Assert.Throws<WrongPassphraseException>(() => v.ChangePassphrase("nope nope", "battery staple"));
            v.ChangePassphrase("correct horse", "battery staple");
        }
        Assert.Throws<WrongPassphraseException>(() => VaultSession.Open(VaultPath, "correct horse"));
        VaultSession.Open(VaultPath, "battery staple").Dispose();
    }

    [Fact]
    public void Lock_from_this_process_is_not_reported_as_another_user()
    {
        var lockPath = Path.Combine(_dir, "Data", "vault.lock");
        using (VaultLock.Acquire(lockPath))
            Assert.Null(VaultLock.ReadOther(lockPath));
        Assert.False(File.Exists(lockPath));
    }

    [Fact]
    public void Lock_from_another_machine_is_reported()
    {
        var lockPath = Path.Combine(_dir, "vault.lock");
        File.WriteAllText(lockPath, System.Text.Json.JsonSerializer.Serialize(new LockInfo("OTHER-PC", "someone", 1234, DateTime.UtcNow)));
        Assert.Equal("OTHER-PC", VaultLock.ReadOther(lockPath)?.Machine);
    }
}
