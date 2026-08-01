using System.Globalization;

namespace ExpenseApp.UI.Converters;

/// <summary>
/// Inverte un valore booleano. Usato tipicamente per disabilitare un bottone (es. "Salva")
/// mentre IsBusy è true, senza dover introdurre una proprietà calcolata dedicata per
/// ogni singolo comando nel ViewModel.
/// </summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b ? !b : true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b ? !b : true;
}
