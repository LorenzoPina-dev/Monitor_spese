using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

/// <summary>
/// Test funzionali di DataPortabilityService: round-trip export→import JSON (fedeltà dei
/// dati, sostituzione completa invece di merge, ricalcolo delle MonthlySummaries), e import
/// CSV (creazione automatica di categorie mancanti, tolleranza a righe malformate).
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
    public async Task ImportFromJsonAsync_CalledTwiceWithSameBundle_ReplacesInsteadOfDuplicating()
    {
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Spesa 1", null, new DateTime(2025, 6, 5), _categoryA.Id));
        var json = await _sut.ExportToJsonAsync();

        await using var freshDb = new SqliteTestDatabase();
        await freshDb.InitializeSchemaAsync();
        var freshSut = new DataPortabilityService(freshDb);

        var first = await freshSut.ImportFromJsonAsync(json);
        var second = await freshSut.ImportFromJsonAsync(json);

        // Con la semantica "sostituzione completa" ogni import riparte da un DB vuoto (lo
        // svuota lui stesso prima di inserire): entrambe le chiamate riportano quindi
        // ExpensesCreated=1 (mai "Updated", che resta sempre 0 — non esiste più merge/upsert).
        first.Value!.ExpensesCreated.Should().Be(1);
        second.Value!.ExpensesCreated.Should().Be(1);
        second.Value.ExpensesUpdated.Should().Be(0);

        var freshAnalytics = new AnalyticsService(freshDb);
        var total = await freshAnalytics.GetTotalForMonthAsync(2025, 6);
        total.Should().Be(50m); // nessun duplicato: il secondo import ha SOSTITUITO, non sommato
    }

    [Fact]
    public async Task ImportFromJsonAsync_WithDataAlreadyPresent_ReplacesExpensesButLeavesCategoriesUntouched()
    {
        // _db contiene già _categoryA/_categoryB (da InitializeAsync) e la spesa aggiunta qui:
        // la spesa NON compare nel bundle importato sotto, quindi deve sparire (sostituzione
        // delle spese); _categoryA/_categoryB invece NON compaiono nel bundle e NON devono
        // sparire: le Categorie non vengono mai toccate dall'import (vedi commento XML su
        // ImportFromJsonAsync/ClearExpensesAsync — fix a seguito del bug segnalato: le
        // categorie diventavano grigie/sparivano ad ogni reimport).
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(999m, "Spesa da sostituire", null, new DateTime(2024, 1, 1), _categoryA.Id));

        var newCategory = Category.Create("Salute", "#FF5722", "medkit");
        var bundle = new ExportBundleDto(
            1,
            DateTime.UtcNow,
            new[] { new ExportedCategoryDto(newCategory.Id, newCategory.Name, newCategory.ColorHex, newCategory.IconName) },
            new[]
            {
                new ExportedExpenseDto(
                    Guid.NewGuid(), 20m, "Spesa nuova", null, new DateTime(2025, 3, 1), newCategory.Id,
                    DateTime.UtcNow, DateTime.UtcNow)
            },
            Array.Empty<ExportedBudgetDto>());
        var json = System.Text.Json.JsonSerializer.Serialize(bundle);

        var result = await _sut.ImportFromJsonAsync(json);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CategoriesCreated.Should().Be(1); // solo "Salute", nuova

        await using var context = _db.CreateDbContext();
        var categoryNames = await context.Categories.Select(c => c.Name).ToListAsync();
        var expenseTitles = await context.Expenses.Select(e => e.Title).ToListAsync();

        // Le categorie preesistenti restano TUTTE, invariate, accanto a quella nuova importata.
        categoryNames.Should().BeEquivalentTo(new[] { "Alimentari", "Trasporti", "Salute" });
        // Le spese invece sono state sostituite: quella vecchia è sparita, resta solo quella importata.
        expenseTitles.Should().BeEquivalentTo(new[] { "Spesa nuova" });

        var unchangedCategoryA = await context.Categories.SingleAsync(c => c.Id == _categoryA.Id);
        unchangedCategoryA.ColorHex.Should().Be("#4CAF50"); // colore originale, non sovrascritto
    }

    [Fact]
    public async Task ImportExpensesFromCsvAsync_WithCategoryAlreadyExisting_ReusesItInsteadOfCreatingGrayDuplicate()
    {
        // FIX per il bug segnalato: reimportare un CSV ricreava SEMPRE le categorie citate
        // per nome con un colore segnaposto grigio fisso ("#9E9E9E"), sovrascrivendo di fatto
        // il colore reale scelto dall'utente per categorie già esistenti. Il dizionario di
        // ImportExpensesFromCsvAsync ora parte precaricato dalle categorie del DB (per nome,
        // case-insensitive): una categoria già presente va riusata così com'è.
        const string csv = "Data,Titolo,Descrizione,Importo,Categoria\n" +
                            "2025-06-05,Spesa test,,50,Alimentari\n"; // "Alimentari" = _categoryA, colore #4CAF50

        var result = await _sut.ImportExpensesFromCsvAsync(csv);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CategoriesCreated.Should().Be(0); // "Alimentari" esisteva già: nessuna categoria nuova

        await using var context = _db.CreateDbContext();
        var categories = await context.Categories.ToListAsync();

        categories.Should().HaveCount(2); // _categoryA e _categoryB, nessun duplicato grigio
        categories.Single(c => c.Name == "Alimentari").ColorHex.Should().Be("#4CAF50"); // colore originale invariato

        var importedExpense = await context.Expenses.SingleAsync();
        importedExpense.CategoryId.Should().Be(_categoryA.Id); // riusa la categoria esistente, non una nuova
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
