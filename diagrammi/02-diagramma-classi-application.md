# Diagramma di Classe — ExpenseApp.Application

Interfacce (contratti) + implementazioni concrete dei servizi applicativi. Tutti i Services
dipendono unicamente da `IAppDbContextFactory` (Infrastructure) e sono registrati come
Singleton stateless (creano un `AppDbContext` short-lived per ogni operazione).

```mermaid
classDiagram
    class IExpenseService {
        <<interface>>
        +AddExpenseAsync(request, ct) Task~Result~ExpenseDto~~
        +UpdateExpenseAsync(expenseId, request, ct) Task~Result~ExpenseDto~~
        +DeleteExpenseAsync(expenseId, ct) Task~Result~
        +GetByIdAsync(expenseId, ct) Task~ExpenseDto?~
        +GetExpensesPagedAsync(pageNumber, pageSize, ct) Task~PagedResult~ExpenseDto~~
        +GetExpensesByDateRangeAsync(dateFrom, dateTo, pageNumber, pageSize, ct) Task~PagedResult~ExpenseDto~~
    }

    class ICategoryService {
        <<interface>>
        +GetAllAsync(ct) Task~IReadOnlyList~CategoryDto~~
        +GetByIdAsync(categoryId, ct) Task~CategoryDto?~
        +CreateAsync(name, colorHex, iconName, ct) Task~Result~CategoryDto~~
        +UpdateAsync(categoryId, name, colorHex, iconName, ct) Task~Result~CategoryDto~~
        +DeleteAsync(categoryId, ct) Task~Result~
    }

    class IBudgetService {
        <<interface>>
        +GetBudgetsForMonthAsync(year, month, ct) Task~IReadOnlyList~BudgetDto~~
        +SetBudgetAsync(categoryId, year, month, limitAmount, ct) Task~Result~BudgetDto~~
        +DeleteBudgetAsync(budgetId, ct) Task~Result~
    }

    class IAnalyticsService {
        <<interface>>
        +GetMonthlySummariesForYearAsync(year, ct) Task~IReadOnlyList~MonthlySummaryDto~~
        +GetCategoryBreakdownForMonthAsync(year, month, ct) Task~IReadOnlyList~MonthlySummaryDto~~
        +GetCategoryTrendAsync(categoryId, fromYear, toYear, ct) Task~IReadOnlyList~MonthlySummaryDto~~
        +GetTotalForMonthAsync(year, month, ct) Task~decimal~
        +GetTotalForYearAsync(year, ct) Task~decimal~
        +GetDailySpendingForMonthAsync(year, month, ct) Task~IReadOnlyList~DailySpendingDto~~
        +GetRadarComparisonAsync(year, month, historyMonths, ct) Task~IReadOnlyList~CategoryRadarPointDto~~
    }

    class ISearchService {
        <<interface>>
        +SearchAsync(query, ct) Task~PagedResult~ExpenseDto~~
    }

    class IDataPortabilityService {
        <<interface>>
        +ExportToJsonAsync(ct) Task~string~
        +ExportExpensesToCsvAsync(ct) Task~string~
        +ImportFromJsonAsync(jsonContent, ct) Task~Result~ImportSummaryDto~~
        +ImportExpensesFromCsvAsync(csvContent, ct) Task~Result~ImportSummaryDto~~
    }

    class ExpenseService {
        <<sealed>>
        -IAppDbContextFactory _dbContextFactory
        +ExpenseService(dbContextFactory)
        +AddExpenseAsync(request, ct) Task~Result~ExpenseDto~~
        +UpdateExpenseAsync(expenseId, request, ct) Task~Result~ExpenseDto~~
        +DeleteExpenseAsync(expenseId, ct) Task~Result~
        +GetByIdAsync(expenseId, ct) Task~ExpenseDto?~
        +GetExpensesPagedAsync(pageNumber, pageSize, ct) Task~PagedResult~ExpenseDto~~
        +GetExpensesByDateRangeAsync(...) Task~PagedResult~ExpenseDto~~
        -GetOrCreateSummaryAsync(context, year, month, categoryId, ct)$ Task~MonthlySummary~
        -ProjectPagedAsync(context, baseQuery, orderKey, descending, pageNumber, pageSize, ct)$ Task~PagedResult~ExpenseDto~~
    }

    class CategoryService {
        <<sealed>>
        -IAppDbContextFactory _dbContextFactory
        +CategoryService(dbContextFactory)
        +GetAllAsync(ct)
        +GetByIdAsync(categoryId, ct)
        +CreateAsync(name, colorHex, iconName, ct)
        +UpdateAsync(categoryId, name, colorHex, iconName, ct)
        +DeleteAsync(categoryId, ct)
    }

    class BudgetService {
        <<sealed>>
        -IAppDbContextFactory _dbContextFactory
        +BudgetService(dbContextFactory)
        +GetBudgetsForMonthAsync(year, month, ct)
        +SetBudgetAsync(categoryId, year, month, limitAmount, ct)
        +DeleteBudgetAsync(budgetId, ct)
    }

    class AnalyticsService {
        <<sealed>>
        -IAppDbContextFactory _dbContextFactory
        +AnalyticsService(dbContextFactory)
        +GetMonthlySummariesForYearAsync(year, ct)
        +GetCategoryBreakdownForMonthAsync(year, month, ct)
        +GetCategoryTrendAsync(categoryId, fromYear, toYear, ct)
        +GetTotalForMonthAsync(year, month, ct)
        +GetTotalForYearAsync(year, ct)
        +GetDailySpendingForMonthAsync(year, month, ct)
        +GetRadarComparisonAsync(year, month, historyMonths, ct)
    }

    class SearchService {
        <<sealed>>
        -IAppDbContextFactory _dbContextFactory
        +SearchService(dbContextFactory)
        +SearchAsync(query, ct)
        -BuildFilteredQuery(context, query)$ IQueryable~Expense~
        -BuildTextFilteredQuery(context, text)$ IQueryable~Expense~
        -ApplySort(query, sortBy, descending)$ IQueryable~Expense~
    }

    class DataPortabilityService {
        <<sealed>>
        -int CurrentSchemaVersion = 1$
        -IAppDbContextFactory _dbContextFactory
        +DataPortabilityService(dbContextFactory)
        +ExportToJsonAsync(ct)
        +ExportExpensesToCsvAsync(ct)
        +ImportFromJsonAsync(jsonContent, ct)
        +ImportExpensesFromCsvAsync(csvContent, ct)
    }

    class MappingExtensions {
        <<static>>
        +ToDto(Category)$ CategoryDto
        +ToDto(Expense, Category)$ ExpenseDto
        +ToDto(MonthlySummary, Category)$ MonthlySummaryDto
    }

    class Result {
        <<class>>
        +bool IsSuccess
        +string? Error
        +Success()$ Result
        +Failure(error)$ Result
        +Success~T~(value)$ Result~T~
        +Failure~T~(error)$ Result~T~
    }

    class Result~T~ {
        <<sealed>>
        +T? Value
    }

    class PagedResult~T~ {
        <<sealed>>
        +IReadOnlyList~T~ Items
        +int PageNumber
        +int PageSize
        +int TotalCount
        +int TotalPages
        +bool HasNextPage
        +bool HasPreviousPage
        +Empty(pageNumber, pageSize)$ PagedResult~T~
    }

    class CsvUtils {
        <<static>>
        +EscapeField(value)$ string
        +FormatDecimalInvariant(value)$ string
        +FormatDateInvariant(value)$ string
        +ParseRows(csvContent)$ List~List~string~~
    }

    IExpenseService <|.. ExpenseService
    ICategoryService <|.. CategoryService
    IBudgetService <|.. BudgetService
    IAnalyticsService <|.. AnalyticsService
    ISearchService <|.. SearchService
    IDataPortabilityService <|.. DataPortabilityService

    ExpenseService ..> MappingExtensions : usa
    CategoryService ..> MappingExtensions : usa
    SearchService ..> MappingExtensions : usa

    ExpenseService --> Result~T~ : ritorna
    CategoryService --> Result~T~ : ritorna
    BudgetService --> Result~T~ : ritorna
    DataPortabilityService --> Result~T~ : ritorna
    ExpenseService --> PagedResult~T~ : ritorna
    SearchService --> PagedResult~T~ : ritorna
    DataPortabilityService ..> CsvUtils : usa
    Result~T~ --|> Result
```

## Note

- Tutti i Service concreti dipendono **solo** da `IAppDbContextFactory` (astrazione
  definita in Infrastructure ma iniettata via DI): nessun Service tiene un `DbContext`
  come campo di istanza (evita problemi di thread-safety/lifetime in MAUI).
- `Result`/`Result<T>` disaccoppia i ViewModel dal dover fare `try/catch` su
  `DomainException`: i Service catturano le violazioni di dominio e le traducono in un
  `Result.Failure(...)`.
- `MappingExtensions` centralizza la conversione Entity → DTO, evitando duplicazione tra
  `ExpenseService`, `AnalyticsService`, `SearchService`.
