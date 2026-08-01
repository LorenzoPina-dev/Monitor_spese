using System.Globalization;

namespace ExpenseApp.UI.Converters;

/// <summary>
/// Converte una stringa in bool per pilotare la visibilità di banner/label condizionali
/// (es. ErrorMessage): true se la stringa non è null/vuota/whitespace. Usato al posto di
/// un DataTrigger per restare dichiarativo e riusabile in tutte le pagine.
/// </summary>
public sealed class StringToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && !string.IsNullOrWhiteSpace(s);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException($"{nameof(StringToBoolConverter)} supporta solo conversione one-way.");
}
