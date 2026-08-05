# Diagramma di Sequenza — Caricamento schermata Analytics (grafici)

Mostra come `AnalyticsViewModel` orchestri più servizi in parallelo/sequenza, e la
distinzione tra le query che leggono solo `MonthlySummaries` (istantanee) e l'unica
eccezione (Heatmap giornaliera) che interroga `Expenses`.

```mermaid
sequenceDiagram
    actor Utente
    participant Page as AnalyticsPage
    participant VM as AnalyticsViewModel
    participant Analytics as AnalyticsService
    participant Budget as BudgetService
    participant Category as CategoryService
    participant Ctx as AppDbContext
    participant SumT as MonthlySummaries
    participant ExpT as Expenses

    Utente->>Page: apre schermata Analytics
    Page->>VM: OnAppearing() -> LoadAnalyticsAsync()

    par Donut Chart (ripartizione mese)
        VM->>Analytics: GetCategoryBreakdownForMonthAsync(year, month)
        Analytics->>Ctx: CreateDbContext()
        Ctx->>SumT: JOIN Categories WHERE Year/Month
        SumT-->>VM: IReadOnlyList<MonthlySummaryDto>
    and Stacked Bar Chart (andamento annuale)
        VM->>Analytics: GetMonthlySummariesForYearAsync(year)
        Analytics->>SumT: JOIN Categories WHERE Year
        SumT-->>VM: IReadOnlyList<MonthlySummaryDto>
    and Totali
        VM->>Analytics: GetTotalForMonthAsync(year, month)
        VM->>Analytics: GetTotalForYearAsync(year)
        SumT-->>VM: SUM(TotalAmount) — su poche centinaia di righe
    and Heatmap calendario (ECCEZIONE)
        VM->>Analytics: GetDailySpendingForMonthAsync(year, month)
        Note over Analytics,ExpT: Unica query che legge Expenses:\nMonthlySummaries non ha granularità\ngiornaliera. Sfrutta IX_Expenses_Date,\nlimitata a un solo mese (~31 righe).
        Analytics->>ExpT: GroupBy(Date).Sum(Amount)
        ExpT-->>Analytics: righe grezze
        Analytics->>Analytics: ordina e costruisce DTO in memoria
        Analytics-->>VM: IReadOnlyList<DailySpendingDto>
    and Radar Chart (mese vs media storica)
        VM->>Analytics: GetRadarComparisonAsync(year, month, historyMonths=6)
        Analytics->>SumT: query mese corrente
        Analytics->>SumT: query storico (Year*12+Month range)
        Analytics->>Analytics: raggruppa/calcola media per categoria (in memoria)
        Analytics-->>VM: IReadOnlyList<CategoryRadarPointDto>
    and Bullet Graph (budget)
        VM->>Budget: GetBudgetsForMonthAsync(year, month)
        Budget->>Ctx: LEFT JOIN Budgets/Categories/MonthlySummaries
        Ctx-->>VM: IReadOnlyList<BudgetDto> (con ProgressRatio)
    and Picker categorie
        VM->>Category: GetAllAsync()
        Category-->>VM: IReadOnlyList<CategoryDto>
    end

    VM->>VM: costruisce ObservableCollection<ISeries>\n(LiveCharts2: Donut, StackedBar, Radar)
    VM->>VM: costruisce HeatmapDays, BudgetItems
    VM-->>Page: notifica binding (ObservableProperty)
    Page-->>Utente: renderizza grafici (< 5ms per query MonthlySummaries)
```
