using System.Text.Json;
using System.Text.Json.Serialization;
using DirectDebitTool.Core;

namespace DirectDebitTool.Tests;

/// <summary>
/// Rebuilds known-good ABA files that were accepted by a real bank, byte for byte.
/// The files contain real bank details, so they live in DirectDebitTool.Tests/private/ (gitignored)
/// and these tests are skipped when that folder isn't there. Layout of private/fixture.json:
/// <code>
/// {
///   "settings": { ...same shape as settings.json... },
///   "processingDate": "2026-12-15",
///   "items": [ { "Bsb": "xxx-xxx", "AccountNumber": "...", "AccountTitle": "...", "AmountCents": 5500, "Reference": "INV-0001" } ],
///   "unbalancedFile": "example_unbalanced.aba",
///   "balancedFile": "example_balanced.aba"
/// }
/// </code>
/// </summary>
public class PrivateFixtureTests
{
    private sealed class Fixture
    {
        public AppSettings Settings { get; set; } = new();
        public DateOnly ProcessingDate { get; set; }
        public List<DebitItem> Items { get; set; } = [];
        public string? UnbalancedFile { get; set; }
        public string? BalancedFile { get; set; }
    }

    private static string? PrivateDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "DirectDebitTool.Tests", "private");
            if (Directory.Exists(candidate)) return candidate;
            if (dir.Name == "DirectDebitTool.Tests" && Directory.Exists(Path.Combine(dir.FullName, "private")))
                return Path.Combine(dir.FullName, "private");
        }
        return null;
    }

    private static (Fixture, string) Load()
    {
        var dir = PrivateDir();
        var json = dir == null ? null : Path.Combine(dir, "fixture.json");
        if (json == null || !File.Exists(json)) Assert.Skip("No private fixture (DirectDebitTool.Tests/private/fixture.json).");
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };
        return (JsonSerializer.Deserialize<Fixture>(File.ReadAllText(json!), options)!, dir!);
    }

    [Theory]
    [InlineData(BalancingMode.Unbalanced)]
    [InlineData(BalancingMode.Balanced)]
    public void Rebuilds_reference_file_byte_for_byte(BalancingMode mode)
    {
        var (f, dir) = Load();
        var name = mode == BalancingMode.Balanced ? f.BalancedFile : f.UnbalancedFile;
        if (string.IsNullOrEmpty(name) || !File.Exists(Path.Combine(dir, name))) Assert.Skip($"No {mode} reference file.");

        var settings = f.Settings.Clone();
        settings.BalancingMode = mode;
        var expected = File.ReadAllBytes(Path.Combine(dir, name));
        var actual = AbaWriter.ToBytes(DirectDebitFile.Build(settings, f.ProcessingDate, f.Items));

        if (!expected.SequenceEqual(actual))
        {
            // Point at the first difference without printing the account numbers.
            int i = 0;
            while (i < Math.Min(expected.Length, actual.Length) && expected[i] == actual[i]) i++;
            Assert.Fail($"{name}: first difference at byte {i} (line {i / 122 + 1}, column {i % 122 + 1}); "
                + $"expected length {expected.Length}, actual {actual.Length}.");
        }
    }
}
