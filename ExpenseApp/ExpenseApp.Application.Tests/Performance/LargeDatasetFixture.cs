using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using Xunit;

namespace ExpenseApp.Application.Tests.Performance;

/// <summary>
/// Fixture condivisa (creata UNA SOLA VOLTA per tutti i test della collection
/// "LargeDataset"): semina un dataset che rispecchia il requisito esplicito del progetto
/// — "oltre 10 anni di dati, 30.000+ spese" — una volta sola, perché la sola operazione
/// di seeding di 30.000 righe richiede alcuni secondi e ripeterla per ogni singolo [Fact]
/// renderebbe la suite di performance impraticabile da eseguire di frequente.
///
/// I test che condividono questa fixture devono essere di sola lettura rispetto ai dati
/// seminati (query, non scritture), per non introdurre dipendenze/ordine tra i test.
/// </summary>
public sealed class LargeDatasetFixture : IAsyncLifetime
{
    public const int TotalExpenses = 30_000;
    public const int YearsOfHistory = 10;

    public SqliteTestDatabase Database { get; private set; } = null!;
    public IReadOnlyList<Category> Categories { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Database = new SqliteTestDatabase();
        await Database.InitializeSchemaAsync();

        Categories = TestDataGenerator.BuildCategories(count: 10);
        await TestDataGenerator.SeedAsync(Database, Categories, TotalExpenses, YearsOfHistory);
    }

    public async Task DisposeAsync() => await Database.DisposeAsync();
}

[CollectionDefinition("LargeDataset")]
public sealed class LargeDatasetCollection : ICollectionFixture<LargeDatasetFixture>
{
    // Marker class: nessun corpo necessario, xUnit la usa solo per legare la fixture
    // al nome "LargeDataset" referenziato da [Collection("LargeDataset")].
}
