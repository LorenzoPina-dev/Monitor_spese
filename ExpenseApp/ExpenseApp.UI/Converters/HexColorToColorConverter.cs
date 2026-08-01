using System.Globalization;

namespace ExpenseApp.UI.Converters;

/// <summary>
/// Converte il ColorHex di una Category (#RRGGBB o #AARRGGBB) in un Microsoft.Maui.Graphics.Color
/// per il binding diretto di indicatori visivi (BoxView, Border) nelle liste di spese/categorie,
/// senza dover duplicare la logica di parsing in ogni pagina XAML.
/// </summary>
public sealed class HexColorToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                return Color.FromArgb(hex);
            }
            catch (FormatException)
            {
                return Colors.Gray;
            }
        }

        return Colors.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException($"{nameof(HexColorToColorConverter)} supporta solo conversione one-way.");
}
