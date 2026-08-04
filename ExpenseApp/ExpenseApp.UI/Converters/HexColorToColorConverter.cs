using System.Globalization;

namespace ExpenseApp.UI.Converters;

/// <summary>
/// Converte il ColorHex di una Category (#RRGGBB o #AARRGGBB) in un Microsoft.Maui.Graphics.Color
/// per il binding diretto di indicatori visivi (BoxView, Border) nelle liste di spese/categorie,
/// senza dover duplicare la logica di parsing in ogni pagina XAML. Il parsing vero e proprio
/// vive in ExpenseApp.UI.Common.ColorHexParser (unico punto per tutta la UI, vedi quella
/// classe): questo converter è solo l'adattatore all'interfaccia IValueConverter di XAML.
/// </summary>
public sealed class HexColorToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        ExpenseApp.UI.Common.ColorHexParser.ToMauiColor(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException($"{nameof(HexColorToColorConverter)} supporta solo conversione one-way.");
}
