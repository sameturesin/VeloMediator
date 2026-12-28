using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace VeloMediator.Migration;

/// <summary>Changes to the text of one file. Everything that is not named here keeps its formatting and its comments.</summary>
internal sealed class Edits(string text)
{
    private readonly List<(TextSpan Span, string Text)> _edits = [];

    public string Text => text;

    public bool IsEmpty => _edits.Count == 0;

    public void Replace(TextSpan span, string replacement) => _edits.Add((span, replacement));

    public void Insert(int position, string inserted) => _edits.Add((new TextSpan(position, 0), inserted));

    /// <summary>Forgets the changes inside of a part that is replaced as a whole.</summary>
    public void ReplaceAll(TextSpan span, string replacement)
    {
        _edits.RemoveAll(e => span.Contains(e.Span));
        Replace(span, replacement);
    }

    public string Apply() => Apply(new TextSpan(0, text.Length));

    /// <summary>One part of the text, with the changes inside of it.</summary>
    public string Apply(TextSpan part)
    {
        var result = new StringBuilder();
        var position = part.Start;
        foreach (var (span, replacement) in _edits.Where(e => part.Contains(e.Span)).OrderBy(static e => e.Span.Start).ThenBy(static e => e.Span.Length > 0))
        {
            if (span.Start < position)
            {
                throw new InvalidOperationException($"Two changes overlap at position {span.Start}: '{replacement}'.");
            }

            result.Append(text, position, span.Start - position).Append(replacement);
            position = span.End;
        }

        return result.Append(text, position, part.End - position).ToString();
    }
}
