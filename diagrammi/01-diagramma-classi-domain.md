# Diagramma di Classe — ExpenseApp.Domain

Entità pure del dominio (nessuna dipendenza da EF Core/MAUI). Incapsulamento tramite
costruttore privato + factory method statico (`Create` per nuove istanze, `Reconstruct`
per rimaterializzazione da persistenza/import), niente setter pubblici: ogni istanza è
sempre valida (invariante di dominio) fin dalla creazione.

```mermaid
classDiagram
    class Expense {
        <<sealed>>
        -const decimal MaxAmount = 1_000_000_000
        +Guid Id
        +decimal Amount
        +string Title
        +string? Description
        +DateTime Date
        +Guid CategoryId
        +DateTime CreatedAtUtc
        +DateTime UpdatedAtUtc
        -Expense(id, amount, title, description, date, categoryId, createdAtUtc, updatedAtUtc)
        -Expense()
        +Create(amount, title, description, date, categoryId)$ Expense
        +Reconstruct(id, amount, title, description, date, categoryId, createdAtUtc, updatedAtUtc)$ Expense
        +UpdateAmount(newAmount) void
        +UpdateTitle(newTitle) void
        +UpdateDescription(newDescription) void
        +UpdateDate(newDate) void
        +ReassignCategory(newCategoryId) void
        +ApplyChanges(amount, title, description, date, categoryId) void
        -Touch() void
        -ValidateAmount(amount)$ void
        -ValidateTitle(title)$ void
        -ValidateCategoryId(categoryId)$ void
        -NormalizeDescription(description)$ string?
        -NormalizeDate(date)$ DateTime
    }

    class Category {
        <<sealed>>
        -Regex HexColorPattern$
        +Guid Id
        +string Name
        +string ColorHex
        +string IconName
        -Category(id, name, colorHex, iconName)
        -Category()
        +Create(name, colorHex, iconName)$ Category
        +Reconstruct(id, name, colorHex, iconName)$ Category
        +Rename(newName) void
        +ChangeColor(newColorHex) void
        +ChangeIcon(newIconName) void
        -ValidateName(name)$ void
        -ValidateColorHex(colorHex)$ void
        -ValidateIconName(iconName)$ void
    }

    class Budget {
        <<sealed>>
        +Guid Id
        +Guid CategoryId
        +int Year
        +int Month
        +decimal LimitAmount
        -Budget(id, categoryId, year, month, limitAmount)
        -Budget()
        +Create(categoryId, year, month, limitAmount)$ Budget
        +Reconstruct(id, categoryId, year, month, limitAmount)$ Budget
        +UpdateLimit(newLimitAmount) void
        -ValidateCategoryId(categoryId)$ void
        -ValidateYear(year)$ void
        -ValidateMonth(month)$ void
        -ValidateLimitAmount(limitAmount)$ void
    }

    class MonthlySummary {
        <<sealed>>
        +int Year
        +int Month
        +Guid CategoryId
        +decimal TotalAmount
        +int ExpenseCount
        -MonthlySummary(year, month, categoryId, totalAmount, expenseCount)
        -MonthlySummary()
        +CreateEmpty(year, month, categoryId)$ MonthlySummary
        +Reconstruct(year, month, categoryId, totalAmount, expenseCount)$ MonthlySummary
        +ApplyExpenseAdded(amount) void
        +ApplyExpenseRemoved(amount) void
        +ApplyAmountDelta(delta) void
        -ValidateYear(year)$ void
        -ValidateMonth(month)$ void
        -ValidateCategoryId(categoryId)$ void
    }

    class DomainException {
        <<sealed, Exception>>
        +DomainException(message)
        +DomainException(message, innerException)
    }

    Expense "N" --> "1" Category : CategoryId (riferimento logico, no navigation property)
    Budget "N" --> "1" Category : CategoryId
    MonthlySummary "N" --> "1" Category : CategoryId
    MonthlySummary "1" ..> "N" Expense : aggregato pre-calcolato\n(Year, Month, CategoryId)

    Expense ..> DomainException : lancia in caso di\nviolazione invarianti
    Category ..> DomainException : lancia
    Budget ..> DomainException : lancia
    MonthlySummary ..> DomainException : lancia
```

## Note di design

- **Nessuna navigation property**: `Expense`/`Budget`/`MonthlySummary` conoscono solo
  `CategoryId` (Guid), non un riferimento diretto a `Category` → bassa coerenza di dominio;
  il vincolo relazionale (FK, `DeleteBehavior.Restrict`) è comunque applicato a livello di
  schema in `AppDbContext` (Infrastructure).
- **`MonthlySummary` come tabella di pre-aggregazione**: mantenuta sincronizzata ad ogni
  scrittura su `Expenses`, nella stessa transazione DB (vedi `ExpenseService`), per evitare
  `SUM`/`GROUP BY` a runtime su tabelle potenzialmente con 30.000+ righe.
- **`MaxAmount` su `Expense`**: guardia di business (1 miliardo) contro importi
  irrealistici/errori di digitazione.
- **Normalizzazione data**: `Expense.NormalizeDate` tronca l'orario alla precisione del
  giorno, per coerenza negli aggregati mensili e nelle ricerche per intervallo.
