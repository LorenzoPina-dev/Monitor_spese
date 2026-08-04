using System.Globalization;

namespace ExpenseApp.UI.Converters;

/// <summary>
/// Converte un bool in un'opacità (1.0 / 0.15): usato nella Heatmap del calendario
/// (AnalyticsPage) per attenuare visivamente le celle di "riempimento" dei giorni fuori
/// dal mese selezionato (HeatmapDayItem.IsInCurrentMonth = false), mantenendo comunque
/// occupato lo spazio della griglia per il corretto allineamento Lun-Dom a 7 colonne
/// (a differenza di IsVisible=False, che rimuoverebbe la cella e disallineerebbe la riga).
/// </summary>
public sealed class BoolToOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 1.0 : 0.15;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException($"{nameof(BoolToOpacityConverter)} supporta solo conversione one-way.");
}
