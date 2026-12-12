using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static TitanDataStudio.UiText;

namespace TitanDataStudio
{
    internal sealed partial class MapEditor : Form
    {
        readonly Settings cfg;
        readonly MapHistory history=new MapHistory();
        readonly MapBrush brush=new MapBrush();
        readonly MapCanvas canvas=new MapCanvas();
        readonly MapViewport viewport=new MapViewport{Dock=DockStyle.Fill,Visible=false,Name="mapViewport"};
        readonly ToolStripStatusLabel status=new ToolStripStatusLabel{Spring=true,TextAlign=ContentAlignment.MiddleLeft};
        readonly ToolStripStatusLabel coords=new ToolStripStatusLabel();
        readonly ToolStrip top=new ToolStrip(),viewBar=new ToolStrip();
        readonly ToolStripDropDownButton catalog=new ToolStripDropDownButton();
        readonly ToolStripButton undo=new ToolStripButton(),redo=new ToolStripButton();
        readonly ToolStripButton plan=new ToolStripButton("2D"),scene=new ToolStripButton("3D");
        readonly ToolStripButton attr=new ToolStripButton(),objects=new ToolStripButton(),markers=new ToolStripButton();
        readonly ToolStripComboBox shading=new ToolStripComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AutoSize=false,Width=100};
        readonly Dictionary<MapTool,Button> tools=new Dictionary<MapTool,Button>();
        readonly FlowLayoutPanel left=new FlowLayoutPanel(),right=new FlowLayoutPanel();
        readonly Label summary=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(10,0,0,0)};
        readonly Label welcome=new Label{Dock=DockStyle.Fill,BackColor=Color.FromArgb(22,31,42),ForeColor=Color.White,
            TextAlign=ContentAlignment.MiddleCenter};
        readonly List<ToolStripItem> requireMap=new List<ToolStripItem>();
        static readonly Color Ink=Color.FromArgb(30,50,73),Accent=Color.FromArgb(0,116,124);
        MapDocument Doc {get{return history.Current;}}
        string project;
        bool three;
        int modelSlot=-1;
        object selected;
        bool busy;

        internal MapEditor(Settings settings)
        {
            cfg=settings;Name="mapEditor";
            Font=new Font("Microsoft YaHei UI",9);AutoScaleMode=AutoScaleMode.Dpi;KeyPreview=true;
            ClientSize=new Size(1330,810);MinimumSize=new Size(1000,654);
            StartPosition=FormStartPosition.CenterParent;
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=5,Padding=Padding.Empty,Margin=Padding.Empty};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,272));
            foreach(int height in new[]{41,34,38,0,28})
                grid.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
            Controls.Add(grid);
            foreach(var strip in new[]{top,viewBar})
            {
                strip.Font=Font;strip.GripStyle=ToolStripGripStyle.Hidden;strip.Dock=DockStyle.Fill;
                strip.Padding=new Padding(7,3,7,3);strip.RenderMode=ToolStripRenderMode.System;
                strip.AutoSize=false;strip.BackColor=Color.White;
            }
            grid.Controls.Add(top,0,0);grid.SetColumnSpan(top,3);
            grid.Controls.Add(summary,0,1);grid.SetColumnSpan(summary,3);
            summary.BackColor=Ink;summary.ForeColor=Color.White;summary.Margin=Padding.Empty;
            grid.Controls.Add(viewBar,0,2);grid.SetColumnSpan(viewBar,3);
            foreach(var p in new[]{left,right})
            {
                p.Dock=DockStyle.Fill;p.Margin=Padding.Empty;p.AutoScroll=true;p.Padding=new Padding(7,5,4,10);
                p.BackColor=Color.FromArgb(240,244,248);
            }
            grid.Controls.Add(left,0,3);grid.Controls.Add(right,2,3);
            var view=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            view.Controls.AddRange(new Control[]{welcome,canvas,viewport});
            grid.Controls.Add(view,1,3);
            welcome.Text=T("新建地图、打开工程，或从运行包载入一张地图。","Create a world, open a project or load an installed world.");
            var bottom=new StatusStrip{Dock=DockStyle.Fill,SizingGrip=false,BackColor=Color.White};
            bottom.Items.Add(status);bottom.Items.Add(coords);
            grid.Controls.Add(bottom,0,4);grid.SetColumnSpan(bottom,3);
            SetupActions();SetupTools();Wire(canvas);Wire(viewport);
            FormClosing+=(s,e)=>{if(!Resolve())e.Cancel=true;};
            FormClosed+=(s,e)=>MapStorage.Cleanup();
            RefreshHeader();
            Shown+=(s,e)=>Try(()=>{
                if(Doc!=null)return;
                var available=ReloadCatalog();
                if(available.Count>0)LoadInstalled(available.ContainsKey(124)?124:available.Keys.Min());
            });
        }

        void Try(Action action)
        {
            if(busy)return;
            try{busy=true;action();}
            catch(Exception ex)
            {
                MouseCaptureEnd();status.Text=ex.Message;
                MessageBox.Show(this,ex.Message,T("地图编辑器","Map editor"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally{busy=false;UseWaitCursor=false;}
        }

        ToolStripButton ActionOn(ToolStrip strip,string title,Action action,bool needsDoc=true,ToolStripButton button=null)
        {
            var b=button??new ToolStripButton();b.Text=title;b.DisplayStyle=ToolStripItemDisplayStyle.Text;
            b.Padding=new Padding(4,0,4,0);b.Click+=(s,e)=>Try(action);
            strip.Items.Add(b);if(needsDoc)requireMap.Add(b);return b;
        }

        void SetupActions()
        {
            ActionOn(top,T("新建","New"),NewMap,false).Name="mapNew";
            ActionOn(top,T("打开工程","Open"),Open,false).Name="mapOpen";
            string example=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"Examples\Windbell\Windbell.ttworld");
            if(File.Exists(example))ActionOn(top,T("风铃屿示例","Example"),()=>{
                if(!Resolve())return;
                Bind(MapStorage.Open(example),null,true);SetView(true);
            },false).Name="mapExample";
            catalog.Text=T("载入地图","Installed maps");catalog.DropDownOpening+=(s,e)=>Try(()=>ReloadCatalog());top.Items.Add(catalog);
            ActionOn(top,T("保存","Save"),()=>Save(false)).Name="mapSave";
            ActionOn(top,T("另存为","Save as"),()=>Save(true));
            top.Items.Add(new ToolStripSeparator());
            ActionOn(top,T("撤销","Undo"),()=>Step(true),true,undo);
            ActionOn(top,T("重做","Redo"),()=>Step(false),true,redo);
            top.Items.Add(new ToolStripSeparator());
            ActionOn(top,T("地图设置","Settings"),()=>Properties(null));
            var images=new ToolStripDropDownButton(T("图层 PNG","Layer PNG"));top.Items.Add(images);requireMap.Add(images);
            foreach(var layer in (MapLayer[])Enum.GetValues(typeof(MapLayer)))
            {
                var menu=new ToolStripMenuItem(new[]{T("高度","Height"),T("光照","Light"),"ATT",T("底层索引","Base tile"),
                    T("表层索引","Top tile"),T("混合权重","Blend") }[(int)layer]);
                menu.DropDownItems.Add(T("导入","Import"),null,(s,e)=>Try(()=>Layer(layer,true)));
                menu.DropDownItems.Add(T("导出","Export"),null,(s,e)=>Try(()=>Layer(layer,false)));
                images.DropDownItems.Add(menu);
            }
            images.DropDownItems.Add(T("导出地表预览","Export terrain preview"),null,(s,e)=>Try(Overview));
            images.DropDownItems.Add(T("生成小地图资源","Generate minimap"),null,(s,e)=>Try(MiniMap));
            ActionOn(top,T("检查","Check"),CheckWorld).Name="mapCheck";
            var export=ActionOn(top,T("双端导出","Export package"),Export);
            export.BackColor=Accent;export.ForeColor=Color.White;export.Name="mapExport";
            ActionOn(viewBar,"2D",()=>SetView(false),true,plan);
            ActionOn(viewBar,"3D",()=>SetView(true),true,scene);
            ActionOn(viewBar,T("复位","Reset"),()=>{if(three){viewport.Bind(Doc);viewport.Selected=selected;}else canvas.ResetView();});
            ActionOn(viewBar,T("定位","Go to"),Goto);
            viewBar.Items.Add(new ToolStripSeparator());
            shading.Items.AddRange(new object[]{T("地表","Surface"),T("高度","Height"),T("光照","Light")});
            shading.SelectedIndex=0;
            shading.SelectedIndexChanged+=(s,e)=>{canvas.Mode=shading.SelectedIndex;canvas.UpdateTerrain();};
            viewBar.Items.Add(shading);
            var grid=ActionOn(viewBar,T("网格","Grid"),()=>{
                viewport.ShowGrid=canvas.ShowGrid=!canvas.ShowGrid;canvas.Invalidate();viewport.Invalidate();
            });
            grid.CheckOnClick=true;
            var buttons=new[]{attr,objects,markers};
            string[] labels={T("碰撞","Collision"),T("物件","Objects"),T("门与刷点","Gates / spawns")};
            for(int i=0;i<3;i++)
            {
                ActionOn(viewBar,labels[i],Layers,true,buttons[i]);buttons[i].CheckOnClick=true;buttons[i].Checked=i!=0;
            }
            Layers();
            var controls=new ToolStripLabel{Text=T("滚轮缩放  ·  中键平移  ·  3D 右键旋转","Wheel zoom   •   Middle pan   •   RMB orbit in 3D"),
                ForeColor=Color.SlateGray,Alignment=ToolStripItemAlignment.Right};viewBar.Items.Add(controls);
        }
        void Layers()
        {
            viewport.ShowAttr=canvas.ShowAttr=attr.Checked;
            viewport.ShowObjects=canvas.ShowObjects=objects.Checked;
            viewport.ShowMarkers=canvas.ShowMarkers=markers.Checked;
            canvas.UpdateTerrain();viewport.Invalidate();
        }

        Dictionary<int,string> ReloadCatalog()
        {
            catalog.DropDownItems.Clear();
            var available=MapDeployment.Catalog(cfg);
            foreach(var entry in available.OrderBy(x=>x.Key))
                catalog.DropDownItems.Add(entry.Key+"    "+entry.Value,null,(s,e)=>Try(()=>{if(Resolve())LoadInstalled(entry.Key);}));
            return available;
        }

        internal void LoadInstalled(int id)
        {
            UseWaitCursor=true;
            Bind(MapCommands.Load(cfg,id),null,true);
            UseWaitCursor=false;
        }

        internal void Bind(MapDocument map,string file,bool saved)
        {
            history.Reset(map,saved);project=file;selected=null;welcome.Hide();browserIndex=0;
            coords.Text="";boxGesture=false;
            canvas.Bind(map);viewport.Bind(map);
            modelSlot=-1;brush.Slot=0;brush.Elevation=map.Height[128*256+128];
            SetView(false);Choose(MapTool.Select);
            RefreshHeader();
        }
        void RefreshHeader()
        {
            Text=(history.Dirty?"* ":"")+(Doc==null?"":Doc.NameChn+"  ·  ")+T("地图编辑器","Map editor")+"  |  Titan Data Studio";
            summary.Text=Doc==null?T("地图编辑器","Map editor"):MapCommands.Summary(Doc);
            foreach(var i in requireMap)i.Enabled=Doc!=null;
            undo.Enabled=history.CanUndo;redo.Enabled=history.CanRedo;
            left.Enabled=right.Enabled=Doc!=null;
        }
        internal void SetView(bool use3D)
        {
            three=use3D;scene.Checked=three;plan.Checked=!three;shading.Enabled=!three;
            viewport.Visible=three;canvas.Visible=!three;
            if(three){viewport.BringToFront();viewport.Focus();}else{canvas.BringToFront();canvas.Focus();}
            if(Doc!=null)Inspector();
        }
        void Goto()
        {
            int x=128,y=128;
            using(var f=new MapDialog(T("定位坐标","Go to cell")))
            {
                f.Number("X",128,0,255,v=>x=v);f.Number("Y",128,0,255,v=>y=v);
                if(f.Confirm(this))FocusAt(x+.5f,y+.5f);
            }
        }
        void FocusAt(float x,float y){canvas.FocusAt(x,y);viewport.FocusAt(x,y);}
        bool Resolve()
        {
            if(!history.Dirty)return true;
            var answer=MessageBox.Show(this,T("保存当前地图工程的修改？","Save the current map project?"),
                Text,MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            if(answer==DialogResult.No)return true;
            if(answer!=DialogResult.Yes)return false;
            try{return Save(false);}catch(Exception ex){MessageBox.Show(this,ex.Message);return false;}
        }

        void NewMap()
        {
            if(!Resolve())return;
            int id=MapDeployment.FreeId(cfg);
            if(id<0)throw new InvalidOperationException(T("没有可用地图编号。","No free world ID."));
            string cn="",en="";int mode=0;
            using(var f=new MapDialog(T("新建地图","New world")))
            {
                f.Hint(T("自动避开已注册与已占用的目录。新建地图为 256 × 256 格，入口位于中心。",
                    "IDs skip occupied folders and registered maps. The 256 × 256 grid starts with a central entry."));
                f.Number(T("地图编号","World ID"),id,82,127,v=>id=v);
                f.Field(T("中文名","Chinese name"),"新地图 "+id,v=>cn=v);
                f.Field(T("英文名","English name"),"World "+id,v=>en=v);
                var modes=new List<string>{T("空白草地","Blank grass"),T("空白泥地","Blank earth"),T("从灰度图创建","From height image")};
                modes.Add(T("从 S6 World 目录导入","Import an S6 World folder"));
                if(Doc!=null)
                {
                    modes.Add(T("仅复制当前场景","Clone scene only"));
                    modes.Add(T("复制场景、传送门和刷点","Clone scene, gates and spawns"));
                }
                f.Choice(T("起始地形","Terrain"),modes.ToArray(),v=>mode=v);
                f.Hint(T("新图使用独立门号与菜单。导入场景后请核对重生位置。","New worlds receive their own gates and menu entry. Review the arrival after importing."));
                if(!f.Confirm(this))return;
            }
            if(mode==5){Bind(MapCommands.Clone(cfg,Doc,id,cn,en),null,false);return;}
            var m=MapCommands.New(cfg,id,cn,en);
            if(mode==1)m.Tile=Enumerable.Repeat((byte)2,65536).ToArray();
            if(mode==2)
            {
                string path=PickFile("PNG|*.png");if(path==null)return;
                MapLayers.Import(m,MapLayer.Height,path);
            }
            if(mode==3)
            {
                using(var d=new FolderBrowserDialog{Description=T("选择 WorldN 文件夹，旁边需有配套的 ObjectN。","Select WorldN with its sibling ObjectN folder.")})
                {
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    MapStorage.ImportScene(m,d.SelectedPath,cfg.Root("ClientRoot"));
                    MapCommands.PlaceEntry(m);
                }
            }
            if(mode==4)
            {
                var copy=Doc.Snapshot();
                copy.Id=m.Id;copy.NameChn=m.NameChn;copy.NameEng=m.NameEng;copy.EntryGate=m.EntryGate;copy.MoveId=m.MoveId;
                copy.IsNew=true;copy.SourceHash=null;copy.ExportHash=null;copy.OpenedHash=null;
                copy.Gates=m.Gates;copy.Spawns.Clear();
                var entry=Doc.Gates.FirstOrDefault(g=>g.Id==Doc.EntryGate);
                if(entry!=null)
                {
                    var dest=copy.Gates[0];dest.X=entry.X;dest.X2=entry.X2;dest.Y=entry.Y;dest.Y2=entry.Y2;
                }
                m=copy;
            }
            Bind(m,null,false);
        }

        string PickFile(string filter)
        {
            using(var d=new OpenFileDialog{Filter=filter,RestoreDirectory=true})return d.ShowDialog(this)==DialogResult.OK?d.FileName:null;
        }
        void Open()
        {
            if(!Resolve())return;
            string file=PickFile("Titan World|*.ttworld");if(file==null)return;
            Bind(MapStorage.Open(file),file,true);
        }
        bool Save(bool saveAs)
        {
            string path=project;
            if(path==null || saveAs)
                using(var d=new SaveFileDialog{Filter="Titan World|*.ttworld",DefaultExt="ttworld",FileName="World"+Doc.Id+".ttworld",RestoreDirectory=true})
                {
                    if(d.ShowDialog(this)!=DialogResult.OK)return false;path=d.FileName;
                }
            MapStorage.Save(Doc,path);project=path;history.MarkSaved();RefreshHeader();
            status.Text=T("已保存工程  ","Saved project  ")+path;return true;
        }

        void CheckWorld()
        {
            MapCommands.Validate(cfg,Doc);
            MessageBox.Show(this,MapCommands.Summary(Doc)+Environment.NewLine+T("资源与双端配置检查通过。","Assets and client/server configuration passed."),
                T("检查结果","Check results"),MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        void Export()
        {
            using(var d=new FolderBrowserDialog{Description=T("选择父目录。将生成新的双端补丁文件夹，不直接写入运行包。",
                "Select a parent folder for a new client/server package. Installed files are untouched.")})
            {
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                string path=Path.Combine(d.SelectedPath,"World"+Doc.Id+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                UseWaitCursor=true;MapCommands.Export(cfg,Doc,path);UseWaitCursor=false;
                status.Text=path;
                MessageBox.Show(this,T("双端补丁已导出。请先备份，在测试副本中合并 Client 和 Server。导出后保存工程可记录此次配置版本。",
                    "Package created. Back up and merge Client and Server into test copies. Save the project to record this version.")+
                    Environment.NewLine+path,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
        }
        void Layer(MapLayer layer,bool import)
        {
            string name=layer==MapLayer.Height && Doc.Height24?"Height24_RGB":layer.ToString();
            if(import)
            {
                if(layer==MapLayer.Height && Doc.Height24 && MessageBox.Show(this,T("当前为 24 位高度。请使用 RGB 编码的高度图（RGB 整数减 500），继续？",
                    "This map uses packed RGB height (RGB integer minus 500). Continue?"),Text,MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                string path=PickFile("PNG|*.png");if(path==null)return;
                var m=Doc.Snapshot();MapLayers.Import(m,layer,path);Commit(m,null,false);
            }
            else using(var d=new SaveFileDialog{Filter="PNG|*.png",FileName=name+".png"})
                if(d.ShowDialog(this)==DialogResult.OK)
                    using(var image=MapLayers.Image(Doc,layer))image.Save(d.FileName,ImageFormat.Png);
        }
        void Overview()
        {
            using(var d=new SaveFileDialog{Filter="PNG|*.png",FileName="World"+Doc.Id+".png"})
                if(d.ShowDialog(this)==DialogResult.OK)
                    using(var image=canvas.RenderMap(false,0,4))image.Save(d.FileName,ImageFormat.Png);
        }
        void MiniMap()
        {
            if(MessageBox.Show(this,T("用当前地表生成 512 × 512 的 mini_map.OZT？已有小地图将被替换，后续修改地形需重新生成。",
                "Generate a 512 × 512 mini_map.OZT from this terrain? This replaces any existing minimap. Regenerate after terrain edits."),
                Text,MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            var m=Doc.Snapshot();
            using(var image=canvas.RenderMap(false,0,2))MapStorage.MiniMap(m,image);
            Commit(m,null,true);
        }
    }
}
