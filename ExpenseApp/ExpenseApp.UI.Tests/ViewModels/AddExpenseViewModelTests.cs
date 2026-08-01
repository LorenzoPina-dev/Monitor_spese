using System.Reflection;
using ExpenseApp.Application.DTOs;
using ExpenseApp.Application.Services;
using ExpenseApp.Domain.Entities;
using ExpenseApp.UI.Tests.TestSupport;
using ExpenseApp.UI.ViewModels;
using FluentAssertions;
using Xunit;

namespace ExpenseApp.UI.Tests.ViewModels;

/// <summary>
/// Test di AddExpenseViewModel in un host XUnit "headless" (nessuna Shell MAUI reale).
///
/// Una limitazione strutturale del ViewModel guida il design di questi test:
///
/// FIX: AddExpenseViewModel non usa più [QueryProperty(nameof(ExpenseId), "Id")] +
/// OnExpenseIdChanged (rimossi: causavano un InvalidCastException a runtime, perché lo
/// Shell non sa convertire automaticamente una query string in Guid). Il ViewModel ora
/// implementa <see cref="IQueryAttributable"/> direttamente: i test simulano quindi la
/// navigazione Shell chiamando <c>_sut.ApplyQueryAttributes(...)</c> con un dizionario
/// contenente "Id", invece di assegnare <c>_sut.ExpenseId</c> (che ora è una semplice
/// property senza più alcun side effect sul caricamento).
///
/// Il ramo di successo di SaveCommand invoca SEMPRE, come ultimo passo,
///    Shell.Current.GoToAsync(".."). In questo host headless Shell.Current è null: la
///    chiamata solleva una NullReferenceException, che però SaveAsync intercetta nel
///    proprio catch generico e traduce in un ErrorMessage — DOPO che la scrittura sul
///    database è già stata committata con successo. I test sul ramo di successo di
///    SaveCommand verificano quindi lo stato del database (l'invariante che conta),
///    non l'assenza di ErrorMessage: la navigazione va verificata manualmente o con un
///    test UI end-to-end reale (stesso principio già applicato in MainViewModelTests
///    per i comandi di navigazione).
/// </summary>
public sealed class AddExpenseViewModelTests : IAsyncLifetime
{
    private static readonly MethodInfo InitializeAsyncMethod = typeof(AddExpenseViewModel)
        .GetMethod("InitializeAsync", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException(
            "AddExpenseViewModel.InitializeAsync non trovato: il test va aggiornato se il metodo è stato rinominato.");

    private SqliteTestDatabase _db = null!;
    private ExpenseService _expenseService = null!;
    private CategoryService _categoryService = null!;
    private AddExpenseViewModel _sut = null!;
    private Category _categoryA = null!;
    private Category _categoryB = null!;

    public async Task InitializeAsync()
    {
        _db = new SqliteTestDatabase();
        await _db.InitializeSchemaAsync();
        _expenseService = new ExpenseService(_db);
        _categoryService = new CategoryService(_db);
        _sut = new AddExpenseViewModel(_expenseService, _categoryService);

        _categoryA = Category.Create("Alimentari", "#4CAF50", "cart");
        _categoryB = Category.Create("Trasporti", "#2196F3", "car");

        await using var context = _db.CreateDbContext();
        context.Categories.AddRange(_categoryA, _categoryB);
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    private static Task InvokeInitializeAsync(AddExpenseViewModel viewModel) =>
        (Task)InitializeAsyncMethod.Invoke(viewModel, null)!;

    /// <summary>
    /// OnExpenseIdChanged avvia InitializeAsync in modo "fire-and-forget" (<c>_ = InitializeAsync()</c>),
    /// quindi impostare ExpenseId da un test non garantisce che il caricamento sia già
    /// completato alla riga successiva: attendiamo esplicitamente il completamento,
    /// con un timeout di sicurezza per non bloccare la suite in caso di regressione.
    /// </summary>
    private static async Task WaitUntilNotBusyAsync(AddExpenseViewModel viewModel, int timeoutMs = 3000)
    {
        var elapsed = 0;
        const int pollIntervalMs = 10;
        while (viewModel.IsBusy && elapsed < timeoutMs)
        {
            await Task.Delay(pollIntervalMs);
            elapsed += pollIntervalMs;
        }
    }

    [Fact]
    public void Constructor_DefaultsToCreateMode_WithNuovaSpesaTitle()
    {
        _sut.Title.Should().Be("Nuova spesa");
        _sut.IsEditMode.Should().BeFalse();
        _sut.ExpenseId.Should().BeNull();
    }

    [Fact]
    public async Task InitializeAsync_InCreateMode_LoadsAllAvailableCategories()
    {
        await InvokeInitializeAsync(_sut);

        _sut.Categories.Should().HaveCount(2);
        _sut.Categories.Select(c => c.Name).Should().BeEquivalentTo("Alimentari", "Trasporti");
        _sut.Title.Should().Be("Nuova spesa");
        _sut.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task SettingExpenseId_ToExistingExpense_SwitchesToEditModeAndPrefillsForm()
    {
        var addResult = await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(42.5m, "Spesa originale", "Una nota", new DateTime(2025, 6, 1), _categoryA.Id));

        // Simula la navigazione Shell in modifica (vedi MainViewModel.EditExpenseAsync),
        // che invoca ApplyQueryAttributes con il dizionario dei query parameter dell'URL.
        _sut.ApplyQueryAttributes(new Dictionary<string, object> { ["Id"] = addResult.Value!.Id.ToString() });

        await WaitUntilNotBusyAsync(_sut);

        _sut.IsEditMode.Should().BeTrue();
        _sut.Title.Should().Be("Modifica spesa");
        _sut.Amount.Should().Be(42.5m);
        _sut.ExpenseTitle.Should().Be("Spesa originale");
        _sut.Description.Should().Be("Una nota");
        _sut.Date.Should().Be(new DateTime(2025, 6, 1));
        _sut.SelectedCategory.Should().NotBeNull();
        _sut.SelectedCategory!.Id.Should().Be(_categoryA.Id);
        _sut.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task SettingExpenseId_ToNonExistentExpense_SetsErrorMessage_AndLeavesFormEmpty()
    {
        _sut.ApplyQueryAttributes(new Dictionary<string, object> { ["Id"] = Guid.NewGuid().ToString() });

        await WaitUntilNotBusyAsync(_sut);

        _sut.ErrorMessage.Should().Contain("non è stata trovata");
        _sut.Amount.Should().Be(0m);
    }

    [Fact]
    public async Task SaveCommand_WithoutSelectedCategory_SetsError_AndPersistsNothing()
    {
        await InvokeInitializeAsync(_sut);
        _sut.Amount = 10m;
        _sut.ExpenseTitle = "Test";
        _sut.SelectedCategory = null;

        await _sut.SaveCommand.ExecuteAsync(null);

        _sut.ErrorMessage.Should().Be("Seleziona una categoria.");

        var page = await _expenseService.GetExpensesPagedAsync(1, 10);
        page.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveCommand_WithInvalidAmount_SurfacesDomainValidationError_WithoutAttemptingNavigation()
    {
        // Amount <= 0 viola l'invariante di dominio di Expense: ExpenseService.AddExpenseAsync
        // restituisce un Result.Failure PRIMA che SaveAsync raggiunga la riga di navigazione,
        // quindi è l'unico ramo del comando Save verificabile end-to-end (incluso il messaggio
        // d'errore) in un host headless, senza incorrere nella limitazione di Shell.Current
        // descritta nel commento di classe.
        await InvokeInitializeAsync(_sut);
        _sut.Amount = -5m;
        _sut.ExpenseTitle = "Spesa non valida";
        _sut.SelectedCategory = _sut.Categories.First();

        await _sut.SaveCommand.ExecuteAsync(null);

        _sut.ErrorMessage.Should().Contain("maggiore di zero");

        var page = await _expenseService.GetExpensesPagedAsync(1, 10);
        page.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveCommand_CreateMode_WithValidData_PersistsNewExpenseToDatabase()
    {
        await InvokeInitializeAsync(_sut);
        _sut.Amount = 25m;
        _sut.ExpenseTitle = "Spesa valida";
        _sut.Description = "Descrizione";
        _sut.Date = new DateTime(2025, 8, 1);
        _sut.SelectedCategory = _sut.Categories.Single(c => c.Name == "Alimentari");

        await _sut.SaveCommand.ExecuteAsync(null);

        var page = await _expenseService.GetExpensesPagedAsync(1, 10);
        page.Items.Should().ContainSingle(e =>
            e.Title == "Spesa valida" && e.Amount == 25m && e.CategoryId == _categoryA.Id);
    }

    [Fact]
    public async Task SaveCommand_EditMode_WithValidData_UpdatesExistingExpenseInDatabase()
    {
        var addResult = await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(10m, "Originale", null, new DateTime(2025, 1, 1), _categoryA.Id));

        _sut.ApplyQueryAttributes(new Dictionary<string, object> { ["Id"] = addResult.Value!.Id.ToString() });
        await WaitUntilNotBusyAsync(_sut);

        _sut.Amount = 99m;
        _sut.ExpenseTitle = "Aggiornata";
        _sut.SelectedCategory = _sut.Categories.Single(c => c.Name == "Trasporti");

        await _sut.SaveCommand.ExecuteAsync(null);

        var updated = await _expenseService.GetByIdAsync(addResult.Value.Id);
        updated.Should().NotBeNull();
        updated!.Amount.Should().Be(99m);
        updated.Title.Should().Be("Aggiornata");
        updated.CategoryId.Should().Be(_categoryB.Id);
    }

    [Fact]
    public async Task SaveCommand_EditMode_WithInvalidTitle_DoesNotPersistChanges()
    {
        var addResult = await _expenseService.AddExpenseAsync(
            new CreateExpenseRequest(10m, "Originale", null, new DateTime(2025, 1, 1), _categoryA.Id));

        _sut.ApplyQueryAttributes(new Dictionary<string, object> { ["Id"] = addResult.Value!.Id.ToString() });
        await WaitUntilNotBusyAsync(_sut);

        _sut.ExpenseTitle = string.Empty; // viola l'invariante di dominio (titolo non vuoto)

        await _sut.SaveCommand.ExecuteAsync(null);

        _sut.ErrorMessage.Should().Contain("titolo");

        var stillOriginal = await _expenseService.GetByIdAsync(addResult.Value.Id);
        stillOriginal!.Title.Should().Be("Originale");
    }

    [Fact]
    public async Task CancelCommand_ExecutesWithoutThrowing_EvenWithoutAnActiveShell()
    {
        // FIX di TESTING.md §3: CancelCommand ora intercetta l'eccezione di navigazione
        // (Shell.Current è null in questo host headless) invece di propagarla, per
        // coerenza con il ramo di successo di SaveCommand. Prima del fix questo test
        // avrebbe fallito con una NullReferenceException non gestita.
        var act = async () => await _sut.CancelCommand.ExecuteAsync(null);

        await act.Should().NotThrowAsync();
    }
}
