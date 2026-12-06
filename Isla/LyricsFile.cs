using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Isla;

/// <summary>
/// Lee el formato "Lyricsfile" de LRCLIB (YAML), que trae el momento en que empieza cada palabra.
/// Solo entiende la parte "lines" que usa ese formato; ante algo inesperado devuelve null y la
/// letra se muestra línea por línea como siempre.
/// </summary>
public static class LyricsFile
{
    private static readonly Regex Entry = new(@"^( *)(- )?([a-z_]+):(?: (.*))?$", RegexOptions.Compiled);

    private sealed class Raw
    {
        public string Text = "";
        public int? Start, End;
        public List<Raw> Words = new();
    }

    public static List<LyricLine>? Parse(string yaml)
    {
        var raw = new List<Raw>();
        bool inLines = false;
        foreach (var full in yaml.Split('\n'))
        {
            string l = full.TrimEnd('\r');
            if (l.Length == 0) continue;
            if (!inLines) { inLines = l.TrimEnd() == "lines:"; continue; }

            var m = Entry.Match(l);
            if (!m.Success) return null;
            int indent = m.Groups[1].Length;
            bool item = m.Groups[2].Success;
            string key = m.Groups[3].Value, value = m.Groups[4].Value.Trim();
            if (indent == 0 && !item) break; // empieza otra sección ("plain:")

            if (item && indent == 0) raw.Add(new Raw());
            if (raw.Count == 0) return null;
            var line = raw[^1];
            if (item && indent > 0) line.Words.Add(new Raw());
            bool isWord = (item && indent > 0) || indent > 2;
            if (isWord && line.Words.Count == 0) return null;
            var target = isWord ? line.Words[^1] : line;

            if (key == "text")
            {
                var text = Unquote(value);
                if (text == null) return null;
                target.Text = text;
            }
            else if (key is "start_ms" or "end_ms")
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms)) return null;
                if (key == "start_ms") target.Start = ms; else target.End = ms;
            }
        }

        if (raw.Count == 0 || raw.Any(r => r.Start == null)) return null;
        raw = raw.OrderBy(r => r.Start).ToList();

        var result = new List<LyricLine>();
        for (int i = 0; i < raw.Count; i++)
        {
            var r = raw[i];
            int next = i + 1 < raw.Count ? raw[i + 1].Start!.Value : int.MaxValue;
            var words = new List<LyricWord>();
            var parts = r.Words.Where(w => w.Start != null).ToList();
            for (int k = 0; k < parts.Count; k++)
            {
                int start = parts[k].Start!.Value;
                // Sin final propio, la palabra dura hasta la siguiente; la última, hasta el final de
                // la línea (con un mínimo, para que no se llene de golpe)
                int end = parts[k].End
                    ?? (k + 1 < parts.Count ? parts[k + 1].Start!.Value
                        : Math.Min(next, Math.Max(r.End ?? 0, start + 350)));
                words.Add(new LyricWord(TimeSpan.FromMilliseconds(start),
                    TimeSpan.FromMilliseconds(Math.Max(end, start)), parts[k].Text));
            }

            int lineEnd = r.End ?? (words.Count > 0 ? (int)words[^1].End.TotalMilliseconds : r.Start!.Value);
            if (words.Count > 0) lineEnd = Math.Max(lineEnd, (int)words[^1].End.TotalMilliseconds);
            result.Add(new LyricLine(TimeSpan.FromMilliseconds(r.Start!.Value), r.Text.Trim())
            {
                End = TimeSpan.FromMilliseconds(lineEnd),
                Words = words.Count > 0 ? words : null,
            });
        }
        return result.Any(x => x.Words != null) ? result : null;
    }

    private static string? Unquote(string v)
    {
        if (v.Length == 0) return "";
        if (v[0] is not ('\'' or '"')) return v is "|" or "|-" or ">" or ">-" ? null : v;
        if (v.Length < 2 || v[^1] != v[0]) return null;
        string inner = v[1..^1];
        if (v[0] == '\'') return inner.Replace("''", "'");
        try { return Regex.Unescape(inner); }
        catch (ArgumentException) { return null; }
    }
}
