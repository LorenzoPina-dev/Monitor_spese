# Diagramma dei Componenti — Converters e Utility UI

Piccoli componenti trasversali della Presentation Layer, usati nel binding XAML delle
Views. `ColorHexParser` è il punto unico di conversione colore, per evitare
implementazioni duplicate/divergenti tra i vari consumer (XAML, LiveCharts/SkiaSharp,
GraphicsView).

```mermaid
classDiagram
    class IValueConverter {
        <<interface, .NET MAUI>>
        +Convert(value, targetType, parameter, culture) object
        +ConvertBack(value, targetType, parameter, culture) object
    }

    class BoolToOpacityConverter {
        <<sealed>>
        +Convert(...) object
        +ConvertBack(...) object
    }

    class HexColorToColorConverter {
        <<sealed>>
        +Convert(...) object
        +ConvertBack(...) object
    }

    class InverseBoolConverter {
        <<sealed>>
        +Convert(...) object
        +ConvertBack(...) object
    }

    class StringToBoolConverter {
        <<sealed>>
        +Convert(...) object
        +ConvertBack(...) object
    }

    class ColorHexParser {
        <<static>>
        +ToMauiColor(colorHex)$ Color
        +ToSKColor(colorHex)$ SKColor
    }

    IValueConverter <|.. BoolToOpacityConverter
    IValueConverter <|.. HexColorToColorConverter
    IValueConverter <|.. InverseBoolConverter
    IValueConverter <|.. StringToBoolConverter

    HexColorToColorConverter --> ColorHexParser : delega il parsing
    ColorHexParser ..> AnalyticsViewModel : usato anche da (LiveCharts/SkiaSharp)
    ColorHexParser ..> TreemapDrawable : usato anche da (GraphicsView)

    class AnalyticsViewModel {
        <<UI.ViewModels>>
    }
    class TreemapDrawable {
        <<UI.ViewModels>>
    }
```

## Utilizzo tipico nelle Views XAML

| Converter | Usato in | Scopo |
|---|---|---|
| `HexColorToColorConverter` | `MainPage`, `AddExpensePage` | Colora `BoxView`/`Border` con il colore della categoria |
| `BoolToOpacityConverter` | `AnalyticsPage` (Heatmap) | Attenua le celle fuori dal mese selezionato mantenendo l'allineamento a griglia 7 colonne |
| `InverseBoolConverter` | `AddExpensePage` | Disabilita il bottone "Salva" mentre `IsBusy = true` |
| `StringToBoolConverter` | tutte le pagine | Pilota la visibilità del banner d'errore in base a `ErrorMessage` |

## Nota architetturale

`ColorHexParser` è stato introdotto per **eliminare la duplicazione**: prima della sua
introduzione, la stessa logica di parsing esadecimale (con fallback a grigio su formato
non valido) era implementata tre volte in modo leggermente diverso (`Color.TryParse` nel
converter XAML, `SKColor.TryParse` in `AnalyticsViewModel`/`TreemapDrawable`). Ora è un
unico punto di verità, con lo stesso comportamento di fallback ovunque.
