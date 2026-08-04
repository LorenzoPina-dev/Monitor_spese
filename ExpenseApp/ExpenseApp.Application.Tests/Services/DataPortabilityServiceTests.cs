using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

/// <summary>
/// Test funzionali di DataPortabilityService: round-trip export→import JSON (fedeltà dei
/// dati, upsert per Id, ricalcolo delle MonthlySummaries), e import CSV (creazione
/// automatica di categorie mancanti, tolleranza a righe malformate).
/// </summary>
public sealed class DataPortabilityServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private DataPortabilityService _sut = null!;
    private ExpenseService _expenseService = null!;
    private AnalyticsService _analyticsService = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _sut = new DataPortabilityService(_db);
        _expenseService = new ExpenseService(_db);
        _analyticsService = new AnalyticsService(_db);

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task ExportToJsonAsync_ThenImportIntoFreshDatabase_RestoresAllExpensesAndCategories()
    {
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Spesa 1", "Nota", new DateTime(2025, 6, 5), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(30m, "Spesa 2", null, new DateTime(2025, 6, 10), _categoryB.Id));

        var json = await _sut.ExportToJsonAsync();

        await using var freshDb = new SqliteTestDatabase();
        await freshDb.InitializeSchemaAsync();
        var freshSut = new DataPortabilityService(freshDb);

        var importResult = await freshSut.ImportFromJsonAsync(json);

        importResult.IsSuccess.Should().BeTrue();
        importResult.Value!.CategoriesCreated.Should().Be(2);
        importResult.Value.ExpensesCreated.Should().Be(2);

        var freshAnalytics = new AnalyticsService(freshDb);
        var total = await freshAnalytics.GetTotalForMonthAsync(2025, 6);
        total.Should().Be(80m); // MonthlySummaries ricalcolate correttamente dopo l'import
    }

    [Fact]
    public async Task ImportFromJsonAsync_CalledTwiceWithSameBundle_UpdatesInsteadOfDuplicating()
    {
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Spesa 1", null, new DateTime(2025, 6, 5), _categoryA.Id));
        var json = await _sut.ExportToJsonAsync();

        // FIX test: importare nello STESSO _db da cui si è esportato renderebbe anche la
        // PRIMA chiamata un "update" (categoria e spesa esistono già con lo stesso Id fin
        // dall'inizio), invalidando l'asserzione "il primo import crea". Un database VUOTO
        // e separato è l'unico modo per osservare davvero create→poi→update sullo stesso Id.
        await using var freshDb = new SqliteTestDatabase();
        await freshDb.InitializeSchemaAsync();
        var freshSut = new DataPortabilityService(freshDb);

        var first = await freshSut.ImportFromJsonAsync(json);
        var second = await freshSut.ImportFromJsonAsync(json);

        first.Value!.ExpensesCreated.Should().Be(1);
        second.Value!.ExpensesUpdated.Should().Be(1);
        second.Value.ExpensesCreated.Should().Be(0);

        var freshAnalytics = new AnalyticsService(freshDb);
        var total = await freshAnalytics.GetTotalForMonthAsync(2025, 6);
        total.Should().Be(50m); // nessun duplicato: stesso importo di prima, non raddoppiato
    }

    [Fact]
    public async Task ExportExpensesToCsvAsync_ThenImportIntoFreshDatabase_CreatesMissingCategoriesAndExpenses()
    {
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Spesa CSV", "Nota", new DateTime(2025, 6, 5), _categoryA.Id));

        var csv = await _sut.ExportExpensesToCsvAsync();

        await using var freshDb = new SqliteTestDatabase();
        await freshDb.InitializeSchemaAsync();
        var freshSut = new DataPortabilityService(freshDb);

        var importResult = await freshSut.ImportExpensesFromCsvAsync(csv);

        importResult.IsSuccess.Should().BeTrue();
        importResult.Value!.ExpensesCreated.Should().Be(1);
        importResult.Value.CategoriesCreated.Should().Be(1); // "Alimentari" non esisteva nel DB vuoto

        var freshAnalytics = new AnalyticsService(freshDb);
        var total = await freshAnalytics.GetTotalForMonthAsync(2025, 6);
        total.Should().Be(50m);
    }

    [Fact]
    public async Task ImportExpensesFromCsvAsync_WithMalformedRow_SkipsItAndReportsWarning_WithoutFailingWholeImport()
    {
        const string csv = "Data,Titolo,Descrizione,Importo,Categoria\n" +
                            "2025-06-05,Spesa valida,,50,Alimentari\n" +
                            "data-non-valida,Spesa scartata,,10,Alimentari\n";

        var result = await _sut.ImportExpensesFromCsvAsync(csv);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ExpensesCreated.Should().Be(1); // solo la riga valida
        result.Value.Warnings.Should().ContainSingle();
    }
}
