using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace TitanDataStudio
{
    public sealed partial class MapDocument
    {
        [XmlIgnore] public string MusicFile;
        [XmlIgnore] internal MapSource Source;
    }

    // Immutable after loading. Undo snapshots may share these original bytes.
    internal sealed class MapSource
    {
        internal byte[] HeightFile, LightFile, HighAttrs, LegacyObjects;
        internal int[] Light;
        internal byte MapVersion;
        internal readonly Dictionary<int,byte[]> Reserved = new Dictionary<int,byte[]>();
    }

    internal static partial class MapStorage
    {
        const int Cells = 256 * 256;
        static readonly byte[] Key = {209,115,82,246,210,154,203,39,62,175,89,49,55,179,231,162};
        static readonly byte[] Mask = {252,207,171};

        static byte[] Transform(byte[] data, bool encode, bool attr = false)
        {
            var result = new byte[data.Length];
            int rolling = 94;
            for (int i = 0; i < data.Length; ++i)
            {
                int filter = attr ? Mask[i % 3] : 0;
                int value = encode ? ((data[i] ^ filter) + rolling) ^ Key[i & 15]
                                   : ((data[i] ^ Key[i & 15]) - rolling) ^ filter;
                result[i] = unchecked((byte)value);
                rolling = 61 + (encode ? result[i] : data[i]);
            }
            return result;
        }

        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidDataException(message);
        }

        static byte[] Read(string path, int limit = 128 * 1024 * 1024)
        {
            var info = new FileInfo(path);
            Check(info.Length <= limit, UiText.T("资源过大或格式无效：", "Asset too large or malformed: ") + path);
            return File.ReadAllBytes(path);
        }

        internal static MapDocument Load(string clientRoot, int id)
        {
            Check(id >= 0 && id < 128, UiText.T("地图编号必须在 0–127 之间。", "Map ID must be in 0–127."));
            var map = new MapDocument {Id = id};
            LoadScene(map, Path.GetFullPath(Path.Combine(clientRoot, "Data")), id+1);
            return map;
        }

        internal static void ImportScene(MapDocument map, string worldDirectory, string clientRoot=null)
        {
            var folder=new DirectoryInfo(worldDirectory);
            int n=0;
            Check(folder.Exists && folder.Parent!=null && folder.Name.StartsWith("World",StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(folder.Name.Substring(5),out n) && n>=1 && n<=255 &&
                folder.Name.Equals("World"+n,StringComparison.OrdinalIgnoreCase),
                UiText.T("请选择含 EncTerrain 文件的 WorldN 目录。","Choose a WorldN folder containing EncTerrain files."));
            var template=new MapDocument {Id=n-1};
            LoadScene(template,folder.Parent.FullName,n);
            template.Id=map.Id;

            // A template targets the generic S6 loader, not the original map-specific
            // callbacks. Discard transient occupancy, unusable sentinel records and
            // normalize short/empty height headers when changing worlds.
            for (int i=0; i<Cells; ++i) template.Attr[i]&=0x7d;
            template.Source.Reserved.Clear();
            template.Source.LegacyObjects=null;
            template.Source.HighAttrs=null;
            template.Source.MapVersion=0;
            if (!template.Height24 && (template.Source.HeightFile.Length!=66620 || template.Source.HeightFile[4]!='B'))
                template.Source.HeightFile=null;
            PrepareTemplateAssets(template,clientRoot);
            Validate(template);

            // Do not touch the target document until the whole template is valid.
            map.Tile=template.Tile; map.Overlay=template.Overlay; map.Blend=template.Blend;
            map.Attr=template.Attr; map.Height=template.Height; map.Height24=template.Height24;
            map.Light=template.Light; map.Objects=template.Objects;
            map.WorldDir=template.WorldDir; map.ObjectDir=template.ObjectDir;
            map.Source=template.Source; map.Assets=template.Assets;
        }

        static void LoadScene(MapDocument map, string data, int number)
        {
            map.WorldDir = Path.Combine(data,"World"+number);
            map.ObjectDir = Path.Combine(data,"Object"+number);
            var source = map.Source = new MapSource();
            string prefix = map.WorldFile("EncTerrain"+number);
            var attr = Transform(Read(prefix+".att", 2*Cells+4),false,true);
            Check((attr.Length == Cells+4 || attr.Length == 2*Cells+4) &&
                attr[0] == 0 && attr[1] == number && attr[2] == 255 && attr[3] == 255,
                UiText.T("需要 S6 地图属性文件：", "Expected an S6 terrain attribute file: ")+prefix+".att");
            if (attr.Length == Cells+4) Buffer.BlockCopy(attr,4,map.Attr,0,Cells);
            else
            {
                source.HighAttrs = new byte[Cells];
                for (int i=0; i<Cells; ++i)
                {
                    map.Attr[i] = attr[4+2*i];
                    source.HighAttrs[i] = attr[5+2*i];
                }
            }

            var tiles = Transform(Read(prefix+".map",3*Cells+2),false);
            Check(tiles.Length == 3*Cells+2 && tiles[1] == number,
                UiText.T("地表数据格式或编号错误：", "Invalid terrain layout or number: ")+prefix+".map");
            source.MapVersion = tiles[0]; // World7 has a nonzero tag with the regular S6 layout.
            Buffer.BlockCopy(tiles,2,map.Tile,0,Cells);
            Buffer.BlockCopy(tiles,2+Cells,map.Overlay,0,Cells);
            Buffer.BlockCopy(tiles,2+2*Cells,map.Blend,0,Cells);

            var scene = Transform(Read(prefix+".obj",4+65535*30),false);
            // This client's original World1 declares 2871 placements but stores 2870.
            // Suppress that one known phantom record without accepting arbitrary truncation.
            bool legacy = number == 1 && scene.Length == 86104 && BitConverter.ToUInt16(scene,2) == 2871;
            Check(scene.Length >= 4 && scene[0] == 0 && scene[1] == number &&
                (legacy || scene.Length == 4 + 30 * BitConverter.ToUInt16(scene,2)),
                UiText.T("需要 S6 v0 场景文件：", "Expected an S6 v0 scene file: ")+prefix+".obj");
            if (legacy) source.LegacyObjects=scene;
            using (var input = new BinaryReader(new MemoryStream(scene, false)))
            {
                input.BaseStream.Position = 4;
                for (int offset=4; offset<scene.Length; offset+=30)
                {
                    var item = new MapObject { Type=input.ReadUInt16(), X=input.ReadSingle(), Y=input.ReadSingle(),
                        Z=input.ReadSingle(), RX=input.ReadSingle(), RY=input.ReadSingle(), RZ=input.ReadSingle(),
                        Scale=input.ReadSingle() };
                    // Some original maps include empty editor sentinels or NaN coordinates.
                    // Preserve them outside the editable list so they never enter the viewport.
                    if (ValidTransform(item)) map.Objects.Add(item);
                    else
                    {
                        var raw = new byte[30];
                        Buffer.BlockCopy(scene,offset,raw,0,30);
                        source.Reserved.Add((offset-4)/30,raw);
                    }
                }
            }
            ReadHeight(map, source.HeightFile = Read(map.WorldFile("TerrainHeight.OZB"),196666));
            string light = map.WorldFile("TerrainLight.OZJ");
            source.LightFile = Read(light);
            using (var image = AssetImages.Read(light))
            {
                var pixels = AssetImages.Pixels(image);
                // Older S6 maps include 112x112 or 160x160 light maps.
                for (int y=0; y<256; ++y)
                    for (int x=0; x<256; ++x)
                        map.Light[y*256+x] = pixels[(y*image.Height/256)*image.Width+x*image.Width/256];
            }
            source.Light = (int[])map.Light.Clone();
        }

        static bool Finite(float value) { return !float.IsInfinity(value) && !float.IsNaN(value); }
        static bool ValidTransform(MapObject o)
        {
            return Finite(o.X) && Finite(o.Y) && Finite(o.Z) && Finite(o.RX) && Finite(o.RY) &&
                Finite(o.RZ) && Finite(o.Scale) && Math.Abs(o.Scale) >= 1e-30f;
        }

        static void ReadHeight(MapDocument map, byte[] raw)
        {
            map.Height24 = raw.Length == 196666;
            bool blankHeader = (raw.Length==66618 || raw.Length==66620) &&
                raw.Take(raw.Length-Cells).All(b=>b==0);
            Check(blankHeader || ((map.Height24 || raw.Length == 66620 || raw.Length == 66618) &&
                raw[4] == 'B' && raw[5] == 'M' && BitConverter.ToInt32(raw,22) == 256 &&
                BitConverter.ToInt32(raw,26) == 256 && BitConverter.ToUInt16(raw,32) == (map.Height24 ? 24 : 8) &&
                BitConverter.ToInt32(raw,34) == 0), UiText.T("高度图必须为 256×256 的 8 或 24 位 OZB。",
                "The height map must be a 256×256 8-bit or 24-bit OZB."));
            // MAIN consumes the raw scanlines in terrain order, not the flipped GDI+ image.
            int pos = raw.Length - Cells*(map.Height24 ? 3 : 1);
            for (int i=0; i<Cells; ++i)
            {
                map.Height[i] = map.Height24 ? ((raw[pos]<<16) | (raw[pos+1]<<8) | raw[pos+2])-500
                                              : raw[pos]*1.5f;
                pos += map.Height24 ? 3 : 1;
            }
        }

        static byte[] HeightFile(MapDocument map)
        {
            var original = map.Source?.HeightFile;
            byte[] raw;
            if (original != null && map.Height24 == (original.Length == 196666))
                raw = (byte[])original.Clone();
            else
            {
                // The 8-bit reader skips a 1080-byte header after the 4-byte OZB prefix.
                int start = map.Height24 ? 54 : 1080;
                raw = new byte[4 + start + Cells*(map.Height24 ? 3 : 1)];
                using (var writer = new BinaryWriter(new MemoryStream(raw)))
                {
                    writer.Write(0);
                    writer.Write((ushort)0x4D42); writer.Write(raw.Length-4); writer.Write(0); writer.Write(start);
                    writer.Write(40); writer.Write(256); writer.Write(256);
                    writer.Write((ushort)1); writer.Write((ushort)(map.Height24 ? 24 : 8));
                    writer.Write(0); writer.Write(raw.Length-start-4);
                    writer.BaseStream.Position = 58;
                    if (!map.Height24)
                        for (int i=0; i<256; ++i) writer.Write(i * 0x010101);
                }
                Buffer.BlockCopy(raw,4,raw,0,4);
            }
            int pos = raw.Length - Cells*(map.Height24 ? 3 : 1);
            foreach (float height in map.Height)
            {
                if (!map.Height24) raw[pos++] = checked((byte)Math.Round(height/1.5));
                else
                {
                    int value = (int)Math.Round(height)+500;
                    raw[pos++] = (byte)(value>>16); raw[pos++] = (byte)(value>>8); raw[pos++] = (byte)value;
                }
            }
            return raw;
        }

        static byte[] Objects(MapDocument map, int number)
        {
            var reserved = map.Source?.Reserved;
            var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes))
            {
                writer.Write((byte)0); writer.Write((byte)number);
                writer.Write((ushort)(map.Objects.Count+(reserved?.Count ?? 0)));
                int index=0;
                foreach (var o in map.Objects)
                {
                    byte[] extra;
                    while (reserved != null && reserved.TryGetValue(index,out extra)) { writer.Write(extra); ++index; }
                    writer.Write((ushort)o.Type);
                    writer.Write(o.X); writer.Write(o.Y); writer.Write(o.Z);
                    writer.Write(o.RX); writer.Write(o.RY); writer.Write(o.RZ); writer.Write(o.Scale);
                    ++index;
                }
                if (reserved != null)
                    foreach (var key in reserved.Keys.Where(k=>k>=index).OrderBy(k=>k)) writer.Write(reserved[key]);
            }
            var result=bytes.ToArray();
            var original=map.Source?.LegacyObjects;
            if (number==1 && original!=null && original.Skip(4).SequenceEqual(result.Skip(4))) return original;
            return result;
        }

        static Dictionary<string,byte[]> Scene(MapDocument map)
        {
            int number = map.Id+1;
            string world = "World"+number+"/", prefix = world+"EncTerrain"+number;
            var result = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            var high = map.Source?.HighAttrs;
            var attr = new byte[4 + (high == null ? 1 : 2)*Cells];
            attr[1] = (byte)number; attr[2] = attr[3] = 255;
            if (high == null) Buffer.BlockCopy(map.Attr,0,attr,4,Cells);
            else for (int i=0; i<Cells; ++i)
            {
                attr[4+i*2] = map.Attr[i];
                attr[5+i*2] = high[i];
            }
            var tiles = new byte[2+3*Cells];
            tiles[0] = map.Source?.MapVersion ?? 0;
            tiles[1] = (byte)number;
            Buffer.BlockCopy(map.Tile,0,tiles,2,Cells);
            Buffer.BlockCopy(map.Overlay,0,tiles,2+Cells,Cells);
            Buffer.BlockCopy(map.Blend,0,tiles,2+2*Cells,Cells);
            result[prefix+".att"] = Transform(attr,true,true);
            result[prefix+".map"] = Transform(tiles,true);
            result[prefix+".obj"] = Transform(Objects(map,number),true);
            result[world+"TerrainHeight.OZB"] = HeightFile(map);
            string light = world+"TerrainLight.OZJ";
            if (map.Source != null && map.Light.SequenceEqual(map.Source.Light)) result[light] = map.Source.LightFile;
            else using (var image = AssetImages.BitmapFromPixels(256,256,map.Light))
                result[light] = AssetImages.Convert(image,".ozj");
            return result;
        }

        static void ValidateLayout(MapDocument map)
        {
            Check(map.Id >= 0 && map.Id < 128, UiText.T("地图编号必须在 0–127 之间。","Map ID must be in 0–127."));
            Check(map.Attr.Length == Cells && map.Tile.Length == Cells && map.Overlay.Length == Cells &&
                map.Blend.Length == Cells && map.Height.Length == Cells && map.Light.Length == Cells,
                UiText.T("地图各层必须为 256×256。","Each map layer must be 256×256."));
            Check(map.Objects.Count + (map.Source?.Reserved.Count ?? 0) <= ushort.MaxValue,
                UiText.T("场景摆件数量超过 65535。","The scene has more than 65535 placements."));
            foreach (var o in map.Objects)
                Check(o.Type >= 0 && o.Type <= ushort.MaxValue && ValidTransform(o),
                    UiText.T("无效的摆件编号、位置或缩放：","Invalid object ID, position or scale: ")+o.Type);
            for (int i=0; i<Cells; ++i)
            {
                float height = map.Height[i];
                if (!Finite(height) || (map.Height24 ? height < -500 || height > 16776715 : height < 0 || height > 382.5f))
                    throw new InvalidDataException(UiText.T("高度超出范围，坐标 ","Height out of range at ")+(i%256)+", "+(i/256));
            }
        }

        internal static void Validate(MapDocument map)
        {
            ValidateLayout(map);
            if (map.Id < 82) return; // Built-in maps have special model names and engine-only effects.
            foreach (int slot in map.Tile.Concat(map.Overlay).Distinct())
            {
                if (slot == 255) continue;
                Check(slot < Tiles.Length && File.Exists(map.WorldFile(Tiles[slot]+".OZJ")),
                    UiText.T("缺失地表材质，槽位 ","Missing tile texture at slot ")+slot);
            }
            foreach (int type in map.Objects.Select(o=>o.Type).Distinct())
            {
                string path = map.ObjectFile(ModelName(type));
                Check(type < 160 && File.Exists(path), UiText.T("缺失摆件模型或槽位超过 159：",
                    "Missing object model or slot exceeds 159: ")+type);
                ValidateModel(map,path);
            }
        }
    }
}
