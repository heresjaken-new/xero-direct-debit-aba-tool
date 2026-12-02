using System.Text.Json;
using DirectDebitTool.Core;

namespace DirectDebitTool.Tests;

/// <summary>
/// Updating the app only replaces the exe, so settings.json and the vault written by one version must stay
/// readable by other versions. These tests pin that down.
/// </summary>
public class CompatibilityTests : IDisposable
{
    private readonly string _dir = TestData.TempDir();
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Settings_from_older_and_newer_versions_still_load()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """
            {
              "BusinessName": "Test Business",
              "ApcaUserId": "123456",
              "BalancingMode": "SomeFutureMode",
              "DefaultProcessingDate": "Tomorrow",
              "AutoLockMinutes": 20,
              "SettingAddedInAFutureVersion": { "anything": [1, 2, 3] }
            }
            """);

        var s = SettingsStore.Load(path);

        Assert.Equal("Test Business", s.BusinessName);
        Assert.Equal(20, s.AutoLockMinutes);
        Assert.Equal(BalancingMode.Unbalanced, s.BalancingMode);                       // unknown → safe default
        Assert.Equal(ProcessingDateMode.NextBusinessDay, s.DefaultProcessingDate);     // old name → default
        Assert.True(s.CheckForUpdates);                                                // missing → default
    }

    [Fact]
    public void Settings_from_the_first_release_still_load()
    {
        // The shape of settings.json written by version 1.0.0, before later options existed.
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """
            {
              "BusinessName": "Test Business", "Abn": "", "FinancialInstitution": "XYZ", "UserName": "TEST BUSINESS",
              "ApcaUserId": "123456", "Description": "DIRECT DEBIT", "RemitterName": "TEST BUSINESS",
              "TraceBsb": "111-222", "TraceAccount": "333444555", "BalancingMode": "Balanced",
              "BalancingAccountTitle": "", "OutputFolder": "ABA Files", "DirectDebitReference": "Direct Debit",
              "AutoLockMinutes": 15, "DisclaimerVersion": 1
            }
            """);

        var s = SettingsStore.Load(path);

        Assert.Empty(s.Validate());
        Assert.Equal(BalancingMode.Balanced, s.BalancingMode);
        Assert.Equal(1, s.DisclaimerVersion);
        Assert.Equal("", s.XeroReportUrl);
    }

    [Fact]
    public void Enums_are_still_written_as_names()
    {
        var json = JsonSerializer.Serialize(TestData.Settings(BalancingMode.Balanced), SettingsStore.Json);
        Assert.Contains("\"BalancingMode\": \"Balanced\"", json);
        Assert.Contains("\"DefaultProcessingDate\": \"NextBusinessDay\"", json);
    }

    [Fact]
    public void Vault_contents_with_unknown_values_still_load()
    {
        var json = """
            {
              "Version": 1,
              "Clients": [ { "XeroContactName": "Example Client Pty Ltd", "AccountTitle": "Example", "Bsb": "000-111",
                             "AccountNumber": "12345678", "DdrSignedDate": "2026-11-01", "Active": true,
                             "FieldFromTheFuture": 42 } ],
              "Runs": [ { "Name": "2026-12-15 run 1", "ProcessingDate": "2026-12-15", "Status": "Archived",
                          "BalancingMode": "Unbalanced", "TotalCents": 5500, "Items": [] } ]
            }
            """;

        var data = JsonSerializer.Deserialize<VaultData>(json, SettingsStore.Json)!;

        Assert.Equal("12345678", Assert.Single(data.Clients).AccountNumber);
        Assert.Equal(RunStatus.Generated, Assert.Single(data.Runs).Status); // unknown status → default
    }
}
