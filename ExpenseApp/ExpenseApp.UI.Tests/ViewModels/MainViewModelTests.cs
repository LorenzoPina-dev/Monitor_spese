using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.Application.Services;
using ExpenseApp.Domain.Entities;
using ExpenseApp.UI.Tests.TestSupport;
using ExpenseApp.UI.ViewModels;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.UI.Tests.ViewModels;

/// <summary>
/// Test di MainViewModel eseguiti in un host XUnit "headless" (nessuna Shell MAUI in
/// esecuzione): sono quindi coperti solo i comandi che NON navigano (LoadExpenses,
/// Refresh, LoadMore, DeleteExpense). NavigateToAddExpenseCommand, NavigateToAnalyticsCommand
/// e EditExpenseCommand invocano Shell.Current.GoToAsync e richiedono una Shell realmente
/// istanziata: sono quindi esclusi da questa suite e vanno verificati manualmente o con un
/// test UI end-to-end (es. Appium/Maui.TestUtils) eseguito su un dispositivo/emulatore reale.
/// </summary>
public sealed class MainViewModelTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private ExpenseService _expenseService = null!;
    private SearchService _searchService = null!;
    private CategoryService _categoryService = null!;
    private MainViewModel _sut = null!;
    private Category _category = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _expenseService = new ExpenseService(_db);
        _sut = new MainViewModel(_expenseService, _searchService, _categoryService);

        _category = Category.Create("Alimentari", "#4CAF50", "cart");
        await using var context = _db.CreateDbContext();
        context.Categories.Add(_category);
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task LoadExpensesCommand_PopulatesCollectionFromFirstPage()
    {
        for (var i = 0; i < 5; i++)
        {
            await _expenseService.AddExpenseAsync(
                new CreateExpenseRequest(10m + i, $"Spesa {i}", null, DateTime.Today.AddDays(-i), _category.Id));
        }

        await _sut.LoadExpensesCommand.ExecuteAsync(null);

        _sut.Expenses.Should().HaveCount(5);
        _sut.IsBusy.Should().BeFalse();
        _sut.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadExpensesCommand_UpdatesTotalSpeseVisibili()
    {
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(10m, "A", null, DateTime.Today, _category.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(20m, "B", null, DateTime.Today, _category.Id));

        await _sut.LoadExpensesCommand.ExecuteAsync(null);

        _sut.TotalSpeseVisibili.Should().Be(30m);
    }

    [Fact]
    public async Task LoadMoreCommand_AppendsNextPage_WithoutClearingExisting()
    {
        for (var i = 0; i < 120; i++)
        {
            await _expenseService.AddExpenseAsync(
                new CreateExpenseRequest(1m, $"Spesa {i}", null, DateTime.Today.AddDays(-i), _category.Id));
        }

        await _sut.LoadExpensesCommand.ExecuteAsync(null); // pagina 1 (50 elementi)
        await _sut.LoadMoreCommand.ExecuteAsync(null);      // pagina 2 (altri 50)

        _sut.Expenses.Should().HaveCount(100);
        _sut.HasMorePages.Should().BeTrue(); // restano 20 elementi sulla pagina 3
    }

    [Fact]
    public async Task LoadMoreCommand_WhenNoMorePages_DoesNotDuplicateItems()
    {
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(10m, "Unica", null, DateTime.Today, _category.Id));

        await _sut.LoadExpensesCommand.ExecuteAsync(null);
        _sut.HasMorePages.Should().BeFalse();

        await _sut.LoadMoreCommand.ExecuteAsync(null); // no-op atteso

        _sut.Expenses.Should().HaveCount(1);
    }

    [Fact]
    public async Task DeleteExpenseCommand_RemovesItemFromCollectionAndDatabase()
    {
        var addResult = await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(10m, "Da eliminare", null, DateTime.Today, _category.Id));
        await _sut.LoadExpensesCommand.ExecuteAsync(null);
        var expenseDto = _sut.Expenses.Single();

        await _sut.DeleteExpenseCommand.ExecuteAsync(expenseDto);

        _sut.Expenses.Should().BeEmpty();
        (await _expenseService.GetByIdAsync(addResult.Value!.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteExpenseCommand_WithNullExpense_IsNoOp()
    {
        await _sut.DeleteExpenseCommand.ExecuteAsync(null);

        _sut.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task RefreshCommand_ReloadsFirstPage_AndResetsIsRefreshingWhenDone()
    {
        await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(10m, "Spesa", null, DateTime.Today, _category.Id));

        await _sut.RefreshCommand.ExecuteAsync(null);

        _sut.Expenses.Should().ContainSingle();
        // IsRefreshing viene azzerato nel blocco finally di LoadExpensesAsync (condiviso da
        // RefreshCommand): un valore rimasto a true bloccherebbe indefinitamente lo spinner
        // del RefreshView nella View reale.
        _sut.IsRefreshing.Should().BeFalse();
        _sut.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task LoadExpensesCommand_WhenServiceThrows_SetsErrorMessage_AndClearsBusyFlag()
    {
        // Verifica che il blocco catch generico di LoadExpensesAsync intercetti QUALUNQUE
        // eccezione proveniente dal Service (non solo esiti di dominio attesi come i
        // Result.Failure) e la traduca in un ErrorMessage leggibile, senza propagarla al
        // chiamante e senza lasciare IsBusy bloccato a true (che impedirebbe per sempre
        // ulteriori tentativi di caricamento, essendo usato come guardia in testa al comando).
        var failingViewModel = new MainViewModel(new ThrowingExpenseService(), null, null);

        await failingViewModel.LoadExpensesCommand.ExecuteAsync(null);

        failingViewModel.ErrorMessage.Should().Contain("Impossibile caricare le spese");
        failingViewModel.IsBusy.Should().BeFalse();
        failingViewModel.Expenses.Should().BeEmpty();
    }

    /// <summary>
    /// Stub minimale di IExpenseService che fa fallire deliberatamente
    /// GetExpensesPagedAsync: usato solo per il test di gestione errori sopra,
    /// per non dover simulare un guasto reale del database SQLite.
    /// </summary>
    private sealed class ThrowingExpenseService : IExpenseService
    {
        public Task<Result<ExpenseDto>> AddExpenseAsync(
            CreateExpenseRequest request, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<Result<ExpenseDto>> UpdateExpenseAsync(
            Guid expenseId, UpdateExpenseRequest request, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<Result> DeleteExpenseAsync(Guid expenseId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<ExpenseDto?> GetByIdAsync(Guid expenseId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<PagedResult<ExpenseDto>> GetExpensesPagedAsync(
            int pageNumber, int pageSize, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Guasto simulato del database.");

        public Task<PagedResult<ExpenseDto>> GetExpensesByDateRangeAsync(
            DateTime dateFrom, DateTime dateTo, int pageNumber, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }
}
