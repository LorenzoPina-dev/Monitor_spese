# Diagramma dei Casi d'Uso — ExpenseApp

Funzionalità principali offerte all'utente, raggruppate per area (gestione spese,
categorie, budget, analisi, portabilità dati). Un solo attore (Utente): l'app è
single-user, locale, senza autenticazione multi-utente.

```mermaid
flowchart LR
    Utente(("👤 Utente"))

    subgraph UC_Spese["Gestione Spese"]
        UC1["Registrare una nuova spesa"]
        UC2["Modificare una spesa esistente"]
        UC3["Eliminare una spesa"]
        UC4["Sfogliare l'elenco spese\n(scroll infinito, paginato)"]
        UC5["Cercare spese\n(testo libero + filtri: data, categoria, importo)"]
    end

    subgraph UC_Categorie["Gestione Categorie"]
        UC6["Creare una categoria"]
        UC7["Modificare una categoria\n(nome, colore, icona)"]
        UC8["Eliminare una categoria\n(solo se senza spese collegate)"]
    end

    subgraph UC_Budget["Gestione Budget"]
        UC9["Impostare/aggiornare il budget\nmensile di una categoria"]
        UC10["Visualizzare l'avanzamento budget\n(Bullet Graph)"]
        UC11["Eliminare un budget"]
    end

    subgraph UC_Analisi["Analisi e Grafici"]
        UC12["Visualizzare ripartizione spese\ndel mese (Donut Chart)"]
        UC13["Visualizzare andamento annuale\nper categoria (Stacked Bar Chart)"]
        UC14["Visualizzare trend pluriennale\ndi una categoria"]
        UC15["Visualizzare Heatmap\ndel calendario giornaliero"]
        UC16["Confrontare mese corrente\nvs media storica (Radar Chart)"]
        UC17["Visualizzare Treemap\nripartizione proporzionale"]
    end

    subgraph UC_DataPortability["Portabilità Dati"]
        UC18["Esportare backup completo (JSON)"]
        UC19["Importare backup completo (JSON)\n— sostituzione totale"]
        UC20["Esportare spese (CSV)"]
        UC21["Importare spese (CSV)\n— sostituzione totale"]
    end

    Utente --> UC1
    Utente --> UC2
    Utente --> UC3
    Utente --> UC4
    Utente --> UC5
    Utente --> UC6
    Utente --> UC7
    Utente --> UC8
    Utente --> UC9
    Utente --> UC10
    Utente --> UC11
    Utente --> UC12
    Utente --> UC13
    Utente --> UC14
    Utente --> UC15
    Utente --> UC16
    Utente --> UC17
    Utente --> UC18
    Utente --> UC19
    Utente --> UC20
    Utente --> UC21

    UC1 -.->|include| UC22["Aggiorna MonthlySummary\n(automatico, transazionale)"]
    UC2 -.->|include| UC22
    UC3 -.->|include| UC22
    UC19 -.->|include| UC23["Ricalcola tutte le MonthlySummary\n(automatico, da zero)"]
    UC21 -.->|include| UC23

    UC6 -.->|extend| UC1
    UC2 -.->|extend, stessa pagina/VM di| UC1

    style UC22 fill:#f5f5f5,stroke:#757575,stroke-dasharray: 5 5
    style UC23 fill:#f5f5f5,stroke:#757575,stroke-dasharray: 5 5
```

## Mappatura Casi d'Uso → Interfacce Application Layer

| Area | Casi d'uso | Interfaccia |
|---|---|---|
| Gestione Spese | UC1-UC4 | `IExpenseService` |
| Ricerca | UC5 | `ISearchService` |
| Gestione Categorie | UC6-UC8 | `ICategoryService` |
| Gestione Budget | UC9-UC11 | `IBudgetService` |
| Analisi e Grafici | UC12-UC17 | `IAnalyticsService` |
| Portabilità Dati | UC18-UC21 | `IDataPortabilityService` |
