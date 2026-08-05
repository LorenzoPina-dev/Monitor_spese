# Diagramma di Classe — ExpenseApp.UI (Presentation Layer, MVVM)

Views (XAML + code-behind), ViewModels (`CommunityToolkit.Mvvm`) e Shell. Ogni ViewModel
dipende solo dalle interfacce dell'Application Layer (mai da Infrastructure/Domain
direttamente), iniettate via costruttore (DI).

```mermaid
classDiagram
    class ViewModelBase {
        <<abstract, ObservableObject>>
        +string Title
        +bool IsBusy
        +string? ErrorMessage
    }

    class MainViewModel {
        <<sealed partial>>
        -const int PageSize = 50
        -IExpenseService _expenseService
        -ISearchService _searchService
        -ICategoryService _categoryService
        -int _currentPage
        -bool _isFilterActive
        +ObservableCollection~ExpenseDto~ Expenses
        +ObservableCollection~CategoryDto~ FilterCategories
        +ObservableCollection~FilterOption~ FilterYears
        +ObservableCollection~FilterOption~ FilterMonths
        +bool IsRefreshing
        +bool HasMorePages
        +decimal TotalSpeseVisibili
        +string? SearchText
        +CategoryDto? SelectedFilterCategory
        +FilterOption? SelectedFilterYear
        +FilterOption? SelectedFilterMonth
        +MainViewModel(expenseService, searchService, categoryService)
        +LoadExpensesAsync() Task
        +LoadMoreAsync() Task
        +ApplyFilterCommand() 
        +EditExpenseAsync(expense) Task
    }

    class AddExpenseViewModel {
        <<sealed partial, IQueryAttributable>>
        -IExpenseService _expenseService
        -ICategoryService _categoryService
        +ObservableCollection~CategoryDto~ Categories
        +Guid? ExpenseId
        +decimal Amount
        +string ExpenseTitle
        +string? Description
        +DateTime Date
        +CategoryDto? SelectedCategory
        +bool IsEditMode
        +AddExpenseViewModel(expenseService, categoryService)
        +ApplyQueryAttributes(query) void
        +SaveCommand() Task
    }

    class AnalyticsViewModel {
        <<sealed partial>>
        -IAnalyticsService _analyticsService
        -IBudgetService _budgetService
        -ICategoryService _categoryService
        -IDataPortabilityService _dataPortabilityService
        +int SelectedYear
        +int SelectedMonth
        +decimal TotalForSelectedYear
        +decimal TotalForSelectedMonth
        +string CenterDonutTotalLabel
        +string? StatusMessage
        +ObservableCollection~ISeries~ MonthlyBreakdownSeries
        +ObservableCollection~ISeries~ YearlySeries
        +ObservableCollection~Axis~ XAxes
        +ObservableCollection~HeatmapDayItem~ HeatmapDays
        +ObservableCollection~BudgetProgressItem~ BudgetItems
        +ObservableCollection~CategoryDto~ Categories
        +ObservableCollection~ISeries~ RadarSeries
        +ObservableCollection~PolarAxis~ RadarAngleAxes
        +CategoryDto? SelectedBudgetCategory
        +string? NewBudgetAmountText
        +AnalyticsViewModel(analyticsService, budgetService, categoryService, dataPortabilityService)
        +LoadAnalyticsAsync() Task
        +SetBudgetCommand() Task
        +ExportJsonCommand() Task
        +ImportJsonCommand() Task
    }

    class FilterOption {
        <<record/class>>
        +string Label
        +int? Value
    }

    class BudgetProgressItem {
        +Guid CategoryId
        +string CategoryName
        +double ProgressRatio
        +string StatusColor
    }

    class HeatmapDayItem {
        +DateTime Date
        +decimal TotalAmount
        +string ColorIntensity
    }

    class ArchivedBackupItem {
        +informazioni sui backup JSON/CSV archiviati
    }

    class TreemapDrawable {
        <<IDrawable>>
        +Draw(canvas, dirtyRect) void
    }

    class MainPage {
        <<XAML + code-behind>>
        +MainPage(viewModel)
    }

    class AddExpensePage {
        <<XAML + code-behind>>
        +AddExpensePage(viewModel)
    }

    class AnalyticsPage {
        <<XAML + code-behind>>
        +AnalyticsPage(viewModel)
    }

    class AppShell {
        <<Shell>>
        +AppShell()
    }

    class MauiProgram {
        <<static>>
        +CreateMauiApp()$ MauiApp
        -RegisterPresentation(services)$ void
        -InitializeDatabase(services)$ void
        -EnsureBudgetsTableExists(context)$ void
        -SeedDefaultCategoriesIfEmpty(context)$ void
    }

    ViewModelBase <|-- MainViewModel
    ViewModelBase <|-- AddExpenseViewModel
    ViewModelBase <|-- AnalyticsViewModel

    MainPage --> MainViewModel : BindingContext
    AddExpensePage --> AddExpenseViewModel : BindingContext
    AnalyticsPage --> AnalyticsViewModel : BindingContext

    AppShell --> MainPage : ShellContent
    AppShell ..> AddExpensePage : Route (push)
    AppShell ..> AnalyticsPage : Route (push)

    AnalyticsViewModel --> BudgetProgressItem : costruisce
    AnalyticsViewModel --> HeatmapDayItem : costruisce
    AnalyticsViewModel ..> TreemapDrawable : usa per il rendering Treemap
    MainViewModel --> FilterOption : usa

    MainViewModel --> IExpenseService
    MainViewModel --> ISearchService
    MainViewModel --> ICategoryService
    AddExpenseViewModel --> IExpenseService
    AddExpenseViewModel --> ICategoryService
    AnalyticsViewModel --> IAnalyticsService
    AnalyticsViewModel --> IBudgetService
    AnalyticsViewModel --> ICategoryService
    AnalyticsViewModel --> IDataPortabilityService

    MauiProgram ..> AppShell : registra (DI)
    MauiProgram ..> MainViewModel : registra Singleton
    MauiProgram ..> AnalyticsViewModel : registra Singleton
    MauiProgram ..> AddExpenseViewModel : registra Transient

    class IExpenseService {<<interface>>}
    class ISearchService {<<interface>>}
    class ICategoryService {<<interface>>}
    class IAnalyticsService {<<interface>>}
    class IBudgetService {<<interface>>}
    class IDataPortabilityService {<<interface>>}
```

## Note MVVM

- **`MainViewModel` e `AnalyticsViewModel`**: registrati come **Singleton** (un solo stato
  "vivo" per l'intera sessione dell'app, essendo le uniche due destinazioni raggiungibili
  dalla navigazione principale via Shell).
- **`AddExpenseViewModel`**: registrato come **Transient** (ogni navigazione crea
  un'istanza pulita, dato che lo stesso form serve sia per "Nuova spesa" sia per "Modifica
  spesa", pilotato da `ExpenseId` tramite `IQueryAttributable`).
- **`IQueryAttributable` invece di `[QueryProperty]`**: il binding automatico Shell non
  converte correttamente `Guid?` da stringa (`Convert.ChangeType` non supporta `Guid`);
  fix con parsing esplicito `Guid.TryParse`.
- **Grafici (LiveCharts2)**: `AnalyticsViewModel` popola `ObservableCollection<ISeries>`
  per Donut Chart, Stacked Bar Chart, Radar Chart; `TreemapDrawable` implementa `IDrawable`
  per il rendering custom della Treemap via SkiaSharp.
