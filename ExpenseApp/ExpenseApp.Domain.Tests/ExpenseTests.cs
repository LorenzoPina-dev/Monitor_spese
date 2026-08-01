using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Domain.Tests;

/// <summary>
/// Unit test dell'entità Expense: copre tutte le regole di validazione centralizzate
/// nei metodi privati ValidateAmount/ValidateTitle/ValidateCategoryId/NormalizeDescription,
/// invocate sia da Create sia da ApplyChanges. Nessuna dipendenza esterna: puro dominio.
/// </summary>
public sealed class ExpenseTests
{
    private static readonly Guid ValidCategoryId = Guid.NewGuid();

    [Fact]
    public void Create_WithValidData_ReturnsExpenseWithGeneratedId()
    {
        var expense = Expense.Create(19.99m, "Spesa supermercato", "Descrizione", DateTime.Today, ValidCategoryId);

        expense.Id.Should().NotBe(Guid.Empty);
        expense.Amount.Should().Be(19.99m);
        expense.Title.Should().Be("Spesa supermercato");
        expense.CategoryId.Should().Be(ValidCategoryId);
        expense.CreatedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(2));
        expense.UpdatedAtUtc.Should().Be(expense.CreatedAtUtc);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    [InlineData(-1000)]
    public void Create_WithNonPositiveAmount_Throws(decimal amount)
    {
        var act = () => Expense.Create(amount, "Titolo", null, DateTime.Today, ValidCategoryId);

        act.Should().Throw<DomainException>()
            .WithMessage("*maggiore di zero*");
    }

    [Fact]
    public void Create_WithAmountAboveBusinessLimit_Throws()
    {
        var act = () => Expense.Create(1_000_000_001m, "Titolo", null, DateTime.Today, ValidCategoryId);

        act.Should().Throw<DomainException>().WithMessage("*non può superare*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_WithEmptyTitle_Throws(string? title)
    {
        var act = () => Expense.Create(10m, title!, null, DateTime.Today, ValidCategoryId);

        act.Should().Throw<DomainException>().WithMessage("*titolo*non può essere vuoto*");
    }

    [Fact]
    public void Create_WithTitleLongerThan120Chars_Throws()
    {
        var tooLong = new string('a', 121);

        var act = () => Expense.Create(10m, tooLong, null, DateTime.Today, ValidCategoryId);

        act.Should().Throw<DomainException>().WithMessage("*120 caratteri*");
    }

    [Fact]
    public void Create_WithTitleAt120Chars_DoesNotThrow()
    {
        var exactly120 = new string('a', 120);

        var act = () => Expense.Create(10m, exactly120, null, DateTime.Today, ValidCategoryId);

        act.Should().NotThrow();
    }

    [Fact]
    public void Create_TrimsTitleAndDescription()
    {
        var expense = Expense.Create(10m, "  Titolo con spazi  ", "  Descrizione con spazi  ", DateTime.Today, ValidCategoryId);

        expense.Title.Should().Be("Titolo con spazi");
        expense.Description.Should().Be("Descrizione con spazi");
    }

    [Fact]
    public void Create_WithWhitespaceOnlyDescription_NormalizesToNull()
    {
        var expense = Expense.Create(10m, "Titolo", "   ", DateTime.Today, ValidCategoryId);

        expense.Description.Should().BeNull();
    }

    [Fact]
    public void Create_WithDescriptionLongerThan500Chars_Throws()
    {
        var tooLong = new string('x', 501);

        var act = () => Expense.Create(10m, "Titolo", tooLong, DateTime.Today, ValidCategoryId);

        act.Should().Throw<DomainException>().WithMessage("*500 caratteri*");
    }

    [Fact]
    public void Create_WithEmptyCategoryId_Throws()
    {
        var act = () => Expense.Create(10m, "Titolo", null, DateTime.Today, Guid.Empty);

        act.Should().Throw<DomainException>().WithMessage("*categoria valida*");
    }

    [Fact]
    public void Create_NormalizesDateToDateOnly_DiscardingTimeComponent()
    {
        var withTime = new DateTime(2025, 3, 14, 15, 30, 45);

        var expense = Expense.Create(10m, "Titolo", null, withTime, ValidCategoryId);

        expense.Date.Should().Be(new DateTime(2025, 3, 14));
        expense.Date.TimeOfDay.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void ApplyChanges_UpdatesAllFieldsAndTouchesUpdatedAt()
    {
        var expense = Expense.Create(10m, "Originale", "Desc originale", new DateTime(2024, 1, 1), ValidCategoryId);
        var originalUpdatedAt = expense.UpdatedAtUtc;
        var newCategoryId = Guid.NewGuid();

        Thread.Sleep(5); // garantisce un delta misurabile su UpdatedAtUtc
        expense.ApplyChanges(25.50m, "Nuovo titolo", "Nuova descrizione", new DateTime(2024, 6, 15), newCategoryId);

        expense.Amount.Should().Be(25.50m);
        expense.Title.Should().Be("Nuovo titolo");
        expense.Description.Should().Be("Nuova descrizione");
        expense.Date.Should().Be(new DateTime(2024, 6, 15));
        expense.CategoryId.Should().Be(newCategoryId);
        expense.UpdatedAtUtc.Should().BeAfter(originalUpdatedAt);
    }

    [Fact]
    public void ApplyChanges_WithInvalidAmount_ThrowsAndLeavesEntityUnchanged()
    {
        var expense = Expense.Create(10m, "Originale", null, DateTime.Today, ValidCategoryId);

        var act = () => expense.ApplyChanges(-5m, "Nuovo titolo", null, DateTime.Today, ValidCategoryId);

        act.Should().Throw<DomainException>();
        // Invariante: una ApplyChanges fallita non deve lasciare l'entità in uno stato
        // parzialmente modificato (tutte le validazioni avvengono PRIMA di ogni assegnazione).
        expense.Amount.Should().Be(10m);
        expense.Title.Should().Be("Originale");
    }

    [Fact]
    public void UpdateAmount_WithNegativeValue_Throws()
    {
        var expense = Expense.Create(10m, "Titolo", null, DateTime.Today, ValidCategoryId);

        var act = () => expense.UpdateAmount(-1m);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Reconstruct_WithEmptyId_Throws()
    {
        var act = () => Expense.Reconstruct(
            Guid.Empty, 10m, "Titolo", null, DateTime.Today, ValidCategoryId, DateTime.UtcNow, DateTime.UtcNow);

        act.Should().Throw<DomainException>().WithMessage("*Guid.Empty*");
    }

    [Fact]
    public void Reconstruct_WithValidData_PreservesOriginalId()
    {
        var id = Guid.NewGuid();
        var createdAt = DateTime.UtcNow.AddDays(-30);

        var expense = Expense.Reconstruct(id, 10m, "Titolo", null, DateTime.Today, ValidCategoryId, createdAt, createdAt);

        expense.Id.Should().Be(id);
        expense.CreatedAtUtc.Should().Be(createdAt);
    }
}
