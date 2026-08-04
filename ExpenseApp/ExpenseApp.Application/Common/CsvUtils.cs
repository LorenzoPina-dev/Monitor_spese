using System.Globalization;
using System.Text;

namespace ExpenseApp.Application.Common;

/// <summary>
/// Utility minimale di lettura/scrittura CSV conforme a RFC 4180 (virgolette per i campi
/// che contengono virgole, virgolette o a-capo; virgolette raddoppiate per l'escape).
/// Scritta ad hoc invece di aggiungere una dipendenza NuGet (es. CsvHelper) perché il
/// bisogno reale del progetto è ridotto a una sola tabella (Expenses, 5 colonne):
/// non giustifica il peso di una libreria esterna.
/// </summary>
public static class CsvUtils
{
    public static string EscapeField(string? value)
    {
        value ??= string.Empty;

        var needsQuoting = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        if (!needsQuoting)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static string FormatDecimalInvariant(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string FormatDateInvariant(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Effettua il parsing dell'intero contenuto CSV in righe di campi stringa (già
    /// "unescaped"). Gestisce correttamente campi quotati con virgole/a-capo/virgolette
    /// incluse al loro interno, cosa che un semplice <c>line.Split(',')</c> non potrebbe fare.
    /// </summary>
    public static List<List<string>> ParseRows(string csvContent)
    {
        var rows = new List<List<string>>();
        var currentRow = new List<string>();
        var currentField = new StringBuilder();
        var insideQuotes = false;
        var i = 0;

        while (i < csvContent.Length)
        {
            var c = csvContent[i];

            if (insideQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csvContent.Length && csvContent[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i += 2;
                        continue;
                    }

                    insideQuotes = false;
                    i++;
                    continue;
                }

                currentField.Append(c);
                i++;
                continue;
            }

            switch (c)
            {
                case '"':
                    insideQuotes = true;
                    i++;
                    break;
                case ',':
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    i++;
                    break;
                case '\r':
                    i++;
                    break;
                case '\n':
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    if (currentRow.Count > 1 || !string.IsNullOrEmpty(currentRow[0]))
                    {
                        rows.Add(currentRow);
                    }

                    currentRow = new List<string>();
                    i++;
                    break;
                default:
                    currentField.Append(c);
                    i++;
                    break;
            }
        }

        // Ultimo campo/riga senza terminatore finale (file che non finisce con newline).
        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            rows.Add(currentRow);
        }

        return rows;
    }
}
