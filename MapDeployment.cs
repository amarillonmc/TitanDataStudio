using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Row = TitanDataStudio.MapConfigText.Row;

namespace TitanDataStudio
{
    public sealed partial class MapDocument
    {
        // A project may be re-exported before or after its previous package is applied.
        public string SourceHash, ExportHash;
        [System.Xml.Serialization.XmlIgnore] internal string OpenedHash;
    }

    internal static partial class MapDeployment
    {
        const string Common = @"SCFData\SCF_Common.ini", Worlds = @"Data\Local\CustomWorlds.ini";
        const string Bot = @"SCFData\SCFBots\SCF_BotWarper.txt", GateBmd = @"Data\gate.bmd";
        const int First = 82, Last = 127, GateCount = 512, GateSize = 14;
        static readonly string[] Languages = { "Chn", "Eng" };
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        static string Terrain(int id) { return @"Data\Terrains\Terrain" + (id + 1) + ".att"; }
        static string Title(int id, string lang) { return @"Data\Local\" + lang + @"\ImgsMapName\MapName_" + id + ".ozt"; }
        static void Check(bool ok, string zh, string en, object detail = null)
        {
            if (!ok) throw new InvalidDataException(UiText.T(zh, en) + (detail == null ? "" : "  " + detail));
        }

        static string Under(string root, string path)
        {
            string prefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(path);
            Check(full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase), "数据路径超出根目录。", "Path outside the data root.", full);
            return full.Substring(prefix.Length);
        }

        internal static Dictionary<int,string> Catalog(Settings cfg)
        {
            var common = new MapConfigText(Path.Combine(cfg.Root("ServerRoot"), Common), cfg.CodePage("Server"));
            var names = new MapConfigText(Path.Combine(cfg.Root("ClientRoot"), Worlds), Utf8, true);
            var result = new Dictionary<int,string>();
            for (int id = First; id <= Last; id++)
            {
                int entry;
                if (!int.TryParse(common.Value("CustomWorlds", "Map" + id), out entry) || entry < 1) continue;
                string chinese = names.Value(id.ToString(), "NameChn"), english = names.Value(id.ToString(), "NameEng");
                result.Add(id, string.IsNullOrEmpty(chinese) ? english ?? "World " + id : chinese);
            }
            return result;
        }

        // Each operation takes a fresh snapshot so unrelated rows edited since the
        // project was opened are carried into the staged files, not reverted.
        sealed class Source
        {
            internal string Client, Server, GatesPath, SpawnPath, LevelPath, MonsterPath;
            internal MapConfigText Settings, Names, Gates, Spawns, Levels, Warpers;
            internal bool BotChanged;
            internal List<Row> GateRows, SpawnRows, LevelRows, BotRows;
            internal TableDoc Moves;
            internal Dictionary<string,TableDoc> Menus = new Dictionary<string, TableDoc>();
            internal byte[] GateData;
            internal HashSet<int> Reserved = new HashSet<int>();

            internal Source(Settings cfg)
            {
                Client = cfg.Root("ClientRoot");
                Server = cfg.Root("ServerRoot");
                Check(Directory.Exists(Client) && Directory.Exists(Server), "请先配置双端数据目录。", "Set both client and server roots first.");
                var enc = cfg.CodePage("Server");
                var ini = new MapConfigText(Path.Combine(Server, @"GameServer\SCF_Connect.ini"), enc, true);
                string Resolve(string key, string fallback)
                {
                    string configured = ini.Value("Data", key) ?? @"..\" + fallback;
                    return Under(Server, Path.Combine(Server, "GameServer", configured));
                }
                GatesPath = Resolve("Data12", @"Data\Gate_Settings\Gate.txt");
                SpawnPath = Resolve("Data10", @"Data\Monsters\MonsterSetBase.txt");
                MonsterPath = Resolve("Data11", @"Data\Monsters\Monster.txt");
                LevelPath = Resolve("Data22", @"Data\Gate_Settings\MoveLevel.txt");
                Settings = new MapConfigText(Path.Combine(Server, Common), enc);
                Names = new MapConfigText(Path.Combine(Client, Worlds), Utf8, true);
                Gates = new MapConfigText(Path.Combine(Server, GatesPath), enc);
                Spawns = new MapConfigText(Path.Combine(Server, SpawnPath), enc);
                Levels = new MapConfigText(Path.Combine(Server, LevelPath), enc);
                Warpers = new MapConfigText(Path.Combine(Server, Bot), enc, true);
                GateRows = Gates.Rows(10);
                SpawnRows = Spawns.Rows(0, true);
                LevelRows = Levels.Rows(6);
                BotRows = Warpers.Rows(4, true, 3);
                Moves = ServerTables.Load("MoveReq", ServerTables.Resolve("MoveReq", Server), enc);
                foreach (string lang in Languages)
                    Menus.Add(lang, MainTables.Load("MoveReq", TitanDataStudio.Catalog.ClientPath(Client, lang, "MoveReq"), cfg.CodePage(lang)));
                GateData = File.ReadAllBytes(Path.Combine(Client, GateBmd));
                Check(GateData.Length == GateCount * GateSize, "gate.bmd 应有 512 行。", "gate.bmd must contain 512 rows.");
                for (int id = 0; id < GateCount; ++id)
                {
                    Bmd104.Xor(GateData, id * GateSize, GateSize);
                    if (Enumerable.Range(id * GateSize, GateSize).Any(i => GateData[i] != 0))
                    {
                        Reserved.Add(id);
                        Reserved.Add(BitConverter.ToUInt16(GateData, id * GateSize + 6));
                    }
                }
                foreach (var r in GateRows) { Reserved.Add(r[0]); Reserved.Add(r[7]); }
                foreach (var doc in Menus.Values.Concat(new[] { Moves }))
                    foreach (var row in doc.Rows.Values) Reserved.Add(int.Parse(row["Gate"]));
                for (int id = First; id <= Last; ++id) Reserved.Add(Entry(id));
            }

            internal int Entry(int id)
            {
                int n;
                string value = Settings.Value("CustomWorlds", "Map" + id);
                return value == null ? 0 : int.TryParse(value, out n) ? n : -1;
            }

            internal bool Available(int id)
            {
                if (id < First || id > Last || Entry(id) != 0) return false;
                string terrain = Settings.Value("Terrains", "Map" + id);
                return (string.IsNullOrEmpty(terrain) || terrain.Contains("(null)")) &&
                    !Directory.Exists(Path.Combine(Client, "Data", "World" + (id + 1))) &&
                    !Directory.Exists(Path.Combine(Client, "Data", "Object" + (id + 1))) &&
                    !File.Exists(Path.Combine(Server, Terrain(id))) &&
                    !Languages.Any(lang => File.Exists(Path.Combine(Client, Title(id, lang)))) &&
                    !new[] {"NameChn", "NameEng", "Music"}.Any(k => Names.Value(id.ToString(), k) != null) &&
                    !GateRows.Any(r => r[2] == id) && !SpawnRows.Concat(LevelRows).Concat(BotRows).Any(r => r[1] == id) &&
                    !Enumerable.Range(0, GateCount).Any(i => GateData[i * GateSize + 1] == id);
            }

            internal int PickGate(MapDocument m)
            {
                // Slots below 348 include hard-coded S6 destinations even where
                // the local Gate.txt appears empty. Never allocate those holes.
                for (int i = 348; i < GateCount; ++i)
                    if (i != 500 && i != 501 && !Reserved.Contains(i) && m.Gates.All(g => g.Id != i)) return i;
                return -1;
            }
        }

        internal static int FreeId(Settings cfg)
        {
            var source = new Source(cfg);
            for (int id = First; id <= Last; id++) if (source.Available(id)) return id;
            return -1;
        }

        internal static int FreeGate(Settings cfg, MapDocument map) { return new Source(cfg).PickGate(map); }

        internal static Queue<int> AllocateGates(Settings cfg,MapDocument map,int count)
        {
            if(count<0 || count>512)throw new ArgumentOutOfRangeException(nameof(count));
            var source=new Source(cfg);
            var ids=new Queue<int>();
            for(int i=0;i<count;i++)
            {
                int id=source.PickGate(map);
                Check(id>0,"没有足够的空闲门号。","Not enough free gate IDs.");
                source.Reserved.Add(id);
                ids.Enqueue(id);
            }
            return ids;
        }

        static string LandingLabel(int world, string name, int gate, int cell)
        {
            return $"{world}  {name}  ({cell % 256}, {cell / 256})  /  #{gate}";
        }

        // The S6 loader uses an exclusive upper edge for built-in destinations
        // with a nonzero span. Custom worlds use the whole inclusive rectangle.
        static int Landing(Row r, byte[] att)
        {
            bool custom = r[2] >= First;
            int x2 = custom ? r[5] : Math.Max(r[3], r[5] - 1);
            int y2 = custom ? r[6] : Math.Max(r[4], r[6] - 1);
            int width = custom ? 256 : att[1], height = custom ? 256 : att[2];
            for (int y = r[4]; y <= y2 && y < height; ++y)
                for (int x = r[3]; x <= x2 && x < width; ++x)
                    if ((att[3 + y * 256 + x] & 14) == 0) return y * 256 + x;
            return -1;
        }

        static Dictionary<int,string> OtherDestinations(Source src, int current, HashSet<int> only = null)
        {
            var result = new Dictionary<int,string>();
            string language = UiText.English ? "Eng" : "Chn";
            var menu = src.Menus[language].Rows.Values;
            var unique = src.GateRows.GroupBy(r => r[0]).Where(g => g.Count() == 1).Select(g => g.Single());
            foreach (var group in unique.Where(r => r[2] != current && r[2] >= 0 && r[2] <= Last)
                .GroupBy(r => r[2]).OrderBy(g => g.Key))
            {
                if (only != null && !group.Any(r => only.Contains(r[0]))) continue;
                int id = group.Key;
                string path = src.Settings.Value("Terrains","Map" + id.ToString("00"));
                if (string.IsNullOrEmpty(path) || path.Contains("(null)")) continue;
                string relative = Under(src.Server,Path.Combine(src.Server,"GameServer",path));
                string filename = Path.Combine(src.Server,relative);
                if (!File.Exists(filename) || new FileInfo(filename).Length != 65539) continue;
                var att = File.ReadAllBytes(filename);
                var valid = group.Where(r => r[0] > 0 && r[0] < GateCount && (r[1] == 0 || r[1] == 2) &&
                    r[7] == 0 && r[8] >= 0 && r[8] <= 7 && r[9] >= 0 && r[9] <= 32767 &&
                    Rect(r[3],r[4],r[5],r[6],255) &&
                    // The client has a padding byte and a maximum level, neither present in Gate.txt.
                    GateRecord(r.Fields).Take(12).SequenceEqual(src.GateData.Skip(r[0] * GateSize).Take(12)) &&
                    !group.Any(t => t[1] == 1 && t[3] <= r[5] && t[5] >= r[3] && t[4] <= r[6] && t[6] >= r[4]))
                    .Select(r => new { Gate = r[0], Cell = Landing(r,att) }).Where(d => d.Cell >= 0).ToArray();
                string name;
                if (id >= First)
                {
                    int entry = src.Entry(id);
                    if (att[1] != 255 || att[2] != 255 || !valid.Any(d => d.Gate == entry)) continue;
                    name = src.Names.Value(id.ToString(),"Name" + language);
                    if (string.IsNullOrEmpty(name)) name = src.Names.Value(id.ToString(),"Name" + (UiText.English ? "Chn" : "Eng"));
                    if (string.IsNullOrWhiteSpace(name)) continue;
                }
                else
                {
                    // Global text IDs map+30 are unrelated strings for many original worlds.
                    // Prefer a real M-menu name for this zone, then the active terrain name.
                    var label = menu.FirstOrDefault(row => valid.Any(d => row["Gate"] == d.Gate.ToString()));
                    name = label == null ? Path.GetFileNameWithoutExtension(filename) : label["Name"];
                }
                foreach (var d in valid) result.Add(d.Gate,LandingLabel(id,name,d.Gate,d.Cell));
            }
            return result;
        }

        internal static Dictionary<int,string> Destinations(Settings cfg, MapDocument map)
        {
            var src = cfg == null ? null : new Source(cfg);
            var result = new Dictionary<int,string>();
            foreach (var g in map.Gates.Where(g => g != null && g.Id > 0 && g.Id < GateCount &&
                (g.Kind == 0 || g.Kind == 2) && g.Target == 0 && Rect(g.X,g.Y,g.X2,g.Y2,255)).OrderBy(g => g.Id))
            {
                if (map.Gates.Count(p => p != null && p.Id == g.Id) != 1) continue;
                if (src != null && src.Reserved.Contains(g.Id) && !src.GateRows.Any(r => r[2] == map.Id && r[0] == g.Id)) continue;
                int cell = Cells(g).Where(i => (map.Attr[i] & 14) == 0).DefaultIfEmpty(-1).First();
                if (cell >= 0) result.Add(g.Id,LandingLabel(map.Id,UiText.English ? map.NameEng : map.NameChn,g.Id,cell));
            }
            if (src != null)
                foreach (var pair in OtherDestinations(src,map.Id)) result.Add(pair.Key,pair.Value);
            return result;
        }

        internal static void Initialize(Settings cfg, MapDocument map)
        {
            var source = new Source(cfg);
            Check(source.Available(map.Id), "地图编号已占用或超出 82–127。", "Map ID in use or outside 82–127.", map.Id);
            int entry = source.PickGate(map);
            int move = Enumerable.Range(48, 464).FirstOrDefault(n => !source.Moves.Rows.ContainsKey(n) &&
                source.Menus.Values.All(d => !d.Rows.ContainsKey(n)));
            Check(entry > 0 && move > 0, "没有可用门号或移动菜单编号。", "No free gate or move menu slot.");
            map.IsNew = true;
            map.SourceHash = map.ExportHash = null;
            map.EntryGate = entry;
            map.MoveId = move;
            if (string.IsNullOrWhiteSpace(map.NameChn)) map.NameChn = "新地图 " + map.Id;
            if (string.IsNullOrWhiteSpace(map.NameEng)) map.NameEng = "World " + map.Id;
            map.Gates.Add(new MapGate { Id = entry, X = 128, Y = 128, X2 = 128, Y2 = 128 });
        }

        static int[] GateFields(int id, MapGate g)
        {
            return new[] { g.Id, g.Kind, id, g.X, g.Y, g.X2, g.Y2, g.Target, g.Direction, g.Level };
        }
        static int[] SpawnFields(int id, MapSpawn s)
        {
            return s.Kind == 0 ? new[] { s.Type, id, s.Radius, s.X, s.Y, s.Direction } :
                new[] { s.Type, id, s.Radius, s.X, s.Y, s.X2 + 1, s.Y2 + 1, s.Direction, s.Count };
        }
        static byte[] GateRecord(int[] fields)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                for (int i = 1; i <= 6; ++i) writer.Write((byte)fields[i]);
                writer.Write((ushort)fields[7]);
                writer.Write((byte)fields[8]);
                writer.Write((byte)0);
                writer.Write((ushort)fields[9]);
                writer.Write((ushort)400);
                return stream.ToArray();
            }
        }

        internal static string Fingerprint(MapDocument m)
        {
            using (var hash = SHA256.Create())
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(m.Id); writer.Write(m.EntryGate); writer.Write(m.MoveId);
                writer.Write(m.Level); writer.Write(m.Cost);
                writer.Write(m.NameChn); writer.Write(m.NameEng); writer.Write(m.Music);
                writer.Write(m.Attr);
                foreach (var g in m.Gates.OrderBy(g => g.Id)) writer.Write(string.Join(",", GateFields(m.Id, g)));
                foreach (var s in m.Spawns.Select(s => string.Join(",", SpawnFields(m.Id, s))).OrderBy(x => x, StringComparer.Ordinal))
                    writer.Write(s);
                return Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
            }
        }

        static MapDocument Existing(Source src, int id)
        {
            int entry = src.Entry(id);
            Check(id >= First && id <= Last && entry > 0 && entry < GateCount, "未注册的自定义地图。", "Unregistered custom map.", id);
            var m = new MapDocument { Id = id, EntryGate = entry };
            string name = id.ToString();
            m.NameChn = src.Names.Value(name, "NameChn") ?? "";
            m.NameEng = src.Names.Value(name, "NameEng") ?? "";
            m.Music = src.Names.Value(name, "Music") ?? "";
            string path = src.Settings.Value("Terrains", "Map" + id);
            Check(!string.IsNullOrEmpty(path) && Under(src.Server, Path.Combine(src.Server, "GameServer", path))
                .Equals(Terrain(id), StringComparison.OrdinalIgnoreCase), "当前地图使用非标准地形路径，请先核对。", "Unexpected terrain path for this map.", path);
            var bytes = File.ReadAllBytes(Path.Combine(src.Server, Terrain(id)));
            Check(bytes.Length == 65539 && bytes[0] == 0 && bytes[1] == 255 && bytes[2] == 255,
                "服务端 ATT 格式错误。", "Invalid server ATT.", id);
            Buffer.BlockCopy(bytes, 3, m.Attr, 0, m.Attr.Length);
            foreach (var row in src.GateRows.Where(r => r[2] == id))
            {
                Check(row[0] > 0 && row[0] < GateCount && src.GateRows.Count(r => r[0] == row[0]) == 1 &&
                    GateRecord(row.Fields).SequenceEqual(src.GateData.Skip(row[0] * GateSize).Take(GateSize)),
                    "门号冲突或双端门数据不一致。", "Duplicate or mismatched gate.", row[0]);
                m.Gates.Add(new MapGate { Id = row[0], Kind = row[1], X = row[3], Y = row[4], X2 = row[5], Y2 = row[6],
                    Target = row[7], Direction = row[8], Level = row[9] });
            }
            Check(m.Gates.Any(g => g.Id == entry && g.Target == 0 && g.Kind != 1),
                "找不到同图重生门。", "Missing respawn gate on this map.", entry);
            foreach (var r in src.SpawnRows.Where(r => r[1] == id && (r.Section == 0 || r.Section == 1)))
                m.Spawns.Add(new MapSpawn { Kind = r.Section, Type = r[0], Radius = r[2], X = r[3], Y = r[4],
                    X2 = r.Section == 0 ? r[3] : r[5] - 1, Y2 = r.Section == 0 ? r[4] : r[6] - 1,
                    Direction = r.Section == 0 ? r[5] : r[7], Count = r.Section == 0 ? 1 : r[8] });
            var moves = src.Moves.Rows.Where(p => p.Value["Gate"] == entry.ToString()).ToArray();
            Check(moves.Length == 1, "M 菜单没有唯一对应的重生门。", "Expected one M menu entry for the respawn gate.", entry);
            m.MoveId = moves[0].Key;
            m.Level = int.Parse(moves[0].Value["ReqLevel"]);
            m.Cost = int.Parse(moves[0].Value["Money"]);
            foreach (var menu in src.Menus.Values)
            {
                Dictionary<string,string> row;
                Check(menu.Rows.TryGetValue(m.MoveId, out row) && row["Gate"] == entry.ToString() &&
                    row["ReqLevel"] == m.Level.ToString() && row["Money"] == m.Cost.ToString(),
                    "双端 M 菜单编号、等级或费用不一致。", "Inconsistent M menu gate, level or cost.", m.MoveId);
            }
            m.SourceHash = Fingerprint(m);
            return m;
        }

        internal static void Load(Settings cfg, MapDocument map)
        {
            var old = Existing(new Source(cfg), map.Id);
            Check(old.Attr.SequenceEqual(map.Attr), "客户端和服务端 ATT 不一致。", "Client/server ATT mismatch.", map.Id);
            map.IsNew = false;
            map.Gates = old.Gates; map.Spawns = old.Spawns;
            map.EntryGate = old.EntryGate; map.MoveId = old.MoveId;
            map.NameChn = old.NameChn; map.NameEng = old.NameEng; map.Music = old.Music;
            map.Level = old.Level; map.Cost = old.Cost;
            map.SourceHash = old.SourceHash; map.ExportHash = null;
        }
    }
}
