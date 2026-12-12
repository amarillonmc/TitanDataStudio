using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TitanDataStudio
{
    // Keep an exact, byte-for-character view of the original lines. Only INI values
    // need transcoding. The edited columns in the three game scripts are numeric.
    internal sealed class MapConfigText
    {
        static readonly Encoding Bytes = Encoding.GetEncoding(28591);
        readonly Encoding encoding;
        readonly string file, eol, preamble;
        readonly List<string> lines;

        internal MapConfigText(string path, Encoding code, bool optional = false)
        {
            file = Path.GetFileName(path);
            string raw = optional && !File.Exists(path) ? "" : Bytes.GetString(File.ReadAllBytes(path));
            preamble = raw.StartsWith("\xEF\xBB\xBF", StringComparison.Ordinal) ? raw.Substring(0, 3) : "";
            encoding = preamble.Length == 0 ? code : new UTF8Encoding(false, true);
            lines = Regex.Matches(raw.Substring(preamble.Length), @"[^\r\n]*(?:\r\n|\n|\r|$)")
                .Cast<Match>().Where(m => m.Length > 0).Select(m => m.Value).ToList();
            eol = raw.Contains("\r\n") || !raw.Contains("\n") ? "\r\n" : "\n";
        }

        internal byte[] Encode() { return Bytes.GetBytes(preamble + string.Concat(lines)); }
        string Decode(string raw) { return encoding.GetString(Bytes.GetBytes(raw)); }

        internal string Value(string section, string key, string replacement = null)
        {
            int header = -1, index = -1, end = lines.Count;
            string value = null;
            for (int i = 0; i < lines.Count; ++i)
            {
                // Latin-1 U+00A0 or U+0085 can be a continuation byte in a UTF-8 name.
                string text = lines[i].Trim(' ', '\t', '\r', '\n');
                if (text.StartsWith("["))
                {
                    if (header >= 0) { end = i; break; }
                    if (text.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase)) header = i;
                    continue;
                }
                if (header < 0) continue;
                int eq = text.IndexOf('=');
                if (eq < 1 || !text.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                if (index >= 0) throw new InvalidDataException(file + " [" + section + "] " + key + " × 2");
                index = i;
                value = Decode(text.Substring(eq + 1).Split(';')[0].Trim(' ', '\t').Trim('"'));
            }
            if (replacement == null || value == replacement) return value;
            string content = Bytes.GetString(encoding.GetBytes(replacement));
            if (index >= 0)
            {
                string line = lines[index];
                int start = line.IndexOf('=') + 1;
                while (start < line.Length && (line[start] == ' ' || line[start] == '\t')) ++start;
                int stop = line.IndexOfAny(new[] {';', '\r', '\n'}, start);
                if (stop < 0) stop = line.Length;
                while (stop > start && (line[stop - 1] == ' ' || line[stop - 1] == '\t')) --stop;
                lines[index] = line.Substring(0, start) + content + line.Substring(stop);
            }
            else
            {
                if (header < 0) Append("[" + section + "]");
                string entry = key + "=" + content;
                if (header < 0 || end == lines.Count) Append(entry);
                else lines.Insert(end, entry + eol);
            }
            return value;
        }

        internal void Append(string row)
        {
            if (lines.Count > 0 && !lines.Last().EndsWith("\n") && !lines.Last().EndsWith("\r"))
                lines[lines.Count - 1] += eol;
            lines.Add(row + eol);
        }

        internal sealed class Row
        {
            internal int Index, Section;
            internal int[] Fields;
            internal int this[int n] { get { return Fields[n]; } }
        }

        // A grouped script can repeat a section multiple times. For BotWarper
        // only the numeric warp destinations in section 3 are of interest.
        internal List<Row> Rows(int columns, bool grouped = false, int only = -1)
        {
            var result = new List<Row>();
            int section = -1;
            for (int i = 0; i < lines.Count; ++i)
            {
                string raw = lines[i];
                int comment = raw.IndexOf("//", StringComparison.Ordinal);
                string text = (comment < 0 ? raw : raw.Substring(0, comment)).Trim();
                if (text.Length == 0 || text.StartsWith(";")) continue;
                if (text.Equals("end", StringComparison.OrdinalIgnoreCase))
                {
                    if (!grouped) break;
                    section = -1;
                    continue;
                }
                if (grouped && section == -1)
                {
                    if (!int.TryParse(text, out section) || section < 0)
                        throw new InvalidDataException(file + " #" + (i + 1) + UiText.T(" 无效分段。", " invalid section."));
                    continue;
                }
                if (only >= 0 && section != only) continue;
                int size = columns > 0 ? columns : (section == 1 || section == 3 ? 9 : 6);
                string[] words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var row = new Row { Index = i, Section = section, Fields = new int[size] };
                if (words.Length != size || grouped && section < 0)
                    throw new InvalidDataException(file + " #" + (i + 1) + UiText.T(" 列数不符。", " has an invalid field count."));
                for (int n = 0; n < size; n++)
                    if (!int.TryParse(words[n], NumberStyles.Integer, CultureInfo.InvariantCulture, out row.Fields[n]))
                        throw new InvalidDataException(file + " #" + (i + 1) + " " + words[n]);
                result.Add(row);
            }
            return result;
        }

        internal void Update(Row row, int[] values)
        {
            string line = lines[row.Index];
            if (values == null)
            {
                int comment = line.IndexOf("//", StringComparison.Ordinal);
                lines[row.Index] = comment < 0 ? "" : line.Substring(comment);
                return;
            }
            if (row.Fields.SequenceEqual(values)) return;
            var tokens = Regex.Matches(line, @"[-+]?\d+");
            for (int i = values.Length - 1; i >= 0; --i)
            {
                if (values[i] == row[i]) continue;
                Match token = tokens[i];
                line = line.Remove(token.Index, token.Length).Insert(token.Index, values[i].ToString(CultureInfo.InvariantCulture));
            }
            lines[row.Index] = line;
        }

        internal void AddFlat(int[] values)
        {
            // Some installations use a final 'end' while the shipped scripts use EOF.
            int index = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*end(?:\s|//|$)", RegexOptions.IgnoreCase));
            if (index < 0) Append(string.Join("\t", values));
            else lines.Insert(index, string.Join("\t", values) + eol);
        }
    }
}
