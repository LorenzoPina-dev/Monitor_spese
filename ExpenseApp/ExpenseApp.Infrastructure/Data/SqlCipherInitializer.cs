using SQLitePCL;

namespace ExpenseApp.Infrastructure.Data;

/// <summary>
/// Registra il provider nativo SQLite3 Multiple Ciphers (bundle_e_sqlite3mc) presso SQLitePCLRaw,
/// sostituendo il motore SQLite "in chiaro" di default. Deve essere invocato UNA SOLA VOLTA, il
/// prima possibile nel ciclo di vita dell'app (in MauiProgram.CreateMauiApp, Fase 5), prima di
/// qualunque apertura di connessione SQLite.
///
/// MIGRAZIONE: prima registrava SQLitePCLRaw.bundle_e_sqlcipher (deprecato dal maintainer).
/// bundle_e_sqlite3mc, a differenza di bundle_e_sqlcipher, non attiva automaticamente lo schema
/// di cifratura SQLCipher: per default usa il proprio schema (ChaCha20). Lo schema SQLCipher va
/// quindi selezionato ESPLICITAMENTE per ogni connessione tramite i parametri URI
/// "cipher=sqlcipher&amp;legacy=4" nella connection string (vedi SqliteConnectionFactory e
/// SqliteTestDatabase) — non basta più la sola keyword "Password".
/// </summary>
public static class SqlCipherInitializer
{
    private static bool _initialized;
    private static readonly object Lock = new();

    public static void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (Lock)
        {
            if (_initialized)
            {
                return;
            }

            // Il pacchetto NuGet SQLitePCLRaw.bundle_e_sqlite3mc e' un bundle "batteries-included":
            // seleziona ed imposta GIA' da solo il provider nativo di SQLite3 Multiple Ciphers
            // corretto per la piattaforma corrente nel momento in cui viene chiamato
            // Batteries_V2.Init(). Lo schema di cifratura (SQLCipher, il default di SQLite3MC, o
            // altro) NON si sceglie qui: si sceglie per-connessione tramite i parametri URI nella
            // connection string (vedi SqliteConnectionFactory/SqliteTestDatabase). Non va (e non si
            // puo') chiamare manualmente raw.SetProvider(...): superfluo, Batteries_V2.Init() gia'
            // fa tutto il lavoro di selezione/registrazione del provider.
            Batteries_V2.Init();

            _initialized = true;
        }
    }
}

/// <summary>
/// Costruisce il Data Source (URI "file:") da passare a <see cref="Microsoft.Data.Sqlite.SqliteConnectionStringBuilder"/>
/// quando si usa il provider SQLite3 Multiple Ciphers (bundle_e_sqlite3mc, vedi
/// <see cref="SqlCipherInitializer"/>). A differenza del vecchio bundle_e_sqlcipher, questo
/// provider non seleziona automaticamente lo schema di cifratura SQLCipher: va richiesto
/// esplicitamente con i parametri di query "cipher=sqlcipher&amp;legacy=4" nell'URI del file,
/// per restare compatibile con i database già creati dalla versione precedente dell'app
/// (vedi SqliteConnectionFactory).
/// </summary>
public static class SqlCipherConnectionStringHelper
{
    public static string BuildEncryptedDataSource(string databaseFilePath)
    {
        if (string.IsNullOrWhiteSpace(databaseFilePath))
        {
            throw new ArgumentException("Il percorso del file di database non può essere vuoto.", nameof(databaseFilePath));
        }

        // Il percorso fisico va convertito in un URI "file:" valido (es. con gli spazi
        // percent-encoded) prima di appendere i parametri di query cipher/legacy: usare una
        // semplice concatenazione di stringa romperebbe i percorsi con caratteri speciali.
        var uri = new UriBuilder(new Uri(databaseFilePath, UriKind.Absolute))
        {
            Query = "cipher=sqlcipher&legacy=4",
        };

        return uri.Uri.AbsoluteUri;
    }
}
