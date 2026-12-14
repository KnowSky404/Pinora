using System.Text;

namespace Pinora.Core;

public enum RecognitionLayout { Lines, Paragraph, Columns }

public static class RecognitionText
{
    public static bool Includes(PixelRect selection, PixelRect word) =>
        selection.Area == 1 ? word.Contains(new(selection.X, selection.Y)) :
        selection.Contains(new(word.X + word.Width / 2, word.Y + word.Height / 2));

    public static string Format(Recognition result, PixelRect? selection, RecognitionLayout layout)
    {
        if (selection == null && (layout != RecognitionLayout.Columns || result.Words.Count == 0))
            return layout == RecognitionLayout.Paragraph
                ? JoinParagraph(result.Text.ReplaceLineEndings("\n").Split('\n')) : result.Text;

        var words = result.Words.Where(word => selection == null || Includes(selection.Value, word.Bounds));
        if (layout == RecognitionLayout.Columns)
            return Columns(words);
        var lines = words.GroupBy(word => word.Line).Select(line => JoinWords(line));
        return layout == RecognitionLayout.Paragraph ? JoinParagraph(lines) : string.Join(Environment.NewLine, lines);
    }

    private static string JoinParagraph(IEnumerable<string> lines) =>
        Recognition.NormalizeLine(string.Join(" ", lines.Select(line => line.Trim()).Where(line => line.Length > 0)));

    private static string JoinWords(IEnumerable<TextFragment> words)
    {
        var line = new StringBuilder();
        foreach (var word in words)
        {
            if (word.Text.Length == 0) continue;
            if (line.Length > 0 && !",.;:!?%)]}，。！？：；、".Contains(word.Text[0]) &&
                !"([{（《".Contains(line[^1]))
                line.Append(' ');
            line.Append(word.Text);
        }
        return Recognition.NormalizeLine(line.ToString());
    }

    // Geometric reading order is opt-in. Keep the engine's order for normal text.
    private static string Columns(IEnumerable<TextFragment> words)
    {
        var lines = new List<string>();
        var row = new List<TextFragment>();
        int center = 0, height = 0;
        foreach (var word in words.OrderBy(w => w.Bounds.Y + w.Bounds.Height / 2))
        {
            var box = word.Bounds;
            int y = box.Y + box.Height / 2;
            if (row.Count > 0 && (y - center) * 2 > Math.Min(height, box.Height))
            {
                lines.Add(Cells(row));
                row.Clear();
            }
            if (row.Count == 0)
                (center, height) = (y, box.Height);
            row.Add(word);
        }
        if (row.Count > 0) lines.Add(Cells(row));
        return string.Join(Environment.NewLine, lines);
    }

    private static string Cells(List<TextFragment> row)
    {
        var cells = new List<string>();
        var cell = new List<TextFragment>();
        int right = 0;
        foreach (var word in row.OrderBy(w => w.Bounds.X))
        {
            if (cell.Count > 0 && word.Bounds.X - right >= Math.Max(word.Bounds.Height, cell[^1].Bounds.Height))
            {
                cells.Add(JoinWords(cell));
                cell.Clear();
            }
            cell.Add(word);
            right = Math.Max(right, word.Bounds.Right);
        }
        cells.Add(JoinWords(cell));
        return string.Join("\t", cells);
    }
}
