using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

/// <summary>
/// Test funzionali di SearchService: verifica ogni filtro singolarmente e in combinazione,
/// oltre a ordinamento e paginazione dei risultati.
/// </summary>
public sealed class SearchServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private SearchService _sut = null!;
    private ExpenseService _expenseService = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _sut = new SearchService(_db);
        _expenseService = new ExpenseService(_db);

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();

        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(15m, "Spesa supermercato Esselunga", "Frutta e verdura", new DateTime(2025, 1, 5), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(60m, "Biglietto treno Milano", null, new DateTime(2025, 2, 10), _categoryB.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(200m, "Bolletta luce", "Fornitore Enel", new DateTime(2025, 3, 1), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(8m, "Caffè al bar", null, new DateTime(2025, 3, 15), _categoryA.Id));
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task SearchAsync_WithNoFilters_ReturnsAllExpensesPaginated()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(PageSize: 2, PageNumber: 1));

        result.TotalCount.Should().Be(4);
        result.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task SearchAsync_FiltersByTextInTitle()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(Text: "treno"));

        result.Items.Should().ContainSingle(e => e.Title.Contains("treno", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SearchAsync_FiltersByTextInDescription()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(Text: "Enel"));

        result.Items.Should().ContainSingle(e => e.Description != null && e.Description.Contains("Enel"));
    }

    [Fact]
    public async Task SearchAsync_FiltersByDateRange()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(
            DateFrom: new DateTime(2025, 3, 1), DateTo: new DateTime(2025, 3, 31)));

        result.TotalCount.Should().Be(2); // Bolletta luce + Caffè al bar
    }

    [Fact]
    public async Task SearchAsync_FiltersByCategory()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(CategoryId: _categoryB.Id));

        result.Items.Should().OnlyContain(e => e.CategoryId == _categoryB.Id);
    }

    [Fact]
    public async Task SearchAsync_FiltersByAmountRange()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(MinAmount: 10m, MaxAmount: 70m));

        result.Items.Should().OnlyContain(e => e.Amount >= 10m && e.Amount <= 70m);
        result.TotalCount.Should().Be(2); // Supermercato (15) + Treno (60)
    }

    [Fact]
    public async Task SearchAsync_CombinesMultipleFilters()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(
            CategoryId: _categoryA.Id,
            MinAmount: 0m,
            MaxAmount: 20m));

        result.Items.Should().OnlyContain(e => e.CategoryId == _categoryA.Id && e.Amount <= 20m);
        result.TotalCount.Should().Be(2); // Supermercato (15) + Caffè (8)
    }

    [Fact]
    public async Task SearchAsync_SortsByAmountAscending()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(
            SortBy: ExpenseSortField.Amount, Descending: false, PageSize: 50));

        result.Items.Select(e => e.Amount).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task SearchAsync_SortsByAmountDescending()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(
            SortBy: ExpenseSortField.Amount, Descending: true, PageSize: 50));

        result.Items.Select(e => e.Amount).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task SearchAsync_WithNoMatches_ReturnsEmptyPagedResult()
    {
        var result = await _sut.SearchAsync(new SearchExpensesQuery(Text: "nessuna corrispondenza xyz123"));

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task SearchAsync_FiltersByMonth_IndependentlyOfYear()
    {
        // Marzo compare sia nel seed 2025 (Bolletta luce, Caffè) sia in un anno diverso:
        // il filtro Month da solo (senza DateFrom/DateTo) deve prendere ENTRAMBI, a
        // conferma che è scollegato dall'anno (vedi MainViewModel.BuildSearchQuery).
        await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(500m, "Marzo anno diverso", null, new DateTime(2019, 3, 20), _categoryB.Id));

        var result = await _sut.SearchAsync(new SearchExpensesQuery(Month: 3, PageSize: 50));

        result.TotalCount.Should().Be(3); // Bolletta luce (2025-03) + Caffè (2025-03) + Marzo anno diverso (2019-03)
        result.Items.Should().OnlyContain(e => e.Date.Month == 3);
    }

    [Fact]
    public async Task SearchAsync_CombinesYearRangeAndMonth_RestrictsToThatSpecificMonth()
    {
        await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(500m, "Marzo anno diverso", null, new DateTime(2019, 3, 20), _categoryB.Id));

        var result = await _sut.SearchAsync(new SearchExpensesQuery(
            DateFrom: new DateTime(2025, 1, 1), DateTo: new DateTime(2025, 12, 31), Month: 3, PageSize: 50));

        result.TotalCount.Should().Be(2); // solo Marzo 2025, esclude Marzo 2019
        result.Items.Should().OnlyContain(e => e.Date.Year == 2025 && e.Date.Month == 3);
    }
}
