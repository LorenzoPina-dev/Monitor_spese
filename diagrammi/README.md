# Diagrammi Architetturali — ExpenseApp

Diagrammi generati analizzando in dettaglio il codice sorgente presente in
`D:\github\Monitor_spese\ExpenseApp` (solution .NET MAUI, Clean Architecture a 4 layer).
Tutti i diagrammi sono in formato **Mermaid** (blocchi ` ```mermaid `), renderizzati
automaticamente da GitHub, GitLab, Azure DevOps, Obsidian, VS Code (estensione "Markdown
Preview Mermaid Support") e molti altri editor Markdown.

## Indice

| # | File | Contenuto |
|---|---|---|
| 00 | [00-architettura-generale.md](00-architettura-generale.md) | Overview dei 4 layer (Domain/Infrastructure/Application/UI) e direzione delle dipendenze |
| 01 | [01-diagramma-classi-domain.md](01-diagramma-classi-domain.md) | Diagramma di classe — entità `Expense`, `Category`, `Budget`, `MonthlySummary`, `DomainException` |
| 02 | [02-diagramma-classi-application.md](02-diagramma-classi-application.md) | Diagramma di classe — interfacce e implementazioni dei Service applicativi (`I*Service` → `*Service`) |
| 03 | [03-diagramma-dto-contratti-dati.md](03-diagramma-dto-contratti-dati.md) | Contratti dati (DTO) — lettura/binding, richiesta/input, formato file export/import |
| 04 | [04-diagramma-classi-infrastructure.md](04-diagramma-classi-infrastructure.md) | Diagramma di classe — persistenza EF Core/SQLite/SQLCipher, sicurezza, FTS5 |
| 05 | [05-diagramma-classi-ui.md](05-diagramma-classi-ui.md) | Diagramma di classe — ViewModels MVVM, Views, Shell, composition root |
| 06 | [06-diagramma-er-database.md](06-diagramma-er-database.md) | Diagramma Entità-Relazione dello schema SQLite fisico (tabelle, indici, FK) |
| 07 | [07-diagramma-sequenza-add-expense.md](07-diagramma-sequenza-add-expense.md) | Sequenza — creazione spesa con transazione atomica Expenses + MonthlySummaries |
| 08 | [08-diagramma-sequenza-analytics.md](08-diagramma-sequenza-analytics.md) | Sequenza — caricamento schermata grafici (Donut, Stacked Bar, Radar, Heatmap, Bullet Graph) |
| 09 | [09-diagramma-sequenza-avvio-app.md](09-diagramma-sequenza-avvio-app.md) | Sequenza — bootstrap `MauiProgram`, DI, apertura DB cifrato, seed dati |
| 10 | [10-diagramma-sequenza-import-export.md](10-diagramma-sequenza-import-export.md) | Sequenza — export/import JSON (backup completo) e CSV (solo spese) |
| 11 | [11-diagramma-componenti-progetti.md](11-diagramma-componenti-progetti.md) | Diagramma dei componenti — progetti `.csproj` della solution e loro dipendenze |
| 12 | [12-diagramma-dependency-injection.md](12-diagramma-dependency-injection.md) | Diagramma DI — ciclo di vita (Singleton/Transient) di tutti i servizi registrati |
| 13 | [13-diagramma-converters-utility-ui.md](13-diagramma-converters-utility-ui.md) | Converters XAML e utility trasversali (`ColorHexParser`) |
| 14 | [14-diagramma-casi-uso.md](14-diagramma-casi-uso.md) | Diagramma dei casi d'uso — funzionalità offerte all'utente, mappate sulle interfacce Application |
| 15 | [15-diagrammi-stato-lifecycle.md](15-diagrammi-stato-lifecycle.md) | Diagrammi di stato — ciclo di vita `Expense`, `MonthlySummary`, avvio app/sicurezza |
| 16 | [16-diagramma-strategia-test.md](16-diagramma-strategia-test.md) | Struttura e strategia dei 4 progetti di test (unit, performance, scalabilità, sicurezza) |

## Struttura del progetto analizzato

```
ExpenseApp/
├── ExpenseApp.Domain/              → Entità pure (Expense, Category, Budget, MonthlySummary)
├── ExpenseApp.Domain.Tests/
├── ExpenseApp.Infrastructure/      → EF Core, SQLite/SQLCipher, SecureStorage, FTS5
├── ExpenseApp.Application/         → Services, Interfaces, DTOs, Mapping, Common (Result/PagedResult)
├── ExpenseApp.Application.Tests/   → Unit + Performance + Scalability + Security
├── ExpenseApp.UI/                  → .NET MAUI: Views, ViewModels, MauiProgram (composition root)
└── ExpenseApp.UI.Tests/            → Test dei ViewModel
```

## Come visualizzare i diagrammi

- **GitHub/GitLab**: aprire direttamente i file `.md`, i blocchi Mermaid si renderizzano
  automaticamente nella pagina.
- **VS Code**: installare l'estensione "Markdown Preview Mermaid Support" e usare
  `Ctrl+Shift+V`.
- **Editor online**: incollare il contenuto di un blocco ` ```mermaid ` su
  https://mermaid.live per un rendering/export immediato in SVG/PNG.
