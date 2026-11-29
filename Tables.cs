using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace TitanDataStudio
{
    internal static class Bmd104
    {
        static readonly byte[] Keys = { 0xfc, 0xcf, 0xab };

        public static void Xor(byte[] data, int start, int length)
        {
            for (int i = 0; i < length; i++) data[start + i] ^= Keys[i % 3];
        }

        // The client checks the encoded DWORDs, before decrypting each record.
        public static uint Checksum(byte[] data, int start, int length, uint seed)
        {
            unchecked
            {
                uint check = seed << 9;
                for (int i = 0; i + 4 <= length; i += 4)
                {
                    uint word = BitConverter.ToUInt32(data, start + i);
                    check = ((i / 4 + seed) & 1) != 0 ? check + word : check ^ word;
                    if ((i & 15) == 0) check ^= (check + seed) >> ((i / 4 % 8) + 1);
                }
                return check;
            }
        }
    }

    internal static class MainTables
    {
        public static TableDoc Load(string kind, string path, Encoding encoding)
        {
            return new MainBmd(kind, path, encoding);
        }
    }

    internal sealed class MainBmd : TableDoc
    {
        readonly MainLayout layout;
        readonly Dictionary<int, int> positions = new Dictionary<int, int>();
        readonly byte[] decoded;
        bool IsMove { get { return Kind == "MoveReq"; } }

        internal MainBmd(string kind, string path, Encoding encoding)
        {
            Kind = kind; Path = path;
            Encoding = Encoding.GetEncoding(encoding.CodePage, EncoderFallback.ExceptionFallback,
                DecoderFallback.ReplacementFallback);
            layout = MainLayout.For(kind);
            foreach (var col in layout.Columns)
                Fields.Add(new Field(col.Key, col.Label, col.Type == BmdNumber.Text));
            Original = File.ReadAllBytes(path);
            int count;
            if (IsMove)
            {
                if (Original.Length < 4 || (Original.Length - 4) % layout.Size != 0)
                    throw Invalid(UiText.Get("记录长度不符"));
                count = BitConverter.ToInt32(Original, 0);
                if (count < 0 || count > layout.Capacity || count > (Original.Length - 4) / layout.Size)
                    throw Invalid(UiText.Get("文件头数量超出范围"));
            }
            else
            {
                count = layout.Capacity;
                int body = count * layout.Size;
                if (Original.Length != body + (layout.Seed == 0 ? 0 : 4))
                    throw Invalid(UiText.Get("不是本版 MAIN 使用的记录尺寸"));
                if (layout.Seed != 0 && BitConverter.ToUInt32(Original, body) != Bmd104.Checksum(Original, 0, body, layout.Seed))
                    throw Invalid(UiText.Get("校验和不匹配"));
            }
            decoded = (byte[])Original.Clone();
            for (int i = 0; i < count; i++)
            {
                int pos = Offset(i);
                Bmd104.Xor(decoded, pos, layout.Size);
                if (!IsMove && !Occupied(decoded, pos)) continue;
                int id = IsMove ? BitConverter.ToInt32(decoded, pos) : i;
                if (id < 0 || positions.ContainsKey(id)) throw Invalid(UiText.Get("无效或重复编号 ") + id);
                positions.Add(id, pos);
                if (Kind == "Quest") CheckQuestCounts(decoded, pos);
                var row = new Dictionary<string, string>();
                foreach (var col in layout.Columns) row.Add(col.Key, Read(decoded, pos, col));
                Rows.Add(id, row);
            }
        }

        int Offset(int slot) { return (IsMove ? 4 : 0) + slot * layout.Size; }
        InvalidDataException Invalid(string detail)
        { return new InvalidDataException(System.IO.Path.GetFileName(Path) + " — " + detail); }

        bool Occupied(byte[] b, int p)
        {
            if (Kind == "ItemSetOption")
            {
                if (b[p] != 0 && b[p] != 0xff) return true;
                // Unused translations have either an empty or a 0xFF-filled name.
                for (int i = 64; i < layout.Size; i++) if (b[p + i] != 0xff) return true;
                return false;
            }
            for (int i = 0; i < layout.Size; i++) if (b[p + i] != 0) return true;
            return false;
        }

        string Read(byte[] b, int pos, BmdColumn col)
        {
            int p = pos + col.Offset;
            if (col.Type == BmdNumber.Text)
            {
                int end = Array.IndexOf(b, (byte)0, p, col.Length);
                if (end < 0) end = p + col.Length;
                if (Kind == "ItemSetOption" && b[p] == 255 && end == p + col.Length) return "";
                return Encoding.GetString(b, p, end - p);
            }
            long n = col.Length == 1 ? b[p] : col.Length == 2 ?
                BitConverter.ToUInt16(b, p) : BitConverter.ToUInt32(b, p);
            long max = (1L << (8 * col.Length)) - 1;
            if (col.Type == BmdNumber.MinusOne && n == max) n = -1;
            return n.ToString(CultureInfo.InvariantCulture);
        }

        public override Dictionary<string, string> NewRow(int id)
        {
            ValidateId(id);
            var row = new Dictionary<string, string>();
            foreach (var col in layout.Columns)
                row.Add(col.Key, col.Type == BmdNumber.Text ? "" : "0");
            if (Kind == "Item")
            {
                row["Width"] = row["Height"] = "1";
                row["Slot"] = "-1";
            }
            if (Kind == "MoveReq") row["MaxLevel"] = "400";
            if (Kind == "Skill") row["Resist"] = "-1";
            if (Kind == "ItemSetOption")
            {
                foreach (var col in layout.Columns)
                    if (col.Type == BmdNumber.MinusOne && col.Offset < 103) row[col.Key] = "-1";
                row["SetCount"] = "2";
            }
            return row;
        }

        void ValidateId(int id)
        {
            if (id < 0 || (!IsMove && id >= layout.Capacity))
                throw Invalid(UiText.Get("编号 ") + id + UiText.Get(" 超出表容量"));
        }

        void Write(byte[] b, int p, BmdColumn col, string value, int id)
        {
            int o = p + col.Offset;
            if (col.Type == BmdNumber.Text)
            {
                if (value == null || value.IndexOf('\0') >= 0) throw Invalid(id + " " + UiText.SchemaLabel(col.Label) + UiText.Get(" 包含空字符"));
                byte[] data;
                try { data = Encoding.GetBytes(value); }
                catch (EncoderFallbackException) { throw Invalid(id + " " + UiText.SchemaLabel(col.Label) + UiText.Get(" 无法以 CP") + Encoding.CodePage + UiText.Get(" 保存")); }
                if (data.Length >= col.Length)
                    throw Invalid(id + " " + UiText.SchemaLabel(col.Label) + UiText.Get(" 最多可用 ") + (col.Length - 1) + UiText.Get(" 字节"));
                Array.Copy(data, 0, b, o, data.Length);
                b[o + data.Length] = 0;
                return;
            }
            long n;
            long max = (1L << (8 * col.Length)) - 1;
            long limit = col.Type == BmdNumber.MinusOne ? max - 1 : max;
            long min = col.Type == BmdNumber.MinusOne ? -1 : 0;
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < min || n > limit)
                throw Invalid(id + " " + UiText.SchemaLabel(col.Label) + UiText.Get(" 应为 ") + min + UiText.Get(" 至 ") + limit + UiText.Get(" 之间的整数"));
            for (int i = 0; i < col.Length; i++) b[o+i] = (byte)(n >> (i*8));
        }

        void CheckQuestCounts(byte[] b, int p)
        {
            if (BitConverter.ToUInt16(b, p) > 16 || BitConverter.ToUInt16(b, p + 2) > 16)
                throw Invalid(UiText.Get("单个任务最多容纳 16 个目标和 16 个条件"));
        }

        void ActivateNewQuestEntries(byte[] record, int originalPos)
        {
            CheckQuestCounts(record, 0);
            int oldObjectives = originalPos < 0 ? 0 : BitConverter.ToUInt16(decoded, originalPos);
            int oldConditions = originalPos < 0 ? 0 : BitConverter.ToUInt16(decoded, originalPos + 2);
            for (int i = oldObjectives; i < BitConverter.ToUInt16(record, 0); i++)
                record[38 + 24 * i] = 1;
            for (int i = oldConditions; i < BitConverter.ToUInt16(record, 2); i++)
                record[424 + 20 * i] = 1;
        }

        byte[] EncodeRow(int id, Dictionary<string, string> row)
        {
            ValidateId(id);
            int source;
            bool existing = positions.TryGetValue(id, out source);
            var record = new byte[layout.Size];
            if (existing) Array.Copy(decoded, source, record, 0, record.Length);
            foreach (var col in layout.Columns)
            {
                string value;
                if (!row.TryGetValue(col.Key, out value)) throw Invalid(id + UiText.Get(" 缺少 ") + UiText.SchemaLabel(col.Label));
                // Preserve the exact original text bytes, padding and terminator on unrelated edits.
                if (!existing || value != Read(decoded, source, col)) Write(record, 0, col, value, id);
            }
            if (Kind == "Quest") ActivateNewQuestEntries(record, existing ? source : -1);
            if (IsMove) Array.Copy(BitConverter.GetBytes(id), record, 4);
            else if (!Occupied(record, 0)) throw Invalid(id + UiText.Get(" 与空槽相同，请填写记录内容"));
            Bmd104.Xor(record, 0, record.Length);
            return record;
        }

        public override void ValidateRow(int id, Dictionary<string, string> row)
        {
            EncodeRow(id, row);
        }

        // Keep the physical record with its original translation bytes and menu order
        // while changing the number that the client sends to GameServer.
        internal void RenumberMoves(Dictionary<int,int> ids)
        {
            if(!IsMove || ids.Count==0)return;
            var rows=Rows.ToArray();
            var offsets=positions.ToArray();
            Func<int,int> newId=i=>ids.ContainsKey(i)?ids[i]:i;
            if(rows.Select(p=>newId(p.Key)).Distinct().Count()!=rows.Length)
                throw Invalid(UiText.Get("目标移动编号重复"));
            Rows.Clear();positions.Clear();
            foreach(var p in rows)Rows.Add(newId(p.Key),p.Value);
            foreach(var p in offsets)positions.Add(newId(p.Key),p.Value);
        }

        public override byte[] Encode()
        {
            byte[] bytes;
            if (IsMove)
            {
                if (Rows.Count > layout.Capacity) throw Invalid(UiText.Get("传送菜单最多支持 ") + layout.Capacity + UiText.Get(" 行"));
                bytes = (byte[])Original.Clone();
                int required = Offset(Rows.Count);
                if (bytes.Length < required) Array.Resize(ref bytes, required);
                Array.Copy(BitConverter.GetBytes(Rows.Count), bytes, 4);
                // The physical order determines the menu order. Append new IDs after existing entries.
                var ordered = positions.OrderBy(p => p.Value).Select(p => p.Key)
                    .Where(Rows.ContainsKey).Concat(Rows.Keys.Where(id => !positions.ContainsKey(id)));
                int slot = 0;
                foreach (int id in ordered)
                    Array.Copy(EncodeRow(id, Rows[id]), 0, bytes, Offset(slot++), layout.Size);
                return bytes;
            }
            bytes = (byte[])Original.Clone();
            foreach (var pair in Rows)
                Array.Copy(EncodeRow(pair.Key, pair.Value), 0, bytes, Offset(pair.Key), layout.Size);
            foreach (var pair in positions)
            {
                if (Rows.ContainsKey(pair.Key)) continue;
                var empty = new byte[layout.Size];
                if (Kind == "ItemSetOption")
                    for (int i = 64; i < empty.Length; i++) empty[i] = 255;
                Bmd104.Xor(empty, 0, empty.Length);
                Array.Copy(empty, 0, bytes, pair.Value, layout.Size);
            }
            if (layout.Seed != 0)
            {
                int body = bytes.Length - 4;
                Array.Copy(BitConverter.GetBytes(Bmd104.Checksum(bytes, 0, body, layout.Seed)), 0, bytes, body, 4);
            }
            return bytes;
        }
    }
}
