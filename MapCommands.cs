using System;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace TitanDataStudio
{
    internal static class MapCommands
    {
        internal static MapDocument New(Settings cfg,int id,string chinese,string english)
        {
            if(id<82 || id>127)throw new InvalidOperationException(UiText.T("没有可用的自定义地图编号。","No custom map ID is available."));
            var map=MapStorage.Create(id);
            map.NameChn=chinese;map.NameEng=english;
            MapDeployment.Initialize(cfg,map);
            return map;
        }

        internal static MapDocument Load(Settings cfg,int id)
        {
            var map=MapStorage.Load(cfg.Root("ClientRoot"),id);
            MapDeployment.Load(cfg,map);
            return map;
        }

        // Copy both geometry and gameplay into the next available slots. Keep
        // references to other worlds intact and remap links inside this world.
        internal static MapDocument Clone(Settings cfg,MapDocument original,int id,string chinese,string english)
        {
            var m=original.Snapshot();
            m.Id=id;m.NameChn=chinese;m.NameEng=english;m.SourceHash=null;m.ExportHash=null;m.OpenedHash=null;
            m.Gates.Clear();MapDeployment.Initialize(cfg,m);
            var entry=original.Gates.Single(g=>g.Id==original.EntryGate).Copy();
            entry.Id=m.EntryGate;m.Gates[0]=entry;
            var ids=new System.Collections.Generic.Dictionary<int,int>{{original.EntryGate,entry.Id}};
            var free=MapDeployment.AllocateGates(cfg,m,original.Gates.Count-1);
            foreach(var gate in original.Gates.Where(g=>g.Id!=original.EntryGate))
            {
                var next=gate.Copy();next.Id=free.Dequeue();
                ids.Add(gate.Id,next.Id);m.Gates.Add(next);
            }
            foreach(var g in m.Gates)
                if(g.Target!=0 && ids.TryGetValue(g.Target,out int target))g.Target=target;
            return m;
        }

        internal static void PlaceEntry(MapDocument m)
        {
            var gate=m.Gates.Single(g=>g.Id==m.EntryGate);
            int entry=-1,best=int.MaxValue;
            for(int i=0;i<m.Attr.Length;i++)
            {
                if((m.Attr[i]&14)!=0)continue;
                int dx=(i%256)-128,dy=(i/256)-128,distance=dx*dx+dy*dy;
                if(distance>=best)continue;
                entry=i;best=distance;
            }
            if(entry<0)return;
            gate.X=gate.X2=entry%256;gate.Y=gate.Y2=entry/256;
        }

        internal static void Validate(Settings cfg,MapDocument map)
        {
            MapStorage.Validate(map);
            MapDeployment.Validate(cfg,map);
        }

        internal static void Export(Settings cfg,MapDocument map,string destination)
        {
            // Publish the two trees together only after both compilers finish.
            var target=new DirectoryInfo(destination);
            if(target.Parent==null || target.Exists || File.Exists(target.FullName))
                throw new IOException(UiText.T("请指定尚不存在的导出子目录。","Choose a new export folder."));
            Validate(cfg,map);
            string staging=Path.Combine(target.Parent.FullName,".ttstage-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                MapStorage.Export(map,Path.Combine(staging,"Client"));
                MapDeployment.Export(cfg,map,staging);
                Directory.Move(staging,target.FullName);
            }
            finally
            {
                if(Directory.Exists(staging))Directory.Delete(staging,true);
            }
        }

        internal static string Summary(MapDocument m)
        {
            return string.Format(UiText.T("地图 {0}  ·  {1}    |    物件 {2:N0}    门 {3}    刷点 {4}    高度 {5} 位",
                "World {0}  ·  {1}    |    {2:N0} objects    {3} gates    {4} spawns    {5}-bit height"),
                m.Id,UiText.English?m.NameEng:m.NameChn,m.Objects.Count,m.Gates.Count,m.Spawns.Count,m.Height24?24:8);
        }

        const string Usage=@"TitanDataStudio.exe --map [--config studio.ini] <command>
  list
  new <file.ttworld> <Chinese name> <English name> [id]
  extract <id> <file.ttworld>
  clone <file.ttworld> <new.ttworld> <Chinese name> <English name> [id]
  template <WorldN folder> <file.ttworld> <Chinese name> <English name> [id]
  check <file.ttworld>
  gates <file.ttworld> <number of free gate IDs>
  export <file.ttworld> <new directory>
  unpack <file.ttworld> <new directory>
  apply <file.ttworld> <input directory> <new.ttworld>
  tile|model <file.ttworld> <slot> <image or BMD> <new.ttworld>
unpack/apply: Height.png Light.png Attr.png Tile.png Overlay.png Blend.png Objects.xml
apply reads only files present. Use check before export.";

        internal static int Run(string[] args)
        {
            var utf8=new UTF8Encoding(false);
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),utf8){AutoFlush=true});
            Console.SetError(new StreamWriter(Console.OpenStandardError(),utf8){AutoFlush=true});
            try
            {
                string config=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TitanDataStudio.ini");
                if(args.Length>2 && args[1]=="--config")
                {
                    config=args[2];args=args.Skip(2).ToArray();
                }
                var cfg=new Settings(config); UiText.English=cfg.EnglishInterface;
                if(args.Length<2 || args[1]=="--help"){Console.WriteLine(Usage);return 0;}
                string op=args[1];
                var a=args.Skip(2).ToArray();
                if(op=="list")
                {
                    foreach(var item in MapDeployment.Catalog(cfg).OrderBy(x=>x.Key))Console.WriteLine(item.Key+"\t"+item.Value);
                    return 0;
                }
                MapDocument map;
                string output=null;
                if(op=="new" && (a.Length==3 || a.Length==4))
                {
                    map=New(cfg,a.Length==4?int.Parse(a[3]):MapDeployment.FreeId(cfg),a[1],a[2]); output=a[0];
                }
                else if(op=="extract" && a.Length==2)
                {
                    map=Load(cfg,int.Parse(a[0]));output=a[1];
                }
                else if(op=="template" && (a.Length==4 || a.Length==5))
                {
                    map=New(cfg,a.Length==5?int.Parse(a[4]):MapDeployment.FreeId(cfg),a[2],a[3]);
                    MapStorage.ImportScene(map,a[0],cfg.Root("ClientRoot"));PlaceEntry(map);output=a[1];
                }
                else if(op=="clone" && (a.Length==4 || a.Length==5))
                {
                    map=Clone(cfg,MapStorage.Open(a[0]),a.Length==5?int.Parse(a[4]):MapDeployment.FreeId(cfg),a[2],a[3]);
                    output=a[1];
                }
                else
                {
                    if(a.Length==0)throw new ArgumentException(Usage);
                    map=MapStorage.Open(a[0]);
                    if(op=="gates" && a.Length==2)
                    {
                        int count=int.Parse(a[1]);
                        if(count<1 || count>512)throw new ArgumentException(Usage);
                        foreach(int id in MapDeployment.AllocateGates(cfg,map,count))Console.WriteLine(id);
                        return 0;
                    }
                    if(op=="check" && a.Length==1)Validate(cfg,map);
                    else if(op=="export" && a.Length==2)Export(cfg,map,a[1]);
                    else if(op=="unpack" && a.Length==2)Exchange(map,a[1],true);
                    else if(op=="apply" && a.Length==3){Exchange(map,a[1],false);output=a[2];}
                    else if((op=="tile" || op=="model") && a.Length==4)
                    {
                        if(op=="tile")MapStorage.ImportTile(map,int.Parse(a[1]),a[2]);
                        else MapStorage.ImportModel(map,int.Parse(a[1]),a[2]);
                        output=a[3];
                    }
                    else throw new ArgumentException(Usage);
                }
                if(output!=null)
                {
                    if(File.Exists(output) || Directory.Exists(output+".assets"))throw new IOException("Destination exists: "+output);
                    MapStorage.Save(map,output);
                }
                Console.WriteLine(Summary(map));
                return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
            finally{MapStorage.Cleanup();}
        }

        internal static void Exchange(MapDocument map,string dir,bool write)
        {
            if(write)
            {
                if(Directory.Exists(dir))throw new IOException("Destination exists: "+dir);
                Directory.CreateDirectory(dir);
            }
            else if(!Directory.Exists(dir))throw new DirectoryNotFoundException(dir);
            foreach(MapLayer layer in Enum.GetValues(typeof(MapLayer)))
            {
                string path=Path.Combine(dir,layer+".png");
                if(write){using(var bitmap=MapLayers.Image(map,layer))bitmap.Save(path,ImageFormat.Png);}
                else if(File.Exists(path))MapLayers.Import(map,layer,path);
            }
            string objects=Path.Combine(dir,"Objects.xml");
            var serializer=new XmlSerializer(typeof(MapObject[]));
            if(write)
            {
                using(var stream=File.Open(objects,FileMode.CreateNew))serializer.Serialize(stream,map.Objects.ToArray());
            }
            else if(File.Exists(objects))
            {
                using(var input=XmlReader.Create(objects,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,
                    XmlResolver=null,MaxCharactersInDocument=32*1024*1024}))
                    map.Objects=((MapObject[])serializer.Deserialize(input)).ToList();
                if(map.Objects.Count>65535 || map.Objects.Contains(null))throw new InvalidDataException("Invalid Objects.xml");
            }
        }
    }
}
