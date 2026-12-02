using DirectDebitTool.Core;

namespace DirectDebitTool.App;

/// <summary>Shared state for the unlocked app: paths, settings and the open vault.</summary>
internal sealed class Workspace(AppPaths paths, AppSettings settings, VaultSession vault)
{
    public AppPaths Paths { get; } = paths;
    public AppSettings Settings { get; set; } = settings;
    public VaultSession Vault { get; } = vault;
    public List<Client> Clients => Vault.Data.Clients;
    public List<RunRecord> Runs => Vault.Data.Runs;

    public event Action? ClientsChanged;
    public event Action? RunsChanged;
    public event Action? SettingsChanged;

    public void SaveVault() => Vault.Save();
    public void NotifyClients() => ClientsChanged?.Invoke();
    public void NotifyRuns() => RunsChanged?.Invoke();
    public void NotifySettings() => SettingsChanged?.Invoke();
}
