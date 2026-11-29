using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace TitanDataStudio
{
    // Data/Local/ItemAddOption.bmd has a single XOR stream across all 8192 slots.
    // The redundant 32-bit ID in an occupied slot is the group-local item number.
    internal sealed class AddOptionClient : TableDoc
    {
        private const int Slots = 8192;
        private const int Size = 16;
        private static readonly byte[] Key = { 0xFC, 0xCF, 0xAB };
        private static readonly string[] Effect = { "Option1", "Value1", "Option2", "Value2" };

        public AddOptionClient(string path, Encoding encoding)
        {
            Kind = "ItemAddOption";
            Path = path;
            Encoding = encoding;
            Original = File.ReadAllBytes(path);
            if (Original.Length != Slots * Size) throw new InvalidDataException(UiText.Get("1.04D 附加效果表应为 8192 × 16 字节。"));
            Fields.Add(new Field("Option1", "效果一"));
            Fields.Add(new Field("Value1", "效果一数值"));
            Fields.Add(new Field("Option2", "效果二"));
            Fields.Add(new Field("Value2", "效果二数值"));
            Fields.Add(new Field("Time", "时效（秒）"));
            byte[] bytes = (byte[])Original.Clone();
            Xor(bytes);
            for (int id = 0; id < Slots; id++)
            {
                int pos = id * Size;
                if (BitConverter.ToUInt64(bytes, pos) == 0 && BitConverter.ToUInt64(bytes, pos + 8) == 0) continue;
                if (BitConverter.ToInt32(bytes, pos + 8) != id % 512)
                    throw new InvalidDataException(UiText.Get("附加效果表槽 ") + id + UiText.Get(" 的组内编号不符。"));
                var row = new Dictionary<string, string>();
                for (int i = 0; i < Effect.Length; i++)
                    row[Effect[i]] = BitConverter.ToUInt16(bytes, pos + i * 2).ToString(CultureInfo.InvariantCulture);
                row["Time"] = BitConverter.ToInt32(bytes, pos + 12).ToString(CultureInfo.InvariantCulture);
                Rows.Add(id, row);
            }
        }

        private static void Xor(byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) bytes[i] ^= Key[i % 3];
        }

        public override Dictionary<string, string> NewRow(int id)
        {
            ServerSchema.ValidateId(Kind, id);
            return Fields.ToDictionary(f => f.Key, f => "0");
        }

        public override void ValidateRow(int id, Dictionary<string, string> row)
        {
            WriteRow(id, row, new byte[Size], 0);
        }

        private void WriteRow(int id, Dictionary<string, string> row, byte[] bytes, int pos)
        {
            ServerSchema.ValidateId(Kind, id);
            for (int i = 0; i < Effect.Length; i++)
            {
                ushort value;
                if (!ushort.TryParse(row[Effect[i]], NumberStyles.None, CultureInfo.InvariantCulture, out value))
                    throw new InvalidDataException(Effect[i] + UiText.Get(" 的取值范围为 0–65535。"));
                Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, pos + i * 2, 2);
            }
            int time;
            if (!int.TryParse(row["Time"], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out time))
                throw new InvalidDataException(UiText.Get("时效必须为 32 位整数。"));
            Buffer.BlockCopy(BitConverter.GetBytes(id % 512), 0, bytes, pos + 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(time), 0, bytes, pos + 12, 4);
            if (BitConverter.ToUInt64(bytes, pos) == 0 && BitConverter.ToUInt64(bytes, pos + 8) == 0)
                throw new InvalidDataException(UiText.Get("物品 ") + id + UiText.Get(" 组内号为 0，请设置至少一项效果或时效以启用此记录。"));
        }

        public override byte[] Encode()
        {
            byte[] bytes = new byte[Slots * Size];
            foreach (var pair in Rows)
                WriteRow(pair.Key, pair.Value, bytes, pair.Key * Size);
            Xor(bytes);
            return bytes;
        }
    }
}
