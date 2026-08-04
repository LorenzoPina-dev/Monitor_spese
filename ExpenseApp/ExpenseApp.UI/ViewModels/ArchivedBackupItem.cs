namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// Voce dell'archivio locale dei backup (AnalyticsPage, sezione Export/Import): ogni
/// export JSON/CSV viene salvato in FileSystem.AppDataDirectory/Backups oltre che
/// condiviso tramite Share, così resta disponibile per una re-importazione rapida anche
/// senza dover ripescare il file da un'app esterna (email, cloud storage...).
/// </summary>
public sealed class ArchivedBackupItem
{
    public required string FileName { get; init; }
    public required string FullPath { get; init; }
    public required DateTime CreatedAtLocal { get; init; }
    public required bool IsJson { get; init; }

    public string KindLabel => IsJson ? "Backup completo (JSON)" : "Spese (CSV)";
    public string CreatedAtLabel => CreatedAtLocal.ToString("g");
}
