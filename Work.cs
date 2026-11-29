using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    internal sealed class Work
    {
        internal readonly Settings Settings;
        readonly Dictionary<string,TableDoc> open=new Dictionary<string,TableDoc>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<TableDoc,Dictionary<int,string>> originalGates=new Dictionary<TableDoc,Dictionary<int,string>>();
        readonly HashSet<TableDoc> dirty=new HashSet<TableDoc>();
        internal bool Dirty { get { return dirty.Count!=0; } }
        internal int FileCount { get { return dirty.Count; } }
        internal Work(Settings settings) {Settings=settings;}

        internal TableDoc Get(string kind,string lang,bool server=false)
        {
            if(server && !Catalog.Paired.Contains(kind)) return null;
            string path=server?ServerTables.Resolve(kind,Settings.Root("ServerRoot")):
                Catalog.ClientPath(Settings.Root("ClientRoot"),lang,kind);
            if(string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FileNotFoundException(
                (server?UiText.Get("找不到服务端配置文件。"):UiText.Get("找不到客户端文件。"))+" "+path,path);
            TableDoc doc;
            if(open.TryGetValue(path,out doc)) return doc;
            doc=server?ServerTables.Load(kind,path,Settings.CodePage("Server")):Catalog.Load(kind,path,Settings.CodePage(lang));
            open.Add(path,doc);
            if(kind=="MoveReq") originalGates[doc]=doc.Rows.ToDictionary(p=>p.Key,p=>p.Value["Gate"]);
            return doc;
        }

        // A translated menu can use another row number for the same gate.
        internal int? Match(TableDoc a,int id,TableDoc b)
        {
            if(b==null || !a.Rows.ContainsKey(id)) return null;
            if(a.Kind!="MoveReq") return b.Rows.ContainsKey(id)?(int?)id:null;
            string gate;
            if(!originalGates[a].TryGetValue(id,out gate)) gate=a.Rows[id]["Gate"];
            string other;
            if(b.Rows.ContainsKey(id) && (originalGates[b].TryGetValue(id,out other)?other:b.Rows[id]["Gate"])==gate) return id;
            var matches=b.Rows.Keys.Where(k=>(originalGates[b].TryGetValue(k,out other)?other:b.Rows[k]["Gate"])==gate).Take(2).ToArray();
            if(matches.Length!=1)return null;
            bool unique=a.Rows.Keys.Count(k=>(originalGates[a].TryGetValue(k,out other)?other:a.Rows[k]["Gate"])==gate)==1;
            return unique?(int?)matches[0]:null;
        }

        internal bool SameNumberConflict(TableDoc a,TableDoc b,int id)
        {
            return a!=null && b!=null && a.Kind=="MoveReq" && b.Kind=="MoveReq" &&
                a.Rows.ContainsKey(id) && b.Rows.ContainsKey(id) && !Match(a,id,b).HasValue && !Match(b,id,a).HasValue;
        }
        internal SyncReport ConfirmMovePair(TableDoc source,TableDoc target,int id,bool texts)
        {
            if(!SameNumberConflict(source,target,id))throw new InvalidOperationException(UiText.Get("该移动编号的配对状态已改变。"));
            var gates=originalGates[target];
            string previous,canonical;
            bool hadGate=gates.TryGetValue(id,out previous);
            if(!originalGates[source].TryGetValue(id,out canonical))canonical=source.Rows[id]["Gate"];
            gates[id]=canonical;
            try
            {
                var report=Sync(source,new[]{target},new[]{id},texts,source);
                if(report.Skipped!=0)
                {
                    if(hadGate)gates[id]=previous;else gates.Remove(id);
                }
                return report;
            }
            catch
            {
                if(hadGate)gates[id]=previous;else gates.Remove(id);
                throw;
            }
        }
        internal void Edit(TableDoc src,int id,string key,string value,TableDoc dest,bool mirrorText)
        {
            var row=src.Rows[id];
            if(row[key]==value) return;
            int? match=Match(src,id,dest);
            var field=src.Fields.First(f=>f.Key==key);
            var changed=new Dictionary<string,string>(row){[key]=value};
            src.ValidateRow(id,changed);
            if(dest!=null && dest.Fields.Any(f=>f.Key==key) && (!field.IsText || mirrorText))
            {
                if(!match.HasValue)
                {
                    if(dest.Rows.ContainsKey(id))throw new InvalidDataException(UiText.Get("该编号已被另一个目的地占用，请先核对 Gate。"));
                    var newRow=dest.NewRow(id);
                    if(newRow.ContainsKey(key))
                    {
                        foreach(var f in src.Fields)
                        {
                            if(!newRow.ContainsKey(f.Key) || !row.ContainsKey(f.Key) || !EnabledField(row,f.Key))continue;
                            if(!f.IsText || mirrorText)newRow[f.Key]=row[f.Key];
                            else if(newRow[f.Key]=="")newRow[f.Key]="#"+id;
                        }
                        newRow[key]=value;dest.ValidateRow(id,newRow);dest.Rows.Add(id,newRow);dirty.Add(dest);
                    }
                }
                else if(dest.Rows[match.Value].ContainsKey(key))
                {
                    var destRow=new Dictionary<string,string>(dest.Rows[match.Value]){[key]=value};
                    dest.ValidateRow(match.Value,destRow);dest.Rows[match.Value][key]=value;dirty.Add(dest);
                }
            }
            row[key]=value;dirty.Add(src);
            // All paired files are checked against their loaded version on save.
            if(dest!=null) dirty.Add(dest);
        }

        internal static Dictionary<string,string> DraftNewRow(TableDoc doc,int id,int? template)
        {
            if(doc.Rows.ContainsKey(id))throw new InvalidDataException(UiText.Get("编号已存在：")+doc.Path+" #"+id);
            var row=doc.NewRow(id);
            if(template.HasValue)
                foreach(var field in doc.Rows[template.Value])
                    if(row.ContainsKey(field.Key))row[field.Key]=field.Value;
            return row;
        }

        internal static void CopySharedNumbers(TableDoc source,Dictionary<string,string> from,Dictionary<string,string> to)
        {
            foreach(var field in source.Fields.Where(f=>!f.IsText))
                if(from.ContainsKey(field.Key) && to.ContainsKey(field.Key) && EnabledField(from,field.Key))
                    to[field.Key]=from[field.Key];
        }

        internal void Add(string kind,string lang,int id,int? clientTemplate,int? serverTemplate,bool copyTooltip)
        {
            var client=Get(kind,lang);
            var server=Get(kind,lang,true);
            var staged=new List<Tuple<TableDoc,Dictionary<string,string>>>();
            Action<TableDoc,int?> add=(doc,template)=>{
                if(doc==null) return;
                staged.Add(Tuple.Create(doc,DraftNewRow(doc,id,template)));
            };
            add(client,clientTemplate);add(server,serverTemplate);
            if(server!=null)
            {
                bool serverSource=!clientTemplate.HasValue && serverTemplate.HasValue;
                var primary=serverSource?staged[1]:staged[0];
                var secondary=serverSource?staged[0]:staged[1];
                CopySharedNumbers(primary.Item1,primary.Item2,secondary.Item2);
            }
            if(copyTooltip && kind=="Item")
            {
                var tips=Get("ItemTooltip",lang);
                if(tips.Rows.ContainsKey(id)) throw new InvalidDataException(UiText.Get("新编号已经有提示模板 #")+id);
                add(tips,clientTemplate.HasValue && tips.Rows.ContainsKey(clientTemplate.Value)?clientTemplate:null);
                if(string.IsNullOrEmpty(staged.Last().Item2["Name"])) staged.Last().Item2["Name"]="#"+id;
            }
            foreach(var p in staged)
            {
                foreach(var key in new[]{"Name","Command","Text"})
                    if(p.Item2.ContainsKey(key) && string.IsNullOrEmpty(p.Item2[key])) p.Item2[key]="#"+id;
                p.Item1.Rows.Add(id,p.Item2);dirty.Add(p.Item1);
            }
        }

        internal static bool EnabledField(Dictionary<string,string> row,string key)
        {
            if(key.Length<4 || (key[0]!='C' && key[0]!='O'))return true;
            int dot=key.IndexOf('.'),index,count;string limit;
            if(dot<2 || !int.TryParse(key.Substring(1,dot-1),out index) ||
                !row.TryGetValue(key[0]=='C'?"ConditionCount":"ObjectiveCount",out limit) || !int.TryParse(limit,out count))return true;
            return index<count;
        }
        internal sealed class SyncReport
        {
            internal int Rows, Fields, Added, Skipped, Renumbered;
            internal readonly List<string> Details=new List<string>();
            internal void Skip(int id,string why) {Skipped++;Details.Add("#"+id+" "+why);}
            public override string ToString()
            {
                return UiText.Get("更新 ")+Rows+UiText.Get(" 行、")+Fields+UiText.Get(" 个字段，新增 ")+Added+UiText.Get(" 行，调整移动编号 ")+Renumbered+UiText.Get(" 个，跳过 ")+Skipped+UiText.Get(" 行。")+
                    (Details.Count>0?Environment.NewLine+string.Join(Environment.NewLine,Details):"");
            }
        }
        internal SyncReport Sync(TableDoc source,IList<TableDoc> targets,IEnumerable<int> ids,bool texts,TableDoc pair=null,TableDoc moveAuthority=null)
        {
            var sourceIds=ids.ToArray();
            var remaps=new List<Tuple<MainBmd,Dictionary<int,int>>>();
            var summary=new SyncReport();
            try
            {
                if(moveAuthority!=null && source.Kind=="MoveReq" && sourceIds.Length==source.Rows.Count)
                {
                    foreach(var target in targets.OfType<MainBmd>().Where(d=>d!=source).Distinct())
                    {
                        var planned=new Dictionary<int,int>();
                        foreach(int id in target.Rows.Keys)
                        {
                            int? mapped=Match(target,id,moveAuthority);
                            if(mapped.HasValue && mapped.Value!=id)planned[id]=mapped.Value;
                        }
                        while(true)
                        {
                            var blocked=planned.Where(p=>target.Rows.ContainsKey(p.Value) && !planned.ContainsKey(p.Value))
                                .Select(p=>p.Key).Concat(planned.GroupBy(p=>p.Value).Where(g=>g.Count()>1)
                                .SelectMany(g=>g.Select(p=>p.Key))).Distinct().ToArray();
                            if(blocked.Length==0)break;
                            foreach(int id in blocked){planned.Remove(id);summary.Skip(id,UiText.Get("移动编号与其他目的地冲突"));}
                        }
                        if(planned.Count==0)continue;
                        Renumber(target,planned);remaps.Add(Tuple.Create(target,planned));
                        summary.Renumbered+=planned.Count;
                    }
                }
                SyncRows(source,targets,sourceIds,texts,pair,moveAuthority,summary);
            }
            catch
            {
                foreach(var remap in Enumerable.Reverse(remaps))
                    Renumber(remap.Item1,remap.Item2.ToDictionary(p=>p.Value,p=>p.Key));
                throw;
            }
            foreach(var map in remaps)dirty.Add(map.Item1);
            if(remaps.Count>0 && pair!=null)dirty.Add(pair);
            return summary;
        }
        void Renumber(MainBmd target,Dictionary<int,int> mapping)
        {
            var gates=originalGates[target].ToDictionary(p=>mapping.ContainsKey(p.Key)?mapping[p.Key]:p.Key,p=>p.Value);
            target.RenumberMoves(mapping);originalGates[target]=gates;
        }
        void SyncRows(TableDoc source,IList<TableDoc> targets,int[] sourceIds,bool texts,TableDoc pair,TableDoc authority,SyncReport summary)
        {
            var staged=new List<Tuple<TableDoc,int,Dictionary<string,string>>>();
            foreach(var target in targets.Where(t=>t!=null && t!=source).Distinct())
            {
                var shared=source.Fields.Where(f=>texts || !f.IsText).Select(f=>f.Key)
                    .Intersect(target.Fields.Select(f=>f.Key)).ToArray();
                if(shared.Length==0) continue;
                foreach(int id in sourceIds)
                {
                    Dictionary<string,string> from;
                    if(!source.Rows.TryGetValue(id,out from)) continue;
                    int? match=Match(source,id,target); bool isNew=!match.HasValue;
                    int destId=match??(authority!=null && target is MainBmd?(Match(source,id,authority)??id):id);
                    Dictionary<string,string> to;
                    if(isNew)
                    {
                        if(target.Rows.ContainsKey(destId)) {summary.Skip(id,UiText.Get("目标编号已用于其他 Gate"));continue;}
                        try {to=target.NewRow(destId);}
                        catch(Exception e) when(e is ArgumentException || e is InvalidDataException)
                        {summary.Skip(id,e.Message);continue;}
                        foreach(var key in new[]{"Name","Text","Command"})
                            if(to.ContainsKey(key) && to[key]=="") to[key]="#"+id;
                    }
                    else to=new Dictionary<string,string>(target.Rows[destId]);
                    int changed=0;
                    foreach(string key in shared)
                    {
                        string v;
                        if(EnabledField(from,key) && from.TryGetValue(key,out v) && to.ContainsKey(key) && to[key]!=v) {to[key]=v;changed++;}
                    }
                    if(changed>0 || isNew)
                    {
                        try {target.ValidateRow(destId,to);}
                        catch(Exception e) when(e is ArgumentException || e is InvalidDataException || e is OverflowException || e is FormatException)
                        {summary.Skip(id,System.IO.Path.GetFileName(target.Path)+" "+e.Message);continue;}
                        staged.Add(Tuple.Create(target,destId,to));summary.Rows++;summary.Fields+=changed;
                        if(isNew) summary.Added++;
                    }
                }
            }
            StageRows(staged,pair);
        }

        // A null row removes a record. Validate every affected representation before
        // exposing any change to callers and keep previous unsaved row objects on failure.
        internal void StageRows(List<Tuple<TableDoc,int,Dictionary<string,string>>> staged,params TableDoc[] guards)
        {
            if(staged.Count==0)return;
            var prior=new List<Tuple<TableDoc,int,Dictionary<string,string>>>();
            try
            {
                foreach(var change in staged)
                {
                    Dictionary<string,string> old;
                    change.Item1.Rows.TryGetValue(change.Item2,out old);
                    prior.Add(Tuple.Create(change.Item1,change.Item2,old));
                    if(change.Item3==null)change.Item1.Rows.Remove(change.Item2);
                    else change.Item1.Rows[change.Item2]=change.Item3;
                }
                foreach(var doc in staged.Select(c=>c.Item1).Distinct()) doc.Encode();
            }
            catch
            {
                foreach(var change in Enumerable.Reverse(prior))
                    if(change.Item3==null) change.Item1.Rows.Remove(change.Item2);else change.Item1.Rows[change.Item2]=change.Item3;
                throw;
            }
            foreach(var doc in staged.Select(c=>c.Item1)) dirty.Add(doc);
            foreach(var doc in guards)if(doc!=null)dirty.Add(doc);
        }
        internal void Save()
        {
            if(!Dirty) return;
            FileBatch.Save(dirty.OrderBy(d=>d.Path,StringComparer.OrdinalIgnoreCase).ToArray());
            Clear();
        }
        internal void Clear() {open.Clear();dirty.Clear();originalGates.Clear();}
    }
}
