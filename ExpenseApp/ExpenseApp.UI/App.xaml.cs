namespace ExpenseApp.UI;

// FIX: qui "Application" deve essere qualificato per esteso
// (Microsoft.Maui.Controls.Application). Scritto senza qualificazione, il compilatore
// C# risolve il nome nudo "Application" al namespace FRATELLO "ExpenseApp.Application"
// (il progetto Application Layer di questa solution) invece che alla classe base di MAUI:
// le regole di lookup dei namespace in C# considerano i namespace annidati/fratelli
// nell'antenato comune (qui "ExpenseApp") con priorità rispetto ai tipi importati da
// una "using" directory esterna, causando l'errore CS0118 ("'Application' è spazio dei
// nomi ma è usato come tipo"). Non un bug di MAUI: è una collisione di nomi che nasce
// dall'aver chiamato il progetto Application Layer letteralmente "ExpenseApp.Application".
public partial class App : Microsoft.Maui.Controls.Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // AppShell è risolta dal container DI (registrata in MauiProgram) così può
        // a sua volta ricevere in costruttore eventuali dipendenze necessarie alla
        // navigazione (nessuna, oggi, ma mantiene l'app coerente con il resto della
        // composition root basata su DI anziché su "new" sparsi nel codice).
        var shell = Handler?.MauiContext?.Services.GetService<AppShell>() ?? new AppShell();
        return new Window(shell);
    }
}
