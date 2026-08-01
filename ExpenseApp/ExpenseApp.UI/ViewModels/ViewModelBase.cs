using CommunityToolkit.Mvvm.ComponentModel;

namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// Classe base per tutti i ViewModel dell'app: centralizza lo stato di "busy" (per
/// mostrare/nascondere indicatori di caricamento e disabilitare comandi durante
/// un'operazione asincrona) e il titolo di pagina, evitando duplicazione tra
/// MainViewModel, AddExpenseViewModel e AnalyticsViewModel.
/// </summary>
public abstract partial class ViewModelBase : ObservableObject
{
    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string title = string.Empty;

    /// <summary>
    /// Messaggio di errore user-friendly (es. proveniente da un Result.Failure di un
    /// Service applicativo), mostrato tramite binding a un banner/label nella View.
    /// Null/vuoto = nessun errore da mostrare.
    /// </summary>
    [ObservableProperty]
    private string? errorMessage;

    /// <summary>
    /// True se il ViewModel non sta eseguendo alcuna operazione asincrona: usato come
    /// CanExecute per i RelayCommand generati, per evitare doppie invocazioni (es. doppio
    /// tap su "Salva") mentre una chiamata al Service è già in corso.
    /// </summary>
    protected bool IsNotBusy => !IsBusy;

    protected void ClearError() => ErrorMessage = null;

    protected void SetError(string message) => ErrorMessage = message;

    /// <summary>
    /// Esegue <paramref name="action"/> sul thread UI tramite MainThread.InvokeOnMainThreadAsync
    /// quando un'Application MAUI è realmente in esecuzione; altrimenti (host headless,
    /// tipicamente un progetto di unit test) esegue l'azione direttamente sul thread
    /// corrente. In produzione MauiProgram garantisce sempre un'Application attiva, quindi
    /// questo fallback non viene mai preso: esiste solo per rendere i ViewModel testabili
    /// senza dover mockare un dispatcher di piattaforma.
    /// </summary>
    protected static async Task RunOnMainThreadAsync(Action action)
    {
        // Qualificazione esplicita OBBLIGATORIA: il progetto ExpenseApp.UI referenzia
        // il progetto ExpenseApp.Application, la cui root namespace è "ExpenseApp.Application".
        // Scrivendo solo "Application.Current" all'interno del namespace ExpenseApp.UI.*,
        // il compilatore C# risolve "Application" come il namespace sibling "ExpenseApp.Application"
        // (namespace annidato sotto il comune genitore "ExpenseApp"), NON come la classe
        // Microsoft.Maui.Controls.Application portata in scope dagli implicit using di MAUI,
        // producendo CS0234 ("Current non esiste nel namespace ExpenseApp.Application").
        if (Microsoft.Maui.Controls.Application.Current is null)
        {
            action();
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(action).ConfigureAwait(false);
    }
}
