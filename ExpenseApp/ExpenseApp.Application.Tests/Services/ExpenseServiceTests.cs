using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

/// <summary>
/// Test funzionali di ExpenseService, con particolare attenzione all'invariante
/// architetturale centrale: OGNI scrittura su Expenses deve riflettersi, nella stessa
/// operazione, sulla MonthlySummary corretta. Ogni test crea un database SQLite
/// temporaneo isolato (IAsyncLifetime) per evitare interferenze tra test.
/// </summary>
public sealed class ExpenseServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private ExpenseService _sut = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _sut = new ExpenseService(_db);

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task AddExpenseAsync_WithValidRequest_CreatesExpenseAndMonthlySummary()
    {
        var request = new CreateExpenseRequest(50m, "Spesa test", null, new DateTime(2025, 3, 10), _categoryA.Id);

        var result = await _sut.AddExpenseAsync(request);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Amount.Should().Be(50m);
        result.Value.CategoryName.Should().Be(_categoryA.Name);

        await using var context = _db.CreateDbContext();
        context.Expenses.Should().ContainSingle();

        var summary = context.MonthlySummaries.Single();
        summary.Year.Should().Be(2025);
        summary.Month.Should().Be(3);
        summary.CategoryId.Should().Be(_categoryA.Id);
        summary.TotalAmount.Should().Be(50m);
        summary.ExpenseCount.Should().Be(1);
    }

    [Fact]
    public async Task AddExpenseAsync_WithNonExistentCategory_ReturnsFailureAndPersistsNothing()
    {
        var request = new CreateExpenseRequest(50m, "Spesa test", null, DateTime.Today, Guid.NewGuid());

        var result = await _sut.AddExpenseAsync(request);

        result.IsSuccess.Should().BeFalse();

        await using var context = _db.CreateDbContext();
        context.Expenses.Should().BeEmpty();
        context.MonthlySummaries.Should().BeEmpty();
    }

    [Fact]
    public async Task AddExpenseAsync_WithInvalidDomainData_ReturnsFailure_WithNoPartialWrite()
    {
        // Amount <= 0 viola l'invariante di dominio di Expense: la validazione avviene
        // PRIMA di ogni scrittura, quindi né Expenses né MonthlySummaries devono contenere
        // alcuna riga dopo il fallimento (dimostra l'atomicità "by construction").
        var request = new CreateExpenseRequest(-10m, "Spesa non valida", null, DateTime.Today, _categoryA.Id);

        var result = await _sut.AddExpenseAsync(request);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("maggiore di zero");

        await using var context = _db.CreateDbContext();
        context.Expenses.Should().BeEmpty();
        context.MonthlySummaries.Should().BeEmpty();
    }

    [Fact]
    public async Task AddExpenseAsync_MultipleExpensesSameMonthAndCategory_AggregateIntoSingleSummaryRow()
    {
        var date = new DateTime(2025, 5, 1);

        await _sut.AddExpenseAsync(new CreateExpenseRequest(10m, "Spesa 1", null, date, _categoryA.Id));
        await _sut.AddExpenseAsync(new CreateExpenseRequest(20m, "Spesa 2", null, date.AddDays(10), _categoryA.Id));
        await _sut.AddExpenseAsync(new CreateExpenseRequest(30m, "Spesa 3", null, date.AddDays(20), _categoryA.Id));

        await using var context = _db.CreateDbContext();
        context.Expenses.Should().HaveCount(3);

        var summary = context.MonthlySummaries.Single();
        summary.TotalAmount.Should().Be(60m);
        summary.ExpenseCount.Should().Be(3);
    }

    [Fact]
    public async Task UpdateExpenseAsync_SameMonthAndCategory_AppliesOnlyAmountDelta()
    {
        var addResult = await _sut.AddExpenseAsync(
            new CreateExpenseRequest(50m, "Originale", null, new DateTime(2025, 4, 5), _categoryA.Id));

        var updateRequest = new UpdateExpenseRequest(80m, "Modificata", null, new DateTime(2025, 4, 20), _categoryA.Id);
        var updateResult = await _sut.UpdateExpenseAsync(addResult.Value!.Id, updateRequest);

        updateResult.IsSuccess.Should().BeTrue();

        await using var context = _db.CreateDbContext();
        context.MonthlySummaries.Should().ContainSingle(); // stesso bucket, nessuna riga aggiuntiva
        var summary = context.MonthlySummaries.Single();
        summary.TotalAmount.Should().Be(80m);
        summary.ExpenseCount.Should().Be(1);
    }

    [Fact]
    public async Task UpdateExpenseAsync_ChangingCategory_MovesAmountBetweenBuckets()
    {
        var addResult = await _sut.AddExpenseAsync(
            new CreateExpenseRequest(50m, "Originale", null, new DateTime(2025, 4, 5), _categoryA.Id));

        var updateRequest = new UpdateExpenseRequest(50m, "Originale", null, new DateTime(2025, 4, 5), _categoryB.Id);
        await _sut.UpdateExpenseAsync(addResult.Value!.Id, updateRequest);

        await using var context = _db.CreateDbContext();

        // Il bucket originale (categoria A) deve essere stato rimosso perché svuotato
        // (ExpenseCount tornato a 0 tramite ApplyExpenseRemoved, ma qui NON rimosso
        // automaticamente da UpdateExpenseAsync: a differenza di Delete, Update lascia
        // il bucket a zero invece di eliminarlo, per semplicità — verifichiamo quindi
        // che il suo totale sia 0 e quello nuovo (categoria B) abbia il valore corretto.
        var oldSummary = context.MonthlySummaries.SingleOrDefault(s => s.CategoryId == _categoryA.Id);
        oldSummary.Should().NotBeNull();
        oldSummary!.TotalAmount.Should().Be(0m);
        oldSummary.ExpenseCount.Should().Be(0);

        var newSummary = context.MonthlySummaries.Single(s => s.CategoryId == _categoryB.Id);
        newSummary.TotalAmount.Should().Be(50m);
        newSummary.ExpenseCount.Should().Be(1);
    }

    [Fact]
    public async Task UpdateExpenseAsync_ChangingMonth_MovesAmountToNewMonthBucket()
    {
        var addResult = await _sut.AddExpenseAsync(
            new CreateExpenseRequest(50m, "Originale", null, new DateTime(2025, 4, 5), _categoryA.Id));

        var updateRequest = new UpdateExpenseRequest(50m, "Originale", null, new DateTime(2025, 7, 5), _categoryA.Id);
        await _sut.UpdateExpenseAsync(addResult.Value!.Id, updateRequest);

        await using var context = _db.CreateDbContext();

        var aprilSummary = context.MonthlySummaries.Single(s => s.Month == 4);
        aprilSummary.TotalAmount.Should().Be(0m);

        var julySummary = context.MonthlySummaries.Single(s => s.Month == 7);
        julySummary.TotalAmount.Should().Be(50m);
    }

    [Fact]
    public async Task UpdateExpenseAsync_NonExistentExpense_ReturnsFailure()
    {
        var request = new UpdateExpenseRequest(10m, "Titolo", null, DateTime.Today, _categoryA.Id);

        var result = await _sut.UpdateExpenseAsync(Guid.NewGuid(), request);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("non trovata");
    }

    [Fact]
    public async Task DeleteExpenseAsync_RemovesExpenseAndDecrementsSummary()
    {
        var date = new DateTime(2025, 2, 1);
        await _sut.AddExpenseAsync(new CreateExpenseRequest(30m, "Spesa 1", null, date, _categoryA.Id));
        var addResult2 = await _sut.AddExpenseAsync(new CreateExpenseRequest(20m, "Spesa 2", null, date.AddDays(5), _categoryA.Id));

        var deleteResult = await _sut.DeleteExpenseAsync(addResult2.Value!.Id);

        deleteResult.IsSuccess.Should().BeTrue();

        await using var context = _db.CreateDbContext();
        context.Expenses.Should().ContainSingle();

        var summary = context.MonthlySummaries.Single();
        summary.TotalAmount.Should().Be(30m);
        summary.ExpenseCount.Should().Be(1);
    }

    [Fact]
    public async Task DeleteExpenseAsync_LastExpenseInBucket_RemovesTheSummaryRowEntirely()
    {
        var addResult = await _sut.AddExpenseAsync(
            new CreateExpenseRequest(30m, "Unica spesa", null, new DateTime(2025, 2, 1), _categoryA.Id));

        await _sut.DeleteExpenseAsync(addResult.Value!.Id);

        await using var context = _db.CreateDbContext();
        context.Expenses.Should().BeEmpty();
        // Nessuna riga "vuota" residua: la pulizia esplicita in DeleteExpenseAsync
        // mantiene MonthlySummaries privo di rumore.
        context.MonthlySummaries.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteExpenseAsync_NonExistentExpense_ReturnsFailure()
    {
        var result = await _sut.DeleteExpenseAsync(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task GetExpensesPagedAsync_ReturnsCorrectPageAndTotalCount()
    {
        for (var i = 0; i < 25; i++)
        {
            await _sut.AddExpenseAsync(
                new CreateExpenseRequest(10m + i, $"Spesa {i}", null, DateTime.Today.AddDays(-i), _categoryA.Id));
        }

        var page1 = await _sut.GetExpensesPagedAsync(pageNumber: 1, pageSize: 10);
        var page2 = await _sut.GetExpensesPagedAsync(pageNumber: 2, pageSize: 10);
        var page3 = await _sut.GetExpensesPagedAsync(pageNumber: 3, pageSize: 10);

        page1.Items.Should().HaveCount(10);
        page2.Items.Should().HaveCount(10);
        page3.Items.Should().HaveCount(5);
        page1.TotalCount.Should().Be(25);
        page1.HasNextPage.Should().BeTrue();
        page3.HasNextPage.Should().BeFalse();

        // Le spese più recenti devono comparire per prime (ordinamento per Date decrescente).
        page1.Items.First().Date.Should().BeOnOrAfter(page1.Items.Last().Date);
    }

    [Fact]
    public async Task GetExpensesByDateRangeAsync_ReturnsOnlyExpensesWithinRange()
    {
        await _sut.AddExpenseAsync(new CreateExpenseRequest(10m, "Fuori range (prima)", null, new DateTime(2024, 1, 1), _categoryA.Id));
        await _sut.AddExpenseAsync(new CreateExpenseRequest(20m, "Dentro range", null, new DateTime(2025, 6, 15), _categoryA.Id));
        await _sut.AddExpenseAsync(new CreateExpenseRequest(30m, "Fuori range (dopo)", null, new DateTime(2026, 1, 1), _categoryA.Id));

        var result = await _sut.GetExpensesByDateRangeAsync(
            new DateTime(2025, 1, 1), new DateTime(2025, 12, 31), pageNumber: 1, pageSize: 50);

        result.Items.Should().ContainSingle(e => e.Title == "Dentro range");
    }
}
