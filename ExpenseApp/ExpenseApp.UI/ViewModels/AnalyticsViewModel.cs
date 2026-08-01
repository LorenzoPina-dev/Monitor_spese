using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// ViewModel della schermata grafici. Ogni dato mostrato proviene ESCLUSIVAMENTE da
/// IAnalyticsService, che a sua volta legge solo la tabella pre-aggregata
/// MonthlySummaries: nessuna query di questo ViewModel tocca mai la tabella Expenses,
/// il che è ciò che garantisce il rendering "istantaneo" richiesto (&lt; 5ms lato query,
/// il resto è puro rendering SkiaSharp) anche con 10+ anni di storico.
/// </summary>
public sealed partial class AnalyticsViewModel : ViewModelBase
{
    private readonly IAnalyticsService _analyticsService;

    [ObservableProperty]
    private int selectedYear = DateTime.Today.Year;

    [ObservableProperty]
    private int selectedMonth = DateTime.Today.Month;

    [ObservableProperty]
    private decimal totalForSelectedYear;

    [ObservableProperty]
    private decimal totalForSelectedMonth;

    /// <summary>
    /// Serie a colonne impilate: una ISeries per categoria, 12 punti (uno per mese)
    /// ciascuna. Alimenta il grafico "andamento annuale per categoria".
    /// </summary>
    public ObservableCollection<ISeries> YearlySeries { get; } = new();

    public ObservableCollection<Axis> XAxes { get; } = new();

    /// <summary>
    /// Serie a torta con la ripartizione per categoria del solo mese selezionato.
    /// </summary>
    public ObservableCollection<ISeries> MonthlyBreakdownSeries { get; } = new();

    public AnalyticsViewModel(IAnalyticsService analyticsService)
    {
        _analyticsService = analyticsService;
        Title = "Analisi spese";

        XAxes.Add(new Axis
        {
            Labels = new[]
            {
                "Gen", "Feb", "Mar", "Apr", "Mag", "Giu",
                "Lug", "Ago", "Set", "Ott", "Nov", "Dic"
            }
        });
    }

    [RelayCommand]
    private async Task LoadYearAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var summaries = await _analyticsService
                .GetMonthlySummariesForYearAsync(SelectedYear)
                .ConfigureAwait(false);

            var total = await _analyticsService
                .GetTotalForYearAsync(SelectedYear)
                .ConfigureAwait(false);

            await RunOnMainThreadAsync(() =>
            {
                BuildYearlySeries(summaries);
                TotalForSelectedYear = total;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile caricare i dati dell'anno: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoadMonthBreakdownAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var breakdown = await _analyticsService
                .GetCategoryBreakdownForMonthAsync(SelectedYear, SelectedMonth)
                .ConfigureAwait(false);

            var total = await _analyticsService
                .GetTotalForMonthAsync(SelectedYear, SelectedMonth)
                .ConfigureAwait(false);

            await RunOnMainThreadAsync(() =>
            {
                BuildMonthlyBreakdownSeries(breakdown);
                TotalForSelectedMonth = total;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile caricare la ripartizione del mese: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PreviousYearAsync()
    {
        SelectedYear--;
        await LoadYearAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task NextYearAsync()
    {
        SelectedYear++;
        await LoadYearAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task PreviousMonthAsync()
    {
        SelectedMonth = SelectedMonth <= 1 ? 12 : SelectedMonth - 1;
        await LoadMonthBreakdownAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task NextMonthAsync()
    {
        SelectedMonth = SelectedMonth >= 12 ? 1 : SelectedMonth + 1;
        await LoadMonthBreakdownAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Trasforma i MonthlySummaryDto piatti (una riga per mese/categoria) in una
    /// ISeries per categoria con 12 valori (mesi mancanti = 0), pronta per un
    /// StackedColumnSeries di LiveCharts2.
    /// </summary>
    private void BuildYearlySeries(IReadOnlyList<MonthlySummaryDto> summaries)
    {
        YearlySeries.Clear();

        var byCategory = summaries
            .GroupBy(s => new { s.CategoryId, s.CategoryName, s.CategoryColorHex })
            .OrderBy(g => g.Key.CategoryName);

        foreach (var group in byCategory)
        {
            var monthlyValues = new double[12];
            foreach (var summary in group)
            {
                // Month è 1-based nel dominio (1 = Gennaio), l'array è 0-based.
                monthlyValues[summary.Month - 1] = (double)summary.TotalAmount;
            }

            var color = ParseColor(group.Key.CategoryColorHex);

            YearlySeries.Add(new StackedColumnSeries<double>
            {
                Name = group.Key.CategoryName,
                Values = monthlyValues,
                Fill = new SolidColorPaint(color),
                Stroke = null
            });
        }
    }

    private void BuildMonthlyBreakdownSeries(IReadOnlyList<MonthlySummaryDto> breakdown)
    {
        MonthlyBreakdownSeries.Clear();

        foreach (var item in breakdown)
        {
            var color = ParseColor(item.CategoryColorHex);

            MonthlyBreakdownSeries.Add(new PieSeries<double>
            {
                Name = item.CategoryName,
                Values = new[] { (double)item.TotalAmount },
                Fill = new SolidColorPaint(color)
            });
        }
    }

    /// <summary>
    /// Converte l'esadecimale della Category (#RRGGBB o #AARRGGBB, già validato dal
    /// Domain in Category.ChangeColor) in un SKColor per SkiaSharp/LiveCharts2.
    /// </summary>
    private static SKColor ParseColor(string colorHex) =>
        SKColor.TryParse(colorHex, out var color) ? color : SKColors.Gray;
}
