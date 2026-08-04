using SkiaSharp;

namespace ExpenseApp.UI.Common;

/// <summary>
/// Punto UNICO di conversione "colore esadecimale della Category (#RRGGBB o #AARRGGBB) →
/// colore nel tipo richiesto dal consumer". Prima dell'introduzione di questa classe,
/// la stessa logica di parsing (con fallback a grigio su formato non valido) era
/// duplicata in tre punti indipendenti — HexColorToColorConverter (per i binding XAML),
/// AnalyticsViewModel.ParseColor (per LiveCharts/SkiaSharp) e TreemapDrawable.ParseColor
/// (per GraphicsView) — con implementazioni leggermente diverse tra loro (API di parsing
/// diverse: Color.FromArgb+try/catch, SKColor.TryParse, Color.TryParse). Un domani, se il
/// formato colore delle categorie cambiasse, andrebbe aggiornato un solo posto invece di
/// tre, con lo stesso comportamento di fallback ovunque.
/// </summary>
public static class ColorHexParser
{
    /// <summary>Colore di fallback quando l'esadecimale non è valido: grigio neutro, mai un colore "a sorpresa".</summary>
    public static Color ToMauiColor(string? colorHex) =>
        !string.IsNullOrWhiteSpace(colorHex) && Color.TryParse(colorHex, out var color) ? color : Colors.Gray;

    public static SKColor ToSKColor(string? colorHex) =>
        !string.IsNullOrWhiteSpace(colorHex) && SKColor.TryParse(colorHex, out var color) ? color : SKColors.Gray;
}
