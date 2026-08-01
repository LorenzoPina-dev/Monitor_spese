using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Domain.Tests;

/// <summary>
/// Unit test di MonthlySummary: è l'entità più "critica" per la correttezza dei grafici,
/// quindi ogni transizione di stato (Add/Remove/Delta) è testata anche sui casi limite
/// (rimozione da bucket vuoto, delta che porterebbe a un totale negativo, clamp difensivo
/// sugli arrotondamenti in virgola mobile).
/// </summary>
public sealed class MonthlySummaryTests
{
    private static readonly Guid ValidCategoryId = Guid.NewGuid();

    [Fact]
    public void CreateEmpty_WithValidData_StartsAtZero()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);

        summary.Year.Should().Be(2025);
        summary.Month.Should().Be(6);
        summary.TotalAmount.Should().Be(0m);
        summary.ExpenseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(3001)]
    public void CreateEmpty_WithYearOutOfRange_Throws(int year)
    {
        var act = () => MonthlySummary.CreateEmpty(year, 1, ValidCategoryId);

        act.Should().Throw<DomainException>().WithMessage("*Anno non valido*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void CreateEmpty_WithMonthOutOfRange_Throws(int month)
    {
        var act = () => MonthlySummary.CreateEmpty(2025, month, ValidCategoryId);

        act.Should().Throw<DomainException>().WithMessage("*mese*compreso tra 1 e 12*");
    }

    [Fact]
    public void CreateEmpty_WithEmptyCategoryId_Throws()
    {
        var act = () => MonthlySummary.CreateEmpty(2025, 6, Guid.Empty);

        act.Should().Throw<DomainException>().WithMessage("*categoria valida*");
    }

    [Fact]
    public void ApplyExpenseAdded_IncrementsTotalAndCount()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);

        summary.ApplyExpenseAdded(50m);
        summary.ApplyExpenseAdded(30m);

        summary.TotalAmount.Should().Be(80m);
        summary.ExpenseCount.Should().Be(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void ApplyExpenseAdded_WithNonPositiveAmount_Throws(decimal amount)
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);

        var act = () => summary.ApplyExpenseAdded(amount);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void ApplyExpenseRemoved_DecrementsTotalAndCount()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);
        summary.ApplyExpenseAdded(100m);
        summary.ApplyExpenseAdded(50m);

        summary.ApplyExpenseRemoved(50m);

        summary.TotalAmount.Should().Be(100m);
        summary.ExpenseCount.Should().Be(1);
    }

    [Fact]
    public void ApplyExpenseRemoved_FromEmptyBucket_Throws()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);

        var act = () => summary.ApplyExpenseRemoved(10m);

        act.Should().Throw<DomainException>().WithMessage("*non contiene spese*");
    }

    [Fact]
    public void ApplyExpenseRemoved_ClampsToZero_WhenFloatingPointRoundingWouldGoNegative()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);
        summary.ApplyExpenseAdded(0.1m);

        // Rimuoviamo un importo leggermente superiore a quanto effettivamente presente
        // (scenario limite dovuto ad arrotondamenti a monte): il clamp difensivo deve
        // impedire un totale negativo pur essendo un caso che, con decimal .NET puro,
        // non dovrebbe verificarsi in pratica — la guardia resta comunque a protezione.
        summary.ApplyExpenseRemoved(0.15m);

        summary.TotalAmount.Should().Be(0m);
    }

    [Fact]
    public void ApplyAmountDelta_PositiveDelta_IncreasesTotal()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);
        summary.ApplyExpenseAdded(100m);

        summary.ApplyAmountDelta(25m);

        summary.TotalAmount.Should().Be(125m);
    }

    [Fact]
    public void ApplyAmountDelta_NegativeDeltaWithinBounds_DecreasesTotal()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);
        summary.ApplyExpenseAdded(100m);

        summary.ApplyAmountDelta(-40m);

        summary.TotalAmount.Should().Be(60m);
    }

    [Fact]
    public void ApplyAmountDelta_ThatWouldMakeTotalNegative_Throws()
    {
        var summary = MonthlySummary.CreateEmpty(2025, 6, ValidCategoryId);
        summary.ApplyExpenseAdded(50m);

        var act = () => summary.ApplyAmountDelta(-100m);

        act.Should().Throw<DomainException>().WithMessage("*negativo*");
        // L'entità deve restare invariata dopo il tentativo fallito.
        summary.TotalAmount.Should().Be(50m);
    }

    [Fact]
    public void Reconstruct_WithNegativeTotalAmount_Throws()
    {
        var act = () => MonthlySummary.Reconstruct(2025, 6, ValidCategoryId, -1m, 0);

        act.Should().Throw<DomainException>().WithMessage("*non può essere negativo*");
    }

    [Fact]
    public void Reconstruct_WithNegativeExpenseCount_Throws()
    {
        var act = () => MonthlySummary.Reconstruct(2025, 6, ValidCategoryId, 0m, -1);

        act.Should().Throw<DomainException>().WithMessage("*conteggio*negativo*");
    }
}
