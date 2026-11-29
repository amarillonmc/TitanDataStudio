using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TitanDataStudio
{
    internal static class ServerTables
    {
        private static readonly Dictionary<string, string[]> Files = new Dictionary<string, string[]>
        {
            {"Item", new[]{"Data01", "Item(New).txt"}}, {"Skill", new[]{"Data02", "Skill(kor).txt"}},
            {"Quest", new[]{"Data03", "Quest(Kor).txt"}}, {"MoveReq", new[]{"Data05", "MoveReq(kor).txt"}},
            {"ItemSetOption", new[]{"Data36", "itemsetoption(Kor).txt"}},
            {"ItemSetType", new[]{"Data37", "itemsettype(Kor).txt"}},
            {"ItemAddOption", new[]{"Data34", "ItemAddOption.txt"}}
        };

        public static string Resolve(string kind, string serverRoot)
        {
            string[] entry;
            if (string.IsNullOrWhiteSpace(serverRoot) || !Files.TryGetValue(kind, out entry)) return null;
            string root = Path.GetFullPath(serverRoot);
            string fallback = kind == "ItemAddOption" ? Path.Combine(root, "Data", "Misc", entry[1]) :
                Path.Combine(root, "Data", "lang", "kor", entry[1]);
            string ini = Path.Combine(root, "GameServer", "SCF_Connect.ini");
            if (File.Exists(ini))
            {
                bool section = false;
                var paths = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in File.ReadLines(ini, Encoding.Default))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("["))
                    {
                        section = line.Equals("[Data]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (!section || eq < 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    if (!key.Equals(entry[0], StringComparison.OrdinalIgnoreCase) &&
                        !(kind == "ItemAddOption" && key.Equals("Data35", StringComparison.OrdinalIgnoreCase))) continue;
                    string configured = line.Substring(eq + 1).Split(';')[0].Trim().Trim('"');
                    if (configured.Length == 0) throw new InvalidDataException(ini + UiText.Get(" 的 ") + entry[0] + UiText.Get(" 为空。"));
                    paths[key] = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ini), configured));
                }
                string active;
                if (!paths.TryGetValue(entry[0], out active)) active = fallback;
                string extra;
                if (kind == "ItemAddOption" && paths.TryGetValue("Data35", out extra) &&
                    !active.Equals(extra, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(UiText.Get("Data34 和 Data35 指向不同文件。当前 ItemAddOption 配对需要此服使用同一份三段配置。"));
                return active;
            }
            return fallback;
        }

        public static TableDoc Load(string kind, string path, Encoding encoding)
        {
            return new ServerDocument(kind, path, encoding);
        }
    }

    internal sealed class ServerDocument : TableDoc
    {
        // A one-to-one byte view lets us retain comments, whitespace, mixed line endings,
        // malformed legacy text and duplicate shadowed item definitions without transcoding.
        private static readonly Encoding Bytes = System.Text.Encoding.GetEncoding(28591);
        private static readonly Regex Token = new Regex("\"([^\"\r\n]*)\"|(?:(?!//)[^ \t\r\n\f\v\"])+", RegexOptions.Compiled);
        private sealed class Line
        {
            public string Raw, Ending;
            public List<Match> Tokens = new List<Match>();
            public int Id = -1, Skip, Section = -1, Child = -1;
            public string[] Keys;
            public Dictionary<string, string> Record;
        }

        private readonly List<Line> lines = new List<Line>();
        private readonly HashSet<string> fieldKeys = new HashSet<string>();
        private readonly HashSet<int> originalIds = new HashSet<int>();
        private readonly Dictionary<int, int> groupEnds = new Dictionary<int, int>();
        private readonly Dictionary<int, int> questEnds = new Dictionary<int, int>();
        private int flatEnd = -1;
        private string newline = "\r\n";
        private string preamble = "";

        private bool Grouped { get { return Kind == "Item" || Kind == "ItemSetType"; } }

        public ServerDocument(string kind, string path, Encoding encoding)
        {
            Kind = kind;
            Path = path;
            Original = File.ReadAllBytes(path);
            bool utf8 = Original.Length >= 3 && Original[0] == 0xEF && Original[1] == 0xBB && Original[2] == 0xBF;
            Encoding = System.Text.Encoding.GetEncoding(utf8 ? 65001 : encoding.CodePage,
                EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
            string raw = Bytes.GetString(Original);
            if (utf8) { preamble = raw.Substring(0, 3); raw = raw.Substring(3); }
            ReadLines(raw);
            if (Kind == "Quest") ReadQuests();
            else ReadRows();
            foreach (var pair in Rows)
            {
                parsedRows.Add(pair.Key, pair.Value);
                initialValues.Add(pair.Key, new Dictionary<string, string>(pair.Value));
            }
            if (Grouped)
                for (int i = 0; i < 16; i++) Register(ServerSchema.Columns(kind, i));
            else Register(ServerSchema.Columns(kind, 0));
            if (Kind == "Quest")
            {
                Register(new[] { "ObjectiveCount", "ConditionCount" });
                for (int i = 0; i < 10; i++) { Register(ServerSchema.ChildColumns(0, i)); Register(ServerSchema.ChildColumns(1, i)); }
            }
            if (Kind == "ItemAddOption")
                Fields.Add(new Field("Section", "服务端分段（0 = 380 属性，1、2 = 附加效果）"));
            if (Kind == "Skill" && Rows.Values.Any(row => row.ContainsKey("ServerCount")))
                Fields.Add(new Field("ServerCount", "服务端计数（超过客户端一字节容量）"));
        }

        private void ReadLines(string raw)
        {
            int start = 0;
            while (start < raw.Length)
            {
                int end = raw.IndexOfAny(new[] { '\r', '\n' }, start);
                if (end < 0) end = raw.Length;
                int next = end;
                if (next < raw.Length && raw[next] == '\r') next++;
                if (next < raw.Length && raw[next] == '\n') next++;
                var line = new Line { Raw = raw.Substring(start, end - start), Ending = raw.Substring(end, next - end) };
                if (lines.Count == 0 && line.Ending.Length > 0) newline = line.Ending;
                int pos = 0;
                while (pos < line.Raw.Length)
                {
                    char c = line.Raw[pos];
                    if (c == ' ' || c == '\t' || c == '\f' || c == '\v') { pos++; continue; }
                    if (pos + 1 < line.Raw.Length && c == '/' && line.Raw[pos + 1] == '/') break;
                    Match token = Token.Match(line.Raw, pos);
                    if (!token.Success || token.Index != pos) throw Error(lines.Count, UiText.Get("引号或字段无效"));
                    line.Tokens.Add(token);
                    pos += token.Length;
                }
                lines.Add(line);
                start = next;
            }
        }

        private InvalidDataException Error(int line, string message)
        {
            return new InvalidDataException(System.IO.Path.GetFileName(Path) + UiText.Get(" 第 ") + (line + 1) + UiText.Get(" 行：") + message);
        }

        private void Register(IEnumerable<string> keys)
        {
            foreach (string key in keys)
                if (fieldKeys.Add(key)) Fields.Add(new Field(key, ServerSchema.Label(key), ServerSchema.Text(key)));
        }

        private int IdAt(int index)
        {
            int id;
            if (!int.TryParse(lines[index].Tokens[0].Value, NumberStyles.None, CultureInfo.InvariantCulture, out id))
                throw Error(index, UiText.Get("编号无效"));
            return id;
        }

        private void ReadRows()
        {
            int group = -1;
            bool options = Kind == "ItemAddOption";
            for (int i = 0; i < lines.Count; i++)
            {
                Line line = lines[i];
                if (line.Tokens.Count == 0) continue;
                if (line.Tokens.Count == 1 && IsEnd(line))
                {
                    if ((Grouped || options) && group >= 0) { groupEnds[group] = i; group = -1; }
                    else if (!Grouped && !options) { flatEnd = i; break; }
                    else throw Error(i, UiText.Get("多余的 end"));
                    continue;
                }
                int number = IdAt(i);
                if ((Grouped || options) && group < 0)
                {
                    int max = options ? 2 : 15;
                    if (number > max || line.Tokens.Count != 1) throw Error(i, UiText.Get("分组应为 0–") + max);
                    group = number;
                    continue;
                }
                if (Grouped && number >= 512) throw Error(i, UiText.Get("组内编号必须小于 512"));
                int id = Grouped ? group * 512 + number : number;
                if (options)
                {
                    int sub;
                    if (number > 15 || line.Tokens.Count < 2 || !int.TryParse(line.Tokens[1].Value, out sub) || sub < 0 || sub > 511)
                        throw Error(i, UiText.Get("物品组内号无效"));
                    id = number * 512 + sub;
                    if (Rows.ContainsKey(id)) throw Error(i, UiText.Get("同一物品的多个附加效果定义不能配对到同一 BMD 槽位"));
                    line.Section = group;
                }
                ServerSchema.ValidateId(Kind, id);
                var row = new Dictionary<string, string>();
                // Legacy duplicate item IDs use the last definition, as in OpenItemScript.
                // MoveCommand scans in file order, so it would use the first duplicate.
                if (!Rows.ContainsKey(id) || Kind != "MoveReq") Rows[id] = row;
                originalIds.Add(id);
                string[] keys = ServerSchema.Columns(Kind, group);
                if (Kind == "Skill" && line.Tokens.Count == keys.Length && keys.Last() == "RF")
                    keys = keys.Take(keys.Length - 1).ToArray();
                Bind(i, id, row, keys, options ? 2 : 1);
                if (options) row["Section"] = group.ToString(CultureInfo.InvariantCulture);
                if (Kind == "Skill" && int.Parse(row["Count"], CultureInfo.InvariantCulture) > 255)
                {
                    // GameServer's WORD and the MAIN's byte have distinct live values for these rows.
                    keys[Array.IndexOf(keys, "Count")] = "ServerCount";
                    row["ServerCount"] = row["Count"];
                    row.Remove("Count");
                }
            }
            if ((Grouped || options) && group != -1) throw Error(lines.Count - 1, UiText.Get("分组缺少 end"));
            if (Kind == "MoveReq" && Rows.Count > 512) throw new InvalidDataException(UiText.Get("传送配置超出 GameServer 的 512 条容量。"));
        }

        private static bool IsEnd(Line line) { return line.Tokens.Count == 1 && line.Tokens[0].Value == "end"; }

        private void Bind(int index, int id, Dictionary<string, string> row, string[] keys, int skip)
        {
            Line line = lines[index];
            if (line.Tokens.Count != keys.Length + skip)
                throw Error(index, UiText.Get("应有 ") + (keys.Length + skip) + UiText.Get(" 个字段，实际为 ") + line.Tokens.Count);
            line.Id = id;
            line.Record = row;
            line.Skip = skip;
            line.Keys = keys;
            for (int j = 0; j < keys.Length; j++)
            {
                Match token = line.Tokens[j + skip];
                string key = keys[j];
                if (!ServerSchema.Text(key))
                {
                    int value;
                    if (!int.TryParse(token.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value))
                        throw Error(index, key + UiText.Get(" 应为整数"));
                    row[key] = value.ToString(CultureInfo.InvariantCulture);
                    continue;
                }
                row[key] = DecodeText(token);
            }
        }

        private string DecodeText(Match token)
        {
            return Encoding.GetString(Bytes.GetBytes(token.Groups[1].Success ? token.Groups[1].Value : token.Value));
        }

        private void ReadQuests()
        {
            int section = -1, id = -1, marker = -1, child = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                Line line = lines[i];
                if (line.Tokens.Count == 0) continue;
                if (section < 0)
                {
                    section = IdAt(i);
                    if (line.Tokens.Count != 1 || section > 1) throw Error(i, UiText.Get("未知任务段"));
                    marker = i;
                    continue;
                }
                if (id < 0)
                {
                    id = IdAt(i);
                    ServerSchema.ValidateId(Kind, id);
                    if (questEnds.ContainsKey(id * 2 + section)) throw Error(i, UiText.Get("重复任务段"));
                    if (!Rows.ContainsKey(id)) Rows.Add(id, NewRow(id));
                    originalIds.Add(id);
                    line.Id = lines[marker].Id = id;
                    if (section == 0) Bind(i, id, Rows[id], ServerSchema.Columns(Kind, 0), 1);
                    else if (line.Tokens.Count != 1) throw Error(i, UiText.Get("条件段须先给出任务 ID"));
                    child = 0;
                    continue;
                }
                if (IsEnd(line))
                {
                    line.Id = id;
                    questEnds.Add(id * 2 + section, i);
                    Rows[id][CountKey(section)] = child.ToString(CultureInfo.InvariantCulture);
                    section = id = -1;
                    continue;
                }
                if (child >= 10) throw Error(i, UiText.Get("一个任务最多有 10 个目标和 10 个条件"));
                line.Section = section;
                line.Child = child;
                Bind(i, id, Rows[id], ServerSchema.ChildColumns(section, child), 0);
                child++;
            }
            if (section != -1) throw Error(lines.Count - 1, UiText.Get("任务段不完整或缺少 end"));
            foreach (int key in Rows.Keys)
                if (!questEnds.ContainsKey(key * 2)) throw new InvalidDataException(UiText.Get("任务 ") + key + UiText.Get(" 缺少主段。"));
        }

        private static string CountKey(int section) { return section == 0 ? "ObjectiveCount" : "ConditionCount"; }

        public override Dictionary<string, string> NewRow(int id)
        {
            ServerSchema.ValidateId(Kind, id);
            var values = new Dictionary<string, string>();
            foreach (string key in ServerSchema.Columns(Kind, id / 512)) values[key] = ServerSchema.Default(Kind, key);
            if (Kind == "ItemAddOption")
                values["Section"] = id / 512 <= 11 ? "0" : id / 512 == 14 ? "1" : "2";
            if (Kind == "Quest")
            {
                for (int section = 0; section < 2; section++)
                {
                    values[CountKey(section)] = "0";
                    for (int i = 0; i < 10; i++)
                        foreach (string key in ServerSchema.ChildColumns(section, i)) values[key] = ServerSchema.Default(Kind, key);
                }
            }
            return values;
        }

        private int Count(Dictionary<string, string> row, int section)
        {
            int n;
            if (!int.TryParse(row[CountKey(section)], out n) || n < 0 || n > 10)
                throw new InvalidDataException(UiText.Get("GameServer 的任务目标数和条件数均须为 0–10。"));
            return n;
        }

        private string Print(string key, string value, bool quoted)
        {
            if (!ServerSchema.Text(key))
            {
                int n;
                if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n))
                    throw new InvalidDataException(key + UiText.Get(" 应为整数。"));
                return n.ToString(CultureInfo.InvariantCulture);
            }
            if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(new[] { '\r', '\n', '\t', '"', '\0' }) >= 0)
                throw new InvalidDataException(key + UiText.Get(" 必须是非空单行文本，不能包含引号或制表符。"));
            byte[] encoded;
            try { encoded = Encoding.GetBytes(value); }
            catch (EncoderFallbackException ex) { throw new InvalidDataException(key + UiText.Get(" 含有服务端码页 ") + Encoding.CodePage + UiText.Get(" 无法表示的字符。"), ex); }
            int capacity = Kind == "Item" ? 31 : 49; // GameServer's char[32] or char[50], including NUL.
            if (encoded.Length > capacity) throw new InvalidDataException(key + UiText.Get(" 超过服务端的 ") + capacity + UiText.Get(" 字节限制：") + value);
            string raw = Bytes.GetString(encoded);
            if (quoted || !Regex.IsMatch(raw, @"^[A-Za-z][A-Za-z0-9_.]*$")) return "\"" + raw + "\"";
            return raw;
        }

        private string UpdateLine(Line line)
        {
            if (line.Id < 0) return line.Raw;
            Dictionary<string, string> row;
            if (!Rows.TryGetValue(line.Id, out row) ||
                (Kind == "ItemAddOption" && OptionSection(row) != line.Section) ||
                (line.Child >= 0 && line.Child >= Count(row, line.Section)))
            {
                // Keep a trailing comment when removing a definition or a quest objective.
                int comment = line.Raw.IndexOf("//", line.Tokens.Last().Index + line.Tokens.Last().Length, StringComparison.Ordinal);
                return comment >= 0 ? line.Raw.Substring(comment) : "";
            }
            if (line.Keys == null) return line.Raw;
            // Earlier definitions of a duplicate are retained byte-for-byte.
            if (line.Record != parsedRows[line.Id]) return line.Raw;
            StringBuilder result = null;
            for (int j = line.Keys.Length - 1; j >= 0; j--)
            {
                string key = line.Keys[j];
                Match token = line.Tokens[j + line.Skip];
                string value = row[key];
                string originalValue = ServerSchema.Text(key) ? DecodeText(token) :
                    int.Parse(token.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                if (value == originalValue) continue;
                string replacement = Print(key, value, token.Groups[1].Success);
                if (result == null) result = new StringBuilder(line.Raw);
                result.Remove(token.Index, token.Length).Insert(token.Index, replacement);
            }
            return result == null ? line.Raw : result.ToString();
        }

        private readonly Dictionary<int, Dictionary<string, string>> parsedRows = new Dictionary<int, Dictionary<string, string>>();
        private readonly Dictionary<int, Dictionary<string, string>> initialValues = new Dictionary<int, Dictionary<string, string>>();

        public override void ValidateRow(int id, Dictionary<string, string> row)
        {
            ServerSchema.ValidateId(Kind, id);
            Dictionary<string, string> before;
            initialValues.TryGetValue(id, out before);
            int objectives = 0, conditions = 0;
            if (Kind == "Quest") { objectives = Count(row, 0); conditions = Count(row, 1); }
            int optionSection = Kind == "ItemAddOption" ? OptionSection(row) : -1;
            bool switchedSection = optionSection >= 0 && before != null && OptionSection(before) != optionSection;
            foreach (var field in row)
            {
                string key = field.Key, value = field.Value, old;
                if (!switchedSection && before != null && before.TryGetValue(key, out old) && old == value) continue;
                if (Kind == "Quest" && key.Contains("."))
                {
                    int index = int.Parse(key.Substring(1, key.IndexOf('.') - 1), CultureInfo.InvariantCulture);
                    if (index >= (key[0] == 'O' ? objectives : conditions)) continue;
                }
                Print(key, value, true);
                if (!ServerSchema.Text(key))
                {
                    int number = int.Parse(value, CultureInfo.InvariantCulture);
                    ServerSchema.ValidateNumber(Kind, key, number);
                    if (optionSection == 0 && ((key.StartsWith("Option", StringComparison.Ordinal) && number > 255) ||
                        (key.StartsWith("Value", StringComparison.Ordinal) && (number < 0 || number > 65535))))
                        throw new InvalidDataException(UiText.Get("380 装备的效果类型必须在 0–255 之间，数值在 0–65535 之间。"));
                }
            }
        }

        private static int OptionSection(Dictionary<string,string> row)
        {
            int section;
            if (!int.TryParse(row["Section"], out section) || section < 0 || section > 2)
                throw new InvalidDataException(UiText.Get("物品附加效果分段应为 0、1 或 2。"));
            return section;
        }

        private string NewLine(Dictionary<string, string> row, string[] keys)
        {
            return string.Join("\t", keys.Select(key => Print(key, row[key], true)));
        }

        public override byte[] Encode()
        {
            if (Kind == "ItemAddOption" && Rows.Values.Count(row => OptionSection(row) != 0) > 100)
                throw new InvalidDataException(UiText.Get("GameServer 的附加效果第 1、2 段合计最多 100 条。"));
            if (Kind == "MoveReq" && lines.Count(l => l.Keys != null && Rows.ContainsKey(l.Id)) + Rows.Keys.Count(id => !originalIds.Contains(id)) > 512)
                throw new InvalidDataException(UiText.Get("传送配置超出 GameServer 的 512 条容量。"));
            var insert = new Dictionary<int, List<string>>();
            var missingGroups = new SortedDictionary<int, List<string>>();
            foreach (var pair in Rows)
            {
                ValidateRow(pair.Key, pair.Value);
                if (Kind == "Quest")
                {
                    AddQuestLines(pair.Key, pair.Value, insert);
                    continue;
                }
                if (Kind == "ItemAddOption")
                {
                    int section = OptionSection(pair.Value);
                    if (originalIds.Contains(pair.Key) && lines.Any(l => l.Id == pair.Key && l.Section == section)) continue;
                    string text = pair.Key / 512 + "\t" + (pair.Key % 512) + "\t" + NewLine(pair.Value, ServerSchema.Columns(Kind, 0));
                    int end;
                    if (groupEnds.TryGetValue(section, out end)) Add(insert, end, text);
                    else Add(missingGroups, section, text);
                    continue;
                }
                if (originalIds.Contains(pair.Key)) continue;
                int group = pair.Key / 512;
                int number = Grouped ? pair.Key % 512 : pair.Key;
                string body = number.ToString(CultureInfo.InvariantCulture) + "\t" + NewLine(pair.Value, ServerSchema.Columns(Kind, group));
                int index;
                if (!Grouped) Add(insert, flatEnd < 0 ? lines.Count : flatEnd, body);
                else if (groupEnds.TryGetValue(group, out index)) Add(insert, index, body);
                else Add(missingGroups, group, body);
            }
            foreach (var group in missingGroups)
            {
                Add(insert, lines.Count, group.Key.ToString(CultureInfo.InvariantCulture));
                foreach (string body in group.Value) Add(insert, lines.Count, body);
                Add(insert, lines.Count, "end");
            }
            var result = new StringBuilder(preamble);
            for (int i = 0; i <= lines.Count; i++)
            {
                List<string> extra;
                if (insert.TryGetValue(i, out extra))
                {
                    if (i == lines.Count && i > 0 && lines[i - 1].Ending.Length == 0) result.Append(newline);
                    foreach (string add in extra) result.Append(add).Append(newline);
                }
                if (i < lines.Count) result.Append(UpdateLine(lines[i])).Append(lines[i].Ending);
            }
            return Bytes.GetBytes(result.ToString());
        }

        private static void Add(IDictionary<int, List<string>> destination, int index, string value)
        {
            List<string> group;
            if (!destination.TryGetValue(index, out group)) destination[index] = group = new List<string>();
            group.Add(value);
        }

        private void AddQuestLines(int id, Dictionary<string, string> row, Dictionary<int, List<string>> insert)
        {
            for (int section = 0; section < 2; section++)
            {
                int count = Count(row, section), index, first = 0;
                bool exists = questEnds.TryGetValue(id * 2 + section, out index);
                if (exists) first = lines.Count(l => l.Id == id && l.Section == section && l.Child >= 0);
                else
                {
                    if (section == 1 && count == 0) continue;
                    index = lines.Count;
                    Add(insert, index, section.ToString(CultureInfo.InvariantCulture));
                    string header = id.ToString(CultureInfo.InvariantCulture);
                    if (section == 0) header += "\t" + NewLine(row, ServerSchema.Columns(Kind, 0));
                    Add(insert, index, header);
                }
                for (int i = first; i < count; i++) Add(insert, index, NewLine(row, ServerSchema.ChildColumns(section, i)));
                if (!exists) Add(insert, index, "end");
            }
        }
    }
}
