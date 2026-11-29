using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    internal sealed class SetPart
    {
        readonly int setId;
        internal readonly int Id;
        internal string ClientName { get; private set; }
        internal string ServerName { get; private set; }
        internal bool ClientDefined { get; private set; }
        internal bool ServerDefined { get; private set; }
        internal int ClientA { get; private set; }
        internal int ClientB { get; private set; }
        internal int ServerA { get; private set; }
        internal int ServerB { get; private set; }
        internal bool ClientMember { get { return ClientA==setId || ClientB==setId; } }
        internal bool ServerMember { get { return ServerA==setId || ServerB==setId; } }
        internal bool OriginalSelected { get { return ClientMember || ServerMember; } }
        internal bool Selected { get; private set; }
        internal bool Changed { get; private set; }

        internal SetPart(int id,int setId,TableDoc clientItems,TableDoc serverItems,TableDoc clientLinks,TableDoc serverLinks)
        {
            Id=id; this.setId=setId;
            Dictionary<string,string> client,server;
            ClientDefined=clientItems.Rows.TryGetValue(id,out client);
            ServerDefined=serverItems.Rows.TryGetValue(id,out server);
            ClientName=Catalog.Title(client); ServerName=Catalog.Title(server);
            Refresh(clientLinks,serverLinks);
        }

        internal void Refresh(TableDoc client,TableDoc server)
        {
            ClientA=SetMembership.Link(client,Id,"SetA"); ClientB=SetMembership.Link(client,Id,"SetB");
            ServerA=SetMembership.Link(server,Id,"SetA"); ServerB=SetMembership.Link(server,Id,"SetB");
            Reset();
        }

        // Instances encode A or B, so a repair must use the same variant on both sides.
        // A pre-existing disagreement remains visible and is changed only on removal.
        internal string PlannedSlot
        {
            get
            {
                if(ClientMember && ServerMember)return "";
                if(ClientMember || ServerMember)
                {
                    if((ClientA==setId && ServerA==0) || (ServerA==setId && ClientA==0))return "A";
                    if((ClientB==setId && ServerB==0) || (ServerB==setId && ClientB==0))return "B";
                    return "";
                }
                if(ClientA==0 && ServerA==0)return "A";
                if(ClientB==0 && ServerB==0)return "B";
                return "";
            }
        }

        internal string AddProblem
        {
            get
            {
                if(ClientMember && ServerMember)return "";
                if(!ClientDefined || !ServerDefined)
                    return !ClientDefined && !ServerDefined?UiText.T("缺少双端物品定义。","The item is missing from both tables."):
                        !ClientDefined?UiText.T("缺少客户端物品定义。","The client item definition is missing."):
                        UiText.T("缺少服务端物品定义。","The server item definition is missing.");
                if(PlannedSlot!="")return "";
                return OriginalSelected?UiText.Get("该部件在另一端的对应槽已被占用。"):UiText.Get("客户端与服务端没有共同空闲的套装槽。");
            }
        }

        internal void SetSelected(bool selected)
        {
            if(selected && AddProblem!="")throw new InvalidOperationException(Catalog.IdText("Item",Id)+"　"+AddProblem);
            Selected=selected;
            Changed=selected?!(ClientMember && ServerMember):OriginalSelected;
        }
        internal void Reset() { Selected=OriginalSelected; Changed=false; }
    }

    internal sealed class SetMembership
    {
        readonly Work work;
        readonly TableDoc clientOptions,serverOptions,clientLinks,serverLinks,clientItems,serverItems;
        readonly Dictionary<int,SetPart> byId;
        bool creating;
        internal readonly int SetId;
        internal readonly List<SetPart> Parts;
        internal string ClientName { get; private set; }
        internal string ServerName { get; private set; }

        internal SetMembership(Work work,string lang,int setId,bool creating=false)
        {
            if(setId<1 || setId>=64)throw new InvalidDataException(UiText.Get("此 MAIN 的套装方案编号为 1–63，0 为空槽。"));
            this.work=work; this.creating=creating; SetId=setId;
            clientOptions=work.Get("ItemSetOption",lang); serverOptions=work.Get("ItemSetOption",lang,true);
            CheckScheme();
            ClientName=creating?"":clientOptions.Rows[setId]["Name"];
            ServerName=creating?"":serverOptions.Rows[setId]["Name"];
            clientItems=work.Get("Item",lang); serverItems=work.Get("Item",lang,true);
            clientLinks=work.Get("ItemSetType",lang); serverLinks=work.Get("ItemSetType",lang,true);
            // Existing links to missing item definitions still need to be visible and removable.
            Parts=clientItems.Rows.Keys.Union(serverItems.Rows.Keys).Union(MemberIds(clientLinks,serverLinks,setId))
                .OrderBy(id=>id).Select(id=>new SetPart(id,setId,clientItems,serverItems,clientLinks,serverLinks)).ToList();
            byId=Parts.ToDictionary(p=>p.Id);
        }

        void CheckScheme()
        {
            bool client=clientOptions.Rows.ContainsKey(SetId), server=serverOptions.Rows.ContainsKey(SetId);
            if(creating && (client || server))throw new InvalidDataException(UiText.Get("套装编号 #")+SetId+UiText.Get(" 已被使用。"));
            if(!creating && (!client || !server))throw new InvalidDataException(UiText.Get("请先将 #")+SetId+UiText.Get(" 套装方案同步到双端。"));
        }

        internal static int Link(TableDoc table,int id,string key)
        {
            Dictionary<string,string> row;
            return table.Rows.TryGetValue(id,out row)?int.Parse(row[key],CultureInfo.InvariantCulture):0;
        }
        internal static IEnumerable<int> MemberIds(TableDoc clientLinks,TableDoc serverLinks,int setId)
        {
            if(setId<=0)return Enumerable.Empty<int>();
            return clientLinks.Rows.Keys.Union(serverLinks.Rows.Keys).Where(id=>
                Link(clientLinks,id,"SetA")==setId || Link(clientLinks,id,"SetB")==setId ||
                Link(serverLinks,id,"SetA")==setId || Link(serverLinks,id,"SetB")==setId);
        }

        internal static int? SuggestId(Work work,string lang)
        {
            var used=new HashSet<int>(work.Get("ItemSetOption",lang).Rows.Keys);
            used.UnionWith(work.Get("ItemSetOption",lang,true).Rows.Keys);
            foreach(var links in new[]{work.Get("ItemSetType",lang),work.Get("ItemSetType",lang,true)})
                foreach(int item in links.Rows.Keys)
                {
                    used.Add(Link(links,item,"SetA"));
                    used.Add(Link(links,item,"SetB"));
                }

            // Some translations ship only a subset of the usual language files.
            string root=work.Settings.Root("ClientRoot");
            foreach(string directory in Directory.GetDirectories(Path.Combine(root,"Data","Local")))
            {
                string locale=Path.GetFileName(directory);
                if(locale.Equals(lang,StringComparison.OrdinalIgnoreCase))continue;
                string file=Catalog.ClientPath(root,locale,"ItemSetOption");
                if(File.Exists(file))used.UnionWith(work.Get("ItemSetOption",locale).Rows.Keys);
            }
            for(int id=1;id<64;id++)if(!used.Contains(id))return id;
            return null;
        }

        internal void SetSelected(int itemId,bool selected) { byId[itemId].SetSelected(selected); }
        internal void Reset(int itemId) { byId[itemId].Reset(); }

        internal void Apply(string clientName,string serverName,int? clientTemplate=null,int? serverTemplate=null)
        {
            CheckScheme();
            var changes=new List<Tuple<TableDoc,int,Dictionary<string,string>>>();
            if(creating)
            {
                var client=Work.DraftNewRow(clientOptions,SetId,clientTemplate);
                var server=Work.DraftNewRow(serverOptions,SetId,serverTemplate);
                if(!clientTemplate.HasValue && serverTemplate.HasValue)Work.CopySharedNumbers(serverOptions,server,client);
                else Work.CopySharedNumbers(clientOptions,client,server);
                client["Name"]=clientName; server["Name"]=serverName;
                changes.Add(Tuple.Create(clientOptions,SetId,client)); changes.Add(Tuple.Create(serverOptions,SetId,server));
            }
            else
            {
                Rename(changes,clientOptions,ClientName,clientName);
                Rename(changes,serverOptions,ServerName,serverName);
            }
            var changedParts=Parts.Where(p=>p.Changed).ToArray();
            foreach(var part in changedParts)
            {
                if(Link(clientLinks,part.Id,"SetA")!=part.ClientA || Link(clientLinks,part.Id,"SetB")!=part.ClientB ||
                    Link(serverLinks,part.Id,"SetA")!=part.ServerA || Link(serverLinks,part.Id,"SetB")!=part.ServerB)
                    throw new InvalidOperationException(UiText.Get("物品归属已改变，请重新打开部件选择器：")+Catalog.IdText("Item",part.Id));
                if(part.Selected && (!clientItems.Rows.ContainsKey(part.Id) || !serverItems.Rows.ContainsKey(part.Id)))
                    throw new InvalidOperationException(UiText.Get("物品定义已改变，请重新打开部件选择器：")+Catalog.IdText("Item",part.Id));
                PlanLink(changes,clientLinks,serverLinks,part);
                PlanLink(changes,serverLinks,clientLinks,part);
            }
            foreach(var change in changes.Where(c=>c.Item1.Kind=="ItemSetOption"))
                if(string.IsNullOrWhiteSpace(change.Item3["Name"]))throw new InvalidDataException(UiText.Get("请输入客户端及服务端套装名称。"));
            work.StageRows(changes,clientOptions,serverOptions,clientLinks,serverLinks);
            creating=false;
            ClientName=clientOptions.Rows[SetId]["Name"]; ServerName=serverOptions.Rows[SetId]["Name"];
            foreach(var part in changedParts)part.Refresh(clientLinks,serverLinks);
        }

        void Rename(List<Tuple<TableDoc,int,Dictionary<string,string>>> changes,TableDoc doc,string previous,string name)
        {
            if(previous==name)return;
            var original=doc.Rows[SetId];
            if(original["Name"]!=previous)throw new InvalidOperationException(UiText.Get("套装名称已改变，请重新打开部件选择器。"));
            var row=new Dictionary<string,string>(original){["Name"]=name};
            changes.Add(Tuple.Create(doc,SetId,row));
        }

        void PlanLink(List<Tuple<TableDoc,int,Dictionary<string,string>>> changes,TableDoc table,TableDoc other,SetPart part)
        {
            int id=part.Id;
            bool has=Link(table,id,"SetA")==SetId || Link(table,id,"SetB")==SetId;
            if(has==part.Selected)return;
            Dictionary<string,string> original;
            var row=table.Rows.TryGetValue(id,out original)?new Dictionary<string,string>(original):table.NewRow(id);
            if(part.Selected)
            {
                string slot=part.PlannedSlot;
                if(slot.Length==0 || Link(table,id,"Set"+slot)!=0)
                    throw new InvalidOperationException(UiText.Get("物品的套装槽已被占用：")+Catalog.IdText("Item",id));
                row["Set"+slot]=SetId.ToString(CultureInfo.InvariantCulture);
                if(Link(other,id,"Set"+slot)==SetId)
                {
                    int source=Link(other,id,"Mix"+slot), target=Link(table,id,"Mix"+slot);
                    if(target!=0 && target!=source)
                        throw new InvalidDataException(Catalog.IdText("Item",id)+UiText.Get(" 的空槽 ")+slot+UiText.Get(" 已有不同的合成等级，请先核对。"));
                    row["Mix"+slot]=source.ToString(CultureInfo.InvariantCulture);
                }
            }
            else
            {
                foreach(string slot in new[]{"A","B"})
                    if(Link(table,id,"Set"+slot)==SetId) { row["Set"+slot]="0";row["Mix"+slot]="0"; }
                if(row["SetA"]=="0" && row["SetB"]=="0")
                {
                    // GameServer treats the very presence of a script row as IsSetItem.
                    if(row["MixA"]!="0" || row["MixB"]!="0")
                        throw new InvalidDataException(Catalog.IdText("Item",id)+UiText.Get(" 的空槽留有合成等级，请先核对原归属表。"));
                    row=null;
                }
            }
            changes.Add(Tuple.Create(table,id,row));
        }
    }
}
