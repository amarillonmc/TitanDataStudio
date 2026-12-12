using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TitanDataStudio
{
    internal static partial class MapStorage
    {
        internal static readonly string[] Tiles = new[] { "TileGrass01", "TileGrass02", "TileGround01", "TileGround02",
            "TileGround03", "TileWater01", "TileWood01" }.Concat(Enumerable.Range(1,7).Select(i=>"TileRock"+i.ToString("00")))
            .Concat(Enumerable.Range(1,16).Select(i=>"ExtTile"+i.ToString("00"))).ToArray();

        internal static string ModelName(int slot) { return "Object"+(slot+1).ToString("00")+".bmd"; }

        // Imports never update a file in place. Undo can retain the previous absolute path.
        static readonly List<string> Scratch = new List<string>();
        static string ScratchDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(),"TitanWorld-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            Scratch.Add(path);
            return path;
        }

        internal static void Cleanup()
        {
            foreach (string path in Scratch)
            {
                try { if (Directory.Exists(path)) Directory.Delete(path,true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            Scratch.Clear();
        }

        static bool SafeName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name != "." && name != ".." &&
                   name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name == name.TrimEnd(' ','.');
        }

        internal static MapDocument Create(int id)
        {
            Check(id >= 82 && id <= 127, UiText.T("自定义地图编号必须为 82–127。","Custom map IDs must be in 82–127."));
            var map = new MapDocument {Id=id, IsNew=true, NameChn="自定义地图"+id, NameEng="World "+id};
            for (int i=0; i<Cells; ++i)
            {
                int x=i%256, y=i/256;
                map.Attr[i] = (byte)(x==0 || y==0 || x==255 || y==255 ? 4 :
                    Math.Abs(x-128)<=4 && Math.Abs(y-128)<=4 ? 1 : 0);
                map.Overlay[i] = 255;
                map.Height[i] = 165;
                map.Light[i] = unchecked((int)0xffdcdcdc);
            }
            // Standalone starter palette. Every base slot is usable without a donor client.
            int[] colors = { 0x658449,0x44643c,0xccad75,0x9b7856,0x88765e,0x437e9b,0x94684b,
                0x807d72,0x6a6a72,0xa89578,0x565654,0x956b59,0x949eab,0xc0b8ab };
            string directory = ScratchDirectory();
            for (int slot=0; slot<colors.Length; ++slot)
            {
                string file = Tiles[slot]+".OZJ";
                string path = Path.Combine(directory,file);
                File.WriteAllBytes(path,StarterTile(slot,Color.FromArgb(colors[slot])));
                map.Assets["World/"+file] = path;
            }
            return map;
        }

        // Periodic noise avoids seams where the ground repeats. The seed is fixed per material.
        static byte[] StarterTile(int slot, Color baseColor)
        {
            const int size=128;
            var random = new Random(7729+slot);
            var noise = new double[size*size];
            for (int scale=32; scale>=1; scale/=2)
            {
                int side=size/scale;
                var grid = new double[side,side];
                for (int y=0; y<side; ++y)
                    for (int x=0; x<side; ++x) grid[x,y]=random.NextDouble()*2-1;
                for (int y=0; y<size; ++y)
                {
                    int row=y/scale, next=(row+1)%side;
                    double v=(y%scale)/(double)scale;
                    for (int x=0; x<size; ++x)
                    {
                        int a=x/scale, b=(a+1)%side;
                        double u=(x%scale)/(double)scale;
                        double top=grid[a,row]*(1-u)+grid[b,row]*u;
                        double bottom=grid[a,next]*(1-u)+grid[b,next]*u;
                        noise[y*size+x] += ((1-v)*top+v*bottom)*(scale==1 ? 17 : 10);
                    }
                }
            }
            var pixels = new int[size*size];
            for (int i=0; i<pixels.Length; ++i)
            {
                int x=i%size, y=i/size;
                double value=noise[i];
                if (slot==5) value = value*.55 + 12*Math.Sin(y*Math.PI/8 + Math.Sin(x*Math.PI/32)*2);
                if (slot==6) value += y%16==0 || (x+32*(y/16))%64==0 ? -50 : 9*Math.Sin(y*3.14159/2+value*.06);
                if (slot>=7) value += 8*Math.Sin(x*Math.PI/32+y*Math.PI/16+value*.04);
                int shade=(int)Math.Min(255-Math.Max(baseColor.R,Math.Max(baseColor.G,baseColor.B)),
                    Math.Max(-Math.Min(baseColor.R,Math.Min(baseColor.G,baseColor.B)),value));
                pixels[i]=Color.FromArgb(baseColor.R+shade,baseColor.G+shade,baseColor.B+shade).ToArgb();
            }
            using (var bitmap=AssetImages.BitmapFromPixels(size,size,pixels)) return AssetImages.Convert(bitmap,".ozj");
        }

        static byte[] Texture(string path, string ext)
        {
            using (var image=AssetImages.Read(path))
            {
                Check(image.Width<=1024 && image.Height<=1024,
                    UiText.T("S6 贴图尺寸不能超过 1024×1024：","S6 textures cannot exceed 1024×1024: ")+path);
                // Keep a compatible packed resource unchanged. Normalize progressive JPEG,
                // grayscale JPEG and nonstandard TGA layouts before the legacy client sees them.
                if (Path.GetExtension(path).Equals(ext,StringComparison.OrdinalIgnoreCase))
                {
                    byte[] data=Read(path);
                    if (ext==".ozt" && data.Length>=22+image.Width*image.Height*4 && data[4]==0 &&
                        data[5]==0 && data[6]==2 && data[20]==32 && (data[21]&240)==0) return data;
                    if (ext==".ozj" && data.Length>28 && data[24]==255 && data[25]==216)
                    {
                        for (int p=26; p+10<data.Length && data[p]==255; )
                        {
                            if (data[p+1]==192 && data[p+9]==3) return data;
                            if (data[p+1]==218) break;
                            int length=(data[p+2]<<8)|data[p+3];
                            if (length<2) break;
                            p+=2+length;
                        }
                    }
                    if (ext==".ozb") return data;
                }
                return AssetImages.Convert(image,ext);
            }
        }

        internal static void MiniMap(MapDocument map, Bitmap preview)
        {
            string path=Path.Combine(ScratchDirectory(),"mini_map.OZT");
            File.WriteAllBytes(path,AssetImages.Convert(preview,".ozt"));
            map.Assets["World/mini_map.OZT"]=path;
        }

        internal static void ImportTile(MapDocument map, int slot, string sourcePath)
        {
            Check(slot>=0 && slot<Tiles.Length, UiText.T("地表材质槽必须为 0–29。","Tile slot must be in 0–29."));
            string file=Tiles[slot]+".OZJ", path=Path.Combine(ScratchDirectory(),file);
            File.WriteAllBytes(path,Texture(sourcePath,".ozj"));
            map.Assets["World/"+file]=path;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
        [DllImport("TitanModelCodec.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
        static extern int DecodeModel14([In,Out] byte[] bytes, int size);

        static byte[] Body(byte[] raw)
        {
            Check(raw.Length>=42 && raw[0]=='B' && raw[1]=='M' && raw[2]=='D',
                UiText.T("模型文件头无效。","Invalid BMD header."));
            if (raw[3]==0 || raw[3]==10) return raw.Skip(4).ToArray();
            Check((raw[3]==12 || raw[3]==14) && BitConverter.ToInt32(raw,4)==raw.Length-8,
                UiText.T("无法读取此 BMD 版本或长度。","Unsupported BMD version or length."));
            var body=new byte[raw.Length-8];
            Buffer.BlockCopy(raw,8,body,0,body.Length);
            if (raw[3]==12) return Transform(body,false);
            Check(body.Length>=72 && DecodeModel14(body,body.Length)!=0,
                UiText.T("BMD v14 解码失败。","BMD v14 decoding failed."));
            return body.Skip(34).ToArray();
        }

        static byte[] Model12(byte[] body)
        {
            var raw=new byte[8+body.Length];
            raw[0]=(byte)'B'; raw[1]=(byte)'M'; raw[2]=(byte)'D'; raw[3]=12;
            Buffer.BlockCopy(BitConverter.GetBytes(body.Length),0,raw,4,4);
            Buffer.BlockCopy(Transform(body,true),0,raw,8,body.Length);
            return raw;
        }

        static IEnumerable<int> TextureOffsets(byte[] body)
        {
            string error=UiText.T("BMD 网格数据不完整。","Incomplete BMD mesh.");
            Check(body.Length>=38,error);
            int count=BitConverter.ToUInt16(body,32), pos=38;
            for (int i=0; i<count; ++i)
            {
                Check(pos<=body.Length-10,error);
                pos=checked(pos+10+16*BitConverter.ToUInt16(body,pos)+20*BitConverter.ToUInt16(body,pos+2)
                    +8*BitConverter.ToUInt16(body,pos+4)+64*BitConverter.ToUInt16(body,pos+6));
                Check(pos<=body.Length-32,error);
                yield return pos;
                pos+=32;
            }
        }

        static string TextureName(byte[] body, int offset)
        {
            int end=Array.IndexOf(body,(byte)0,offset,32);
            string name=Encoding.GetEncoding(1252).GetString(body,offset,end<0 ? 32 : end-offset);
            Check(SafeName(name),UiText.T("不支持贴图路径：","Unsupported texture path: ")+name);
            string ext=Path.GetExtension(name).ToLowerInvariant();
            Check(ext==".jpg" || ext==".tga" || ext==".bmp",
                UiText.T("模型贴图名应以 .jpg、.tga 或 .bmp 结尾：","Expected a .jpg, .tga or .bmp texture name: ")+name);
            return name;
        }

        static void ValidateModel(MapDocument map, string path)
        {
            var raw=Read(path);
            Check(raw.Length>4 && raw[3]!=14,UiText.T("请先导入 v14 模型以转换至 S6：",
                "Import this v14 model to convert it to S6: ")+path);
            var body=Body(raw);
            foreach (int offset in TextureOffsets(body))
            {
                string name=TextureName(body,offset);
                string packed=Path.ChangeExtension(name,AssetImages.Packed(Path.GetExtension(name)));
                Check(File.Exists(map.ObjectFile(packed)), UiText.T("缺失模型贴图：","Missing model texture: ")+packed);
            }
        }

        static void PrepareTemplateAssets(MapDocument map, string clientRoot)
        {
            string scratch=ScratchDirectory();
            string world=Directory.CreateDirectory(Path.Combine(scratch,"World")).FullName;
            string objects=Directory.CreateDirectory(Path.Combine(scratch,"Object")).FullName;
            foreach (string path in Directory.EnumerateFiles(map.WorldDir))
            {
                string file=Path.GetFileName(path), name=Path.GetFileNameWithoutExtension(path);
                string ext=Path.GetExtension(file).ToLowerInvariant();
                if (!Resource("World",file)) continue;
                if (ext==".ozj" && Tiles.Contains(name,StringComparer.OrdinalIgnoreCase))
                    File.WriteAllBytes(Path.Combine(world,file),Texture(path,ext));
                else if (ext==".ozt" || ext==".ozj" || file.Equals("minimap.bmd",StringComparison.OrdinalIgnoreCase))
                    File.Copy(path,Path.Combine(world,file));
            }

            var types=new HashSet<int>(map.Objects.Select(item=>item.Type));
            Check(types.Count<=160,UiText.T("S6 自定义地图最多使用 160 种摆件。",
                "A custom S6 world can use at most 160 distinct object models."));
            var free=new Queue<int>(Enumerable.Range(0,160).Where(i=>!types.Contains(i)).Reverse());
            var slots=new Dictionary<int,int>();
            foreach (int type in types.OrderBy(t=>t))
            {
                int slot=type<160 ? type : free.Dequeue();
                slots[type]=slot;
                string path=map.ObjectFile(ModelName(type));
                Check(File.Exists(path),UiText.T("模板缺少编号模型。原版专用物件需要先转换为通用模型：",
                    "Missing numbered model. Convert built-in map-specific objects to generic models first: ")+path);
                var raw=Read(path);
                var body=Body(raw);
                foreach (int offset in TextureOffsets(body))
                {
                    string name=TextureName(body,offset);
                    string ext=AssetImages.Packed(Path.GetExtension(name)), packed=Path.ChangeExtension(name,ext);
                    string output=Path.Combine(objects,packed);
                    if (File.Exists(output)) continue;
                    string file=new[] {map.ObjectFile(packed),map.ObjectFile(name),
                        Path.ChangeExtension(map.ObjectFile(name),".png")}.FirstOrDefault(File.Exists);
                    if (file==null && !string.IsNullOrEmpty(clientRoot))
                        file=new[]{"Item","Object2"}.Select(folder=>Path.Combine(clientRoot,"Data",folder,packed))
                            .FirstOrDefault(File.Exists);
                    Check(file!=null,UiText.T("模板缺少模型贴图：","Template model texture is missing: ")+packed);
                    File.WriteAllBytes(output,Texture(file,ext));
                }
                File.WriteAllBytes(Path.Combine(objects,ModelName(slot)),raw[3]==14 || raw[3]==0 ? Model12(body) : raw);
            }
            foreach (var item in map.Objects) item.Type=slots[item.Type];
            map.WorldDir=world;
            map.ObjectDir=objects;
        }

        internal static void ImportModel(MapDocument map, int slot, string bmdPath)
        {
            Check(slot>=0 && slot<160,UiText.T("模型槽必须为 0–159。","Model slot must be in 0–159."));
            string src=Path.GetDirectoryName(Path.GetFullPath(bmdPath)), dest=ScratchDirectory();
            var raw=Read(bmdPath);
            var body=Body(raw);
            bool rewrite=raw[3]==14 || raw[3]==0;
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (int offset in TextureOffsets(body))
            {
                string name=TextureName(body,offset), alias;
                if (!names.TryGetValue(name,out alias))
                {
                    string ext=AssetImages.Packed(Path.GetExtension(name)), packed=Path.ChangeExtension(name,ext);
                    string file=new[]{Path.Combine(src,packed),Path.Combine(src,name),Path.ChangeExtension(Path.Combine(src,name),".png"),
                        map.ObjectFile(packed)}.FirstOrDefault(File.Exists);
                    if (file==null) throw new FileNotFoundException(UiText.T("请在模型目录补齐贴图：",
                        "Place the missing texture next to the model: ")+packed);
                    byte[] bytes=Texture(file,ext);
                    string current=map.ObjectFile(packed);
                    alias=name;
                    // A texture is shared by filename across the whole scene. Never change
                    // another model's appearance when importing a conflicting filename.
                    if ((File.Exists(current) && !Read(current).SequenceEqual(bytes)) || File.Exists(Path.Combine(dest,packed)))
                    {
                        int index=0;
                        do
                        {
                            alias="TT"+slot+"_"+(++index)+Path.GetExtension(name);
                            packed=Path.ChangeExtension(alias,ext);
                        } while (File.Exists(map.ObjectFile(packed)) || File.Exists(Path.Combine(dest,packed)));
                    }
                    names.Add(name,alias);
                    File.WriteAllBytes(Path.Combine(dest,packed),bytes);
                }
                if (alias!=name)
                {
                    Array.Clear(body,offset,32);
                    Encoding.GetEncoding(1252).GetBytes(alias,0,alias.Length,body,offset);
                    rewrite=true;
                }
            }
            string model=Path.Combine(dest,ModelName(slot));
            File.WriteAllBytes(model,rewrite ? Model12(body) : raw);
            AssetModel.Load(model); // validate geometry before publishing the complete asset set
            foreach (string file in Directory.GetFiles(dest)) map.Assets["Object/"+Path.GetFileName(file)]=file;
        }
    }
}
