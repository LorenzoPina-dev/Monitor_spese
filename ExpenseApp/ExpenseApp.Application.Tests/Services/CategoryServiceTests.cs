using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Application.Tests.TestSupport;
using ExpenseApp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Application.Tests.Services;

public sealed class CategoryServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private CategoryService _sut = null!;
    private ExpenseService _expenseService = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _sut = new CategoryService(_db);
        _expenseService = new ExpenseService(_db);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task CreateAsync_WithValidData_Succeeds()
    {
        var result = await _sut.CreateAsync("Alimentari", "#4CAF50", "cart");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Alimentari");
    }

    [Fact]
    public async Task CreateAsync_WithDuplicateName_ReturnsFailure()
    {
        await _sut.CreateAsync("Alimentari", "#4CAF50", "cart");

        var result = await _sut.CreateAsync("Alimentari", "#2196F3", "car");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Esiste già");
    }

    [Fact]
    public async Task CreateAsync_WithInvalidColor_ReturnsFailure()
    {
        var result = await _sut.CreateAsync("Nome", "colore-non-valido", "icon");

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task UpdateAsync_NonExistentCategory_ReturnsFailure()
    {
        var result = await _sut.UpdateAsync(Guid.NewGuid(), "Nome", "#4CAF50", "icon");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("non trovata");
    }

    [Fact]
    public async Task UpdateAsync_RenamingToAnExistingName_ReturnsFailure()
    {
        var first = await _sut.CreateAsync("Alimentari", "#4CAF50", "cart");
        var second = await _sut.CreateAsync("Trasporti", "#2196F3", "car");

        var result = await _sut.UpdateAsync(second.Value!.Id, "Alimentari", "#2196F3", "car");

        result.IsSuccess.Should().BeFalse();
        first.Value!.Id.Should().NotBe(second.Value.Id); // sanity check sui dati di setup
    }

    [Fact]
    public async Task DeleteAsync_CategoryWithoutExpenses_Succeeds()
    {
        var created = await _sut.CreateAsync("Svago", "#9C27B0", "movie");

        var result = await _sut.DeleteAsync(created.Value!.Id);

        result.IsSuccess.Should().BeTrue();
        (await _sut.GetByIdAsync(created.Value.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_CategoryWithLinkedExpenses_ReturnsFailure_AndDoesNotDelete()
    {
        var created = await _sut.CreateAsync("Alimentari", "#4CAF50", "cart");
        await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(10m, "Spesa collegata", null, DateTime.Today, created.Value!.Id));

        var result = await _sut.DeleteAsync(created.Value.Id);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("spese collegate");

        // Verifica esplicita di non-eliminazione: la guardia applicativa non deve
        // aver eliminato la categoria nonostante l'errore restituito.
        (await _sut.GetByIdAsync(created.Value.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task DeleteAsync_NonExistentCategory_ReturnsFailure()
    {
        var result = await _sut.DeleteAsync(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task GetAllAsync_ReturnsCategoriesOrderedByName()
    {
        await _sut.CreateAsync("Zebra", "#4CAF50", "icon");
        await _sut.CreateAsync("Alfa", "#2196F3", "icon");

        var all = await _sut.GetAllAsync();

        all.Select(c => c.Name).Should().BeInAscendingOrder();
    }
}
