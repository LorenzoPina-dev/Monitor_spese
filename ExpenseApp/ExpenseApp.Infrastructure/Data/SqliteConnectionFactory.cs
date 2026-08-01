using ExpenseApp.Infrastructure.Security;
using Microsoft.Data.Sqlite;

namespace ExpenseApp.Infrastructure.Data;

/// <summary>
/// Responsabile della costruzione della connection string cifrata verso il database
/// SQLite/SQLCipher. Isola AppDbContext (e il resto dell'app) dai dettagli su dove
/// risiede il file fisico del DB e su come viene recuperata/iniettata la chiave AES-256.
/// </summary>
public interface ISqliteConnectionFactory
{
    /// <summary>
    /// Restituisce una connection string pronta all'uso, con la passphrase SQLCipher
    /// già valorizzata (recuperata o generata da <see cref="ISecurityService"/>).
    /// </summary>
    Task<string> CreateEncryptedConnectionStringAsync();

    /// <summary>
    /// Percorso assoluto del file .db3 sul filesystem sandboxato dell'app
    /// (FileSystem.AppDataDirectory), non accessibile da altre applicazioni.
    /// </summary>
    string DatabaseFilePath { get; }
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly ISecurityService _securityService;

    public SqliteConnectionFactory(ISecurityService securityService)
    {
        _securityService = securityService;
    }

    public string DatabaseFilePath => DatabasePathProvider.GetDatabaseFilePath();

    public async Task<string> CreateEncryptedConnectionStringAsync()
    {
        var passphrase = await _securityService.GetOrCreateDatabasePassphraseAsync().ConfigureAwait(false);

        // SqliteConnectionStringBuilder non espone nativamente "Password" nella versione
        // standard di Microsoft.Data.Sqlite: la proprietà è abilitata a runtime dal
        // provider SQLitePCLRaw.bundle_e_sqlite3mc (registrato in MauiProgram tramite
        // SQLitePCL.Batteries_V2.Init / raw.SetProvider), che sostituisce l'engine SQLite
        // nativo con la variante SQLite3 Multiple Ciphers capace di interpretare PRAGMA key.
        //
        // Il Data Source è un URI "file:" con i parametri di query cipher=sqlcipher&legacy=4
        // (vedi SqlCipherConnectionStringHelper) invece di un semplice percorso: a differenza
        // del vecchio bundle_e_sqlcipher (dove SQLCipher era l'unico schema disponibile),
        // SQLite3 Multiple Ciphers richiede di selezionare esplicitamente lo schema SQLCipher
        // per restare compatibile con i database già creati dalla versione precedente dell'app.
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = SqlCipherConnectionStringHelper.BuildEncryptedDataSource(DatabaseFilePath),
            Mode = SqliteOpenMode.ReadWriteCreate,

            // Cache condivisa disattivata: ogni DbContext/connessione ha il proprio
            // handle, evitando lock contention indesiderata tra thread UI e background.
            Cache = SqliteCacheMode.Private,
            Password = passphrase,
        };

        return builder.ConnectionString;
    }
}
