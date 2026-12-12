using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    internal static partial class MapDeployment
    {
        static byte[] DrawTitle(string text, bool chinese)
        {
            // 1.04D uses a bottom-up BGRA image, with the caption in its upper half.
            using (var bitmap = new Bitmap(166, 90))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var font = new Font(chinese ? "KaiTi" : "Times New Roman", 36, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var letters = new GraphicsPath())
            using (var shadow = new Pen(Color.FromArgb(230,19,12,10), 3f) { LineJoin = LineJoin.Round })
            using (var rule = new Pen(Color.FromArgb(208,206,160,91)))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                letters.AddString(text, font.FontFamily, (int)font.Style, font.Size, PointF.Empty, StringFormat.GenericTypographic);
                var bounds = letters.GetBounds();
                float scale = Math.Min(1, Math.Min(156 / bounds.Width, 39 / bounds.Height));
                using (var matrix = new Matrix(scale,0,0,scale,83 - scale * (bounds.Left + bounds.Width/2),
                    27 - scale * (bounds.Top + bounds.Height/2))) letters.Transform(matrix);
                using (var gold = new LinearGradientBrush(letters.GetBounds(), Color.Ivory, Color.FromArgb(217,150,69),90f))
                {
                    graphics.DrawPath(shadow, letters);
                    graphics.FillPath(gold, letters);
                }
                graphics.DrawLine(rule, 16, 55, 74, 55);
                graphics.DrawLine(rule, 92, 55, 150, 55);
                graphics.DrawPolygon(rule, new[] {new Point(76,55),new Point(83,51),new Point(90,55),new Point(83,59)});
                byte[] bytes = AssetImages.Convert(bitmap, ".ozt");
                Array.Resize(ref bytes, bytes.Length + 2); // same trailing padding as the 1.04D title files
                return bytes;
            }
        }

        static void SetMove(TableDoc table, MapDocument m, string localName)
        {
            Dictionary<string,string> row;
            if (!table.Rows.TryGetValue(m.MoveId, out row)) table.Rows.Add(m.MoveId, row = table.NewRow(m.MoveId));
            row["Name"] = localName ?? m.NameEng.Replace(" ", "");
            row["Command"] = localName ?? m.NameEng;
            row["Money"] = m.Cost.ToString();
            row["ReqLevel"] = m.Level.ToString();
            row["Gate"] = m.EntryGate.ToString();
            if (localName != null) row["MaxLevel"] = "400";
        }

        static void SetGates(Source src, MapDocument m)
        {
            var rows = src.GateRows.Where(r => r[2] == m.Id).ToDictionary(r => r[0]);
            foreach (var r in rows.Values)
            {
                var g = m.Gates.FirstOrDefault(x => x.Id == r[0]);
                src.Gates.Update(r, g == null ? null : GateFields(m.Id,g));
                Array.Clear(src.GateData, r[0] * GateSize, GateSize);
            }
            foreach (var g in m.Gates)
            {
                int[] fields = GateFields(m.Id,g);
                if (!rows.ContainsKey(g.Id)) src.Gates.AddFlat(fields);
                Buffer.BlockCopy(GateRecord(fields), 0, src.GateData, g.Id * GateSize, GateSize);
            }
            for (int i = 0; i < GateCount; ++i) Bmd104.Xor(src.GateData, i * GateSize, GateSize);
        }

        static void SetSpawns(Source src, MapDocument m)
        {
            for (int kind = 0; kind <= 1; ++kind)
            {
                var rows = src.SpawnRows.Where(r => r.Section == kind && r[1] == m.Id).ToList();
                var newRows = m.Spawns.Where(s => s.Kind == kind).Select(s => SpawnFields(m.Id, s)).ToList();
                for (int i = 0; i < rows.Count; ++i)
                    src.Spawns.Update(rows[i], i < newRows.Count ? newRows[i] : null);
                if (newRows.Count <= rows.Count) continue;
                src.Spawns.Append(kind.ToString());
                foreach (var fields in newRows.Skip(rows.Count)) src.Spawns.Append(string.Join("\t", fields));
                src.Spawns.Append("end");
            }
        }

        static void SetArrival(Source src, MapDocument m, MapDocument old)
        {
            var entry = m.Gates.Single(g => g.Id == m.EntryGate);
            var prior = old?.Gates.Single(g => g.Id == old.EntryGate);
            var levels = src.LevelRows.Where(r => r[1] == m.Id && prior != null &&
                r[2] == prior.X && r[3] == prior.Y && r[4] == prior.X2 && r[5] == prior.Y2).ToList();
            Check(levels.Count <= 1 && (levels.Count == 1 || src.LevelRows.Count < 512),
                "MoveLevel.txt 中重生范围重复或容量已满。", "Ambiguous or full MoveLevel.txt.", m.Id);
            int[] level = {m.Level, m.Id, entry.X, entry.Y, entry.X2, entry.Y2};
            if (levels.Count == 1) src.Levels.Update(levels[0], level);
            else src.Levels.AddFlat(level);

            // Only move the existing bot destinations tied to the old arrival box.
            // Do not create a new bot for a new world, or repurpose an unrelated bot.
            foreach (var r in src.BotRows.Where(r => r[1] == m.Id))
            {
                bool linked = prior != null && Overlap(prior,r[2],r[3],r[2],r[3]);
                bool free = Rect(r[2],r[3],r[2],r[3],255) && (m.Attr[r[3]*256+r[2]] & 14) == 0;
                Check(free || linked, "独立传送 Bot 的落点被阻挡。", "Independent warp bot destination blocked.", r[0]);
                if (!linked || free && Overlap(entry,r[2],r[3],r[2],r[3])) continue;
                int cx = (entry.X + entry.X2) / 2, cy = (entry.Y + entry.Y2) / 2;
                int cell = Cells(entry).Where(i => (m.Attr[i] & 14) == 0)
                    .OrderBy(i => Math.Abs(i % 256 - cx) + Math.Abs(i / 256 - cy)).First();
                src.Warpers.Update(r, new[] {r[0], m.Id, cell % 256, cell / 256});
                src.BotChanged = true;
            }
        }

        static void Write(string root, string relative, byte[] bytes)
        {
            string path = Path.Combine(root,relative);
            Under(root,path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var file = File.Open(path,FileMode.CreateNew, FileAccess.Write)) file.Write(bytes, 0, bytes.Length);
        }

        internal static void Export(Settings cfg, MapDocument map, string stage)
        {
            var src = new Source(cfg);
            var old = Validate(src, map);
            string client = Path.Combine(stage,"Client"), server = Path.Combine(stage,"Server");
            var att = new byte[65539];
            att[1] = att[2] = 255;
            Buffer.BlockCopy(map.Attr,0,att,3,65536);
            src.Settings.Value("Terrains","Map" + map.Id, @"..\" + Terrain(map.Id));
            src.Settings.Value("CustomWorlds","Map" + map.Id,map.EntryGate.ToString());
            src.Names.Value(map.Id.ToString(),"Music",map.Music);
            SetGates(src,map);
            SetSpawns(src,map);
            SetMove(src.Moves,map,null);
            if (src.BotChanged) Write(server,Bot,src.Warpers.Encode());
            Write(server,Common,src.Settings.Encode());
            Write(server,Terrain(map.Id),att);
            Write(server,src.GatesPath,src.Gates.Encode());
            Write(server,src.SpawnPath,src.Spawns.Encode());
            Write(server,src.LevelPath,src.Levels.Encode());
            Write(server,Under(src.Server,src.Moves.Path),src.Moves.Encode());
            Write(client,GateBmd,src.GateData);
            foreach (string lang in Languages)
            {
                var menu = src.Menus[lang];
                string text = lang == "Chn" ? map.NameChn : map.NameEng;
                string previous = src.Names.Value(map.Id.ToString(),"Name" + lang,text);
                string relative = Title(map.Id,lang), original = Path.Combine(src.Client,relative);
                Write(client,relative,previous == text && File.Exists(original) ?
                    File.ReadAllBytes(original) : DrawTitle(text,lang == "Chn"));
                SetMove(menu,map,text);
                Write(client,Under(src.Client,menu.Path),menu.Encode());
            }
            Write(client,Worlds,src.Names.Encode());
            map.SourceHash = old?.SourceHash;
            map.ExportHash = Fingerprint(map);
        }
    }
}
