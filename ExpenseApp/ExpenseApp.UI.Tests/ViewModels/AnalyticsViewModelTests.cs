using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Domain.Entities;
using ExpenseApp.UI.Tests.TestSupport;
using ExpenseApp.UI.ViewModels;
using FluentAssertions;
using LiveChartsCore.SkiaSharpView;
using Xunit;

namespace ExpenseApp.UI.Tests.ViewModels;

/// <summary>
/// Test di AnalyticsViewModel in un host XUnit "headless". Nessun comando di questo
/// ViewModel invoca Shell.Current (a differenza di MainViewModel/AddExpenseViewModel),
/// quindi l'intera superficie pubblica (LoadYear, LoadMonthBreakdown, navigazione
/// anno/mese) è testabile end-to-end senza le limitazioni documentate nelle altre due
/// suite. Ogni dato atteso viene seminato tramite ExpenseService (che aggiorna
/// atomicamente le MonthlySummary), mai inserendo MonthlySummary "a mano": così i test
/// esercitano davvero l'intera pipeline scrittura → aggregato → grafico.
/// </summary>
public sealed class AnalyticsViewModelTests : IAsyncLifetime
{
    private SqliteTestDatabase _db = null!;
    private ExpenseService _expenseService = null!;
    private AnalyticsViewModel _sut = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _expenseService = new ExpenseService(_db);

        // FIX: AnalyticsViewModel ora dipende anche da IBudgetService, ICategoryService e
        // IDataPortabilityService (grafici Bullet Graph budget ed export/import dati),
        // oltre a IAnalyticsService. Nessuno dei test in questa suite li esercita
        // direttamente, ma il costruttore li richiede comunque per iniettare le nuove
        // sezioni della schermata: usiamo le implementazioni reali (stesso SqliteTestDatabase),
        // non dei mock, coerentemente con lo stile "end-to-end" già adottato dal resto della suite.
        _sut = new AnalyticsViewModel(
            new AnalyticsService(_db),
            new BudgetService(_db),
            new CategoryService(_db),
            new DataPortabilityService(_db));

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public void Constructor_InitializesXAxisWithTwelveItalianMonthLabels()
    {
        _sut.XAxes.Should().ContainSingle();
        _sut.XAxes.Single().Labels.Should().Equal(
            "Gen", "Feb", "Mar", "Apr", "Mag", "Giu", "Lug", "Ago", "Set", "Ott", "Nov", "Dic");
    }

    [Fact]
    public async Task LoadYearCommand_GroupsMonthlySummariesIntoOneSeriesPerCategory()
    {
        _sut.SelectedYear = 2025;
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(100m, "Gen A", null, new DateTime(2025, 1, 10), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(50m, "Mar A", null, new DateTime(2025, 3, 5), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(30m, "Feb B", null, new DateTime(2025, 2, 1), _categoryB.Id));

        await _sut.LoadYearCommand.ExecuteAsync(null);

        // Una ISeries per ciascuna categoria con almeno un movimento nell'anno: nessuna
        // serie viene creata per categorie senza alcuna MonthlySummary in quell'anno.
        _sut.YearlySeries.Should().HaveCount(2);

        var seriesA = _sut.YearlySeries
            .Cast<StackedColumnSeries<double>>()
            .Single(s => s.Name == _categoryA.Name);
        var valuesA = seriesA.Values!.Cast<double>().ToArray();

        valuesA.Should().HaveCount(12); // un punto per mese, mesi senza spese = 0
        valuesA[0].Should().Be(100d);   // Gennaio, indice 0-based
        valuesA[2].Should().Be(50d);    // Marzo, indice 2
        valuesA.Where((_, index) => index != 0 && index != 2).Should().OnlyContain(v => v == 0d);
    }

    [Fact]
    public async Task LoadYearCommand_SetsTotalForSelectedYear_SummingAllCategories()
    {
        _sut.SelectedYear = 2025;
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(100m, "A", null, new DateTime(2025, 1, 10), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(30m, "B", null, new DateTime(2025, 2, 1), _categoryB.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(999m, "Anno diverso", null, new DateTime(2024, 1, 1), _categoryA.Id));

        await _sut.LoadYearCommand.ExecuteAsync(null);

        _sut.TotalForSelectedYear.Should().Be(130m); // esclude la spesa del 2024
    }

    [Fact]
    public async Task LoadYearCommand_WithNoDataForYear_ClearsSeriesAndSetsZeroTotal_WithoutError()
    {
        _sut.SelectedYear = 1999; // nessuna spesa esistente per questo anno

        await _sut.LoadYearCommand.ExecuteAsync(null);

        _sut.YearlySeries.Should().BeEmpty();
        _sut.TotalForSelectedYear.Should().Be(0m);
        _sut.ErrorMessage.Should().BeNull();
        _sut.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task LoadMonthBreakdownCommand_PopulatesOnePieSlicePerCategoryWithData()
    {
        _sut.SelectedYear = 2025;
        _sut.SelectedMonth = 4;
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(70m, "A", null, new DateTime(2025, 4, 1), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(30m, "B", null, new DateTime(2025, 4, 2), _categoryB.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(999m, "Altro mese", null, new DateTime(2025, 5, 1), _categoryA.Id));

        await _sut.LoadMonthBreakdownCommand.ExecuteAsync(null);

        _sut.MonthlyBreakdownSeries.Should().HaveCount(2);

        var sliceA = _sut.MonthlyBreakdownSeries
            .Cast<PieSeries<double>>()
            .Single(s => s.Name == _categoryA.Name);
        sliceA.Values!.Cast<double>().Single().Should().Be(70d);
    }

    [Fact]
    public async Task LoadMonthBreakdownCommand_SetsTotalForSelectedMonth()
    {
        _sut.SelectedYear = 2025;
        _sut.SelectedMonth = 4;
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(70m, "A", null, new DateTime(2025, 4, 1), _categoryA.Id));
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(30m, "B", null, new DateTime(2025, 4, 2), _categoryB.Id));

        await _sut.LoadMonthBreakdownCommand.ExecuteAsync(null);

        _sut.TotalForSelectedMonth.Should().Be(100m);
    }

    [Fact]
    public async Task PreviousYearCommand_DecrementsSelectedYear_AndReloadsData()
    {
        _sut.SelectedYear = 2025;
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(40m, "A", null, new DateTime(2024, 6, 1), _categoryA.Id));

        await _sut.PreviousYearCommand.ExecuteAsync(null);

        _sut.SelectedYear.Should().Be(2024);
        _sut.TotalForSelectedYear.Should().Be(40m);
    }

    [Fact]
    public async Task NextYearCommand_IncrementsSelectedYear_AndReloadsData()
    {
        _sut.SelectedYear = 2024;
        await _expenseService.AddExpenseAsync(new CreateExpenseRequest(15m, "A", null, new DateTime(2025, 3, 1), _categoryA.Id));

        await _sut.NextYearCommand.ExecuteAsync(null);

        _sut.SelectedYear.Should().Be(2025);
        _sut.TotalForSelectedYear.Should().Be(15m);
    }

    [Fact]
    public async Task PreviousMonthCommand_FromJanuary_WrapsAroundToDecember()
    {
        _sut.SelectedYear = 2025;
        _sut.SelectedMonth = 1;

        await _sut.PreviousMonthCommand.ExecuteAsync(null);

        _sut.SelectedMonth.Should().Be(12);
    }

    [Fact]
    public async Task NextMonthCommand_FromDecember_WrapsAroundToJanuary()
    {
        _sut.SelectedYear = 2025;
        _sut.SelectedMonth = 12;

        await _sut.NextMonthCommand.ExecuteAsync(null);

        _sut.SelectedMonth.Should().Be(1);
    }

    [Fact]
    public async Task PreviousMonthCommand_MidYear_SimplyDecrements()
    {
        _sut.SelectedYear = 2025;
        _sut.SelectedMonth = 6;

        await _sut.PreviousMonthCommand.ExecuteAsync(null);

        _sut.SelectedMonth.Should().Be(5);
    }
}
