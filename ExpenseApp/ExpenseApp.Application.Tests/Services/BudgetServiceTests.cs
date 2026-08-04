using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

/// <summary>
/// Test funzionali di BudgetService: upsert (Set crea se assente, aggiorna se già
/// presente per la stessa combinazione categoria/anno/mese), calcolo dello speso reale
/// da MonthlySummary, e cancellazione.
/// </summary>
public sealed class BudgetServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private BudgetService _sut = null!;
    private ExpenseService _expenseService = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _sut = new BudgetService(_db);
        _expenseService = new ExpenseService(_db);

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task SetBudgetAsync_WithNoExistingBudget_CreatesNewOne()
    {
        var result = await _sut.SetBudgetAsync(_categoryA.Id, 2025, 6, 300m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.LimitAmount.Should().Be(300m);
        result.Value.SpentAmount.Should().Be(0m); // nessuna spesa registrata ancora
    }

    [Fact]
    public async Task SetBudgetAsync_CalledTwiceForSameCategoryYearMonth_UpdatesInsteadOfDuplicating()
    {
        await _sut.SetBudgetAsync(_categoryA.Id, 2025, 6, 300m);
        var second = await _sut.SetBudgetAsync(_categoryA.Id, 2025, 6, 450m);

        second.IsSuccess.Should().BeTrue();
        second.Value!.LimitAmount.Should().Be(450m);

        var all = await _sut.GetBudgetsForMonthAsync(2025, 6);
        all.Should().ContainSingle(b => b.CategoryId == _categoryA.Id); // upsert, non duplicato
    }

    [Fact]
    public async Task SetBudgetAsync_WithUnknownCategory_ReturnsFailure()
    {
        var result = await _sut.SetBudgetAsync(Guid.NewGuid(), 2025, 6, 100m);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Categoria non trovata");
    }

    [Fact]
    public async Task GetBudgetsForMonthAsync_ComputesSpentAmountFromMonthlySummary()
    {
        await _sut.SetBudgetAsync(_categoryA.Id, 2025, 6, 200m);
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Spesa 1", null, new DateTime(2025, 6, 5), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(30m, "Spesa 2", null, new DateTime(2025, 6, 10), _categoryA.Id));

        var budgets = await _sut.GetBudgetsForMonthAsync(2025, 6);

        var budget = budgets.Should().ContainSingle().Subject;
        budget.SpentAmount.Should().Be(80m);
        budget.ProgressRatio.Should().BeApproximately(0.4, 0.0001); // 80/200
    }

    [Fact]
    public async Task GetBudgetsForMonthAsync_WithNoSpendingYet_ReturnsZeroSpentAmount_NotMissingRow()
    {
        await _sut.SetBudgetAsync(_categoryB.Id, 2025, 7, 150m);

        var budgets = await _sut.GetBudgetsForMonthAsync(2025, 7);

        // LEFT JOIN verso MonthlySummaries: il budget deve comparire comunque, con
        // SpentAmount = 0, non scomparire come farebbe un INNER JOIN.
        budgets.Should().ContainSingle(b => b.CategoryId == _categoryB.Id && b.SpentAmount == 0m);
    }

    [Fact]
    public async Task DeleteBudgetAsync_RemovesTheBudget()
    {
        var created = await _sut.SetBudgetAsync(_categoryA.Id, 2025, 6, 200m);

        var deleteResult = await _sut.DeleteBudgetAsync(created.Value!.Id);

        deleteResult.IsSuccess.Should().BeTrue();
        var budgets = await _sut.GetBudgetsForMonthAsync(2025, 6);
        budgets.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteBudgetAsync_WithUnknownId_ReturnsFailure()
    {
        var result = await _sut.DeleteBudgetAsync(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
    }
}
