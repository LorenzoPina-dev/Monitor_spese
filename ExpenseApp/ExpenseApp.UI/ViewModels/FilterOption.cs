namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// Voce di un Picker di filtro numerico opzionale (anno o mese): <see cref="Value"/> null
/// rappresenta l'opzione "tutti" (nessun filtro su questo criterio), <see cref="Label"/> è
/// il testo mostrato nel Picker. Tipo non generico (a differenza di un ipotetico
/// PickerOption&lt;int&gt;) per restare compatibile con x:DataType nel binding XAML di
/// MainPage, che non supporta comodamente generici nell'attributo.
/// </summary>
public sealed record FilterOption(int? Value, string Label)
{
    public override string ToString() => Label;
}
