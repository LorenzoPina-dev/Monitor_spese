using Microsoft.Maui.Storage;

namespace ExpenseApp.Infrastructure.Data;

/// <summary>
/// Punto unico di verità per il percorso fisico del file di database SQLite/SQLCipher.
/// Condiviso tra <see cref="SqliteConnectionFactory"/> (che lo usa per aprire la
/// connessione) e <see cref="Security.SecurityService"/> (che lo usa per distinguere un
/// primo avvio genuino da un fallimento di lettura della chiave con un database già
/// esistente — vedi TESTING.md §2.3): centralizzarlo qui evita che le due classi
/// calcolino il path in modo indipendente e potenzialmente divergente.
/// </summary>
public static class DatabasePathProvider
{
    private const string DatabaseFileName = "expenseapp.db3";

    public static string GetDatabaseFilePath() =>
        Path.Combine(FileSystem.Current.AppDataDirectory, DatabaseFileName);
}
