using ExpenseApp.Domain.Entities;
using ExpenseApp.Domain.Exceptions;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.Domain.Tests;

/// <summary>
/// Unit test dell'entità Category, con particolare attenzione al validatore regex del
/// colore esadecimale (usato poi in UI per BoxView/grafici) e all'unicità applicativa
/// del nome (enforced sia qui a livello di formato sia, a livello di persistenza, da
/// CategoryService + indice UNIQUE su Categories.Name).
/// </summary>
public sealed class CategoryTests
{
    [Fact]
    public void Create_WithValidData_Succeeds()
    {
        var category = Category.Create("Alimentari", "#4CAF50", "cart");

        category.Id.Should().NotBe(Guid.Empty);
        category.Name.Should().Be("Alimentari");
        category.ColorHex.Should().Be("#4CAF50");
        category.IconName.Should().Be("cart");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_WithEmptyName_Throws(string? name)
    {
        var act = () => Category.Create(name!, "#4CAF50", "cart");

        act.Should().Throw<DomainException>().WithMessage("*nome*non può essere vuoto*");
    }

    [Fact]
    public void Create_WithNameLongerThan60Chars_Throws()
    {
        var tooLong = new string('a', 61);

        var act = () => Category.Create(tooLong, "#4CAF50", "cart");

        act.Should().Throw<DomainException>().WithMessage("*60 caratteri*");
    }

    [Theory]
    [InlineData("#4CAF50")]      // #RRGGBB
    [InlineData("#4CAF50FF")]    // #RRGGBBAA
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#abcdef")]      // minuscolo, deve comunque essere valido
    public void Create_WithValidHexColorFormats_Succeeds(string colorHex)
    {
        var act = () => Category.Create("Nome", colorHex, "icon");

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("4CAF50")]       // manca il #
    [InlineData("#4CAF5")]       // 5 cifre, non valido
    [InlineData("#GGGGGG")]      // caratteri non esadecimali
    [InlineData("red")]          // nome colore CSS, non esadecimale
    [InlineData("")]
    [InlineData("#4CAF50FFAA")]  // troppo lungo
    public void Create_WithInvalidHexColorFormats_Throws(string colorHex)
    {
        var act = () => Category.Create("Nome", colorHex, "icon");

        act.Should().Throw<DomainException>().WithMessage("*colore*esadecimale*");
    }

    [Fact]
    public void Create_WithEmptyIconName_Throws()
    {
        var act = () => Category.Create("Nome", "#4CAF50", "");

        act.Should().Throw<DomainException>().WithMessage("*icona*");
    }

    [Fact]
    public void Rename_WithValidName_UpdatesName()
    {
        var category = Category.Create("Vecchio nome", "#4CAF50", "cart");

        category.Rename("Nuovo nome");

        category.Name.Should().Be("Nuovo nome");
    }

    [Fact]
    public void Rename_WithInvalidName_ThrowsAndPreservesOriginal()
    {
        var category = Category.Create("Originale", "#4CAF50", "cart");

        var act = () => category.Rename("");

        act.Should().Throw<DomainException>();
        category.Name.Should().Be("Originale");
    }

    [Fact]
    public void ChangeColor_WithInvalidHex_ThrowsAndPreservesOriginal()
    {
        var category = Category.Create("Nome", "#4CAF50", "cart");

        var act = () => category.ChangeColor("not-a-color");

        act.Should().Throw<DomainException>();
        category.ColorHex.Should().Be("#4CAF50");
    }

    [Fact]
    public void Reconstruct_WithEmptyId_Throws()
    {
        var act = () => Category.Reconstruct(Guid.Empty, "Nome", "#4CAF50", "cart");

        act.Should().Throw<DomainException>().WithMessage("*Guid.Empty*");
    }
}
