using System.Text;

namespace sutty.Core.Plugins;

public sealed record AiReplySegment(string Text, bool IsCode, string Language = "");

/// <summary>Splits a reply into prose and fenced code for display. The reply itself is never changed.</summary>
public static class AiReplyText
{
    public static IReadOnlyList<AiReplySegment> Split(string reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var segments = new List<AiReplySegment>();
        var buffer = new StringBuilder();
        int fence = 0;
        string language = "";

        void Flush(bool code)
        {
            string text = buffer.ToString().Trim('\n');
            buffer.Clear();
            if (!string.IsNullOrWhiteSpace(text)) segments.Add(new AiReplySegment(text, code, code ? language : ""));
        }

        foreach (string raw in reply.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            string trimmed = line.Trim();
            int ticks = trimmed.Length - trimmed.TrimStart('`').Length;
            string info = trimmed[ticks..].Trim();
            if (fence == 0 && ticks >= 3 && !info.Contains('`'))
            {
                Flush(false);
                fence = ticks;
                language = info.Split(' ')[0];
            }
            else if (fence > 0 && ticks >= fence && info.Length == 0)
            {
                Flush(true);
                fence = 0;
            }
            else buffer.Append(line).Append('\n');
        }
        // An unclosed fence is a truncated reply: keep the remainder as code.
        Flush(fence > 0);
        // A reply made only of fences or blank lines must still show something.
        return segments.Count > 0 ? segments : [new AiReplySegment(reply, false)];
    }
}
