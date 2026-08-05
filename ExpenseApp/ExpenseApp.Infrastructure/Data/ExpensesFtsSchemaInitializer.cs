using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ExpenseApp.Infrastructure.Data;

/// <summary>
/// Crea (in modo idempotente) la tabella virtuale FTS5 "Expenses_Fts" con tokenizer
/// <c>trigram</c>, i trigger che la tengono sincronizzata con "Expenses" ad ogni scrittura,
/// e ne esegue il backfill iniziale SOLO la prima volta che viene creata (rilevante per un
/// database già popolato da una versione precedente dell'app, priva di questa tabella).
///
/// Segue lo stesso pattern di MauiProgram.EnsureBudgetsTableExists: questo progetto non usa
/// migrazioni EF Core versionate (schema creato con context.Database.EnsureCreated), quindi
/// l'evoluzione dello schema avviene con DDL raw idempotente (IF NOT EXISTS equivalente,
/// tramite il controllo esplicito in <see cref="EnsureCreatedAsync"/>), sicuro da invocare ad
/// ogni avvio sia per i DB nuovi (dove sarà un no-op sui dati, la tabella non esiste ancora ma
/// "Expenses" è vuota) sia per quelli preesistenti con anni di spese già salvate.
///
/// PERCHÉ TRIGRAM E NON IL TOKENIZER DI DEFAULT (unicode61): il tokenizer standard indicizza
/// solo token/parole intere (o prefissi), non sottostringhe a metà parola — non riprodurrebbe
/// la stessa semantica "contiene ovunque" di LIKE '%testo%' che SearchService offre agli utenti
/// oggi (es. cercare "esa" non troverebbe più "Spesa"). Il tokenizer trigram spezza il testo in
/// triplette di caratteri consecutivi, e in cambio abilita query LIKE/GLOB dirette sulla tabella
/// FTS5 che SQLite ottimizza usando l'indice trigram al posto di uno scan completo — vedi
/// https://www.sqlite.org/fts5.html#the_trigram_tokenizer ("FTS5 tables that use the trigram
/// tokenizer also support indexed GLOB and LIKE pattern matching").
///
/// EXTERNAL CONTENT TABLE: "Expenses_Fts" non duplica il testo di Title/Description (content=
/// punta alla tabella "Expenses" reale), riducendo lo spazio occupato su disco rispetto a una
/// tabella FTS5 "a contenuto proprio" — a fronte della necessità di gestire esplicitamente i
/// trigger INSERT/UPDATE/DELETE sotto, dato che SQLite non li genera automaticamente per le
/// external content table.
/// </summary>
public static class ExpensesFtsSchemaInitializer
{
    private const string FtsTableName = "Expenses_Fts";

    public static async Task EnsureCreatedAsync(AppDbContext context, CancellationToken cancellationToken = default)
    {
        var connection = context.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await TableExistsAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            // Idempotente: tabella e trigger già presenti (creati da un avvio precedente).
            // Nessun bisogno di ri-eseguire il rebuild: i trigger la mantengono sincronizzata
            // ad ogni scrittura da quel momento in poi.
            return;
        }

        // Tutte le istruzioni DDL sotto girano in un'UNICA transazione: se una qualsiasi di
        // esse fallisce (es. il modulo FTS5, o lo specifico tokenizer trigram, non è
        // compilato nella libreria SQLite nativa della piattaforma corrente), il rollback
        // automatico (nessun Commit chiamato) garantisce che non resti alcuna traccia
        // parziale nello schema. Senza questa transazione, un fallimento a metà (es. la
        // CREATE VIRTUAL TABLE riesce ma una CREATE TRIGGER successiva fallisce) lascerebbe
        // la tabella creata ma SENZA trigger di sincronizzazione: TableExistsAsync la
        // troverebbe comunque presente al prossimo avvio e uscirebbe subito sopra, senza mai
        // più tentare di creare i trigger mancanti — la ricerca testuale resterebbe rotta
        // per sempre invece di poter essere ritentata da capo al riavvio successivo.
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, transaction, $"""
            CREATE VIRTUAL TABLE "{FtsTableName}" USING fts5(
                Title,
                Description,
                content='Expenses',
                content_rowid='rowid',
                tokenize='trigram'
            );
            """, cancellationToken).ConfigureAwait(false);

        // Trigger che tengono l'indice trigram sincronizzato con ogni scrittura su Expenses,
        // secondo il pattern standard SQLite per le FTS5 "external content" table (vedi
        // https://www.sqlite.org/fts5.html#external_content_tables): la riga speciale con
        // il nome della tabella FTS5 come primo valore ('delete') istruisce FTS5 a rimuovere
        // la voce corrispondente dall'indice invece di inserirla.
        await ExecuteAsync(connection, transaction, $"""
            CREATE TRIGGER "Expenses_Fts_ai" AFTER INSERT ON "Expenses" BEGIN
                INSERT INTO "{FtsTableName}"(rowid, Title, Description)
                VALUES (new.rowid, new."Title", COALESCE(new."Description", ''));
            END;
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, transaction, $"""
            CREATE TRIGGER "Expenses_Fts_ad" AFTER DELETE ON "Expenses" BEGIN
                INSERT INTO "{FtsTableName}"("{FtsTableName}", rowid, Title, Description)
                VALUES('delete', old.rowid, old."Title", COALESCE(old."Description", ''));
            END;
            """, cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, transaction, $"""
            CREATE TRIGGER "Expenses_Fts_au" AFTER UPDATE ON "Expenses" BEGIN
                INSERT INTO "{FtsTableName}"("{FtsTableName}", rowid, Title, Description)
                VALUES('delete', old.rowid, old."Title", COALESCE(old."Description", ''));
                INSERT INTO "{FtsTableName}"(rowid, Title, Description)
                VALUES (new.rowid, new."Title", COALESCE(new."Description", ''));
            END;
            """, cancellationToken).ConfigureAwait(false);

        // Backfill: popola l'indice trigram per le righe già esistenti in Expenses. Su un DB
        // nuovo (o su un dataset di test seminato DOPO la creazione di questi trigger) questa
        // istruzione è economica (Expenses è vuota in questo istante); è invece l'unico modo
        // per recuperare lo storico di un utente che aggiorna l'app da una versione precedente
        // a questa, dove i trigger non erano ancora attivi al momento di quelle scritture.
        await ExecuteAsync(
            connection,
            transaction,
            $"""INSERT INTO "{FtsTableName}"("{FtsTableName}") VALUES('rebuild');""",
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TableExistsAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @name;";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@name";
        parameter.Value = FtsTableName;
        command.Parameters.Add(parameter);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result) > 0;
    }

    private static async Task ExecuteAsync(DbConnection connection, DbTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
