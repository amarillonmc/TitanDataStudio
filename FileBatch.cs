using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;

namespace TitanDataStudio
{
    // Every replace is on the destination volume. A durable manifest covers the gap
    // between replacements when client and server live on different volumes.
    internal static class FileBatch
    {
        internal static string History=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TitanDataStudio","History");
        sealed class Entry
        {
            public string Path, Before, After, Temp, Backup;
        }
        static string Hash(byte[] data)
        {
            using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(data)).Replace("-","");
        }
        static void Durable(string path,byte[] bytes)
        {
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(bytes,0,bytes.Length);f.Flush(true);}
        }
        static void Locked(Action work)
        {
            using(var m=new Mutex(false,@"Local\TitanDataStudio-Save"))
            {
                bool acquired=false;
                try
                {
                    try {acquired=m.WaitOne(5000);} catch(AbandonedMutexException){acquired=true;}
                    if(!acquired) throw new IOException(UiText.Get("另一个编辑器正在保存，请稍后重试。"));
                    work();
                }
                finally {if(acquired)m.ReleaseMutex();}
            }
        }
        internal static void Recover() {Locked(RecoverAll);}
        static void RecoverAll()
        {
            if(!Directory.Exists(History)) return;
            foreach(string manifest in Directory.GetFiles(History,"pending.xml",SearchOption.AllDirectories))
            {
                var xml=new XmlDocument {XmlResolver=null};xml.Load(manifest);
                var entries=new List<Entry>();
                foreach(XmlElement e in xml.DocumentElement.ChildNodes)
                    entries.Add(new Entry{Path=e.GetAttribute("path"),Before=e.GetAttribute("before"),
                        After=e.GetAttribute("after"),Temp=e.GetAttribute("temp"),Backup=e.GetAttribute("backup")});
                Rollback(manifest,entries);
            }
        }
        static void Rollback(string manifest,List<Entry> entries)
        {
            foreach(var e in Enumerable.Reverse(entries))
            {
                if(File.Exists(e.Backup))
                {
                    string current=Hash(File.ReadAllBytes(e.Path));
                    if(current==e.After) File.Replace(e.Backup,e.Path,null);
                    else if(current==e.Before && Hash(File.ReadAllBytes(e.Backup))==e.Before) File.Delete(e.Backup);
                    else throw new IOException(UiText.Get("恢复期间发现外部更改，请核对 ")+e.Path+UiText.Get(" 与备份 ")+e.Backup+UiText.Get("。记录：")+manifest);
                }
                if(File.Exists(e.Temp)) File.Delete(e.Temp);
            }
            File.Move(manifest,Path.Combine(Path.GetDirectoryName(manifest),"rolled-back.xml"));
        }
        internal static void Save(IList<TableDoc> docs)
        {
            Locked(()=>{
                RecoverAll();
                var changes=new Dictionary<TableDoc,byte[]>();
                foreach(var d in docs)
                {
                    if(!File.ReadAllBytes(d.Path).SequenceEqual(d.Original)) throw new IOException(UiText.Get("文件已由其他程序修改，请重新载入：")+d.Path);
                    var next=d.Encode();if(!next.SequenceEqual(d.Original)) changes.Add(d,next);
                }
                if(changes.Count==0)return;
                string token=Guid.NewGuid().ToString("N");
                string folder=Path.Combine(History,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+token);
                Directory.CreateDirectory(folder);
                var entries=new List<Entry>();
                string manifest=Path.Combine(folder,"pending.xml");
                try
                {
                    var xml=new XmlDocument();var root=xml.CreateElement("batch");xml.AppendChild(root);
                    foreach(var change in changes)
                    {
                        var d=change.Key;
                        var e=new Entry{Path=Path.GetFullPath(d.Path),Before=Hash(d.Original),After=Hash(change.Value),
                            Temp=d.Path+"."+token+".tmp",Backup=d.Path+"."+token+".bak"};
                        entries.Add(e);
                        Durable(e.Temp,change.Value);
                        string copy=entries.Count.ToString("D3")+"-"+Path.GetFileName(e.Path);
                        Durable(Path.Combine(folder,copy),d.Original);
                        var node=xml.CreateElement("file"); root.AppendChild(node);
                        node.SetAttribute("path",e.Path);node.SetAttribute("before",e.Before);node.SetAttribute("after",e.After);
                        node.SetAttribute("temp",e.Temp);node.SetAttribute("backup",e.Backup);node.SetAttribute("original",copy);
                    }
                    Durable(manifest+".new",new UTF8Encoding(false).GetBytes(xml.OuterXml));File.Move(manifest+".new",manifest);
                    foreach(var e in entries)
                    {
                        File.Replace(e.Temp,e.Path,e.Backup);
                        if(Hash(File.ReadAllBytes(e.Backup))!=e.Before) throw new IOException(UiText.Get("保存时文件发生变化：")+e.Path);
                    }
                    File.Move(manifest,Path.Combine(folder,"saved.xml"));
                }
                catch
                {
                    if(File.Exists(manifest)) Rollback(manifest,entries);
                    else foreach(var e in entries) if(File.Exists(e.Temp)) File.Delete(e.Temp);
                    throw;
                }
                foreach(var e in entries)
                {
                    try {File.Delete(e.Backup);} catch(IOException){} catch(UnauthorizedAccessException){}
                }
            });
        }
    }
}
