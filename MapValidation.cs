using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TitanDataStudio
{
    internal static partial class MapDeployment
    {
        static bool Rect(int x, int y, int x2, int y2, int max)
        {
            return x >= 0 && y >= 0 && x <= x2 && y <= y2 && x2 <= max && y2 <= max;
        }
        static bool Overlap(MapGate g, int x, int y, int x2, int y2)
        {
            return g.X <= x2 && x <= g.X2 && g.Y <= y2 && y <= g.Y2;
        }
        static IEnumerable<int> Cells(MapGate g)
        {
            for (int y = g.Y; y <= g.Y2; ++y)
                for (int x = g.X; x <= g.X2; ++x) yield return 256 * y + x;
        }

        static bool[] ValidatePortals(Source src, MapDocument m, MapDocument old)
        {
            var local = new Dictionary<int, MapGate>();
            foreach (var g in m.Gates)
            {
                Check(g != null && g.Id > 0 && g.Id < GateCount && !local.ContainsKey(g.Id),
                    "门号超出范围或重复。", "Gate number out of range or duplicated.", g?.Id);
                bool own = old != null && old.Gates.Any(p => p.Id == g.Id);
                Check(own || (g.Id >= 348 && g.Id != 500 && g.Id != 501 && !src.Reserved.Contains(g.Id)),
                    "门号已占用或保留。", "Gate number is in use or reserved.", g.Id);
                Check(g.Kind >= 0 && g.Kind <= 2 && g.Direction >= 0 && g.Direction <= 7 && g.Level >= 0 && g.Level <= 400 &&
                    g.Target >= 0 && g.Target < GateCount && (g.Kind == 1) == (g.Target != 0) && Rect(g.X,g.Y,g.X2,g.Y2,255),
                    "门的类型、范围、目标、朝向或等级无效。", "Invalid gate kind, bounds, target, direction or level.", g.Id);
                Check(Cells(g).Any(i => (m.Attr[i] & 14) == 0), "门内没有可通行格。", "Gate is blocked.", g.Id);
                local.Add(g.Id,g);
            }
            MapGate entry;
            Check(local.TryGetValue(m.EntryGate, out entry) && entry.Kind != 1,
                "重生门必须是本图的落点。", "The respawn gate must be a local destination.", m.EntryGate);
            var triggers = m.Gates.Where(g => g.Kind == 1).ToList();
            var targets = new HashSet<int>(triggers.Select(g => g.Target).Where(id => !local.ContainsKey(id)));
            var remote = targets.Count == 0 ? null : OtherDestinations(src,m.Id,targets);
            foreach (var g in triggers)
            {
                Check(!m.Gates.Any(p => p != g && Overlap(p,g.X,g.Y,g.X2,g.Y2)),
                    "触发门与其他门重叠。", "Portal overlaps another gate.", g.Id);
                MapGate dest;
                if (local.TryGetValue(g.Target, out dest))
                {
                    Check(dest.Kind != 1, "传送门不能指向另一个触发区。", "A portal cannot target a trigger.", g.Id);
                    continue;
                }
                Check(remote != null && remote.ContainsKey(g.Target),
                    "跨图目标门不存在、未开放或双端不一致。", "Cross-map target gate unavailable or inconsistent.", g.Target);
            }
            if (old != null)
            {
                foreach (var g in old.Gates.Where(g => !local.ContainsKey(g.Id) || local[g.Id].Kind == 1))
                {
                    bool linked = src.GateRows.Any(r => r[2] != m.Id && r[7] == g.Id) ||
                        src.Menus.Values.Concat(new[] {src.Moves}).Any(d => d.Rows.Any(r =>
                            r.Key != old.MoveId && r.Value["Gate"] == g.Id.ToString()));
                    Check(!linked, "其他地图或菜单仍引用此门。", "Another world or menu still references gate", g.Id);
                }
            }
            // Same-world portals may bridge two otherwise disconnected rooms.
            var seen = new bool[65536];
            var queue = new Queue<int>();
            void Visit(int cell)
            {
                if (seen[cell] || (m.Attr[cell] & 14) != 0) return;
                seen[cell] = true;
                queue.Enqueue(cell);
            }
            void Flood()
            {
                while (queue.Count != 0)
                {
                    int i = queue.Dequeue();
                    if (i >= 256) Visit(i - 256);
                    if (i < 65280) Visit(i + 256);
                    if (i % 256 != 0) Visit(i - 1);
                    if (i % 256 != 255) Visit(i + 1);
                }
            }
            // GS may pick any walkable respawn square. Seeding the search from
            // every square at once would hide isolated pockets inside the box.
            Visit(Cells(entry).First(i => (m.Attr[i] & 14) == 0));
            Flood();
            Check(seen.Count(v => v) > 1 && Cells(entry).All(i => seen[i] || (m.Attr[i] & 14) != 0),
                "重生点孤立，或落点范围内存在互不连通的区域。", "Isolated or disconnected respawn area.", entry.Id);
            while (triggers.Count != 0)
            {
                var available = triggers.Where(g => Cells(g).Any(i => seen[i])).ToList();
                Check(available.Count > 0, "无法从重生点抵达传送门。", "Portal unreachable from the respawn gate.", triggers[0].Id);
                foreach (var g in available)
                {
                    MapGate destination;
                    if (local.TryGetValue(g.Target, out destination)) foreach (int i in Cells(destination)) Visit(i);
                    triggers.Remove(g);
                }
                Flood();
            }
            // A second island can legitimately have its own entrance from another map.
            foreach (int id in src.GateRows.Where(r => r[2] != m.Id && r[1] == 1).Select(r => r[7]).Distinct())
            {
                MapGate dest;
                if (local.TryGetValue(id, out dest)) foreach (int i in Cells(dest)) Visit(i);
            }
            Flood();
            return seen;
        }

        static void ValidateSpawns(Source src, MapDocument m, bool[] accessible)
        {
            if (m.Spawns.Count == 0) return;
            var ids = new HashSet<int>();
            foreach (string line in File.ReadLines(Path.Combine(src.Server, src.MonsterPath), Encoding.Default))
            {
                Match match = Regex.Match(line, @"^\s*([0-9]+)\s");
                if (match.Success) ids.Add(int.Parse(match.Groups[1].Value));
            }
            // Normal GS, PACK_EDITION=3. Count all rows conservatively, even if a
            // routing rule might assign some of the built-in maps to the castle GS.
            long total = src.SpawnRows.Where(r => r[1] != m.Id || r.Section > 1)
                .Sum(r => r.Section == 1 || r.Section == 3 ? Math.Max(1L,r[8]) : 1L);
            foreach (var s in m.Spawns)
            {
                Check(s != null && (s.Kind == 0 || s.Kind == 1) && s.Type >= 0 && s.Type < 1024 && ids.Contains(s.Type),
                    "NPC 或怪物类型无效，请核对 Monster.txt。", "Unknown NPC or monster type in Monster.txt.", s?.Type);
                Check(s.Radius >= 0 && s.Radius <= 255 && s.Direction >= -1 && s.Direction <= 7 && s.Count > 0 &&
                      (s.Kind == 0 ? s.Count == 1 && Rect(s.X,s.Y,s.X,s.Y,255) : Rect(s.X,s.Y,s.X2,s.Y2,254)),
                    "刷点坐标、半径、朝向或数量无效。群怪右上角最多 254。", "Invalid spawn bounds, radius, direction or count. Monster areas end at 254.", s.Type);
                total += s.Count;
                Check(total < 13500, "刷怪总数达到普通服容量上限。", "Normal server spawn limit reached.", total);
                for (int y = s.Y; y <= (s.Kind == 0 ? s.Y : s.Y2); y++)
                    for (int x = s.X; x <= (s.Kind == 0 ? s.X : s.X2); x++)
                    {
                        if ((m.Attr[y * 256 + x] & (s.Kind == 0 ? 14 : 15)) != 0)
                            throw new InvalidDataException(UiText.T("刷点遇到阻挡格或群怪进入安全区。", "Blocked spawn or monster in safe zone.") + $" #{s.Type} ({x},{y})");
                        if (!accessible[y * 256 + x])
                            throw new InvalidDataException(UiText.T("刷点位于无法抵达的区域。", "Unreachable spawn.") + $" #{s.Type} ({x},{y})");
                    }
            }
        }

        static void ValidateName(string name, int page)
        {
            var code = Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            int length;
            try { length = code.GetByteCount(name ?? ""); }
            catch (EncoderFallbackException)
            {
                throw new InvalidDataException(UiText.T("地图名称无法按指定编码保存。", "Cannot encode the world name in ") + code.WebName);
            }
            Check(!string.IsNullOrWhiteSpace(name) && name == name.Trim() && !name.Any(char.IsControl) &&
                name.IndexOfAny(new[] {'"', '%', ';'}) < 0 && length <= 31,
                "地图名须为 1–31 字节，不能含引号、分号、% 或首尾空格。", "Map name must be 1–31 bytes without quotes, semicolons, %, or outer spaces.", name);
        }

        static void ValidateMusic(Source src, MapDocument m)
        {
            if (m.Music == "") return;
            Check(m.Music != null && Regex.IsMatch(m.Music, @"\A[A-Za-z0-9_ ()-][A-Za-z0-9_ ().-]{0,45}\.(?:mp3|ogg)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                "音乐须为不含路径的 MP3 或 OGG 文件名，最多 50 字符。", "Use an MP3 or OGG filename up to 50 characters.", m.Music);
            string current = Path.Combine(src.Client, "Data", "Music", m.Music);
            bool external = File.Exists(m.MusicFile) && Path.GetFileName(m.MusicFile).Equals(m.Music, StringComparison.OrdinalIgnoreCase);
            Check(external || File.Exists(current), "缺少地图音乐。", "Missing map music.", m.Music);
            if (!external || !File.Exists(current)) return;
            using (var hash = SHA256.Create())
            using (var a = File.OpenRead(current))
            using (var b = File.OpenRead(m.MusicFile))
                Check(hash.ComputeHash(a).SequenceEqual(hash.ComputeHash(b)),
                    "同名音乐内容不同，请先改名。", "Music file conflicts with a different track. Rename the file.", m.Music);
        }

        static MapDocument Validate(Source src, MapDocument m)
        {
            Check(m.Id >= First && m.Id <= Last, "地图编号须为 82–127。", "Map ID must be in 82–127.", m.Id);
            Check(m.Attr != null && m.Attr.Length == 65536 && !m.Attr.Any(a => (a & 0x82) != 0),
                "ATT 应为 256×256，不能保存角色临时占位或高位标志。", "ATT must be 256×256 without occupancy or high-bit flags.");
            ValidateName(m.NameChn, 936);
            ValidateName(m.NameEng, 20127);
            ValidateMusic(src, m);
            Check(!m.Gates.Contains(null) && !m.Spawns.Contains(null), "门或刷点数据为空。", "Empty gate or spawn definition.");
            Check(m.Level >= 1 && m.Level <= 400 && m.Cost >= 0 && m.MoveId >= 0 && m.MoveId < 512,
                "移动等级、费用或菜单编号无效。", "Invalid move level, cost or menu ID.");
            MapDocument old = null;
            if (m.IsNew && src.Entry(m.Id) == 0)
            {
                Check(src.Available(m.Id), "地图编号已被占用。", "Map ID is in use.", m.Id);
                Check(!src.Moves.Rows.ContainsKey(m.MoveId) && src.Menus.Values.All(d => !d.Rows.ContainsKey(m.MoveId)),
                    "菜单编号已被占用。", "Move menu ID in use.", m.MoveId);
                Check(src.Moves.Rows.Count < 512 && src.Menus.Values.All(d => d.Rows.Count < 512),
                    "移动菜单最多 512 行。", "Move menu limit reached (512 rows).");
            }
            else
            {
                old = Existing(src, m.Id);
                Check((old.SourceHash == m.SourceHash || old.SourceHash == m.ExportHash || old.SourceHash == m.OpenedHash || old.SourceHash == Fingerprint(m))
                    && m.MoveId == old.MoveId, "地图配置已变更，请从运行包重新提取后核对。", "Map configuration changed. Reopen the installed map to compare.", m.Id);
            }
            Check(!src.Moves.Rows.Any(p => p.Key != m.MoveId && string.Equals(p.Value["Name"], m.NameEng.Replace(" ", ""),
                    StringComparison.OrdinalIgnoreCase)), "英文移动指令重复。", "Duplicate English move command.", m.NameEng);
            var accessible = ValidatePortals(src, m, old);
            ValidateSpawns(src, m, accessible);
            SetArrival(src, m, old);
            return old;
        }

        internal static void Validate(Settings cfg, MapDocument map)
        {
            Validate(new Source(cfg), map);
        }
    }
}
