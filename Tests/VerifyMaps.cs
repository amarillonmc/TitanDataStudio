using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace TitanDataStudio
{
    internal static class VerifyMaps
    {
        static string temp;
        static int rejected;
        static readonly int[] ReferenceMaps = {91,92,95,96,100,110,112,113,114,116,117,118,119,120,121,122,124,125};

        static void Assert(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
        }

        static void Reject(Action action, string reason)
        {
            try { action(); }
            catch (InvalidDataException) { ++rejected; return; }
            catch (IOException) { ++rejected; return; }
            throw new InvalidOperationException("Accepted invalid input: " + reason);
        }

        static Settings Roots(string client, string server)
        {
            var cfg = new Settings(Path.Combine(temp, "unused.ini"));
            cfg.Set("ClientRoot", client);
            cfg.Set("ServerRoot", server);
            return cfg;
        }

        static Settings Package(string path)
        {
            return Roots(Path.Combine(path,"Client"), Path.Combine(path,"Server"));
        }

        static byte[] Read(Settings cfg, string root, string path)
        {
            return File.ReadAllBytes(Path.Combine(cfg.Root(root + "Root"),path));
        }

        static void RoundTrip(Settings cfg)
        {
            var catalog = MapDeployment.Catalog(cfg);
            int files = 0, objects = 0;
            foreach (int id in ReferenceMaps)
            {
                Assert(catalog.ContainsKey(id), "Missing reference map " + id);
                var map = MapCommands.Load(cfg,id);
                Assert(catalog[id] == map.NameChn, "Name mismatch " + id);
                objects += map.Objects.Count;
                string path = Path.Combine(temp, "World" + id);
                MapCommands.Export(cfg,map,path);
                foreach (string file in Directory.EnumerateFiles(path,"*",SearchOption.AllDirectories))
                {
                    string relative = file.Substring(path.Length + 1);
                    int separator = relative.IndexOf(Path.DirectorySeparatorChar);
                    byte[] source = Read(cfg,relative.Substring(0,separator),relative.Substring(separator+1));
                    Assert(File.ReadAllBytes(file).SequenceEqual(source), id + " changed " + relative);
                    ++files;
                }
                var loaded = MapCommands.Load(Package(path),id);
                Assert(loaded.SourceHash == map.ExportHash && loaded.Objects.Count == map.Objects.Count &&
                    loaded.Height.SequenceEqual(map.Height) && loaded.Overlay.SequenceEqual(map.Overlay), "Round-trip mismatch " + id);
            }
            Console.WriteLine("Byte-identical exports of {0} reference maps, {1} placements, {2} package files.",ReferenceMaps.Length,objects,files);
        }

        static void InvalidEdits(Settings cfg, MapDocument map)
        {
            void Bad(Action<MapDocument> edit, string reason)
            {
                var copy = map.Snapshot();
                edit(copy);
                Reject(() => MapCommands.Validate(cfg,copy),reason);
            }
            Reject(() => MapDeployment.Initialize(cfg,new MapDocument {Id=124}),"registered map ID");
            Reject(() => MapDeployment.Initialize(cfg,new MapDocument {Id=82}),"unregistered but occupied World83");
            Reject(() => MapDeployment.Initialize(cfg,new MapDocument {Id=128}),"out of range map ID");
            Bad(m => m.MoveId=48,"occupied M menu");
            Bad(m => m.EntryGate=m.Gates[1].Id,"respawn on trigger");
            Bad(m => m.Gates[1].Id=464,"occupied gate");
            Bad(m => m.Gates[1].Target=m.Gates[1].Id,"portal loop");
            Bad(m => m.Gates[1].X2=256,"gate bounds");
            Bad(m => m.Gates[1].X=m.Gates[1].Y=m.Gates[1].X2=m.Gates[1].Y2=128,"overlapping trigger");
            Bad(m => m.Attr[128*256+128]=4,"blocked respawn");
            Bad(m => { int p=128*256+128; foreach(int d in new[] {-256,-1,1,256})m.Attr[p+d]=8; },"isolated respawn");
            Bad(m => { m.Gates[0].X2=130; for(int i=0;i<256;i++)m.Attr[i*256+129]=8; },"split respawn");
            Bad(m => { for(int i=0;i<256;i++)m.Attr[140*256+i]=4; },"isolated portal");
            Bad(m => { for(int i=0;i<256;i++)m.Attr[80*256+i]=4; },"isolated hunting area");
            Bad(m => m.Attr[0]=2,"temporary occupancy");
            Bad(m => m.Attr[66*256+66]=1,"unsafe monster area");
            Bad(m => m.Spawns[1].Y2=255,"wrapped spawn endpoint");
            Bad(m => m.Spawns[1].Count=13500,"spawn capacity");
            Bad(m => m.Spawns[0].Type=1024,"unknown NPC");
            Bad(m => m.NameChn=new string('图',16),"oversized title");
            Bad(m => m.NameEng="World%1","format specifier");
            Bad(m => m.Music=@"..\out.mp3","audio path");
            Bad(m => m.Tile[0]=30,"tile overflow");
            Bad(m => m.Objects[0].Type=160,"model overflow");
            Bad(m => m.Objects[0].Scale=0,"zero scale");
        }

        static void NewMap(Settings cfg)
        {
            int id = MapDeployment.FreeId(cfg);
            Assert(id >= 82 && id <= 127 && !MapDeployment.Catalog(cfg).ContainsKey(id),"no free custom ID");
            var map = MapCommands.New(cfg,id,"新世界","Garden " + id);
            Assert(map.EntryGate >= 348 && map.MoveId >= 48, "unexpected allocation");
            var first = MapCommands.Load(cfg,124);
            MapStorage.ImportModel(map,159,first.ObjectFile(MapStorage.ModelName(first.Objects[0].Type)));
            map.Objects.Add(new MapObject { Type=159, X=12125, Y=12650, Z=165, RZ=42, Scale=1.5f });
            map.Level=37; map.Cost=12345;
            map.Height24=true; map.Height[771]=-34;
            map.Tile[300]=6; map.Overlay[300]=2; map.Blend[300]=78;
            map.Light[512]=Color.CadetBlue.ToArgb();
            map.Spawns.Add(new MapSpawn {Kind=0,Type=240,X=129,Y=129,Direction=3});
            map.Spawns.Add(new MapSpawn {Kind=1,Type=2,X=64,Y=64,X2=66,Y2=66,Direction=-1,Count=4,Radius=3});
            int portal=MapDeployment.FreeGate(cfg,map);
            map.Gates.Add(new MapGate {Id=portal,Kind=1,Target=first.EntryGate,X=150,Y=150,X2=152,Y2=152});
            int spare=MapDeployment.FreeGate(cfg,map);
            Assert(spare!=portal && spare!=map.EntryGate && spare>0,"duplicate gate allocation");
            map.Gates.Add(new MapGate {Id=spare,Kind=2,X=192,Y=66,X2=193,Y2=67});
            var destinations=MapDeployment.Destinations(cfg,map);
            Assert(destinations.ContainsKey(17) && destinations.ContainsKey(first.EntryGate) &&
                destinations[spare].Contains(map.NameEng) && !destinations.ContainsKey(portal) &&
                !destinations.ContainsKey(1),"invalid destination picker contents");
            var edge=map.Snapshot();
            edge.Gates[0].X=edge.Gates[0].Y=edge.Gates[0].X2=edge.Gates[0].Y2=255;
            edge.Attr[65535]=edge.Attr[65534]=0;
            Assert(MapDeployment.Destinations(cfg,edge)[map.EntryGate].Contains("(255, 255)"),"last custom cell");
            MapCommands.Validate(cfg,edge);
            map.Music = "Garden"+id+".mp3";
            map.MusicFile = Path.Combine(temp,map.Music);
            File.Copy(Path.Combine(cfg.Root("ClientRoot"),"Data","Music","MuTheme.mp3"),map.MusicFile);
            MapCommands.Validate(cfg,map);
            InvalidEdits(cfg,map);

            string project=Path.Combine(temp,"garden.ttworld");
            MapStorage.Save(map,project);
            var draft=MapStorage.Open(project);
            Assert(draft.Light.SequenceEqual(map.Light) && draft.Height.SequenceEqual(map.Height) &&
                draft.Objects.Single().RZ==42 && File.Exists(draft.MusicFile),"project resource or layer lost");
            string layers=Path.Combine(temp,"layers");
            MapCommands.Exchange(draft,layers,true);
            draft.Height[771]=0; draft.Objects.Clear(); draft.Blend[300]=0; draft.Light[512]=0;
            MapCommands.Exchange(draft,layers,false);
            Assert(draft.Height[771]==-34 && draft.Blend[300]==78 && draft.Light[512]==map.Light[512] &&
                draft.Objects.Single().Scale==1.5f,"layer exchange mismatch");

            string package=Path.Combine(temp,"Garden");
            MapCommands.Export(cfg,draft,package);
            Reject(() => MapCommands.Export(cfg,draft,package),"replace nonempty package");
            var installed=Package(package);
            var restored=MapCommands.Load(installed,id);
            Assert(restored.SourceHash==draft.ExportHash && restored.NameChn=="新世界" && restored.NameEng==map.NameEng,
                "reloaded project settings");
            Assert(restored.Height24 && restored.Height[771]==-34 && restored.Tile[300]==6 && restored.Blend[300]==78 &&
                restored.Gates.Count==3 && restored.Spawns[1].X2==66 && restored.Spawns[1].Y2==66, "reloaded project cells");
            Assert(MapDeployment.Catalog(installed).Count==MapDeployment.Catalog(cfg).Count+1,"registration lost");
            byte[] gate=Read(installed,"Client",@"Data\gate.bmd"), original=Read(cfg,"Client",@"Data\gate.bmd");
            for (int i=0;i<512;++i)
            {
                if(map.Gates.All(g=>g.Id!=i))
                    Assert(original.Skip(i*14).Take(14).SequenceEqual(gate.Skip(i*14).Take(14)),"altered foreign gate "+i);
                Bmd104.Xor(gate,i*14,14);
            }
            Assert(gate[portal*14]==1 && gate[portal*14+1]==id && BitConverter.ToUInt16(gate,portal*14+6)==first.EntryGate,
                "client gate flags, world or 16-bit target");
            foreach (var lang in new[] {"Chn","Eng"})
            {
                string menu=Catalog.ClientPath(installed.Root("ClientRoot"),lang,"MoveReq");
                var row=MainTables.Load("MoveReq",menu,cfg.CodePage(lang)).Rows[map.MoveId];
                Assert(row["Name"]==(lang=="Chn"?map.NameChn:map.NameEng) && row["Money"]=="12345" &&
                    row["ReqLevel"]=="37" && row["Gate"]==map.EntryGate.ToString(),"menu "+lang);
                using(var title=AssetImages.Read(Path.Combine(Path.GetDirectoryName(menu),"ImgsMapName","MapName_"+id+".ozt")))
                    Assert(title.Width==166 && title.Height==90 && AssetImages.Pixels(title).Any(c=>c<0),"empty title "+lang);
            }
            foreach(string path in new[]{@"Data\Gate_Settings\Gate.txt",@"Data\Gate_Settings\MoveLevel.txt",
                @"Data\Monsters\MonsterSetBase.txt",@"Data\lang\kor\MoveReq(kor).txt"})
            {
                byte[] before=Read(cfg,"Server",path), after=Read(installed,"Server",path);
                Assert(after.Take(before.Length).SequenceEqual(before),"lost prior server rows: "+path);
            }
            string monster=@"Data\Monsters\Monster.txt";
            File.Copy(Path.Combine(cfg.Root("ServerRoot"),monster),Path.Combine(installed.Root("ServerRoot"),monster));
            string terrain=@"Data\Terrains\Terrain125.att";
            File.Copy(Path.Combine(cfg.Root("ServerRoot"),terrain),Path.Combine(installed.Root("ServerRoot"),terrain));
            string gateFile=Path.Combine(installed.Root("ClientRoot"),@"Data\gate.bmd");
            var originalGates=File.ReadAllBytes(gateFile);
            var altered=(byte[])originalGates.Clone();
            altered[first.EntryGate*14+2]^=1;
            File.WriteAllBytes(gateFile,altered);
            Assert(!MapDeployment.Destinations(installed,draft).ContainsKey(first.EntryGate),"mismatched gate offered by picker");
            Reject(()=>MapDeployment.Validate(installed,draft),"inconsistent remote gate");
            File.WriteAllBytes(gateFile,originalGates);
            Assert(MapDeployment.FreeId(installed)!=id,"reused a registered map");
            // Reopen the original, unmodified project after applying CLI output.
            draft=MapStorage.Open(project);
            draft.NameChn="新地图"; draft.Gates.RemoveAt(2); draft.Spawns.RemoveAt(1);
            string revision=Path.Combine(temp,"Garden-revision");
            MapCommands.Export(installed,draft,revision);
            var edited=Package(revision);
            var latest=MapCommands.Load(edited,id);
            Assert(latest.Spawns.Count==1 && latest.Gates.Count==2 && latest.NameChn=="新地图","update after deployment");
            Assert(MapDeployment.FreeGate(edited,latest)==spare,"deleted gate slot was not reclaimed");
            Reject(() => MapDeployment.Validate(edited,restored),"stale draft");
            Console.WriteLine("New world {0}, menu {1}, gates {2}/{3}/{4}. Project, layers, paired deployment, revision and slot reuse passed.",
                id,map.MoveId,map.EntryGate,portal,spare);
        }

        static void Relocate(Settings cfg)
        {
            var map=MapCommands.Load(cfg,124);
            var entry=map.Gates.Single(g=>g.Id==map.EntryGate);
            // Choose a reachable square in the original town, away from the bot's
            // former centre. Some isolated scenery pixels are also marked safe.
            int cell=Enumerable.Range(0,65536).First(i => map.Attr[i]==1 && i%256==entry.X &&
                i/256>=entry.Y && i/256<=entry.Y2 && (map.Attr[i+1]&14)==0);
            entry.X=entry.X2=cell%256; entry.Y=entry.Y2=cell/256;
            var path=Path.Combine(temp,"entry");
            MapCommands.Export(cfg,map,path);
            var copy=Package(path);
            var warps=new MapConfigText(Path.Combine(copy.Root("ServerRoot"),@"SCFData\SCFBots\SCF_BotWarper.txt"),cfg.CodePage("Server"));
            var row=warps.Rows(4,true,3).Single(r=>r[1]==124);
            Assert(row[2]==entry.X && row[3]==entry.Y,"warp destination did not follow moved respawn");
            var loaded=MapCommands.Load(copy,124);
            Assert(loaded.SourceHash==map.ExportHash,"changed gate mismatch");
            Console.WriteLine("Existing world respawn, menu and BotWarper relocation passed.");
        }

        static void Editing(Settings cfg)
        {
            var m=MapCommands.Load(cfg,114);
            int free=MapDeployment.FreeId(cfg);
            var clone=MapCommands.Clone(cfg,m,free,"测试复制","CloneTest");
            Assert(clone.Gates.Count==m.Gates.Count && clone.Spawns.Count==m.Spawns.Count &&
                clone.Gates.All(g=>m.Gates.All(h=>h.Id!=g.Id)),"cloned gate or actor count");
            foreach(var g in m.Gates.Where(g=>g.Kind==1))
            {
                var placed=clone.Gates.Single(h=>h.X==g.X && h.Y==g.Y && h.Kind==1);
                var target=m.Gates.SingleOrDefault(h=>h.Id==g.Target);
                Assert(target==null?placed.Target==g.Target:clone.Gates.Any(h=>h.Id==placed.Target &&
                    h.X==target.X && h.Y==target.Y),"lost link in clone");
            }
            MapCommands.Validate(cfg,clone);
            int slot=m.Objects[0].Type;
            var plain=MapCommands.New(cfg,free,"测试绘制","BrushTest");
            var copy=plain.Snapshot();
            var box=new Rectangle(112,114,42,38);
            foreach(var map in new[]{plain,copy})
            {
                int count=MapScatter.Apply(map,slot,box,25,100,225,80,115,10,250,985);
                Assert(count>0 && count<=100,"empty scatter");
                foreach(var obj in map.Objects)
                {
                    int x=(int)(obj.X/100),y=(int)(obj.Y/100);
                    Assert(box.Contains(x,y) && map.Attr[x+y*256]==0 && obj.Z==165,"scatter boundary");
                    Assert(map.Objects.Where(o=>o!=obj).All(o=>Math.Pow(o.X-obj.X,2)+Math.Pow(o.Y-obj.Y,2)>=225*225),"scatter spacing");
                }
            }
            Assert(plain.Objects.Select(o=>o.X).SequenceEqual(copy.Objects.Select(o=>o.X)),"scatter seed");
            MapStorage.ImportScene(copy,m.WorldDir,cfg.Root("ClientRoot"));
            MapCommands.PlaceEntry(copy);
            Assert(copy.Id==free && copy.Objects.Count==m.Objects.Count,"template did not transfer to a new ID");
            MapStorage.Validate(copy);
            Console.WriteLine("Template, isolated gate remapping, seeded terrain scattering and exclusion zones passed.");
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                temp=args[2];
                UiText.English=true;
                var cfg=Roots(args[0],args[1]);
                RoundTrip(cfg);
                NewMap(cfg);
                Editing(cfg);
                Relocate(cfg);
                Console.WriteLine("Rejected {0} invalid edits, conflicts and overwrites.",rejected);
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { MapStorage.Cleanup(); }
        }
    }
}
