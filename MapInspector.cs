using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static TitanDataStudio.UiText;

namespace TitanDataStudio
{
    internal sealed partial class MapEditor
    {
        readonly NumericUpDown radius=new NumericUpDown(),strength=new NumericUpDown();
        readonly PictureBox preview=new PictureBox{Width=232,Height=136,SizeMode=PictureBoxSizeMode.Zoom,
            BackColor=Color.FromArgb(22,31,42),Margin=new Padding(3,5,3,7)};
        readonly CheckBox snap=new CheckBox{AutoSize=true,Checked=true,Text=T("随地形高度移动","Follow terrain height")};
        readonly CheckBox center=new CheckBox{AutoSize=true,Text=T("吸附格子中心","Snap to cell center")};
        readonly Label detail=new Label{AutoSize=true,MaximumSize=new Size(232,0),Margin=new Padding(4,4,0,6)};
        int browserIndex;
        bool rebuilding;

        static void Heading(FlowLayoutPanel panel,string title)
        {
            panel.Controls.Add(new Label{Text=title,ForeColor=Ink,Width=panel.Width<215?151:228,Height=26,
                TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(4,4,0,2)});
        }

        Button SmallButton(FlowLayoutPanel panel,string label,int width,Action click)
        {
            var b=new Button{Text=label,Width=width,Height=31,Margin=new Padding(2),BackColor=Color.White,
                FlatStyle=FlatStyle.Flat,ForeColor=Ink,AutoEllipsis=true,UseVisualStyleBackColor=false};
            b.FlatAppearance.BorderColor=Color.FromArgb(211,221,231);
            b.Click+=(s,e)=>Try(click);panel.Controls.Add(b);return b;
        }

        void SetupTools()
        {
            left.Width=190;right.Width=272;
            void Tool(MapTool tool,string label,bool wide=false)
            {
                var b=SmallButton(left,label,wide?152:74,()=>Choose(tool));b.Name="tool"+tool;tools.Add(tool,b);
            }
            Heading(left,T("场景","Scene"));
            Tool(MapTool.Select,T("选择 / 移动","Select / move"),true);
            Tool(MapTool.Object,T("放置物件","Place object"),true);
            Heading(left,T("地形与材质","Terrain"));
            Tool(MapTool.Raise,T("抬高","Raise"));Tool(MapTool.Lower,T("降低","Lower"));
            Tool(MapTool.Flatten,T("平整","Flatten"));Tool(MapTool.Smooth,T("平滑","Smooth"));
            Tool(MapTool.Tile,T("铺地","Paint"));Tool(MapTool.Blend,T("混合","Blend"));
            Tool(MapTool.Light,T("绘制光照","Paint light"),true);
            Heading(left,T("通行属性","Collision"));
            Tool(MapTool.Walk,T("通行","Walk"));Tool(MapTool.Safe,T("安全区","Safe"));
            Tool(MapTool.Block,T("阻挡 4","Block 4"));Tool(MapTool.Wall,T("阻挡 8","Wall 8"));
            Heading(left,T("角色与传送","Actors & gates"));
            Tool(MapTool.Npc,"NPC");Tool(MapTool.Monsters,T("刷怪","Mobs"));
            Tool(MapTool.Entry,T("移动重生区","Respawn area"),true);
            Tool(MapTool.Gate,T("落点","Arrival"));Tool(MapTool.Portal,T("传送门","Portal"));
            Heading(left,T("笔刷","Brush"));
            void Slider(string name,NumericUpDown n,int min,int max,int value,Action<int> change)
            {
                left.Controls.Add(new Label{Text=name,AutoSize=false,Width=76,Height=26,TextAlign=ContentAlignment.MiddleLeft});
                n.Width=67;n.Minimum=min;n.Maximum=max;n.Value=value;n.ValueChanged+=(s,e)=>change((int)n.Value);left.Controls.Add(n);
            }
            Slider(T("半径","Radius"),radius,0,40,brush.Radius,v=>brush.Radius=v);
            Slider(T("强度 %","Power %"),strength,1,100,brush.Strength,v=>brush.Strength=v);
            preview.Disposed+=(s,e)=>{if(preview.Image!=null)preview.Image.Dispose();};
        }

        internal void Choose(MapTool tool)
        {
            brush.Tool=tool;
            foreach(var pair in tools)
            {
                bool active=pair.Key==tool;
                pair.Value.BackColor=active?Accent:Color.White;
                pair.Value.ForeColor=active?Color.White:Ink;
            }
            if(tool>=MapTool.Walk && tool<=MapTool.Safe)attr.Checked=true;
            else if(brush.IsPaint)attr.Checked=false;
            if(tool>=MapTool.Npc)markers.Checked=true;
            if(tool==MapTool.Object)objects.Checked=true;
            Layers();
            radius.Enabled=brush.IsPaint;
            strength.Enabled=tool==MapTool.Raise || tool==MapTool.Lower || tool==MapTool.Smooth ||
                tool==MapTool.Light || tool==MapTool.Blend;
            if(tool!=MapTool.Select)SetSelection(null);
            canvas.Radius=-1;viewport.Brush(PointF.Empty,-1);
            status.Text=tool==MapTool.Select?T("拖动移动，双击编辑。Shift 框选批量变换，Ctrl+D 复制，Del 删除。","Drag to move, double-click to edit. Shift-drag for groups, Ctrl+D duplicates, Del removes."):
                brush.IsArea?T("拖出矩形设置区域，单击可指定一个格子。","Drag an area or click a single cell."):
                brush.IsPaint?T("按住左键绘制。Alt + 单击取样高度、材质或光照。","Drag to paint. Alt + click samples height, material or light."):
                T("单击地面放置。","Click the ground to place.");
            Inspector();
        }

        void Hint(string text)
        {
            right.Controls.Add(new Label{Text=text,AutoSize=true,MaximumSize=new Size(228,0),Margin=new Padding(4,7,5,7),
                ForeColor=Color.FromArgb(60,79,98)});
        }
        void ClearInspector()
        {
            foreach(var c in new Control[]{preview,snap,center,detail,scatter,boxBrush})right.Controls.Remove(c);
            if(preview.Image!=null){preview.Image.Dispose();preview.Image=null;}
            while(right.Controls.Count!=0)right.Controls[0].Dispose();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                foreach(var c in new Control[]{preview,snap,center,detail,scatter,boxBrush})c.Dispose();
            }
            base.Dispose(disposing);
        }
        void Inspector()
        {
            if(Doc==null || rebuilding)return;
            rebuilding=true;right.SuspendLayout();
            try
            {
                ClearInspector();
                right.AutoScrollPosition=Point.Empty;
                Heading(right,tools[brush.Tool].Text);
                if(brush.IsPaint){right.Controls.Add(boxBrush);right.SetFlowBreak(boxBrush,true);}
                switch(brush.Tool)
                {
                    case MapTool.Select:
                        SelectionPanel();break;
                    case MapTool.Object:case MapTool.Tile:case MapTool.Blend:
                        AssetPanel(brush.Tool==MapTool.Object);break;
                    case MapTool.Flatten:
                        Hint(T("目标高度（MU 单位）","Target height (MU units)"));
                        var elevation=new NumericUpDown{Width=160,Minimum=Doc.Height24?-500:0,
                            Maximum=Doc.Height24?16776715:382.5m,DecimalPlaces=1,Increment=Doc.Height24?1:1.5m};
                        elevation.Value=Math.Max(elevation.Minimum,Math.Min(elevation.Maximum,(decimal)brush.Elevation));
                        brush.Elevation=(float)elevation.Value;
                        elevation.ValueChanged+=(s,e)=>brush.Elevation=(float)elevation.Value;
                        right.Controls.Add(elevation);
                        Hint(T("Alt + 单击地面可吸取当前高度。","Alt + click the ground to sample a height."));break;
                    case MapTool.Light:
                        var color=SmallButton(right,T("选择颜色…","Light color…"),228,()=>{
                            using(var d=new ColorDialog{Color=Color.FromArgb(brush.Tint),FullOpen=true})
                            if(d.ShowDialog(this)==DialogResult.OK){brush.Tint=d.Color.ToArgb();Inspector();}
                        });
                        color.BackColor=Color.FromArgb(brush.Tint);color.ForeColor=color.BackColor.GetBrightness()<.6?Color.White:Color.Black;
                        Hint(T("光照单独存为无损图层。客户端导出使用 OZJ。","Lighting stays lossless in the project. Client export uses OZJ."));break;
                    default:
                        if(brush.Tool>=MapTool.Walk && brush.Tool<=MapTool.Safe)
                            Hint(T("绿色为安全区，红色为阻挡 4，紫色为阻挡 8。通行笔刷清除这三项，保留其它标志。","Green is safe, red is block 4, purple is wall 8. Walk clears these flags only."));
                        else if(brush.IsPaint)
                            Hint(T("地形按 256 × 256 采样。改变地形后，可选中物件并用「贴地」重新放置。","Terrain uses 256 × 256 samples. Use Ground on selected objects after sculpting."));
                        else if(brush.Tool==MapTool.Entry)
                            Hint(T("拖动定义新的重生区。M 菜单也会同步使用这里。","Drag to relocate the arrival and respawn area."));
                        else if(brush.Tool==MapTool.Gate || brush.Tool==MapTool.Portal)
                            Hint(T("先设落点，再把传送门的目标设为落点编号。","Create an arrival first, then target its ID with a portal."));
                        else Hint(T("使用 Monster.txt 中已有的角色编号。群怪区域要避开安全区和阻挡格。","Use IDs from Monster.txt. Mob areas must avoid safe and blocked cells."));
                        break;
                }
                if(brush.Tool!=MapTool.Select)SmallButton(right,T("返回选择工具   Esc","Select tool   Esc"),229,()=>Choose(MapTool.Select));
                if(three)
                {
                    Heading(right,T("小地图  ·  单击定位","Click map to navigate"));
                    var mini=new PictureBox{Width=158,Height=158,Margin=new Padding(38,1,0,0),Cursor=Cursors.Hand,
                        Image=canvas.RenderMap(false,0,1),SizeMode=PictureBoxSizeMode.StretchImage};
                    mini.Disposed+=(s,e)=>mini.Image?.Dispose();
                    mini.MouseDown+=(s,e)=>FocusAt(e.X*256f/mini.Width,e.Y*256f/mini.Height);
                    right.Controls.Add(mini);right.SetFlowBreak(mini,true);
                }
                if(brush.Tool!=MapTool.Object && brush.Tool!=MapTool.Tile && brush.Tool!=MapTool.Blend)
                {
                    Heading(right,T("地图信息","World"));
                    Hint("ID "+Doc.Id+"    World"+(Doc.Id+1)+"    M #"+Doc.MoveId+
                        "\n"+T("重生门 #","Respawn gate #")+Doc.EntryGate+"    "+Doc.NameEng);
                    SmallButton(right,T("定位重生点","Go to respawn"),229,()=>{
                        var entry=Doc.Gates.FirstOrDefault(g=>g.Id==Doc.EntryGate);
                        if(entry!=null)FocusAt((entry.X+entry.X2+1)/2f,(entry.Y+entry.Y2+1)/2f);
                    });
                }
            }
            finally{right.ResumeLayout();rebuilding=false;}
        }

        void SelectionPanel()
        {
            detail.Text=selected==null?T("点选地图上的标记，或从清单中选择。","Pick on the map or select a row below."):Describe(selected);
            right.Controls.Add(detail);right.SetFlowBreak(detail,true);
            if(selected!=null)
            {
                SmallButton(right,T("属性","Edit"),73,()=>Properties(selected));
                SmallButton(right,T("复制","Copy"),73,Duplicate);
                SmallButton(right,T("删除","Delete"),73,DeleteSelection);
                var model=selected as MapObject;
                if(model!=null)
                {
                    SmallButton(right,T("贴地","Ground"),73,()=>Transform(o=>o.Z=Doc.Elevation(o.X/100,o.Y/100)));
                    SmallButton(right,T("转 15°","Turn 15°"),73,()=>Transform(o=>o.RZ=(o.RZ+15)%360));
                    SmallButton(right,T("同款","Reuse"),73,()=>{modelSlot=model.Type;Choose(MapTool.Object);});
                    SmallButton(right,T("估算底部碰撞","Estimate footprint"),228,()=>Footprint(model));
                    right.Controls.Add(snap);right.Controls.Add(center);right.SetFlowBreak(center,true);
                }
            }
            Heading(right,T("场景清单","Scene list"));
            var group=new ComboBox{Width=230,DropDownStyle=ComboBoxStyle.DropDownList};
            group.Items.AddRange(new[]{T("传送与落点","Gates"),T("NPC 和刷怪","Spawns"),T("场景物件","Objects")});
            group.SelectedIndex=browserIndex;right.Controls.Add(group);
            var list=new ListBox{Width=230,Height=179,IntegralHeight=false,HorizontalScrollbar=true};
            right.Controls.Add(list);
            var entries=new List<object>();
            void Fill()
            {
                browserIndex=group.SelectedIndex;entries.Clear();list.BeginUpdate();list.Items.Clear();
                if(browserIndex==0)entries.AddRange(Doc.Gates);
                else if(browserIndex==1)entries.AddRange(Doc.Spawns);
                else entries.AddRange(Doc.Objects);
                list.Items.AddRange(entries.Select(v=>(object)TitleFor(v)).ToArray());
                list.SelectedIndex=entries.IndexOf(selected);
                list.EndUpdate();
            }
            Fill();
            group.SelectedIndexChanged+=(s,e)=>Fill();
            list.DoubleClick+=(s,e)=>Try(()=>{
                if(list.SelectedIndex<0)return;
                object item=entries[list.SelectedIndex];SetSelection(item);
                var point=Position(item);FocusAt(point.X,point.Y);Inspector();
            });
            Hint(T("双击清单可定位并选中。","Double-click a row to locate and select."));
        }
        void AssetPanel(bool model)
        {
            int length=model?160:MapStorage.Tiles.Length;
            string PathAt(int i){return model?Doc.ObjectFile(MapStorage.ModelName(i)):Doc.WorldFile(MapStorage.Tiles[i]+".ozj");}
            var slots=Enumerable.Range(0,length).Where(i=>File.Exists(PathAt(i))).ToList();
            var list=new ListBox{Width=230,Height=190,IntegralHeight=false};
            right.Controls.Add(preview);
            right.Controls.Add(list);
            foreach(int i in slots)list.Items.Add(i.ToString("000")+"    "+(model?MapStorage.ModelName(i):MapStorage.Tiles[i]));
            void SelectAsset()
            {
                if(preview.Image!=null){preview.Image.Dispose();preview.Image=null;}
                if(list.SelectedIndex<0){if(model)modelSlot=-1;else brush.Slot=-1;return;}
                int i=slots[list.SelectedIndex];
                if(model)modelSlot=i;else brush.Slot=i;
                try
                {
                    preview.Image=model?new AssetScene(PathAt(i),cfg.Root("ClientRoot")){UseGlow=false}.Render(232,136):AssetImages.Read(PathAt(i));
                }
                catch(Exception ex){status.Text=ex.Message;}
            }
            list.SelectedIndex=slots.Count==0?-1:Math.Max(0,slots.IndexOf(model?modelSlot:brush.Slot));
            SelectAsset();list.SelectedIndexChanged+=(s,e)=>SelectAsset();
            SmallButton(right,T("导入新资源","Import new"),113,()=>{
                int free=Enumerable.Range(0,length).FirstOrDefault(i=>!slots.Contains(i));
                if(slots.Count==length)throw new InvalidOperationException(T("没有空闲槽位。","No free slot."));
                ImportAsset(model,free);
            });
            SmallButton(right,T("替换选中项","Replace"),112,()=>{
                int index=list.SelectedIndex;
                if(index>=0 && MessageBox.Show(this,T("替换资源会影响所有使用这个槽位的位置。继续？","Replace this slot everywhere it is used?"),
                    Text,MessageBoxButtons.OKCancel)==DialogResult.OK)ImportAsset(model,slots[index]);
            });
            if(model)
            {
                right.Controls.Add(center);
                right.SetFlowBreak(center,true);right.Controls.Add(scatter);
                Hint(T("导入 Object BMD 和同目录贴图后，单击地面放置。","Import a BMD with its textures alongside, then click the terrain to place."));
            }
            else Hint(T("单击或拖动绘制。导入新纹理会自动选取空槽。","Click or drag to paint. New textures use an available slot."));
        }
        void ImportAsset(bool model,int slot)
        {
            string path=PickFile(model?"BMD|*.bmd":"Image|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.ozj;*.ozt;*.ozb");
            if(path==null)return;
            var m=Doc.Snapshot();
            if(model){MapStorage.ImportModel(m,slot,path);modelSlot=slot;}
            else{MapStorage.ImportTile(m,slot,path);brush.Slot=slot;}
            Commit(m,null,true);
        }
    }
}
