using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using ExpenseApp.Infrastructure.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExpenseApp.Application.Tests.Security;

/// <summary>
/// Verifica end-to-end che la cifratura SQLCipher (AES-256) sia REALMENTE applicata al
/// file fisico del database, non solo "configurata" nel codice. Non passa da
/// ISecurityService/SecureStorage (non disponibili in un host di test), ma esercita
/// direttamente lo stesso meccanismo che userebbe l'app reale: SqlCipherInitializer +
/// Microsoft.Data.Sqlite con la keyword "Password" nella connection string.
/// </summary>
public sealed class SqlCipherEncryptionTests : IAsyncLifetime
{
    // "SQLite format 3\0" è la firma (magic header) dei primi 16 byte di QUALSIASI
    // database SQLite non cifrato. Se un file cifrato con SQLCipher inizia con questi
    // stessi byte, la cifratura non sta avvenendo affatto: è il primo controllo,
    // grezzo ma inequivocabile, di "il dato è davvero al sicuro su disco".
    private static readonly byte[] PlainSqliteMagicHeader =
        "SQLite format 3\0"u8.ToArray();

    public Task InitializeAsync()
    {
        // Deve avvenire prima di QUALSIASI apertura di connessione SQLite in questo
        // processo di test: registra il provider SQLCipher al posto di quello standard.
        SqlCipherInitializer.EnsureInitialized();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task EncryptedDatabaseFile_DoesNotContainThePlaintextSqliteMagicHeader()
    {
        await using var db = new SqliteTestDatabase(passphrase: "correct-horse-battery-staple-256bit");
        await db.InitializeSchemaAsync();

        await using (var context = db.CreateDbContext())
        {
            context.Categories.Add(Category.Create("Test", "#4CAF50", "cart"));
            await context.SaveChangesAsync();
        }

        // Rilascia il lock sul file di QUESTA istanza (non i pool globali: vedi
        // SqliteTestDatabase.CloseConnectionAsync) prima di leggerne i byte grezzi da disco.
        await db.CloseConnectionAsync();

        var headerBytes = await ReadFirstBytesAsync(db.FilePath, PlainSqliteMagicHeader.Length);

        headerBytes.Should().NotEqual(PlainSqliteMagicHeader,
            "un database cifrato con SQLCipher non deve mai esporre l'header SQLite in chiaro sul disco");
    }

    [Fact]
    public async Task Database_OpenedWithCorrectPassphrase_AllowsFullReadWrite()
    {
        const string passphrase = "correct-horse-battery-staple-256bit";
        await using var db = new SqliteTestDatabase(passphrase);
        await db.InitializeSchemaAsync();

        var category = Category.Create("Alimentari", "#4CAF50", "cart");

        await using (var writeContext = db.CreateDbContext())
        {
            writeContext.Categories.Add(category);
            await writeContext.SaveChangesAsync();
        }

        await using var readContext = db.CreateDbContext();
        var reloaded = readContext.Categories.Single();
        reloaded.Name.Should().Be("Alimentari");
    }

    [Fact]
    public async Task Database_OpenedWithWrongPassphrase_FailsToRead()
    {
        const string correctPassphrase = "correct-horse-battery-staple-256bit";
        await using var db = new SqliteTestDatabase(correctPassphrase);
        await db.InitializeSchemaAsync();

        await using (var context = db.CreateDbContext())
        {
            context.Categories.Add(Category.Create("Alimentari", "#4CAF50", "cart"));
            await context.SaveChangesAsync();
        }

        // Rilascia il lock sul file di QUESTA istanza prima di riaprirlo con un'altra connessione.
        await db.CloseConnectionAsync();

        // Riapriamo lo STESSO file fisico con una passphrase diversa: SQLCipher deve
        // rifiutarsi di interpretarne il contenuto come un database valido.
        var wrongConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = SqlCipherConnectionStringHelper.BuildEncryptedDataSource(db.FilePath),
            Mode = SqliteOpenMode.ReadWrite,
            Password = "una-passphrase-completamente-diversa",
        }.ConnectionString;

        await using var wrongConnection = new SqliteConnection(wrongConnectionString);

        var act = async () =>
        {
            await wrongConnection.OpenAsync();
            await using var command = wrongConnection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Categories;";
            await command.ExecuteScalarAsync();
        };

        // SQLCipher, con una chiave errata, non riesce a decifrare le pagine e
        // restituisce un errore "file is not a database" (o equivalente) invece di
        // esporre dati leggibili: è la garanzia di confidenzialità richiesta.
        await act.Should().ThrowAsync<SqliteException>();
    }

    [Fact]
    public async Task Database_OpenedWithoutAnyPassphrase_FailsToReadEncryptedFile()
    {
        const string correctPassphrase = "correct-horse-battery-staple-256bit";
        await using var db = new SqliteTestDatabase(correctPassphrase);
        await db.InitializeSchemaAsync();

        await using (var context = db.CreateDbContext())
        {
            context.Categories.Add(Category.Create("Alimentari", "#4CAF50", "cart"));
            await context.SaveChangesAsync();
        }

        // Rilascia il lock sul file di QUESTA istanza prima di riaprirlo con un'altra connessione.
        await db.CloseConnectionAsync();

        var plainConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = db.FilePath,
            Mode = SqliteOpenMode.ReadWrite,
        }.ConnectionString; // nessuna Password: simula un tentativo di apertura "in chiaro"

        await using var plainConnection = new SqliteConnection(plainConnectionString);

        var act = async () =>
        {
            await plainConnection.OpenAsync();
            await using var command = plainConnection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Categories;";
            await command.ExecuteScalarAsync();
        };

        await act.Should().ThrowAsync<SqliteException>();
    }

    private static async Task<byte[]> ReadFirstBytesAsync(string filePath, int count)
    {
        await using var stream = File.OpenRead(filePath);
        var buffer = new byte[count];
        var totalRead = 0;
        while (totalRead < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead, count - totalRead));
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return buffer;
    }
}
