using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExpenseApp.Application.Common;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;

namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// ViewModel della schermata principale: elenco spese con paginazione (Skip/Take lato
/// database, mai caricamento completo dello storico), scroll infinito e filtro
/// (testo libero + categoria) tramite <see cref="ISearchService"/>.
///
/// Performance: ogni pagina richiede un numero fisso e contenuto di righe (PageSize),
/// quindi il tempo di caricamento e l'occupazione di RAM restano costanti indipendentemente
/// da quante decine di migliaia di spese siano presenti nel database (requisito "10+ anni
/// di storico, 30.000+ spese") — sia in modalità normale (IExpenseService) sia filtrata
/// (ISearchService, che pagina allo stesso modo).
/// </summary>
public sealed partial class MainViewModel : ViewModelBase
{
    private const int PageSize = 50;

    private readonly IExpenseService _expenseService;
    private readonly ISearchService _searchService;
    private readonly ICategoryService _categoryService;

    /// <summary>
    /// Pagina "logica" corrente lato client: rappresenta quante pagine da PageSize
    /// elementi sono già state caricate in Expenses, non il numero di pagina EF Core
    /// dell'ultima chiamata (che coincide comunque, essendo l'unico consumatore).
    /// </summary>
    private int _currentPage;

    public ObservableCollection<ExpenseDto> Expenses { get; } = new();

    /// <summary>
    /// Categorie disponibili per il Picker di filtro (vedi LoadFilterCategoriesAsync,
    /// invocato una volta sola da MainPage.OnAppearing insieme a LoadExpensesAsync).
    /// </summary>
    public ObservableCollection<CategoryDto> FilterCategories { get; } = new();

    [ObservableProperty]
    private bool isRefreshing;

    /// <summary>
    /// True finché esistono altre pagine da caricare lato database: pilota la
    /// visibilità dell'indicatore "carica altro" / il trigger dello scroll infinito
    /// nella View, evitando chiamate a vuoto quando lo storico è terminato.
    /// </summary>
    [ObservableProperty]
    private bool hasMorePages = true;

    [ObservableProperty]
    private decimal totalSpeseVisibili;

    /// <summary>
    /// Testo libero del filtro (titolo/descrizione), applicato SOLO quando l'utente preme
    /// "Filtra" (ApplyFilterCommand): niente ricerca ad ogni tasto premuto, per non
    /// sovraccaricare il DB con una query per carattere digitato.
    /// </summary>
    [ObservableProperty]
    private string? searchText;

    /// <summary>
    /// Categoria selezionata nel Picker di filtro. Null = "tutte le categorie" (nessun
    /// filtro sulla categoria).
    /// </summary>
    [ObservableProperty]
    private CategoryDto? selectedFilterCategory;

    /// <summary>
    /// True se un filtro (testo e/o categoria) risulta ATTUALMENTE APPLICATO (cioè usato
    /// dall'ultimo LoadExpensesAsync/LoadMoreAsync), non semplicemente digitato/selezionato
    /// nei controlli: pilota se LoadMoreAsync continua a paginare tramite ISearchService
    /// oppure torna al caricamento "semplice" via IExpenseService. Aggiornato esplicitamente
    /// da LoadExpensesAsync, non calcolato da SearchText/SelectedFilterCategory correnti, per
    /// evitare che l'utente modifichi i controlli DOPO aver premuto "Filtra" e la pagina
    /// successiva (LoadMoreAsync) parta silenziosamente con criteri diversi da quelli mostrati
    /// nella lista attuale.
    /// </summary>
    private bool _isFilterActive;

    public MainViewModel(IExpenseService expenseService, ISearchService searchService, ICategoryService categoryService)
    {
        _expenseService = expenseService;
        _searchService = searchService;
        _categoryService = categoryService;
        Title = "Le mie spese";
    }

    /// <summary>
    /// Popola il Picker di filtro categorie. Invocato una tantum da MainPage.OnAppearing
    /// (già protetto da try/catch lì), non nel costruttore: un costruttore non può essere
    /// async, e un fire-and-forget non protetto qui rischierebbe lo stesso tipo di crash
    /// già visto per OnAppearing (vedi commenti in MainPage.xaml.cs/AnalyticsPage.xaml.cs).
    /// </summary>
    [RelayCommand]
    private async Task LoadFilterCategoriesAsync()
    {
        try
        {
            var categories = await _categoryService.GetAllAsync().ConfigureAwait(false);
            await RunOnMainThreadAsync(() =>
            {
                FilterCategories.Clear();
                foreach (var category in categories)
                {
                    FilterCategories.Add(category);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile caricare le categorie per il filtro: {ex.Message}");
        }
    }

    /// <summary>
    /// Caricamento iniziale (o refresh completo, es. dopo l'aggiunta di una nuova spesa):
    /// azzera la collezione e ricarica la prima pagina. Se SearchText/SelectedFilterCategory
    /// sono valorizzati, usa ISearchService invece del semplice elenco paginato.
    /// </summary>
    [RelayCommand]
    private async Task LoadExpensesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            _currentPage = 1;
            _isFilterActive = HasAnyFilterCriteria();

            var page = _isFilterActive
                ? await _searchService.SearchAsync(BuildSearchQuery(_currentPage)).ConfigureAwait(false)
                : await _expenseService.GetExpensesPagedAsync(_currentPage, PageSize).ConfigureAwait(false);

            await ReplaceExpensesAsync(page.Items).ConfigureAwait(false);
            HasMorePages = page.HasNextPage;
            RecalculateVisibleTotal();
        }
        catch (Exception ex)
        {
            SetError($"Impossibile caricare le spese: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            IsRefreshing = false;
        }
    }

    /// <summary>
    /// Invocato dal pull-to-refresh della View (RefreshView.Command): ricicla la stessa
    /// logica di LoadExpensesAsync ma gestisce esplicitamente il flag IsRefreshing,
    /// distinto da IsBusy per non mostrare due indicatori di caricamento sovrapposti.
    /// </summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        await LoadExpensesAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Applica il filtro corrente (SearchText/SelectedFilterCategory): equivale a un
    /// LoadExpensesAsync che tiene però conto dei criteri impostati nei controlli.
    /// Comando separato (invece di far scattare la ricerca ad ogni carattere digitato
    /// o ad ogni cambio di selezione del Picker) per lasciare all'utente il controllo
    /// esplicito di quando lanciare la query, evitando un giro al DB per ogni tasto.
    /// </summary>
    [RelayCommand]
    private async Task ApplyFilterAsync() => await LoadExpensesAsync().ConfigureAwait(false);

    /// <summary>
    /// Azzera SearchText/SelectedFilterCategory e ricarica l'elenco completo (non filtrato).
    /// </summary>
    [RelayCommand]
    private async Task ClearFilterAsync()
    {
        SearchText = null;
        SelectedFilterCategory = null;
        await LoadExpensesAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Carica la pagina successiva e la accoda a quella corrente (infinite scroll),
    /// continuando a paginare con GLI STESSI criteri (filtrati o no) dell'ultimo
    /// LoadExpensesAsync (vedi _isFilterActive). No-op se è già in corso un caricamento
    /// o se non ci sono altre pagine: la View può quindi invocare questo comando ad ogni
    /// evento di "raggiunta fine lista" senza doversi preoccupare di debouncing o stato
    /// duplicato.
    /// </summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsBusy || !HasMorePages)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var nextPage = _currentPage + 1;

            var page = _isFilterActive
                ? await _searchService.SearchAsync(BuildSearchQuery(nextPage)).ConfigureAwait(false)
                : await _expenseService.GetExpensesPagedAsync(nextPage, PageSize).ConfigureAwait(false);

            foreach (var expense in page.Items)
            {
                Expenses.Add(expense);
            }

            _currentPage = nextPage;
            HasMorePages = page.HasNextPage;
            RecalculateVisibleTotal();
        }
        catch (Exception ex)
        {
            SetError($"Impossibile caricare altre spese: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool HasAnyFilterCriteria() =>
        !string.IsNullOrWhiteSpace(SearchText) || SelectedFilterCategory is not null;

    private SearchExpensesQuery BuildSearchQuery(int pageNumber) =>
        new(
            Text: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
            CategoryId: SelectedFilterCategory?.Id,
            PageNumber: pageNumber,
            PageSize: PageSize);

    /// <summary>
    /// FIX applicato a seguito di TESTING.md §3 ("Altre osservazioni"): la navigazione
    /// passa ora esplicitamente Id=Guid.Empty come query parameter. Prima del fix la
    /// navigazione avveniva senza alcun parametro "Id": lo Shell non toccava mai
    /// AddExpenseViewModel.ExpenseId (restava al suo default, null), il che significava
    /// che OnExpenseIdChanged non scattava MAI e LoadCategoriesAsync non veniva invocato
    /// per una spesa nuova, lasciando il Picker categorie vuoto alla prima apertura.
    /// Passare Guid.Empty risolve il problema sfruttando il meccanismo già esistente:
    /// ExpenseId passa da null (default) a Guid.Empty, un valore diverso che quindi FA
    /// scattare OnExpenseIdChanged, mentre AddExpenseViewModel.IsEditMode tratta
    /// Guid.Empty esplicitamente come "non è una modifica" (vedi la sua definizione),
    /// così le categorie vengono caricate senza attivare per errore la modalità modifica.
    /// </summary>
    [RelayCommand]
    private async Task NavigateToAddExpenseAsync()
    {
        // CORREZIONE: prima era "private static" senza alcun try/catch attorno a
        // Shell.Current.GoToAsync. Un AsyncRelayCommand generato da CommunityToolkit.Mvvm
        // viene invocato in modo "fire and forget" dal binding del bottone/ToolbarItem: se
        // il Task restituito fallisce, l'eccezione non ha nessuno che la osservi lungo lo
        // stesso stack di chiamata sincrono che l'ha originata. Su Android in particolare,
        // questo emerge come un Java.Lang.Throwable non gestito che termina l'intero processo
        // (Android.Runtime.JavaProxyThrowable), anche per eccezioni altrimenti innocue (es.
        // temporaneo problema di risoluzione della pagina/ViewModel dal container DI). Il
        // resto dei comandi di navigazione qui sotto (NavigateToAnalyticsAsync, EditExpenseAsync)
        // aveva lo stesso problema: nessuno tranne CancelAsync in AddExpenseViewModel proteggeva
        // la navigazione. Ora ogni fallimento diventa un ErrorMessage visibile invece di un crash.
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var route = $"{nameof(Views.AddExpensePage)}?{nameof(ExpenseDto.Id)}={Guid.Empty}";
            await Shell.Current.GoToAsync(route).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile aprire il form di nuova spesa: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task NavigateToAnalyticsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            await Shell.Current.GoToAsync(nameof(Views.AnalyticsPage)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile aprire i grafici: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Apre la spesa selezionata in modalità modifica, passando l'Id come query
    /// parameter Shell (pattern IQueryAttributable consumato da AddExpenseViewModel).
    /// </summary>
    [RelayCommand]
    private async Task EditExpenseAsync(ExpenseDto? expense)
    {
        if (expense is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var route = $"{nameof(Views.AddExpensePage)}?{nameof(ExpenseDto.Id)}={expense.Id}";
            await Shell.Current.GoToAsync(route).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile aprire la spesa in modifica: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteExpenseAsync(ExpenseDto? expense)
    {
        if (expense is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var result = await _expenseService.DeleteExpenseAsync(expense.Id).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                SetError(result.Error!);
                return;
            }

            Expenses.Remove(expense);
            RecalculateVisibleTotal();
        }
        catch (Exception ex)
        {
            SetError($"Impossibile eliminare la spesa: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReplaceExpensesAsync(IReadOnlyList<ExpenseDto> items)
    {
        // Aggiornamento della ObservableCollection sul thread UI: i comandi generati da
        // CommunityToolkit.Mvvm vengono invocati dal thread che solleva l'evento (tipicamente
        // già il thread UI in MAUI per RelayCommand da tap), ma restiamo espliciti per
        // sicurezza quando il metodo è chiamato da un pull-to-refresh in background.
        // Vedi ViewModelBase.RunOnMainThreadAsync per la motivazione del fallback headless.
        await RunOnMainThreadAsync(() =>
        {
            Expenses.Clear();
            foreach (var item in items)
            {
                Expenses.Add(item);
            }
        }).ConfigureAwait(false);
    }

    private void RecalculateVisibleTotal()
    {
        // Nota: questo è il totale delle sole righe attualmente caricate in memoria
        // (pagina/e visitate), NON il totale storico complessivo — quello, se servisse
        // in UI, andrebbe richiesto ad AnalyticsService (che lo calcola da MonthlySummaries
        // in tempo costante) invece di sommare le spese caricate qui.
        TotalSpeseVisibili = Expenses.Sum(e => e.Amount);
    }
}
