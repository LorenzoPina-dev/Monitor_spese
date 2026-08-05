# Diagramma DTO / Contratti Dati — ExpenseApp.Application.DTOs

Tutti i DTO sono `record` immutabili (`sealed record`): eliminano il rischio che la
Presentation Layer modifichi per errore uno stato che dovrebbe invece passare sempre dai
metodi dei Service. I DTO "di lettura" (per binding UI) sono volutamente separati dai
DTO "di richiesta" (input) e dai DTO "di export" (contratto di formato file stabile).

```mermaid
classDiagram
    class ExpenseDto {
        <<record>>
        +Guid Id
        +decimal Amount
        +string Title
        +string? Description
        +DateTime Date
        +Guid CategoryId
        +string CategoryName
        +string CategoryColorHex
        +string CategoryIconName
    }

    class CategoryDto {
        <<record>>
        +Guid Id
        +string Name
        +string ColorHex
        +string IconName
    }

    class BudgetDto {
        <<record>>
        +Guid Id
        +Guid CategoryId
        +string CategoryName
        +string CategoryColorHex
        +int Year
        +int Month
        +decimal LimitAmount
        +decimal SpentAmount
        +double ProgressRatio
    }

    class MonthlySummaryDto {
        <<record>>
        +int Year
        +int Month
        +Guid CategoryId
        +string CategoryName
        +string CategoryColorHex
        +decimal TotalAmount
        +int ExpenseCount
    }

    class DailySpendingDto {
        <<record>>
        +DateTime Date
        +decimal TotalAmount
    }

    class CategoryRadarPointDto {
        <<record>>
        +Guid CategoryId
        +string CategoryName
        +string CategoryColorHex
        +decimal CurrentAmount
        +decimal HistoricalAverageAmount
    }

    class CreateExpenseRequest {
        <<record - INPUT>>
        +decimal Amount
        +string Title
        +string? Description
        +DateTime Date
        +Guid CategoryId
    }

    class UpdateExpenseRequest {
        <<record - INPUT>>
        +decimal Amount
        +string Title
        +string? Description
        +DateTime Date
        +Guid CategoryId
    }

    class SearchExpensesQuery {
        <<record - INPUT>>
        +string? Text
        +DateTime? DateFrom
        +DateTime? DateTo
        +int? Month
        +Guid? CategoryId
        +decimal? MinAmount
        +decimal? MaxAmount
        +ExpenseSortField SortBy
        +bool Descending
        +int PageNumber
        +int PageSize
    }

    class ExpenseSortField {
        <<enum>>
        Date
        Amount
        Title
    }

    class ExportedCategoryDto {
        <<record - FILE FORMAT>>
        +Guid Id
        +string Name
        +string ColorHex
        +string IconName
    }

    class ExportedExpenseDto {
        <<record - FILE FORMAT>>
        +Guid Id
        +decimal Amount
        +string Title
        +string? Description
        +DateTime Date
        +Guid CategoryId
        +DateTime CreatedAtUtc
        +DateTime UpdatedAtUtc
    }

    class ExportedBudgetDto {
        <<record - FILE FORMAT>>
        +Guid Id
        +Guid CategoryId
        +int Year
        +int Month
        +decimal LimitAmount
    }

    class ExportBundleDto {
        <<record - FILE FORMAT>>
        +int SchemaVersion
        +DateTime ExportedAtUtc
        +IReadOnlyList~ExportedCategoryDto~ Categories
        +IReadOnlyList~ExportedExpenseDto~ Expenses
        +IReadOnlyList~ExportedBudgetDto~ Budgets
    }

    class ImportSummaryDto {
        <<record - OUTPUT>>
        +int CategoriesCreated
        +int CategoriesUpdated
        +int ExpensesCreated
        +int ExpensesUpdated
        +int BudgetsCreated
        +int BudgetsUpdated
        +IReadOnlyList~string~ Warnings
    }

    ExpenseDto "N" --> "1" CategoryDto : denormalizzato\n(nome/colore/icona già risolti)
    BudgetDto "N" --> "1" CategoryDto : denormalizzato
    MonthlySummaryDto "N" --> "1" CategoryDto : denormalizzato
    CategoryRadarPointDto "N" --> "1" CategoryDto : denormalizzato
    SearchExpensesQuery --> ExpenseSortField : usa
    ExportBundleDto --> "N" ExportedCategoryDto
    ExportBundleDto --> "N" ExportedExpenseDto
    ExportBundleDto --> "N" ExportedBudgetDto
    CreateExpenseRequest ..> ExpenseDto : produce (via IExpenseService)
    UpdateExpenseRequest ..> ExpenseDto : produce (via IExpenseService)
```

## Distinzione dei contratti

| Categoria | DTO | Direzione | Scopo |
|---|---|---|---|
| Lettura/Binding UI | `ExpenseDto`, `CategoryDto`, `BudgetDto`, `MonthlySummaryDto`, `DailySpendingDto`, `CategoryRadarPointDto` | Service → UI | Rendering diretto, denormalizzati con dati categoria |
| Richiesta/Input | `CreateExpenseRequest`, `UpdateExpenseRequest`, `SearchExpensesQuery` | UI → Service | Evita che la UI "reinvii" un DTO di lettura con campi non modificabili (es. `Id`) |
| Formato file (stabile) | `ExportedCategoryDto`, `ExportedExpenseDto`, `ExportedBudgetDto`, `ExportBundleDto` | Service ↔ File JSON | Contratto retrocompatibile tra versioni dell'app (`SchemaVersion`) |
| Esito operazione | `ImportSummaryDto`, `Result`, `Result<T>` | Service → UI | Esito di import/CRUD senza eccezioni non gestite |
