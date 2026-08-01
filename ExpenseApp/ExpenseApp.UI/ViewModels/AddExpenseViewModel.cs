using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;

namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// ViewModel del form di creazione/modifica spesa. Un unico ViewModel gestisce entrambi
/// i casi d'uso (create/edit) per evitare duplicazione di validazione e binding: la
/// modalità è determinata dalla presenza di <see cref="ExpenseId"/>, valorizzato tramite
/// query parameter Shell quando si naviga in modifica (vedi MainViewModel.EditExpenseAsync).
///
/// FIX: NON usare più [QueryProperty(nameof(ExpenseId), "Id")]. Il binding automatico di
/// .NET MAUI Shell per i query parameter converte il valore (una stringa) verso il tipo
/// della property di destinazione tramite Convert.ChangeType. Guid/Guid? non implementano
/// una conversione utilizzabile da Convert.ChangeType, quindi qualunque navigazione verso
/// questa pagina (sia "Nuova spesa" con Guid.Empty, sia "Modifica spesa" con un Id reale)
/// falliva SEMPRE con "Invalid cast from 'System.String' to 'System.Guid'", impedendo persino
/// l'apertura del form. Si implementa quindi IQueryAttributable per fare il parsing esplicito
/// con Guid.TryParse, che è l'approccio raccomandato da Microsoft per i tipi non nativamente
/// supportati dal binding automatico dei query parameter di Shell.
/// </summary>
public sealed partial class AddExpenseViewModel : ViewModelBase, IQueryAttributable
{
    private readonly IExpenseService _expenseService;
    private readonly ICategoryService _categoryService;

    public ObservableCollection<CategoryDto> Categories { get; } = new();

    [ObservableProperty]
    private Guid? expenseId;

    [ObservableProperty]
    private decimal amount;

    [ObservableProperty]
    private string expenseTitle = string.Empty;

    [ObservableProperty]
    private string? description;

    [ObservableProperty]
    private DateTime date = DateTime.Today;

    [ObservableProperty]
    private CategoryDto? selectedCategory;

    /// <summary>
    /// True se ExpenseId è valorizzato (navigazione in modifica): pilota sia il titolo
    /// della pagina sia il testo del bottone "Salva"/"Aggiorna" via binding.
    /// </summary>
    public bool IsEditMode => ExpenseId.HasValue && ExpenseId.Value != Guid.Empty;

    public AddExpenseViewModel(IExpenseService expenseService, ICategoryService categoryService)
    {
        _expenseService = expenseService;
        _categoryService = categoryService;
        Title = "Nuova spesa";
    }

    /// <summary>
    /// Invocato automaticamente dallo Shell subito dopo la navigazione verso questa pagina,
    /// con il dizionario dei query parameter dell'URL (es. "Id" da
    /// MainViewModel.NavigateToAddExpenseAsync / EditExpenseAsync). Sostituisce il precedente
    /// [QueryProperty(nameof(ExpenseId), "Id")] + OnExpenseIdChanged: qui il parsing verso
    /// Guid è esplicito (Guid.TryParse), invece di affidarsi alla conversione automatica di
    /// Shell (Convert.ChangeType) che non supporta Guid e causava un InvalidCastException ad
    /// ogni navigazione verso il form (vedi commento XML sulla classe).
    /// </summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("Id", out var rawId) &&
            Guid.TryParse(rawId?.ToString(), out var parsedId))
        {
            ExpenseId = parsedId;
        }
        else
        {
            ExpenseId = null;
        }

        OnPropertyChanged(nameof(IsEditMode));
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            await LoadCategoriesAsync().ConfigureAwait(false);

            if (IsEditMode)
            {
                Title = "Modifica spesa";

                var existing = await _expenseService.GetByIdAsync(ExpenseId!.Value).ConfigureAwait(false);
                if (existing is null)
                {
                    SetError("La spesa richiesta non è stata trovata (potrebbe essere già stata eliminata).");
                    return;
                }

                Amount = existing.Amount;
                ExpenseTitle = existing.Title;
                Description = existing.Description;
                Date = existing.Date;
                SelectedCategory = Categories.FirstOrDefault(c => c.Id == existing.CategoryId);
            }
            else
            {
                Title = "Nuova spesa";
            }
        }
        catch (Exception ex)
        {
            SetError($"Impossibile inizializzare il form: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadCategoriesAsync()
    {
        var categories = await _categoryService.GetAllAsync().ConfigureAwait(false);

        Categories.Clear();
        foreach (var category in categories)
        {
            Categories.Add(category);
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ClearError();

        if (SelectedCategory is null)
        {
            SetError("Seleziona una categoria.");
            return;
        }

        IsBusy = true;
        try
        {
            if (IsEditMode)
            {
                var updateRequest = new UpdateExpenseRequest(Amount, ExpenseTitle, Description, Date, SelectedCategory.Id);
                var result = await _expenseService
                    .UpdateExpenseAsync(ExpenseId!.Value, updateRequest)
                    .ConfigureAwait(false);

                if (!result.IsSuccess)
                {
                    // Errore di validazione di dominio (es. importo <= 0, titolo vuoto):
                    // rimane nel form, mostrato all'utente, nessuna navigazione.
                    SetError(result.Error!);
                    return;
                }
            }
            else
            {
                var createRequest = new CreateExpenseRequest(Amount, ExpenseTitle, Description, Date, SelectedCategory.Id);
                var result = await _expenseService.AddExpenseAsync(createRequest).ConfigureAwait(false);

                if (!result.IsSuccess)
                {
                    SetError(result.Error!);
                    return;
                }
            }

            // Torna alla lista principale: Shell.GoToAsync("..") fa da "pop" della
            // pagina corrente, coerente con la navigazione push effettuata da
            // MainViewModel.NavigateToAddExpenseAsync / EditExpenseAsync.
            await Shell.Current.GoToAsync("..").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile salvare la spesa: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// FIX applicato a seguito di TESTING.md §3 ("Altre osservazioni"): aggiunto un
    /// try/catch attorno alla navigazione, per coerenza con il ramo di successo di
    /// SaveAsync (che intercetta la stessa situazione). Prima del fix, in un host senza
    /// Shell attiva (es. i test headless in ExpenseApp.UI.Tests) Shell.Current era null
    /// e la chiamata a GoToAsync propagava una NullReferenceException non gestita.
    /// In produzione, dove Shell.Current è sempre valorizzato, questo branch catch non
    /// viene mai raggiunto: qui non c'è nulla di significativo da mostrare all'utente
    /// (si sta comunque abbandonando la pagina), quindi l'eccezione viene solo assorbita
    /// invece di tradursi in un ErrorMessage come fa invece SaveAsync.
    /// </summary>
    [RelayCommand]
    private static async Task CancelAsync()
    {
        try
        {
            await Shell.Current.GoToAsync("..").ConfigureAwait(false);
        }
        catch
        {
            // Vedi commento XML sopra: nessuna azione necessaria in un host headless.
        }
    }
}
