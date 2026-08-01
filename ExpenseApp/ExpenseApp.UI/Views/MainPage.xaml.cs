using ExpenseApp.UI.ViewModels;

namespace ExpenseApp.UI.Views;

/// <summary>
/// Code-behind della pagina principale. Il ViewModel è iniettato dal container DI
/// (registrato in MauiProgram.cs) e assegnato a BindingContext qui: MainPage stessa
/// è registrata come Transient, per ottenere sempre uno stato pulito ad ogni
/// navigazione verso questa pagina.
/// </summary>
public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Try/catch esplicito: OnAppearing è "async void" per obbligo dell'API di
        // ContentPage (non può restituire Task), quindi nessuna eccezione che sfugge da
        // qui può essere osservata da alcun chiamante. Su Android in particolare questo si
        // traduce in un crash dell'intero processo (Android.Runtime.JavaProxyThrowable),
        // anche se la causa reale fosse un problema transitorio e recuperabile. Il comando
        // sottostante ha già il proprio try/catch interno (vedi LoadExpensesAsync), ma lo
        // racchiudiamo comunque per blindare anche eventuali eccezioni sollevate dal
        // meccanismo stesso di IAsyncRelayCommand.ExecuteAsync (es. rientranza).
        try
        {
            // Ricarica sempre la prima pagina all'ingresso nella view: copre sia il primo
            // avvio sia il ritorno da AddExpensePage dopo un salvataggio/eliminazione,
            // mantenendo la lista coerente con lo stato reale del database. Le categorie di
            // filtro vengono caricate una tantum (solo se ancora vuote): tabella piccola,
            // non cambia tra una navigazione e l'altra all'interno della stessa sessione.
            if (_viewModel.Expenses.Count == 0 || !_viewModel.IsBusy)
            {
                await _viewModel.LoadExpensesCommand.ExecuteAsync(null);
            }

            if (_viewModel.FilterCategories.Count == 0)
            {
                await _viewModel.LoadFilterCategoriesCommand.ExecuteAsync(null);
            }
        }
        catch
        {
            // Ultima rete di sicurezza: LoadExpensesAsync gestisce già i propri errori
            // impostando ErrorMessage, quindi qui non c'è altro da mostrare all'utente.
        }
    }
}
