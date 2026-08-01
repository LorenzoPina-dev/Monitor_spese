using ExpenseApp.UI.Views;

namespace ExpenseApp.UI;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        // Route per la navigazione push (Shell.GoToAsync) verso pagine che non sono
        // ShellContent di primo livello: AddExpensePage (creazione E modifica, tramite
        // query parameter "Id") e AnalyticsPage.
        Routing.RegisterRoute(nameof(AddExpensePage), typeof(AddExpensePage));
        Routing.RegisterRoute(nameof(AnalyticsPage), typeof(AnalyticsPage));
    }
}
