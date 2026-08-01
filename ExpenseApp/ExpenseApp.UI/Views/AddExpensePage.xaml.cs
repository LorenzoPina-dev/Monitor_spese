using ExpenseApp.UI.ViewModels;

namespace ExpenseApp.UI.Views;

/// <summary>
/// Code-behind del form spesa. Registrata come Transient nel container DI: ogni
/// navigazione (sia "Nuova spesa" che "Modifica spesa") ottiene un'istanza pulita
/// del ViewModel, evitando che lo stato di una modifica precedente sopravviva
/// accidentalmente alla successiva apertura in modalità creazione.
/// </summary>
public partial class AddExpensePage : ContentPage
{
    public AddExpensePage(AddExpenseViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
