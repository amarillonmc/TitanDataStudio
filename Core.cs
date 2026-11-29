using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TitanDataStudio
{
    public sealed class Field
    {
        public string Key;
        string sourceLabel;
        public string Label { get { return UiText.SchemaLabel(sourceLabel); } set { sourceLabel=value; } }
        public bool IsText;
        public Field(string key, string label, bool isText = false) { Key = key; Label = label; IsText = isText; }
    }

    public abstract class TableDoc
    {
        public string Kind, Path;
        public Encoding Encoding;
        public byte[] Original;
        public List<Field> Fields = new List<Field>();
        public SortedDictionary<int, Dictionary<string, string>> Rows = new SortedDictionary<int, Dictionary<string, string>>();
        public virtual void ValidateRow(int id,Dictionary<string,string> row) { }
        public abstract byte[] Encode();
        public abstract Dictionary<string, string> NewRow(int id);
    }

    internal static class Catalog
    {
        internal static readonly Dictionary<string,string> Names = new Dictionary<string,string>
        {
            {"Item","物品属性"}, {"ItemSetType","物品套装归属"}, {"ItemSetOption","套装方案"},
            {"ItemAddOption","物品附加效果"}, {"MoveReq","移动指令"}, {"Skill","技能"}, {"Quest","旧任务"},
            {"ItemTooltip","物品提示模板"}, {"ItemLevelTooltip","等级提示模板"},
            {"ItemTooltipText","提示文案字典"}, {"Text","全局文本"}, {"QuestWords","任务对白"},
            {"BuffEffect","状态效果说明"}, {"HelpData","帮助文本"}, {"Slide","滚动提示"}, {"PentagramJewelOptionValue","元素宝石说明"}, {"SocketItem","镶嵌选项译名"}, {"JewelOfHarmonyOption","和谐选项译名"}, {"JewelOfHarmonySmelt","精炼物品译名"}, {"Dialog","NPC 对话"}, {"NpcName","NPC 名称"}, {"MasterSkillTooltip","大师技能提示"}
        };
        internal static readonly HashSet<string> Paired = new HashSet<string>(
            new[]{"Item","ItemSetType","ItemSetOption","ItemAddOption","MoveReq","Skill","Quest"});
        internal static bool ItemId(string kind) { return kind=="Item" || kind=="ItemTooltip" || kind=="ItemSetType" || kind=="ItemAddOption"; }
        internal static string IdText(string kind,int id)
        {
            return ItemId(kind) ? (id/512)+"/"+(id%512)+"  ["+id+"]" : id.ToString();
        }
        internal static string ClientPath(string root, string lang, string kind)
        {
            string dir = System.IO.Path.Combine(root,"Data","Local");
            if (kind=="ItemSetType" || kind=="ItemAddOption") return System.IO.Path.Combine(dir,kind+".bmd");
            return System.IO.Path.Combine(dir,lang,kind+"_"+lang+".bmd");
        }
        internal static bool TranslationOnly(string kind)
        {
            return kind=="PentagramJewelOptionValue" || kind=="SocketItem" || kind=="JewelOfHarmonyOption" || kind=="JewelOfHarmonySmelt";
        }
        internal static TableDoc Load(string kind,string path,Encoding enc)
        {
            if (kind=="ItemAddOption") return new AddOptionClient(path,enc);
            if (TranslationOnly(kind) && kind!="PentagramJewelOptionValue") return new ResourceNames(kind,path,enc);
            return Paired.Contains(kind) ? MainTables.Load(kind,path,enc) : LocalText.Load(kind,path,enc);
        }
        internal static string Title(Dictionary<string,string> row)
        {
            if (row==null) return "";
            foreach (var key in new[]{"Name","Text","Description","Command","Message0","SetA","Gate"})
                if (row.ContainsKey(key) && !string.IsNullOrWhiteSpace(row[key])) return row[key];
            return "";
        }
    }

    internal sealed class Settings
    {
        internal readonly string FilePath;
        readonly Dictionary<string,string> values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal Settings(string path)
        {
            FilePath=Path.GetFullPath(path);
            if (File.Exists(FilePath)) foreach(var line in File.ReadAllLines(FilePath,Encoding.UTF8))
            {
                var s=line.Trim(); if(s.StartsWith("#") || s.StartsWith(";")) continue;
                int eq=s.IndexOf('='); if(eq>0) values[s.Substring(0,eq).Trim()]=s.Substring(eq+1).Trim();
            }
        }
        internal string Get(string key,string fallback="") { string v; return values.TryGetValue(key,out v)?v:fallback; }
        internal void Set(string key,string value) { values[key]=value; }
        internal bool EnglishInterface {
            get {
                string ui=Get("UILanguage","zh-CN");
                return ui.Equals("en",StringComparison.OrdinalIgnoreCase)||ui.StartsWith("en-",StringComparison.OrdinalIgnoreCase)||
                    ui.Equals("English",StringComparison.OrdinalIgnoreCase);
            }
        }
        internal void SaveInterfaceLanguage(bool english)
        {
            string value=english?"en-US":"zh-CN";
            byte[] before=File.Exists(FilePath)?File.ReadAllBytes(FilePath):new byte[0];
            bool bom=before.Length>=3 && before[0]==239 && before[1]==187 && before[2]==191;
            string original=Encoding.UTF8.GetString(before,bom?3:0,before.Length-(bom?3:0));
            var pattern=new System.Text.RegularExpressions.Regex(@"^[ \t]*UILanguage[ \t]*=[^\r\n]*",
                System.Text.RegularExpressions.RegexOptions.Multiline|System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string eol=original.Contains("\r\n")?"\r\n":original.Contains("\n")?"\n":Environment.NewLine;
            string entry="UILanguage="+value;
            string updated=pattern.IsMatch(original)?pattern.Replace(original,entry):
                original+((original.Length>0&&!original.EndsWith("\n"))?eol:"")+entry+eol;
            string tmp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(tmp,updated,new UTF8Encoding(bom));
                if(File.Exists(FilePath))File.Replace(tmp,FilePath,null);else File.Move(tmp,FilePath);
                Set("UILanguage",value);
            } finally {if(File.Exists(tmp))File.Delete(tmp);}
        }
        internal string Root(string key)
        {
            var value=Get(key);
            return value.Length==0 ? "" : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(FilePath),Environment.ExpandEnvironmentVariables(value)));
        }
        internal Encoding CodePage(string lang)
        {
            int cp=int.Parse(Get("CodePage."+lang,(lang.Equals("Chn",StringComparison.OrdinalIgnoreCase)||lang.Equals("Server",StringComparison.OrdinalIgnoreCase))?"936":
                lang.Equals("Kor",StringComparison.OrdinalIgnoreCase)?"949":lang.Equals("Jpn",StringComparison.OrdinalIgnoreCase)?"932":"1252"));
            return Encoding.GetEncoding(cp,EncoderFallback.ExceptionFallback,DecoderFallback.ReplacementFallback);
        }
        internal string[] Languages()
        {
            var dir=Path.Combine(Root("ClientRoot"),"Data","Local");
            if(!Directory.Exists(dir)) return new string[0];
            return Directory.GetDirectories(dir).Select(Path.GetFileName)
                .Where(l=>File.Exists(Catalog.ClientPath(Root("ClientRoot"),l,"Item"))).OrderBy(l=>l).ToArray();
        }
        internal void Save()
        {
            var content=string.Join(Environment.NewLine,values.Select(p=>p.Key+"="+p.Value))+Environment.NewLine;
            var tmp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(tmp,content,new UTF8Encoding(true));
            if(File.Exists(FilePath)) File.Replace(tmp,FilePath,null); else File.Move(tmp,FilePath);
        }
    }
}
