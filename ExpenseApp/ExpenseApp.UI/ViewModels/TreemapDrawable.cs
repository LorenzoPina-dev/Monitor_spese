using ExpenseApp.Application.DTOs;
using ExpenseApp.UI.Common;
using Microsoft.Maui.Graphics;

namespace ExpenseApp.UI.ViewModels;

/// <summary>
/// Disegna un Treemap (rettangoli proporzionali all'importo) tramite l'algoritmo
/// "squarified" (Bruls, Huizing, van Wijk): ad ogni passo sceglie quanti elementi
/// includere nella prossima "striscia" (riga o colonna, a seconda di quale lato del
/// rettangolo residuo è più corto) in modo da minimizzare il rapporto d'aspetto dei
/// rettangoli risultanti, così le celle restano leggibili invece di diventare strisce
/// sottilissime come farebbe un semplice layout proporzionale in una singola riga.
///
/// Nota di scope: il Domain di questa app non ha sottocategorie (solo Category), quindi
/// questo Treemap rappresenta un solo livello (categoria del mese selezionato, stessi dati
/// del grafico a ciambella): non è quindi una gerarchia "macro/sotto-categoria" annidata
/// come nella descrizione originale del grafico, ma la stessa scomposizione proporzionale
/// applicata a un layout diverso, più efficace quando le categorie sono numerose.
///
/// Renderizzato tramite GraphicsView nativo di .NET MAUI (IDrawable): nessuna dipendenza
/// da LiveCharts2, che non offre un tipo di serie Treemap.
/// </summary>
public sealed class TreemapDrawable : IDrawable
{
    private sealed record Item(string Name, decimal Value, Color Color);

    private readonly List<Item> _items;
    private readonly decimal _total;

    public TreemapDrawable(IReadOnlyList<MonthlySummaryDto> breakdown)
    {
        _items = breakdown
            .Where(b => b.TotalAmount > 0)
            .OrderByDescending(b => b.TotalAmount)
            .Select(b => new Item(b.CategoryName, b.TotalAmount, ParseColor(b.CategoryColorHex)))
            .ToList();

        _total = _items.Sum(i => i.Value);
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (_items.Count == 0 || _total <= 0)
        {
            canvas.FontColor = Colors.Gray;
            canvas.FontSize = 14;
            canvas.DrawString(
                "Nessuna spesa nel mese selezionato", dirtyRect, HorizontalAlignment.Center, VerticalAlignment.Center);
            return;
        }

        var totalArea = (double)dirtyRect.Width * dirtyRect.Height;
        var scaled = _items
            .Select(i => (Item: i, Area: (double)(i.Value / _total) * totalArea))
            .ToList();

        Squarify(scaled, dirtyRect, canvas);
    }

    private static void Squarify(List<(Item Item, double Area)> items, RectF rect, ICanvas canvas)
    {
        if (items.Count == 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        if (items.Count == 1)
        {
            DrawCell(canvas, items[0].Item, rect);
            return;
        }

        var remaining = new List<(Item Item, double Area)>(items);
        var shorterSide = Math.Min(rect.Width, rect.Height);

        // Costruisce la prossima striscia aggiungendo elementi uno alla volta finché
        // l'aggiunta migliora (o non peggiora) il rapporto d'aspetto peggiore della
        // striscia corrente: appena peggiora, la striscia è "chiusa" e va disegnata.
        var row = new List<(Item Item, double Area)>();
        while (remaining.Count > 0)
        {
            var candidateRow = new List<(Item Item, double Area)>(row) { remaining[0] };

            if (row.Count == 0 || Worst(candidateRow, shorterSide) <= Worst(row, shorterSide))
            {
                row.Add(remaining[0]);
                remaining.RemoveAt(0);
            }
            else
            {
                break;
            }
        }

        var remainingRect = LayoutRow(row, rect, canvas);
        Squarify(remaining, remainingRect, canvas);
    }

    /// <summary>
    /// Il "worst aspect ratio" della striscia proposta: più è vicino a 1, più le celle
    /// risultanti si avvicinano a dei quadrati (da cui il nome "squarified").
    /// </summary>
    private static double Worst(List<(Item Item, double Area)> row, double shorterSide)
    {
        var sum = row.Sum(r => r.Area);
        if (sum <= 0)
        {
            return double.MaxValue;
        }

        var maxArea = row.Max(r => r.Area);
        var minArea = row.Min(r => r.Area);
        var sideSquared = shorterSide * shorterSide;

        return Math.Max(
            sideSquared * maxArea / (sum * sum),
            sum * sum / (sideSquared * minArea));
    }

    /// <summary>
    /// Disegna la striscia lungo il lato più corto del rettangolo residuo (verticale se
    /// il rettangolo è più largo che alto, orizzontale altrimenti) e restituisce il
    /// rettangolo residuo per la ricorsione successiva.
    /// </summary>
    private static RectF LayoutRow(List<(Item Item, double Area)> row, RectF rect, ICanvas canvas)
    {
        var rowSum = row.Sum(r => r.Area);
        var layoutVertically = rect.Width >= rect.Height;

        if (layoutVertically)
        {
            var stripWidth = (float)(rowSum / rect.Height);
            var y = rect.Y;
            foreach (var (item, area) in row)
            {
                var h = (float)(area / stripWidth);
                DrawCell(canvas, item, new RectF(rect.X, y, stripWidth, h));
                y += h;
            }

            return new RectF(rect.X + stripWidth, rect.Y, Math.Max(0, rect.Width - stripWidth), rect.Height);
        }

        var stripHeight = (float)(rowSum / rect.Width);
        var x = rect.X;
        foreach (var (item, area) in row)
        {
            var w = (float)(area / stripHeight);
            DrawCell(canvas, item, new RectF(x, rect.Y, w, stripHeight));
            x += w;
        }

        return new RectF(rect.X, rect.Y + stripHeight, rect.Width, Math.Max(0, rect.Height - stripHeight));
    }

    private static void DrawCell(ICanvas canvas, Item item, RectF cellRect)
    {
        if (cellRect.Width <= 0 || cellRect.Height <= 0)
        {
            return;
        }

        const float padding = 1.5f;
        var inner = new RectF(
            cellRect.X + padding,
            cellRect.Y + padding,
            Math.Max(0, cellRect.Width - (2 * padding)),
            Math.Max(0, cellRect.Height - (2 * padding)));

        canvas.FillColor = item.Color;
        canvas.FillRectangle(inner);

        // Etichetta disegnata solo se la cella è abbastanza grande da contenerla in modo
        // leggibile: evita testo illeggibile sovrapposto su celle minuscole (categorie
        // marginali), che con un vero treemap possono facilmente ridursi a pochi pixel.
        if (inner.Width > 42 && inner.Height > 24)
        {
            canvas.FontColor = ReadableTextColor(item.Color);
            canvas.FontSize = 12;
            canvas.DrawString($"{item.Name}\n{item.Value:C0}", inner, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
    }

    /// <summary>Sceglie testo bianco o nero in base alla luminanza percepita dello sfondo (WCAG semplificato).</summary>
    private static Color ReadableTextColor(Color background)
    {
        var luminance = (0.299 * background.Red) + (0.587 * background.Green) + (0.114 * background.Blue);
        return luminance > 0.6 ? Colors.Black : Colors.White;
    }

    private static Color ParseColor(string colorHex) => ColorHexParser.ToMauiColor(colorHex);
}
