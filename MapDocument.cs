using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace TitanDataStudio
{
    // Grids use the game's (y * 256 + x) indexing. Scene positions and
    // heights use MU world units, with 100 units per terrain cell.
    public sealed partial class MapDocument
    {
        public int Id, EntryGate, MoveId = -1, Level = 1, Cost;
        public string NameChn = "", NameEng = "", Music = "";
        public List<MapGate> Gates = new List<MapGate>();
        public List<MapSpawn> Spawns = new List<MapSpawn>();
        public bool IsNew;

        [XmlIgnore] public string WorldDir, ObjectDir;
        [XmlIgnore] public byte[] Attr = new byte[65536], Tile = new byte[65536], Overlay = new byte[65536], Blend = new byte[65536];
        [XmlIgnore] public float[] Height = new float[65536];
        [XmlIgnore] public bool Height24;
        [XmlIgnore] public int[] Light = new int[65536]; // ARGB
        [XmlIgnore] public List<MapObject> Objects = new List<MapObject>();
        [XmlIgnore] internal Dictionary<string,string> Assets = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);

        // The dictionary holds imported files until the project is saved.
        internal string WorldFile(string name) { return Asset("World", WorldDir, name); }
        internal string ObjectFile(string name) { return Asset("Object", ObjectDir, name); }
        string Asset(string group, string dir, string name)
        {
            string value;
            if (Assets.TryGetValue(group + "/" + name, out value)) return value;
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name);
        }
    }

    public sealed class MapGate
    {
        public int Id, Kind, X, Y, X2, Y2, Target, Direction, Level;
        internal MapGate Copy() { return (MapGate)MemberwiseClone(); }
    }

    public sealed class MapSpawn
    {
        public int Kind, Type, Radius, X, Y, X2, Y2, Direction, Count = 1; // Kind: section 0 NPC or 1 monster area
        internal MapSpawn Copy() { return (MapSpawn)MemberwiseClone(); }
    }

    public sealed class MapObject
    {
        public int Type;
        public float X, Y, Z, RX, RY, RZ, Scale = 1;
        internal MapObject Copy() { return (MapObject)MemberwiseClone(); }
    }
}
