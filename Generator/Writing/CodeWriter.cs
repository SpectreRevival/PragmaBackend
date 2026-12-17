using System.Text;

namespace Generator.Writing;

/// <summary>Builds indented C#.</summary>
public sealed class CodeWriter
{
    private readonly StringBuilder text = new();
    private int depth;

    public void Line(string line = "")
    {
        text.Append(' ', line.Length == 0 ? 0 : depth * 4).Append(line).Append('\n');
    }

    /// <summary>Writes a block in braces. Dispose the result to close it.</summary>
    public IDisposable Block(string header, string closing = "}")
    {
        Line(header);
        Line("{");
        depth++;
        return new Scope(() =>
        {
            depth--;
            Line(closing);
        });
    }

    public override string ToString()
    {
        return text.ToString();
    }

    private sealed class Scope(Action close) : IDisposable
    {
        public void Dispose()
        {
            close();
        }
    }
}
