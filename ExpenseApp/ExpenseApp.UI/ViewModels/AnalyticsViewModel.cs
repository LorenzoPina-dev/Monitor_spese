using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Interfaces;
using ExpenseApp.UI.Common;
using LiveChartsCore;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Maui.Storage;
using SkiaSharp;

namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// ViewModel della schermata grafici. La maggior parte dei dati proviene da
/// IAnalyticsService, che a sua volta legge quasi esclusivamente la tabella pre-aggregata
/// MonthlySummaries (unica eccezione motivata: la Heatmap giornaliera, che richiede
/// granularità che MonthlySummaries non ha — vedi commento su
/// IAnalyticsService.GetDailySpendingForMonthAsync). I dati di budget (IBudgetService) e
/// l'import/export (IDataPortabilityService) sono funzionalità distinte ma condividono
/// questa schermata perché entrambe ruotano attorno al periodo Anno/Mese selezionato.
/// </summary>
public sealed partial class AnalyticsViewModel : ViewModelBase
{
    private static readonly string[] MonthAbbreviations =
    {
        "Gen", "Feb", "Mar", "Apr", "Mag", "Giu", "Lug", "Ago", "Set", "Ott", "Nov", "Dic"
    };

    private static readonly string[] WeekdayAbbreviations = { "Lun", "Mar", "Mer", "Gio", "Ven", "Sab", "Dom" };

    private readonly IAnalyticsService _analyticsService;
    private readonly IBudgetService _budgetService;
    private readonly ICategoryService _categoryService;
    private readonly IDataPortabilityService _dataPortabilityService;

    [ObservableProperty]
    private int selectedYear = DateTime.Today.Year;

    [ObservableProperty]
    private int selectedMonth = DateTime.Today.Month;

    [ObservableProperty]
    private decimal totalForSelectedYear;

    [ObservableProperty]
    private decimal totalForSelectedMonth;

    /// <summary>Testo mostrato al centro del Donut Chart (vedi commento su BuildMonthlyBreakdownSeries).</summary>
    [ObservableProperty]
    private string centerDonutTotalLabel = "€ 0";

    /// <summary>
    /// Messaggio informativo NON di errore (es. esito di un import/export riuscito).
    /// Distinto da ViewModelBase.ErrorMessage per non dare un falso allarme visivo
    /// (colore/icona d'errore) a un'operazione in realtà andata a buon fine.
    /// </summary>
    [ObservableProperty]
    private string? statusMessage;

    // === 1. DONUT CHART: ripartizione per categoria del mese selezionato ===
    public ObservableCollection<ISeries> MonthlyBreakdownSeries { get; } = new();

    // === 2. STACKED BAR CHART: andamento annuale, una serie per categoria ===
    public ObservableCollection<ISeries> YearlySeries { get; } = new();
    public ObservableCollection<Axis> XAxes { get; } = new();

    // === 5. HEATMAP DEL CALENDARIO ===
    public ObservableCollection<HeatmapDayItem> HeatmapDays { get; } = new();
    public ObservableCollection<string> HeatmapWeekdayLabels { get; } = new(WeekdayAbbreviations);

    // === 6. BULLET GRAPH: avanzamento budget per categoria ===
    public ObservableCollection<BudgetProgressItem> BudgetItems { get; } = new();
    public ObservableCollection<CategoryDto> Categories { get; } = new();

    [ObservableProperty]
    private CategoryDto? selectedBudgetCategory;

    [ObservableProperty]
    private string? newBudgetAmountText;

    // === 7. RADAR CHART: mese corrente vs media storica ===
    public ObservableCollection<ISeries> RadarSeries { get; } = new();
    public ObservableCollection<PolarAxis> RadarAngleAxes { get; } = new();

    // === 8. TREEMAP: stessa ripartizione del Donut, layout proporzionale a rettangoli ===
    [ObservableProperty]
    private Microsoft.Maui.Graphics.IDrawable? treemapDrawable;

    // === Archivio locale backup (export/import) ===
    public ObservableCollection<ArchivedBackupItem> ArchivedBackups { get; } = new();

    /// <summary>
    /// Esito della conferma mostrata all'utente PRIMA di ogni import: l'operazione cancella
    /// TUTTI i dati esistenti prima di inserire quelli del file (vedi
    /// DataPortabilityService.ClearAllDataAsync), quindi non può partire silenziosamente.
    /// </summary>
    private enum ImportConfirmationChoice
    {
        Cancel,
        BackupThenImport,
        ImportOnly
    }

    public AnalyticsViewModel(
        IAnalyticsService analyticsService,
        IBudgetService budgetService,
        ICategoryService categoryService,
        IDataPortabilityService dataPortabilityService)
    {
        _analyticsService = analyticsService;
        _budgetService = budgetService;
        _categoryService = categoryService;
        _dataPortabilityService = dataPortabilityService;
        Title = "Analisi spese";

        XAxes.Add(new Axis { Labels = MonthAbbreviations });
    }

    [RelayCommand]
    private async Task LoadYearAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await LoadYearCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Logica di caricamento vera e propria, SENZA controllo/toggle di IsBusy: estratta da
    /// LoadYearAsync perché quel controllo ("if (IsBusy) return;", pensato per evitare doppie
    /// esecuzioni da un doppio tap dell'utente) bloccava silenziosamente il refresh dei
    /// grafici subito dopo un import. Import*Async (vedi più sotto) imposta IsBusy=true per
    /// TUTTA la propria durata e lo riporta a false solo alla fine: chiamare il comando
    /// pubblico LoadYearAsync() da lì dentro faceva scattare la sua stessa guardia
    /// (IsBusy era già true), quindi il metodo usciva subito senza ricaricare nulla. Import*Async
    /// ora chiama questo metodo CORE direttamente, che fa il lavoro senza preoccuparsi di IsBusy
    /// (già gestito dal chiamante).
    /// </summary>
    private async Task LoadYearCoreAsync()
    {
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
    }

    /// <summary>
    /// Orchestratore di TUTTI i dati legati al mese selezionato (Donut, Treemap, Heatmap,
    /// Radar, Bullet Graph budget): un solo comando/indicatore di caricamento per l'intera
    /// schermata "dettaglio mese", invece di 5 comandi indipendenti che lascerebbero la UI
    /// in stati intermedi incoerenti tra loro mentre l'utente cambia mese.
    ///
    /// FIX: ogni sezione viene recuperata e applicata in un try/catch INDIPENDENTE, non
    /// più in un unico blocco try che avvolgeva tutte e 5 le chiamate in sequenza. Prima
    /// di questo fix, un'eccezione in una qualsiasi sezione aggiunta successivamente
    /// (es. la Heatmap, la cui query interroga Expenses invece di MonthlySummaries ed è
    /// quindi più delicata da tradurre in SQL) faceva fallire l'INTERO comando prima che
    /// RunOnMainThreadAsync venisse mai raggiunto: anche il Donut e il Totale mese, i cui
    /// dati erano già stati recuperati correttamente, restavano non aggiornati. Isolando
    /// ogni sezione, un guasto locale mostra un errore ma non spegne le altre.
    /// </summary>
    [RelayCommand]
    private async Task LoadMonthBreakdownAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await LoadMonthBreakdownCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Logica di caricamento vera e propria, SENZA controllo/toggle di IsBusy: vedi commento
    /// identico su LoadYearCoreAsync per la motivazione (chiamata diretta da Import*Async,
    /// che gestisce già IsBusy per tutta la durata dell'import, refresh incluso).
    /// </summary>
    private async Task LoadMonthBreakdownCoreAsync()
    {
        ClearError();
        var sectionErrors = new List<string>();

        // Il Donut/Treemap condividono la stessa fonte dati (breakdown per categoria):
        // se questa chiamata fallisce non ha senso proseguire con le altre sezioni, che
        // sono comunque indipendenti tra loro ma tutte meno centrali di questa.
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
                TreemapDrawable = new TreemapDrawable(breakdown);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            sectionErrors.Add($"ripartizione per categoria: {ex.Message}");
        }

        try
        {
            var dailySpending = await _analyticsService
                .GetDailySpendingForMonthAsync(SelectedYear, SelectedMonth)
                .ConfigureAwait(false);

            await RunOnMainThreadAsync(() => BuildHeatmap(dailySpending)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            sectionErrors.Add($"heatmap: {ex.Message}");
        }

        try
        {
            var radarPoints = await _analyticsService
                .GetRadarComparisonAsync(SelectedYear, SelectedMonth, historyMonths: 6)
                .ConfigureAwait(false);

            await RunOnMainThreadAsync(() => BuildRadar(radarPoints)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            sectionErrors.Add($"radar: {ex.Message}");
        }

        try
        {
            var budgets = await _budgetService
                .GetBudgetsForMonthAsync(SelectedYear, SelectedMonth)
                .ConfigureAwait(false);

            IReadOnlyList<CategoryDto>? categories = null;
            if (Categories.Count == 0)
            {
                categories = await _categoryService.GetAllAsync().ConfigureAwait(false);
            }

            await RunOnMainThreadAsync(() =>
            {
                BuildBudgetItems(budgets);

                if (categories is not null)
                {
                    Categories.Clear();
                    foreach (var category in categories)
                    {
                        Categories.Add(category);
                    }
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            sectionErrors.Add($"budget: {ex.Message}");
        }

        if (sectionErrors.Count > 0)
        {
            SetError("Alcuni dati del mese non sono stati caricati (" + string.Join("; ", sectionErrors) + ").");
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
        if (SelectedMonth <= 1)
        {
            SelectedMonth = 12;
            SelectedYear--;
        }
        else
        {
            SelectedMonth--;
        }

        await LoadMonthBreakdownAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task NextMonthAsync()
    {
        if (SelectedMonth >= 12)
        {
            SelectedMonth = 1;
            SelectedYear++;
        }
        else
        {
            SelectedMonth++;
        }

        await LoadMonthBreakdownAsync().ConfigureAwait(false);
    }

    // === Bullet Graph: gestione budget ===

    [RelayCommand]
    private async Task SetBudgetAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (SelectedBudgetCategory is null)
        {
            SetError("Seleziona una categoria per impostare un budget.");
            return;
        }

        if (!decimal.TryParse(NewBudgetAmountText, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) ||
            amount <= 0)
        {
            SetError("Inserisci un importo di budget valido, maggiore di zero.");
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var result = await _budgetService
                .SetBudgetAsync(SelectedBudgetCategory.Id, SelectedYear, SelectedMonth, amount)
                .ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                SetError(result.Error!);
                return;
            }

            var budgets = await _budgetService
                .GetBudgetsForMonthAsync(SelectedYear, SelectedMonth)
                .ConfigureAwait(false);

            await RunOnMainThreadAsync(() =>
            {
                NewBudgetAmountText = null;
                BuildBudgetItems(budgets);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile salvare il budget: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteBudgetAsync(BudgetProgressItem? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        try
        {
            var result = await _budgetService.DeleteBudgetAsync(item.BudgetId).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                SetError(result.Error!);
                return;
            }

            await RunOnMainThreadAsync(() => BudgetItems.Remove(item)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile eliminare il budget: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // === Export / Import ===

    /// <summary>
    /// Cartella persistente dell'archivio backup: FileSystem.AppDataDirectory (a differenza
    /// di CacheDirectory) NON viene ripulita automaticamente dal sistema operativo per
    /// liberare spazio, quindi i file restano disponibili per una re-importazione anche a
    /// distanza di tempo, senza dipendere dal fatto che l'utente li abbia salvati altrove
    /// dopo la condivisione (Share).
    /// </summary>
    private static string GetBackupsDirectory()
    {
        var directory = Path.Combine(FileSystem.AppDataDirectory, "Backups");
        Directory.CreateDirectory(directory);
        return directory;
    }

    [RelayCommand]
    private async Task LoadArchivedBackupsAsync()
    {
        try
        {
            var directory = GetBackupsDirectory();
            var files = Directory.EnumerateFiles(directory)
                .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTime)
                .Select(f => new ArchivedBackupItem
                {
                    FileName = f.Name,
                    FullPath = f.FullName,
                    CreatedAtLocal = f.LastWriteTime,
                    IsJson = f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                })
                .ToList();

            await RunOnMainThreadAsync(() =>
            {
                ArchivedBackups.Clear();
                foreach (var file in files)
                {
                    ArchivedBackups.Add(file);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile leggere l'archivio backup: {ex.Message}");
        }
    }

    /// <summary>
    /// Mostra un ActionSheet a 3 opzioni PRIMA di qualunque import: l'operazione cancella
    /// TUTTI i dati esistenti (spese, categorie, budget) e li sostituisce con quelli del
    /// file (vedi DataPortabilityService.ImportFromJsonAsync/ImportExpensesFromCsvAsync),
    /// quindi l'utente deve poterla annullare esplicitamente, farla precedere da un backup
    /// automatico dello stato attuale, o procedere direttamente se sa già di non averne bisogno.
    /// Il bottone di annullamento di sistema (freccia indietro Android, tap fuori dal foglio
    /// su iOS) restituisce null da DisplayActionSheet: trattato come Cancel esattamente come
    /// un tap esplicito su "Annulla", non deve MAI far proseguire l'import.
    /// </summary>
    private static async Task<ImportConfirmationChoice> AskImportConfirmationAsync()
    {
        const string backupOption = "Fai un backup e importa";
        const string importOnlyOption = "Importa e basta";
        const string cancelOption = "Annulla";

        var choice = await Shell.Current.DisplayActionSheet(
            "Importare cancellerà TUTTE le spese, categorie e budget attuali e li sostituirà con quelli del file. Vuoi continuare?",
            cancelOption,
            null,
            backupOption,
            importOnlyOption).ConfigureAwait(false);

        return choice switch
        {
            backupOption => ImportConfirmationChoice.BackupThenImport,
            importOnlyOption => ImportConfirmationChoice.ImportOnly,
            _ => ImportConfirmationChoice.Cancel // include cancelOption ESPLICITO e null (annullamento di sistema)
        };
    }

    /// <summary>
    /// Backup automatico "silenzioso" (nessuna interazione utente, a differenza di
    /// ExportJsonAsync che apre anche il foglio di condivisione): stesso formato e stessa
    /// cartella persistente di un export JSON normale, così il file compare comunque in
    /// ArchivedBackups e può essere reimportato in caso di ripensamento dopo un import che
    /// ha sostituito dati che servivano ancora. Usato SOLO quando l'utente sceglie
    /// "Fai un backup e importa" in AskImportConfirmationAsync. Ritorna false (impostando
    /// ErrorMessage) se il backup stesso fallisce: in quel caso l'import NON deve procedere,
    /// altrimenti la richiesta di sicurezza dell'utente verrebbe silenziosamente ignorata.
    /// </summary>
    private async Task<bool> CreatePreImportBackupAsync()
    {
        try
        {
            var json = await _dataPortabilityService.ExportToJsonAsync().ConfigureAwait(false);
            var fileName = $"ExpenseApp_Backup_PreImport_{DateTime.Now:yyyyMMdd_HHmmss}.json";
            var path = Path.Combine(GetBackupsDirectory(), fileName);
            await File.WriteAllTextAsync(path, json).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            SetError($"Backup automatico non riuscito, import annullato per sicurezza: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Importa direttamente un file già presente nell'archivio locale (nessun FilePicker:
    /// il file è già sul dispositivo, selezionarlo di nuovo tramite il picker di sistema
    /// sarebbe un passaggio ridondante). Il tipo di import (JSON completo vs CSV spese)
    /// è dedotto dall'estensione, coerentemente con come il file è stato salvato in fase
    /// di export (vedi ExportJsonAsync/ExportCsvAsync).
    /// </summary>
    [RelayCommand]
    private async Task ImportFromArchiveAsync(ArchivedBackupItem? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        var choice = await AskImportConfirmationAsync().ConfigureAwait(false);
        if (choice == ImportConfirmationChoice.Cancel)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = null;
        try
        {
            if (choice == ImportConfirmationChoice.BackupThenImport &&
                !await CreatePreImportBackupAsync().ConfigureAwait(false))
            {
                return; // CreatePreImportBackupAsync ha già impostato ErrorMessage
            }

            var content = await File.ReadAllTextAsync(item.FullPath).ConfigureAwait(false);

            var result = item.IsJson
                ? await _dataPortabilityService.ImportFromJsonAsync(content).ConfigureAwait(false)
                : await _dataPortabilityService.ImportExpensesFromCsvAsync(content).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                SetError(result.Error!);
                return;
            }

            StatusMessage = FormatImportSummary(result.Value!);

            await LoadYearCoreAsync().ConfigureAwait(false);
            await LoadMonthBreakdownCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile importare \"{item.FileName}\": {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteArchivedBackupAsync(ArchivedBackupItem? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        try
        {
            File.Delete(item.FullPath);
            await RunOnMainThreadAsync(() => ArchivedBackups.Remove(item)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile eliminare \"{item.FileName}\" dall'archivio: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = null;
        try
        {
            var json = await _dataPortabilityService.ExportToJsonAsync().ConfigureAwait(false);
            var fileName = $"ExpenseApp_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.json";
            var path = Path.Combine(GetBackupsDirectory(), fileName);
            await File.WriteAllTextAsync(path, json).ConfigureAwait(false);

            // Nessuna dipendenza aggiuntiva (es. CommunityToolkit.Maui.Storage.FileSaver):
            // .NET MAUI Essentials include già Share, che delega a Sistema il "dove salvare"
            // (Salva su File, invia per email, carica su Drive/iCloud...), coerente con
            // l'esperienza nativa di ciascuna piattaforma senza dover gestire permessi di
            // scrittura su cartelle utente arbitrarie. Il file resta COMUNQUE anche
            // nell'archivio locale persistente (vedi GetBackupsDirectory), quindi la
            // condivisione è un'opzione in più, non l'unico modo per conservarlo.
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Esporta backup ExpenseApp (JSON)",
                File = new ShareFile(path)
            }).ConfigureAwait(false);

            StatusMessage = "Backup JSON esportato e salvato nell'archivio locale.";
            await LoadArchivedBackupsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile esportare il backup JSON: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = null;
        try
        {
            var csv = await _dataPortabilityService.ExportExpensesToCsvAsync().ConfigureAwait(false);
            var fileName = $"ExpenseApp_Spese_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            var path = Path.Combine(GetBackupsDirectory(), fileName);
            await File.WriteAllTextAsync(path, csv).ConfigureAwait(false);

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Esporta spese ExpenseApp (CSV)",
                File = new ShareFile(path)
            }).ConfigureAwait(false);

            StatusMessage = "CSV esportato e salvato nell'archivio locale.";
            await LoadArchivedBackupsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile esportare il CSV: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportJsonAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var choice = await AskImportConfirmationAsync().ConfigureAwait(false);
        if (choice == ImportConfirmationChoice.Cancel)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = null;
        try
        {
            if (choice == ImportConfirmationChoice.BackupThenImport &&
                !await CreatePreImportBackupAsync().ConfigureAwait(false))
            {
                return; // CreatePreImportBackupAsync ha già impostato ErrorMessage
            }

            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Seleziona il file di backup JSON",
                FileTypes = BuildFileType(
                    android: "application/json",
                    appleUti: "public.json",
                    windowsExtension: ".json")
            }).ConfigureAwait(false);

            if (file is null)
            {
                // Utente ha annullato la selezione: non è un errore da mostrare.
                return;
            }

            var content = await File.ReadAllTextAsync(file.FullPath).ConfigureAwait(false);
            var result = await _dataPortabilityService.ImportFromJsonAsync(content).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                SetError(result.Error!);
                return;
            }

            StatusMessage = FormatImportSummary(result.Value!);

            // Il backup importato può contenere spese/budget di qualunque anno/mese:
            // ricarica sia la vista annuale che quella mensile correnti, così i grafici
            // riflettono subito i nuovi dati se ricadono nel periodo attualmente visibile.
            // Chiama i metodi CORE (non i comandi LoadYearAsync/LoadMonthBreakdownAsync): questo
            // metodo ha già IsBusy=true impostato da sé stesso qui sopra, e i comandi pubblici
            // uscirebbero subito per via della propria guardia "if (IsBusy) return" senza
            // ricaricare nulla — vedi commento XML su LoadYearCoreAsync.
            await LoadYearCoreAsync().ConfigureAwait(false);
            await LoadMonthBreakdownCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile importare il backup JSON: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportCsvAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var choice = await AskImportConfirmationAsync().ConfigureAwait(false);
        if (choice == ImportConfirmationChoice.Cancel)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = null;
        try
        {
            if (choice == ImportConfirmationChoice.BackupThenImport &&
                !await CreatePreImportBackupAsync().ConfigureAwait(false))
            {
                return; // CreatePreImportBackupAsync ha già impostato ErrorMessage
            }

            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Seleziona il file CSV delle spese",
                FileTypes = BuildFileType(
                    android: "text/comma-separated-values",
                    appleUti: "public.comma-separated-values-text",
                    windowsExtension: ".csv")
            }).ConfigureAwait(false);

            if (file is null)
            {
                return;
            }

            var content = await File.ReadAllTextAsync(file.FullPath).ConfigureAwait(false);
            var result = await _dataPortabilityService.ImportExpensesFromCsvAsync(content).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                SetError(result.Error!);
                return;
            }

            StatusMessage = FormatImportSummary(result.Value!);

            await LoadYearCoreAsync().ConfigureAwait(false);
            await LoadMonthBreakdownCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetError($"Impossibile importare il CSV: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static FilePickerFileType BuildFileType(string android, string appleUti, string windowsExtension) =>
        new(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            { DevicePlatform.Android, new[] { android } },
            { DevicePlatform.iOS, new[] { appleUti } },
            { DevicePlatform.MacCatalyst, new[] { appleUti } },
            { DevicePlatform.WinUI, new[] { windowsExtension } }
        });

    private static string FormatImportSummary(ImportSummaryDto summary)
    {
        var parts = new List<string>();
        if (summary.CategoriesCreated + summary.CategoriesUpdated > 0)
        {
            parts.Add($"categorie: {summary.CategoriesCreated} create, {summary.CategoriesUpdated} aggiornate");
        }

        if (summary.ExpensesCreated + summary.ExpensesUpdated > 0)
        {
            parts.Add($"spese: {summary.ExpensesCreated} create, {summary.ExpensesUpdated} aggiornate");
        }

        if (summary.BudgetsCreated + summary.BudgetsUpdated > 0)
        {
            parts.Add($"budget: {summary.BudgetsCreated} creati, {summary.BudgetsUpdated} aggiornati");
        }

        var message = "Import completato" + (parts.Count > 0 ? " — " + string.Join(", ", parts) : string.Empty) + ".";

        if (summary.Warnings.Count > 0)
        {
            var shown = summary.Warnings.Take(5);
            message += $" {summary.Warnings.Count} avviso/i: {string.Join("; ", shown)}";
            if (summary.Warnings.Count > 5)
            {
                message += "…";
            }
        }

        return message;
    }

    // === Costruzione dati per i grafici ===

    /// <summary>
    /// Trasforma i MonthlySummaryDto piatti (una riga per mese/categoria) in una
    /// ISeries per categoria con 12 valori (mesi mancanti = 0), pronta per uno
    /// StackedColumnSeries di LiveCharts2 (Stacked Bar Chart, andamento annuale).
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

    /// <summary>
    /// Grafico 1 (Donut Chart): InnerRadius &gt; 0 trasforma la torta in una ciambella;
    /// il totale al centro NON è un'API nativa di LiveChartsCore per PieChart (che non
    /// espone un "centro" configurabile) ma un Label MAUI sovrapposto via Grid in XAML,
    /// bindato a CenterDonutTotalLabel calcolato qui. Ogni fetta mostra inoltre la propria
    /// percentuale sul totale come DataLabel esterno.
    /// </summary>
    private void BuildMonthlyBreakdownSeries(IReadOnlyList<MonthlySummaryDto> breakdown)
    {
        MonthlyBreakdownSeries.Clear();

        var total = breakdown.Sum(b => b.TotalAmount);

        foreach (var item in breakdown)
        {
            var color = ParseColor(item.CategoryColorHex);
            var percentage = total > 0 ? item.TotalAmount / total : 0m;

            MonthlyBreakdownSeries.Add(new PieSeries<double>
            {
                Name = item.CategoryName,
                Values = new[] { (double)item.TotalAmount },
                Fill = new SolidColorPaint(color),
                InnerRadius = 55,
                DataLabelsPosition = PolarLabelsPosition.Outer,
                DataLabelsPaint = new SolidColorPaint(SKColors.DimGray),
                DataLabelsFormatter = _ => percentage.ToString("P0", CultureInfo.CurrentCulture)
            });
        }

        CenterDonutTotalLabel = total.ToString("C", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Grafico 5 (Heatmap del calendario): una cella per ogni giorno del mese selezionato,
    /// più celle "vuote" (IsInCurrentMonth=false) per allineare il primo giorno alla
    /// colonna corretta di una griglia Lun-Dom a 7 colonne. L'intensità del colore è
    /// relativa al giorno di spesa massima DEL MESE (non un valore assoluto fisso), così
    /// la heatmap resta leggibile sia in un mese "leggero" che in uno di picco.
    /// </summary>
    private void BuildHeatmap(IReadOnlyList<DailySpendingDto> dailySpending)
    {
        HeatmapDays.Clear();

        var firstOfMonth = new DateTime(SelectedYear, SelectedMonth, 1);
        var daysInMonth = DateTime.DaysInMonth(SelectedYear, SelectedMonth);
        var amountByDate = dailySpending.ToDictionary(d => d.Date.Date, d => d.TotalAmount);
        var maxAmount = amountByDate.Count > 0 ? amountByDate.Values.Max() : 0m;

        // .NET DayOfWeek: Domenica=0 ... Sabato=6. Vogliamo Lunedì=0 (settimana italiana):
        // la trasformazione "(dow + 6) % 7" mappa Lunedì→0, ..., Domenica→6.
        var leadingBlankDays = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        for (var i = leadingBlankDays; i > 0; i--)
        {
            HeatmapDays.Add(new HeatmapDayItem
            {
                Date = firstOfMonth.AddDays(-i),
                IsInCurrentMonth = false,
                HasSpending = false,
                CellColor = Colors.Transparent,
                TextColor = Colors.Transparent
            });
        }

        for (var day = 1; day <= daysInMonth; day++)
        {
            var date = new DateTime(SelectedYear, SelectedMonth, day);
            var amount = amountByDate.TryGetValue(date, out var a) ? a : 0m;
            var intensity = maxAmount > 0 ? (double)(amount / maxAmount) : 0d;

            HeatmapDays.Add(new HeatmapDayItem
            {
                Date = date,
                Amount = amount,
                IsInCurrentMonth = true,
                HasSpending = amount > 0,
                CellColor = ComputeHeatColor(intensity),
                TextColor = intensity > 0.55 ? Colors.White : Color.FromArgb("#333333")
            });
        }
    }

    /// <summary>
    /// Interpola verde chiarissimo (nessuna/poca spesa) → arancio → rosso (giorno di picco
    /// del mese): stessa semantica cromatica "verde/giallo/rosso" già usata per i Bullet
    /// Graph budget, per coerenza visiva nell'intera schermata.
    /// </summary>
    private static Color ComputeHeatColor(double intensity)
    {
        if (intensity <= 0)
        {
            return Color.FromArgb("#F1F3F4");
        }

        var light = Color.FromArgb("#C8E6C9");
        var mid = Color.FromArgb("#FFB74D");
        var dark = Color.FromArgb("#E53935");

        return intensity < 0.5
            ? LerpColor(light, mid, intensity / 0.5)
            : LerpColor(mid, dark, (intensity - 0.5) / 0.5);
    }

    private static Color LerpColor(Color from, Color to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new Color(
            (float)(from.Red + ((to.Red - from.Red) * t)),
            (float)(from.Green + ((to.Green - from.Green) * t)),
            (float)(from.Blue + ((to.Blue - from.Blue) * t)));
    }

    /// <summary>
    /// Grafico 7 (Radar Chart): due PolarLineSeries sugli stessi assi (uno per categoria),
    /// "Mese selezionato" vs "Media storica" (vedi IAnalyticsService.GetRadarComparisonAsync
    /// per come viene calcolata quest'ultima). Se non ci sono categorie con movimenti nel
    /// periodo analizzato, gli assi restano vuoti e il grafico si mostra semplicemente vuoto
    /// (nessun errore: è uno stato legittimo per un mese/periodo ancora senza dati).
    /// </summary>
    private void BuildRadar(IReadOnlyList<CategoryRadarPointDto> points)
    {
        RadarSeries.Clear();
        RadarAngleAxes.Clear();

        RadarAngleAxes.Add(new PolarAxis
        {
            Labels = points.Select(p => p.CategoryName).ToArray()
        });

        if (points.Count == 0)
        {
            return;
        }

        RadarSeries.Add(new PolarLineSeries<double>
        {
            Name = $"{MonthAbbreviations[SelectedMonth - 1]} {SelectedYear}",
            Values = points.Select(p => (double)p.CurrentAmount).ToArray(),
            Fill = new SolidColorPaint(SKColors.CornflowerBlue.WithAlpha(90)),
            Stroke = new SolidColorPaint(SKColors.CornflowerBlue) { StrokeThickness = 2 },
            GeometryFill = new SolidColorPaint(SKColors.CornflowerBlue),
            GeometrySize = 6
        });

        RadarSeries.Add(new PolarLineSeries<double>
        {
            Name = "Media storica (6 mesi)",
            Values = points.Select(p => (double)p.HistoricalAverageAmount).ToArray(),
            Fill = new SolidColorPaint(SKColors.Gray.WithAlpha(60)),
            Stroke = new SolidColorPaint(SKColors.Gray) { StrokeThickness = 2 },
            GeometryFill = new SolidColorPaint(SKColors.Gray),
            GeometrySize = 6
        });
    }

    /// <summary>Grafico 6 (Bullet Graph): un BudgetProgressItem per ogni budget impostato nel mese, ordinato per urgenza (più vicino/oltre il limite prima).</summary>
    private void BuildBudgetItems(IReadOnlyList<BudgetDto> budgets)
    {
        BudgetItems.Clear();

        foreach (var budget in budgets.OrderByDescending(b => b.ProgressRatio))
        {
            BudgetItems.Add(new BudgetProgressItem
            {
                BudgetId = budget.Id,
                CategoryId = budget.CategoryId,
                CategoryName = budget.CategoryName,
                LimitAmount = budget.LimitAmount,
                SpentAmount = budget.SpentAmount,
                ProgressRatio = budget.ProgressRatio
            });
        }
    }

    /// <summary>
    /// Converte l'esadecimale della Category (#RRGGBB o #AARRGGBB, già validato dal
    /// Domain in Category.ChangeColor) in un SKColor per SkiaSharp/LiveCharts2. Delega a
    /// ColorHexParser (unico punto di parsing colore per tutta la UI, vedi quella classe).
    /// </summary>
    private static SKColor ParseColor(string colorHex) => ColorHexParser.ToSKColor(colorHex);
}
