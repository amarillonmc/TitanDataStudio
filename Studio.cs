using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal sealed class Studio : Form
    {
        sealed class Entry {internal int? Client,Server; internal int Id {get{return Client??Server.Value;}}}
        readonly Work work;
        readonly Settings cfg;
        readonly TreeView tree=new TreeView();
        readonly ListView list=new ListView();
        readonly DataGridView grid=new DataGridView();
        readonly ComboBox language=new ComboBox(),scope=new ComboBox();
        readonly ComboBox interfaceLanguage=new ComboBox { Name="interfaceLanguage",DropDownStyle=ComboBoxStyle.DropDownList,Width=100 };
        readonly List<Action> refreshCaptions=new List<Action>();
        readonly TextBox search=new TextBox();
        readonly CheckBox textSync=new CheckBox();
        readonly ToolStripStatusLabel status=new ToolStripStatusLabel();
        readonly Label heading=new Label(),record=new Label();
        readonly ToolTip hints=new ToolTip();
        readonly SetPartsStrip setStrip;
        readonly RowStyle setStripHeight=new RowStyle(SizeType.Absolute,0);
        readonly Button save,add,toServer,toClient,langs,preview,model,layout;
        TableDoc client,server;
        string kind="Item", lang="",loadError="";
        bool binding;
        Entry active;

        internal Studio(Settings settings)
        {
            cfg=settings;work=new Work(cfg);UiText.English=cfg.EnglishInterface;Text="Titan Data Studio · Mu76573";
            Font=new Font("Microsoft YaHei UI",9F);ClientSize=new Size(1240,750);MinimumSize=new Size(940,590);
            AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterScreen;KeyPreview=true;
            var outer=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute,53));outer.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
            outer.RowStyles.Add(new RowStyle(SizeType.Percent,100));outer.RowStyles.Add(new RowStyle(SizeType.Absolute,29));Controls.Add(outer);
            var top=new Panel{Dock=DockStyle.Fill,BackColor=Color.FromArgb(31,49,69),Margin=Padding.Empty};
            var title=new Label{Text="Titan Data Studio",ForeColor=Color.White,Font=new Font("Segoe UI Semibold",17F),Left=15,Top=8,AutoSize=true};
            var edition=new Label{Text="Mu76573   /   1.04D",ForeColor=Color.FromArgb(191,213,230),Left=231,Top=20,AutoSize=true};
            top.Controls.AddRange(new Control[]{title,edition});outer.Controls.Add(top,0,0);
            var preferences=new FlowLayoutPanel {Dock=DockStyle.Right,Width=270,WrapContents=false,Padding=new Padding(0,12,0,0)};
            var interfaceCaption=Caption("界面语言");interfaceCaption.ForeColor=Color.White;
            preferences.Controls.Add(interfaceCaption);preferences.Controls.Add(interfaceLanguage);top.Controls.Add(preferences);
            interfaceLanguage.Items.AddRange(new object[]{"简体中文","English"});interfaceLanguage.SelectedIndex=UiText.English?1:0;
            var nav=Bar();outer.Controls.Add(nav,0,1);
            ButtonOn(nav,"数据目录…",()=>Configure());
            nav.Controls.Add(Caption("数据语言"));language.Name="dataLanguage";language.DropDownStyle=ComboBoxStyle.DropDownList;language.Width=88;nav.Controls.Add(language);
            ButtonOn(nav,"模型与图片…",()=>AssetTools.Open(this,cfg.Root("ClientRoot")));
            ButtonOn(nav,"地图编辑器…",()=>{using(var editor=new MapEditor(cfg))editor.ShowDialog(this);});
            save=ButtonOn(nav,"保存全部",()=>Save());ButtonOn(nav,"重新载入",()=>Reload());
            hints.SetToolTip(save,"Ctrl+S · 保存所有待写入的客户端、服务端及语言文件");
            var main=new SplitContainer{Dock=DockStyle.Fill,SplitterWidth=5,FixedPanel=FixedPanel.Panel1,Size=new Size(1230,600),SplitterDistance=172};
            outer.Controls.Add(main,0,2);
            tree.Dock=DockStyle.Fill;tree.BorderStyle=BorderStyle.None;tree.HideSelection=false;tree.ItemHeight=27;
            var paired=tree.Nodes.Add("双端数据");var local=tree.Nodes.Add("客户端文本");
            foreach(var p in Catalog.Names)
            {
                var parent=Catalog.Paired.Contains(p.Key)?paired:local;
                var n=parent.Nodes.Add(p.Key,p.Value);n.Tag=p.Key;
            }
            tree.ExpandAll();main.Panel1.Padding=new Padding(6,8,3,4);main.Panel1.Controls.Add(tree);
            var body=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Padding=new Padding(2)};
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,38));body.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
            body.RowStyles.Add(new RowStyle(SizeType.Percent,100));main.Panel2.Controls.Add(body);
            var header=Bar();body.Controls.Add(header,0,0);
            heading.Font=new Font(Font,FontStyle.Bold);heading.AutoSize=true;heading.Margin=new Padding(3,5,14,0);header.Controls.Add(heading);
            header.Controls.Add(Caption("查找"));search.Width=212;header.Controls.Add(search);
            hints.SetToolTip(search,"输入名称、ID 或 组/组内号");add=ButtonOn(header,"新增…",()=>Add());
            preview=ButtonOn(header,"Tooltip 预览",()=>TooltipPreview.Open(this,work,lang,SelectedItem()));
            model=ButtonOn(header,"物品模型…",()=>AssetTools.OpenItem(this,cfg.Root("ClientRoot"),SelectedItem()));
            layout=ButtonOn(header,"提示模板",()=>GoToLayout());
            var sync=Bar();body.Controls.Add(sync,0,1);sync.Controls.Add(Caption("同步范围"));
            scope.DropDownStyle=ComboBoxStyle.DropDownList;scope.Width=86;scope.Items.AddRange(new object[]{"选中记录","当前全表"});
            scope.SelectedIndex=0;sync.Controls.Add(scope);
            toServer=ButtonOn(sync,"客户 → 服务",()=>Sync(0));toClient=ButtonOn(sync,"服务 → 客户",()=>Sync(1));
            textSync.Text="包含文本";textSync.AutoSize=true;textSync.Margin=new Padding(5,5,6,0);sync.Controls.Add(textSync);
            hints.SetToolTip(textSync,"双端编辑或同步时，一并传递共享文本。跨语言同步始终保留已有译文。");
            langs=ButtonOn(sync,"同步数值到其他语言",()=>Sync(2));
            var inner=new SplitContainer{Dock=DockStyle.Fill,Size=new Size(1000,530),SplitterDistance=345,SplitterWidth=6};
            body.Controls.Add(inner,0,2);
            list.Dock=DockStyle.Fill;list.View=View.Details;list.FullRowSelect=true;list.HideSelection=false;list.MultiSelect=false;
            list.Columns.Add("编号",103);list.Columns.Add("名称 / 内容",197);list.Columns.Add("来源",66);
            inner.Panel1.Controls.Add(list);
            var detail=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1};
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            detail.RowStyles.Add(new RowStyle(SizeType.Absolute,31));detail.RowStyles.Add(setStripHeight);
            detail.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            inner.Panel2.Controls.Add(detail);record.AutoEllipsis=true;record.Dock=DockStyle.Fill;record.TextAlign=ContentAlignment.MiddleLeft;
            detail.Controls.Add(record,0,0);
            setStrip=new SetPartsStrip(EditSetParts){Dock=DockStyle.Fill,Visible=false};
            detail.Controls.Add(setStrip,0,1);
            grid.Dock=DockStyle.Fill;grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.FixedSingle;
            grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.RowHeadersVisible=false;grid.MultiSelect=false;
            grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
            grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;grid.EditMode=DataGridViewEditMode.EditOnEnter;
            grid.Columns.Add("field","字段");grid.Columns.Add("client","客户端");grid.Columns.Add("server","服务端");
            grid.Columns[0].ReadOnly=true;grid.Columns[0].FillWeight=88;grid.Columns[0].DefaultCellStyle.BackColor=Color.FromArgb(245,248,251);
            foreach(DataGridViewColumn c in grid.Columns)c.SortMode=DataGridViewColumnSortMode.NotSortable;
            detail.Controls.Add(grid,0,2);
            var footer=new StatusStrip{Dock=DockStyle.Fill,SizingGrip=false};
            status.Spring=true;status.TextAlign=ContentAlignment.MiddleLeft;footer.Items.Add(status);outer.Controls.Add(footer,0,3);
            CaptureCaptions(this);
            CaptureNode(paired);CaptureNode(local);
            foreach(ColumnHeader col in list.Columns)RegisterCaption(col.Text,v=>col.Text=v);
            foreach(DataGridViewColumn col in grid.Columns)RegisterCaption(col.HeaderText,v=>col.HeaderText=v);
            ApplyCaptions();
            interfaceLanguage.SelectedIndexChanged+=(s,e)=>{
                if(binding)return;
                Run(()=>{
                    try {
                        EndEdit();
                        bool english=interfaceLanguage.SelectedIndex==1;
                        cfg.SaveInterfaceLanguage(english);UiText.English=english;
                    } catch {
                        binding=true;try{interfaceLanguage.SelectedIndex=UiText.English?1:0;}finally{binding=false;}
                        throw;
                    }
                    int? selected=active==null?null:(int?)active.Id;
                    SuspendLayout();try{ApplyCaptions();LoadTable(selected);}finally{ResumeLayout(true);}
                });
            };

            tree.AfterSelect+=(s,e)=>{if(e.Node.Tag!=null && !binding) Run(()=>{EndEdit();kind=(string)e.Node.Tag;binding=true;search.Clear();binding=false;LoadTable();});};
            language.SelectedIndexChanged+=(s,e)=>{if(!binding && language.SelectedItem!=null) Run(()=>{EndEdit();int? current=active==null?null:(int?)active.Id;lang=(string)language.SelectedItem;LoadTable(current);});};
            search.TextChanged+=(s,e)=>{if(!binding) Filter();};
            list.SelectedIndexChanged+=(s,e)=>{if(!binding && list.SelectedItems.Count>0) {EndEdit();ShowEntry((Entry)list.SelectedItems[0].Tag);}};
            list.DoubleClick+=(s,e)=>{if(kind=="ItemSetOption" && setStrip.CanEdit)EditSetParts(null);};
            grid.CellEndEdit+=(s,e)=>ApplyCell(e.RowIndex,e.ColumnIndex);
            grid.CellDoubleClick+=(s,e)=>{
                if(e.ColumnIndex!=0 || e.RowIndex<0 || active==null || !active.Client.HasValue ||
                    (kind!="ItemTooltip" && kind!="ItemLevelTooltip")) return;
                var key=((Field)grid.Rows[e.RowIndex].Tag).Key;
                if(key!="LevelBase" && !key.StartsWith("Line"))return;
                int id;if(!int.TryParse(Convert.ToString(grid.Rows[e.RowIndex].Cells[1].Value),out id) || id<0)return;
                string table=key=="LevelBase"?"ItemLevelTooltip":"ItemTooltipText";
                Run(()=>{if(!work.Get(table,lang).Rows.ContainsKey(id))throw new InvalidDataException(UiText.Get("找不到引用的记录 #")+id);OpenRecord(table,id);});
            };
            grid.DataError+=(s,e)=>{status.Text=e.Exception.Message;e.ThrowException=false;};
            FormClosing+=(s,e)=>{EndEdit();if(!ResolvePending())e.Cancel=true;};
            Shown+=(s,e)=>Run(()=>{binding=true;tree.SelectedNode=paired.Nodes[0];binding=false;LoadLanguages();});
            KeyDown+=(s,e)=>{if(e.Control && e.KeyCode==Keys.S){Run(()=>Save());e.SuppressKeyPress=true;}
                if(e.Control && e.KeyCode==Keys.F){search.Focus();search.SelectAll();e.SuppressKeyPress=true;}};
        }

        static FlowLayoutPanel Bar() { return new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,
            AutoScroll=true,Padding=new Padding(4,3,0,0),Margin=Padding.Empty}; }
        static Label Caption(string text) {return new Label{Text=text,AutoSize=true,Margin=new Padding(5,5,5,0)};}
        void RegisterCaption(string source,Action<string> apply)
        {
            if(UiText.Has(source))refreshCaptions.Add(()=>apply(UiText.Get(source)));
        }
        // Capture static designer text before records are bound. User-entered values and game
        // names are rendered directly from their documents and never passed to the translator.
        void CaptureCaptions(Control control)
        {
            if(control is Label || control is ButtonBase)RegisterCaption(control.Text,s=>control.Text=s);
            string hint=hints.GetToolTip(control);RegisterCaption(hint,s=>hints.SetToolTip(control,s));
            foreach(Control child in control.Controls)CaptureCaptions(child);
        }
        void CaptureNode(TreeNode node)
        {
            RegisterCaption(node.Text,s=>node.Text=s);
            foreach(TreeNode child in node.Nodes)CaptureNode(child);
        }
        void ApplyCaptions()
        {
            foreach(Action apply in refreshCaptions)apply();
            int selected=scope.SelectedIndex;
            scope.Items[0]=UiText.Get("选中记录");scope.Items[1]=UiText.Get("当前全表");scope.SelectedIndex=selected;
        }
        Button ButtonOn(Control bar,string text,Action action)
        {
            var b=new Button{Text=text,AutoSize=true,Height=28,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new Padding(3,0,3,0),Padding=new Padding(4,0,4,0)};
            b.Click+=(s,e)=>Run(()=>{EndEdit();action();});bar.Controls.Add(b);return b;
        }
        void Run(Action action)
        {
            try {action();}catch(Exception ex){status.Text=ex.Message;MessageBox.Show(this,ex.Message,"Titan Data Studio",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void EndEdit()
        {
            if(binding || !grid.IsCurrentCellInEditMode || grid.CurrentCell==null)return;
            var cell=grid.CurrentCell;
            var entry=active;
            if(!grid.EndEdit())throw new InvalidOperationException(UiText.Get("当前单元格无法提交。"));
            // WinForms can commit EditOnEnter cells without raising CellEndEdit.
            // Applying the committed value is idempotent if the event already fired.
            if(active==entry && cell.RowIndex>=0 && cell.ColumnIndex>0)ApplyCell(cell.RowIndex,cell.ColumnIndex);
        }
        bool ResolvePending()
        {
            if(!work.Dirty)return true;
            var r=MessageBox.Show(this,UiText.Get("保存待写入的 ")+work.FileCount+UiText.Get(" 个文件？"),UiText.Get("尚有修改"),MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            if(r==DialogResult.Yes){try {work.Save();return true;}catch(Exception e){MessageBox.Show(this,e.Message);return false;}}
            if(r==DialogResult.No){work.Clear();return true;}return false;
        }
        void Configure()
        {
            if(!ResolvePending()) return;
            if(Dialogs.Paths(this,cfg)){work.Clear();LoadLanguages();}else LoadTable();
        }
        void LoadLanguages()
        {
            binding=true;
            try
            {
                string[] all=cfg.Languages();language.Items.Clear();language.Items.AddRange(all);
                string preferred=string.IsNullOrEmpty(lang)?cfg.Get("Language","Chn"):lang;
                lang=all.FirstOrDefault(x=>x.Equals(preferred,StringComparison.OrdinalIgnoreCase))??all.FirstOrDefault()??"";
                language.SelectedItem=lang;
            }finally{binding=false;}
            LoadTable();
        }
        void LoadTable(int? select=null)
        {
            client=null;server=null;active=null;loadError="";
            try {if(lang.Length==0)throw new IOException(UiText.Get("请在「数据目录」中选择包含 Data\\Local 的客户端。"));client=work.Get(kind,lang);}
            catch(Exception e){loadError=e.Message;}
            if(client!=null && Catalog.Paired.Contains(kind))
                try {server=work.Get(kind,lang,true);}catch(Exception e){loadError=e.Message+UiText.Get("   请在「数据目录」配置服务端。");}
            heading.Text=UiText.Get(Catalog.Names[kind]);grid.Columns[2].Visible=Catalog.Paired.Contains(kind);
            Filter(select);
        }
        void Filter(int? select=null)
        {
            binding=true;
            try
            {
                list.BeginUpdate();list.Items.Clear();grid.Rows.Clear();active=null;
                if(client==null)return;
                var used=new HashSet<int>();var entries=new List<Entry>();
                foreach(int id in client.Rows.Keys)
                {
                    int? dest=work.Match(client,id,server);if(dest.HasValue)used.Add(dest.Value);
                    entries.Add(new Entry{Client=id,Server=dest});
                }
                if(server!=null)foreach(int id in server.Rows.Keys.Where(i=>!used.Contains(i))) entries.Add(new Entry{Server=id});
                string pattern=search.Text.Trim();ListViewItem first=null;
                int? exact=null;
                var parts=pattern.Split('/');
                int group,number;
                if(Catalog.ItemId(kind) && parts.Length==2 && int.TryParse(parts[0],out group) &&
                    int.TryParse(parts[1],out number) && group>=0 && group<16 && number>=0 && number<512)
                    exact=group*512+number;
                foreach(var e in entries.OrderBy(x=>x.Id))
                {
                    string id=Catalog.IdText(kind,e.Id);var c=e.Client.HasValue?client.Rows[e.Client.Value]:null;
                    var s=e.Server.HasValue?server.Rows[e.Server.Value]:null;
                    var cn=Catalog.Title(c);var sn=Catalog.Title(s);
                    if(exact.HasValue ? e.Id!=exact.Value : pattern.Length>0 && !(id+" "+cn+" "+sn).ContainsText(pattern))continue;
                    var item=new ListViewItem(new[]{id,OneLine(cn.Length>0?cn:sn),server==null?UiText.Get("客户端"):c!=null && s!=null?UiText.Get("双端"):s!=null?UiText.Get("服务端"):UiText.Get("客户端")}){Tag=e};
                    list.Items.Add(item);
                    if(first==null || (select.HasValue && e.Id==select.Value))first=item;
                }
                if(first!=null){first.Selected=true;first.Focused=true;first.EnsureVisible();active=(Entry)first.Tag;}
            }finally{list.EndUpdate();binding=false;ShowEntry(active);}
        }
        static string OneLine(string s) {return s.Replace('\r',' ').Replace('\n',' ');}
        void ShowEntry(Entry entry)
        {
            binding=true;active=entry;
            try
            {
                grid.Rows.Clear();
                if(entry==null){record.Text="";return;}
                var a=entry.Client.HasValue?client.Rows[entry.Client.Value]:null;
                var b=entry.Server.HasValue?server.Rows[entry.Server.Value]:null;
                record.Text=Catalog.IdText(kind,entry.Id)+"   "+OneLine(Catalog.Title(a??b))+
                    (entry.Server.HasValue && entry.Client.HasValue && entry.Server!=entry.Client?UiText.Get("    服务端 #")+entry.Server:"");
                IEnumerable<Field> fields=client.Fields;
                if(server!=null)fields=fields.Concat(server.Fields);
                foreach(var f in fields.GroupBy(x=>x.Key).Select(g=>g.First()))
                {
                    bool ac=a!=null && a.ContainsKey(f.Key),bc=b!=null && b.ContainsKey(f.Key);
                    if(!ac && !bc)continue;
                    if(kind=="Quest" && !(ac && Work.EnabledField(a,f.Key)) && !(bc && Work.EnabledField(b,f.Key)))continue;
                    int n=grid.Rows.Add(f.Label,ac?a[f.Key]:null,bc?b[f.Key]:null);
                    var row=grid.Rows[n];row.Tag=f;row.Cells[0].ToolTipText=f.Key;
                    row.Cells[1].ReadOnly=!ac || loadError!="";
                    row.Cells[2].ReadOnly=!bc;
                    if(!ac) row.Cells[1].Style.BackColor=Color.Gainsboro;
                    if(!bc) row.Cells[2].Style.BackColor=Color.Gainsboro;
                }
            }finally{binding=false;ShowSetParts(entry);Buttons();}
        }
        void ShowSetParts(Entry entry)
        {
            bool show=kind=="ItemSetOption" && entry!=null;
            setStripHeight.Height=show?setStrip.StripHeight:0;
            setStrip.Visible=show;
            if(!show){setStrip.Clear();return;}
            if(entry.Id<1 || entry.Id>63)
            {
                setStrip.ShowMessage(UiText.Get("本版客户端的部件归属支持套装编号 1–63。"));return;
            }
            if(server==null || !entry.Client.HasValue || !entry.Server.HasValue)
            {
                setStrip.ShowMessage(server==null?UiText.Get("请先连接服务端数据目录。"):
                    UiText.Get("请先用「")+(entry.Client.HasValue?UiText.Get("客户 → 服务"):UiText.Get("服务 → 客户"))+UiText.Get("」补齐另一端的套装方案。"));
                return;
            }
            try {setStrip.ShowSet(work,lang,entry.Id);}
            catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {setStrip.ShowMessage(ex.Message);}
        }
        void EditSetParts(int? itemId)
        {
            if(active==null || kind!="ItemSetOption" || !setStrip.CanEdit)return;
            int id=active.Id;
            Run(()=>{EndEdit();if(SetPartsForm.Edit(this,work,lang,id,itemId))LoadTable(id);});
        }
        void ApplyCell(int rowIndex,int col)
        {
            if(binding || active==null || col<1 || rowIndex<0 || rowIndex>=grid.Rows.Count)return;
            var row=grid.Rows[rowIndex];var f=(Field)row.Tag;if(f==null)return;
            Run(()=>{
                var src=col==1?client:server;var dest=col==1?server:client;
                int id=(col==1?active.Client:active.Server).Value;
                string value=Convert.ToString(row.Cells[col].Value);
                try {work.Edit(src,id,f.Key,value,dest,textSync.Checked);}
                catch {row.Cells[col].Value=src.Rows[id][f.Key];throw;}
                int? other=work.Match(src,id,dest);int opposite=col==1?2:1;
                if(other.HasValue && dest.Rows[other.Value].ContainsKey(f.Key))row.Cells[opposite].Value=dest.Rows[other.Value][f.Key];
                if(list.SelectedItems.Count>0)
                {
                    var primary=active.Client.HasValue?client.Rows[active.Client.Value]:src.Rows[id];
                    list.SelectedItems[0].SubItems[1].Text=OneLine(Catalog.Title(primary));
                }
                if((kind=="Quest" && (f.Key=="ConditionCount" || f.Key=="ObjectiveCount")) || (dest!=null && other.HasValue && (!active.Client.HasValue || !active.Server.HasValue)))
                    BeginInvoke(new Action(()=>Filter(id)));
                Buttons();
            });
        }
        void Buttons()
        {
            bool ready=client!=null && loadError=="";
            save.Enabled=ready || work.Dirty;add.Enabled=ready && kind!="Slide" && !Catalog.TranslationOnly(kind);
            toClient.Enabled=toServer.Enabled=textSync.Enabled=ready && server!=null;
            langs.Enabled=ready && kind!="ItemSetType" && kind!="ItemAddOption" && client.Fields.Any(f=>!f.IsText);
            bool item=active!=null && active.Client.HasValue && Catalog.ItemId(kind);
            preview.Enabled=model.Enabled=item;layout.Enabled=item && kind!="ItemTooltip";
            Text="Titan Data Studio · Mu76573"+(work.Dirty?"  *":"");
            status.Text=loadError!=""?loadError:list.Items.Count+UiText.Get(" 条记录    ")+(work.Dirty?work.FileCount+UiText.Get(" 个文件待保存    "):"")+
                (client==null?"":client.Path)+(server==null?"":"     ↔     "+server.Path);
            status.ToolTipText=status.Text;
        }
        int SelectedItem(){return active.Client.Value;}
        void GoToLayout()
        {
            int id=SelectedItem();
            var tips=work.Get("ItemTooltip",lang);
            if(!tips.Rows.ContainsKey(id)){MessageBox.Show(this,UiText.Get("此物品尚无提示模板，可在「物品提示模板」以相同编号新增。"));return;}
            OpenRecord("ItemTooltip",id);
        }
        void OpenRecord(string k,int id)
        {
            binding=true;
            try {kind=k;tree.SelectedNode=tree.Nodes.Find(k,true)[0];search.Clear();}
            finally{binding=false;}LoadTable(id);
        }
        void Reload()
        {
            if(!ResolvePending())return;work.Clear();LoadLanguages();
        }
        void Save()
        {
            EndEdit();
            int? id=active==null?null:(int?)active.Id;
            if(!work.Dirty)return;
            work.Save();LoadTable(id);status.Text=UiText.Get("已保存。备份目录：")+FileBatch.History;
        }
        void Add()
        {
            int id;bool clone,tips;
            var occupied=kind=="ItemSetOption"?new HashSet<int>(client.Rows.Keys.Concat(server.Rows.Keys)):null;
            int? suggested=occupied==null?null:SetMembership.SuggestId(work,lang);
            if(!Dialogs.NewId(this,kind,active==null?"":Catalog.IdText(kind,active.Id),out id,out clone,out tips,occupied,suggested))return;
            int? clientTemplate=clone?active.Client:null,serverTemplate=clone?active.Server:null;
            if(kind=="ItemSetOption")
            {
                if(!SetPartsForm.Create(this,work,lang,id,clientTemplate,serverTemplate))return;
            }
            else work.Add(kind,lang,id,clientTemplate,serverTemplate,tips);
            binding=true;search.Clear();binding=false;LoadTable(id);
        }
        void Sync(int direction)
        {
            var src=direction==1?server:client;
            var selected=active==null?null:(direction==1?active.Server:active.Client);
            if(scope.SelectedIndex==0 && direction!=2 && active!=null && work.SameNumberConflict(client,server,active.Id))
            {
                int id=active.Id;var target=direction==0?server:client;
                var a=src.Rows[id];var b=target.Rows[id];
                string msg=UiText.Get("同一移动编号 #")+id+UiText.Get(" 指向不同 Gate。")+Environment.NewLine+
                    (direction==0?UiText.Get("客户端"):UiText.Get("服务端"))+"　"+a["Name"]+"　Gate "+a["Gate"]+Environment.NewLine+
                    (direction==0?UiText.Get("服务端"):UiText.Get("客户端"))+"　"+b["Name"]+"　Gate "+b["Gate"]+Environment.NewLine+Environment.NewLine+
                    UiText.Get("将两条记录视为同一目的地，采用 Gate ")+a["Gate"]+UiText.Get(" 并同步所选方向的字段？");
                if(MessageBox.Show(this,msg,UiText.Get("核对目的地"),MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                {
                    var resolution=work.ConfirmMovePair(src,target,id,textSync.Checked);
                    LoadTable(id);Dialogs.Report(this,resolution.ToString());
                }
                return;
            }
            if(scope.SelectedIndex==0 && !selected.HasValue)throw new InvalidOperationException(UiText.Get("请先选中来源一侧的记录。"));
            int[] ids=scope.SelectedIndex==0?new[]{selected.Value}:src.Rows.Keys.ToArray();
            var targets=new List<TableDoc>();
            var missing=new List<string>();
            if(direction==2)
            {
                foreach(string l in cfg.Languages().Where(l=>!l.Equals(lang,StringComparison.OrdinalIgnoreCase)))
                {
                    if(File.Exists(Catalog.ClientPath(cfg.Root("ClientRoot"),l,kind))) targets.Add(work.Get(kind,l));
                    else missing.Add(l+UiText.Get(" 缺少 ")+kind+UiText.Get(" 表。"));
                }
                if(targets.Count==0)throw new InvalidOperationException(UiText.Get("没有可同步的其他语言文件。"));
            }
            else targets.Add(direction==0?server:client);
            Cursor=Cursors.WaitCursor;
            try
            {
                var report=work.Sync(src,targets,ids,direction!=2 && textSync.Checked,direction==2?server:src,kind=="MoveReq" && scope.SelectedIndex==1?server:null);
                LoadTable(selected);
                string message=report.ToString()+(missing.Count>0?Environment.NewLine+string.Join(Environment.NewLine,missing):"");
                Dialogs.Report(this,message);
            }finally{Cursor=Cursors.Default;}
        }
    }
    internal static class SearchText
    {
        internal static bool ContainsText(this string s,string value){return s.IndexOf(value,StringComparison.OrdinalIgnoreCase)>=0;}
    }
}
