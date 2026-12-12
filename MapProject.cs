using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;

namespace TitanDataStudio
{
    // XML holds editable settings and relative resource names only. The companion
    // folder carries the world in its runtime format, plus a lossless light layer.
    [XmlRoot("TitanWorld")]
    public sealed class MapProject
    {
        [XmlAttribute] public int Version;
        [XmlAttribute] public int SceneNumber;
        public MapDocument Map;
        [XmlArrayItem("File")] public string[] Resources;
    }

    internal static partial class MapStorage
    {
        static readonly XmlSerializer Projects = new XmlSerializer(typeof(MapProject));

        static bool Resource(string group, string file)
        {
            if (!SafeName(file)) return false;
            string ext=Path.GetExtension(file).ToLowerInvariant();
            if (group=="Music") return ext==".mp3" || ext==".ogg";
            if (group!="World" && group!="Object") return false;
            if (group=="World" && (file.Equals("TerrainHeight.OZB",StringComparison.OrdinalIgnoreCase) ||
                file.Equals("TerrainLight.OZJ",StringComparison.OrdinalIgnoreCase))) return false;
            return ext==".ozj" || ext==".ozt" || ext==".ozb" || ext==".bmd" ||
                   ext==".bmp" || ext==".jpg" || ext==".tga";
        }

        static Dictionary<string,string> ResourcePaths(MapDocument map)
        {
            int n=map.Id+1;
            var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (string group in new[] {"World","Object"})
            {
                string dir=group=="World" ? map.WorldDir : map.ObjectDir;
                if (!Directory.Exists(dir)) continue;
                foreach (string path in Directory.EnumerateFiles(dir))
                {
                    string name=Path.GetFileName(path);
                    if (Resource(group,name)) files[group+n+"/"+name]=path;
                }
            }
            foreach (var pair in map.Assets)
            {
                string[] parts=pair.Key.Split('/');
                Check(parts.Length==2 && (parts[0]=="World" || parts[0]=="Object") && Resource(parts[0],parts[1]),
                    UiText.T("无效的工程资源名：","Invalid project asset name: ")+pair.Key);
                files[parts[0]+n+"/"+parts[1]]=pair.Value;
            }
            if (File.Exists(map.MusicFile) && Resource("Music",map.Music) &&
                Path.GetFileName(map.MusicFile).Equals(map.Music,StringComparison.OrdinalIgnoreCase))
                files["Music/"+map.Music]=map.MusicFile;
            return files;
        }

        static IEnumerable<string> ScenePaths(int n)
        {
            string world="World"+n+"/", prefix=world+"EncTerrain"+n;
            return new[] {prefix+".att",prefix+".map",prefix+".obj",world+"TerrainHeight.OZB",
                world+"TerrainLight.OZJ","Light.png"};
        }

        static MapProject Metadata(string path)
        {
            var settings = new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null,
                MaxCharactersInDocument=16*1024*1024 };
            MapProject project;
            using (var stream=File.OpenRead(path))
            using (var reader=XmlReader.Create(stream,settings)) project=(MapProject)Projects.Deserialize(reader);
            string error=UiText.T("地图工程格式或版本无效：","Invalid map project format or version: ")+path;
            Check(project!=null && project.Version==1 && project.Map!=null && project.SceneNumber>=1 &&
                project.SceneNumber<=128 && project.Resources!=null &&
                project.Map.Gates!=null && !project.Map.Gates.Contains(null) &&
                project.Map.Spawns!=null && !project.Map.Spawns.Contains(null),error);
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in project.Resources)
            {
                string[] parts=(name ?? "").Split('/');
                Check(parts.Length==2 && seen.Add(name),error);
                string group=parts[0]=="World"+project.SceneNumber ? "World" :
                    parts[0]=="Object"+project.SceneNumber ? "Object" : parts[0]=="Music" ? "Music" : "";
                Check(Resource(group,parts[1]),error);
            }
            return project;
        }

        static string LocalPath(string root, string relative)
        {
            string path=root;
            foreach (string part in relative.Split('/'))
            {
                if (Directory.Exists(path)) NoRedirect(path);
                path=Path.Combine(path,part);
            }
            if (File.Exists(path)) NoRedirect(path);
            return path;
        }

        static void NoRedirect(string path)
        {
            Check((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,
                UiText.T("工程不能包含重定向路径：","Redirected project path: ")+path);
        }

        internal static MapDocument Open(string projectFile)
        {
            projectFile=Path.GetFullPath(projectFile);
            var project=Metadata(projectFile);
            var map=project.Map;
            // Detach the snapshot so saving over this project never changes older undo entries.
            string root=projectFile+".assets", temp=ScratchDirectory();
            foreach (var name in ScenePaths(project.SceneNumber).Concat(project.Resources))
            {
                string source=LocalPath(root,name), dest=Path.Combine(temp,name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(source,dest);
            }
            LoadScene(map,temp,project.SceneNumber);
            using (var image=AssetImages.Read(Path.Combine(temp,"Light.png")))
            {
                Check(image.Width==256 && image.Height==256,
                    UiText.T("工程光照图必须为 256×256。","The project light image must be 256×256."));
                map.Light=AssetImages.Pixels(image);
            }
            if (Resource("Music",map.Music))
            {
                string music=Path.Combine(temp,"Music",map.Music);
                if (File.Exists(music)) map.MusicFile=music;
            }
            ValidateLayout(map);
            // CLI export leaves the source project untouched. If this exact saved
            // project was deployed, later edits may use that revision as their base.
            map.OpenedHash=MapDeployment.Fingerprint(map);
            return map;
        }

        internal static void Save(MapDocument map, string projectFile)
        {
            // Drafts can be saved before every resource or portal has been supplied.
            ValidateLayout(map);
            projectFile=Path.GetFullPath(projectFile);
            string root=projectFile+".assets";
            var owned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(projectFile))
            {
                NoRedirect(projectFile);
                var previous=Metadata(projectFile);
                owned.UnionWith(previous.Resources);
                owned.UnionWith(ScenePaths(previous.SceneNumber));
            }
            var resources=ResourcePaths(map);
            var project=new MapProject { Version=1, SceneNumber=map.Id+1, Map=map,
                Resources=resources.Keys.OrderBy(s=>s,StringComparer.OrdinalIgnoreCase).ToArray() };
            var scene=Scene(map);
            using (var light=AssetImages.BitmapFromPixels(256,256,map.Light)) scene["Light.png"]=AssetImages.Convert(light,".png");
            var changes=new List<AssetInstall.Change>();
            foreach (var name in project.Resources.Concat(scene.Keys))
            {
                string path=LocalPath(root,name);
                byte[] data;
                if (!scene.TryGetValue(name,out data)) data=Read(resources[name]);
                if (File.Exists(path) && !owned.Contains(name))
                {
                    Check(Read(path).SequenceEqual(data),UiText.T("工程目录中已有无关的同名文件：",
                        "A different file already exists in the project folder: ")+path);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                AssetInstall.Add(changes,path,data);
            }
            using (var stream=new MemoryStream())
            {
                Projects.Serialize(stream,project);
                AssetInstall.Add(changes,projectFile,stream.ToArray());
            }
            // Stage on the destination volume, then replace XML last. AssetInstall keeps
            // backups of replaced files and rolls back earlier writes if a replace fails.
            AssetInstall.Write(changes);
        }

        internal static void Export(MapDocument map, string clientRoot)
        {
            Validate(map);
            string data=Path.Combine(Path.GetFullPath(clientRoot),"Data");
            var resources=ResourcePaths(map);
            var scene=Scene(map);
            foreach (string name in scene.Keys.Concat(resources.Keys))
            {
                string path=LocalPath(data,name);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                byte[] bytes;
                if (scene.TryGetValue(name,out bytes))
                {
                    using (var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        stream.Write(bytes,0,bytes.Length);
                }
                else File.Copy(resources[name],path);
            }
        }
    }
}
