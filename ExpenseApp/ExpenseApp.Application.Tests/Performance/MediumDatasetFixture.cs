using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using Xunit;

namespace ExpenseApp.Application.Tests.Performance;

/// <summary>
/// Fixture condivisa da 10.000 spese (dimensione esplicitamente richiesta per lo stress
/// test "apertura completa dell'app": più realistica del dataset da 30.000 usato altrove
/// per isolare singole query, qui l'obiettivo è misurare il costo CUMULATIVO di caricare
/// insieme lista, grafico annuale, grafico mensile, heatmap, radar e budget — come
/// avviene realmente quando l'utente apre MainPage o AnalyticsPage).
///
/// Include anche alcuni Budget impostati (a differenza di LargeDatasetFixture): senza,
/// GetBudgetsForMonthAsync tornerebbe sempre una lista vuota e il suo tempo misurato non
/// sarebbe rappresentativo di un utilizzo reale dell'app.
/// </summary>
public sealed class MediumDatasetFixture : IAsyncLifetime
{
    public const int TotalExpenses = 1_000_000;
    public const int YearsOfHistory = 100;
    public const int CategoryCount = 12;

    public SqliteTestDatabase Database { get; private set; } = null!;
    public IReadOnlyList<Category> Categories { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Database = new SqliteTestDatabase();
        await Database.InitializeSchemaAsync();

        Categories = TestDataGenerator.BuildCategories(count: CategoryCount);
        await TestDataGenerator.SeedAsync(Database, Categories, TotalExpenses, YearsOfHistory);

        var budgetService = new BudgetService(Database);
        var targetYear = DateTime.Today.Year;
        var targetMonth = DateTime.Today.Month;
        foreach (var category in Categories.Take(5))
        {
            await budgetService.SetBudgetAsync(category.Id, targetYear, targetMonth, 500m);
        }
    }

    public async Task DisposeAsync() => await Database.DisposeAsync();
}

[CollectionDefinition("MediumDataset")]
public sealed class MediumDatasetCollection : ICollectionFixture<MediumDatasetFixture>
{
    // Marker class: nessun corpo necessario, vedi LargeDatasetFixture per lo stesso pattern.
}
