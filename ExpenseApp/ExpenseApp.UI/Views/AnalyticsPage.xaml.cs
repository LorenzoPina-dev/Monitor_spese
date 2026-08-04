using ExpenseApp.UI.ViewModels;

namespace ExpenseApp.UI.Views;

/// <summary>
/// Code-behind della pagina grafici. Registrata come Singleton nel container DI
/// (a differenza di MainPage/AddExpensePage): non ha uno stato "per istanza" da isolare
/// tra una navigazione e l'altra, e riutilizzare lo stesso ViewModel evita di dover
/// ricostruire le serie LiveCharts2 da zero ad ogni ingresso nella schermata.
/// </summary>
public partial class AnalyticsPage : ContentPage
{
    private readonly AnalyticsViewModel _viewModel;

    public AnalyticsPage(AnalyticsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Vedi commento identico in MainPage.xaml.cs: OnAppearing è "async void" per obbligo
        // dell'API di ContentPage, quindi va blindato esplicitamente contro crash del processo
        // su Android (Android.Runtime.JavaProxyThrowable) per qualunque eccezione non gestita.
        try
        {
            await _viewModel.LoadYearCommand.ExecuteAsync(null);
            await _viewModel.LoadMonthBreakdownCommand.ExecuteAsync(null);
            await _viewModel.LoadArchivedBackupsCommand.ExecuteAsync(null);
        }
        catch
        {
            // I comandi gestiscono già i propri errori impostando ErrorMessage.
        }
    }
}
