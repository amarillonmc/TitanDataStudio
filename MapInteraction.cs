using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static TitanDataStudio.UiText;

namespace TitanDataStudio
{
    internal sealed partial class MapEditor
    {
        PointF origin;
        Point lastCell;
        Control gesture;
        MapDocument baseline;
        object dragItem;

        static PointF Position(object item)
        {
            if(item is MapObject o)return new PointF(o.X/100,o.Y/100);
            if(item is MapGate g)return new PointF((g.X+g.X2+1)*.5f,(g.Y+g.Y2+1)*.5f);
            var s=(MapSpawn)item;
            return s.Kind==0?new PointF(s.X+.5f,s.Y+.5f):new PointF((s.X+s.X2+1)*.5f,(s.Y+s.Y2+1)*.5f);
        }
        string TitleFor(object item)
        {
            var p=Position(item);
            string xy="   ("+(int)p.X+", "+(int)p.Y+")";
            if(item is MapObject o)return "Object "+o.Type+xy;
            if(item is MapSpawn s)return (s.Kind==0?"NPC ":T("怪物 ","Mob "))+s.Type+xy;
            var g=(MapGate)item;
            return "#"+g.Id+(g.Id==Doc.EntryGate?T(" 重生"," Spawn"):g.Kind==1?" → "+g.Target:T(" 落点"," Arrival"))+xy;
        }
        string Describe(object item)
        {
            string title=TitleFor(item);
            if(item is MapObject o)return title+string.Format("\nZ  {0:0.##}    RZ  {1:0.##}°    × {2:0.##}",o.Z,o.RZ,o.Scale);
            if(item is MapSpawn s && s.Kind==1)return title+"  × "+s.Count;
            return title;
        }
        void SetSelection(object item)
        {
            selected=canvas.Selected=item;viewport.Selected=item;
            if(item!=null)
            {
                browserIndex=item is MapGate?0:item is MapSpawn?1:2;
                detail.Text=Describe(item);
            }
            viewport.Invalidate();canvas.Invalidate();
        }

        static object Equivalent(MapDocument old,object item,MapDocument next)
        {
            if(item is MapGate g)return next.Gates[old.Gates.IndexOf(g)];
            if(item is MapObject o)return next.Objects[old.Objects.IndexOf(o)];
            if(item is MapSpawn s)return next.Spawns[old.Spawns.IndexOf(s)];
            return null;
        }
        void ApplyChange(bool assets,object item)
        {
            canvas.Map=Doc;canvas.UpdateTerrain(assets);
            viewport.UpdateDocument(Doc,assets);SetSelection(item);
            RefreshHeader();
        }
        void Commit(MapDocument next,object item,bool assets)
        {
            history.Commit(next);ApplyChange(assets,item);Inspector();
        }
        internal void Step(bool backward)
        {
            if(gesture!=null || !(backward?history.CanUndo:history.CanRedo))return;
            var old=Doc;history.Step(backward);
            bool assets=old.Assets.Count!=Doc.Assets.Count || old.Assets.Any(p=>!Doc.Assets.TryGetValue(p.Key,out var path) || p.Value!=path);
            ApplyChange(assets,null);Inspector();
        }
        void Properties(object item)
        {
            var m=Doc.Snapshot();
            object copy=Equivalent(Doc,item,m);
            if(MapDialog.Properties(this,m,copy,cfg))Commit(m,copy,false);
        }

        void Transform(Action<MapObject> transform)
        {
            if(!(selected is MapObject))return;
            var m=Doc.Snapshot();var obj=(MapObject)Equivalent(Doc,selected,m);
            transform(obj);Commit(m,obj,false);
        }

        void DeleteSelection()
        {
            if(selected==null)return;
            var m=Doc.Snapshot();object copy=Equivalent(Doc,selected,m);
            if(copy is MapObject obj)m.Objects.Remove(obj);
            if(copy is MapSpawn s)m.Spawns.Remove(s);
            if(copy is MapGate g)
            {
                if(g.Id==Doc.EntryGate || Doc.Gates.Any(p=>p.Target==g.Id))
                    throw new InvalidOperationException(T("此门为重生点或仍被引用。","This is the respawn gate or a referenced gate."));
                m.Gates.Remove(g);
            }
            Commit(m,null,false);
        }

        int NextGate(MapDocument m)
        {
            int id=MapDeployment.FreeGate(cfg,m);
            if(id<1)throw new InvalidOperationException(T("门表已满。","No free gate."));
            return id;
        }

        void Duplicate()
        {
            if(selected==null)return;
            var m=Doc.Snapshot();object copy;
            if(selected is MapObject obj){var o=obj.Copy();copy=o;m.Objects.Add(o);}
            else if(selected is MapSpawn spawn){var s=spawn.Copy();copy=s;m.Spawns.Add(s);}
            else
            {
                var g=((MapGate)selected).Copy();g.Id=NextGate(m);copy=g;m.Gates.Add(g);
            }
            MoveSelection(selected,copy,Position(copy).X>=253?-2:2,0);
            Commit(m,copy,false);
        }

        static int Delta(float delta,int min,int max,int end)
        {return Math.Max(-min,Math.Min(end-max,(int)Math.Round(delta)));}
        void MoveSelection(object source,object destination,float dx,float dy)
        {
            if(source is MapObject o)
            {
                var p=(MapObject)destination;
                float x=Math.Min(255.99f,Math.Max(0,o.X/100+dx)),y=Math.Min(255.99f,Math.Max(0,o.Y/100+dy));
                p.X=100*(center.Checked?(int)x+.5f:x);
                p.Y=100*(center.Checked?(int)y+.5f:y);
                if(snap.Checked)p.Z=o.Z+Doc.Elevation(p.X/100,p.Y/100)-Doc.Elevation(o.X/100,o.Y/100);
            }
            else if(source is MapGate g)
            {
                var p=(MapGate)destination;
                int a=Delta(dx,g.X,g.X2,255),b=Delta(dy,g.Y,g.Y2,255);
                p.X=g.X+a;p.X2=g.X2+a;p.Y=g.Y+b;p.Y2=g.Y2+b;
            }
            else if(source is MapSpawn s)
            {
                var p=(MapSpawn)destination;
                int end=s.Kind==0?255:254;
                int a=Delta(dx,s.X,s.Kind==0?s.X:s.X2,end),b=Delta(dy,s.Y,s.Kind==0?s.Y:s.Y2,end);
                p.X=s.X+a;p.Y=s.Y+b;
                if(s.Kind!=0){p.X2=s.X2+a;p.Y2=s.Y2+b;}
            }
        }

        object FindItem(PointF mouse,Point pixel)
        {
            int x=(int)mouse.X,y=(int)mouse.Y;
            if(markers.Checked && (ModifierKeys & Keys.Control)==0)
            {
                var gate=Doc.Gates.LastOrDefault(g=>g.X<=x && g.Y<=y && g.X2>=x && g.Y2>=y);
                if(gate!=null)return gate;
                var spawn=Doc.Spawns.LastOrDefault(s=>s.Kind==0?s.X==x && s.Y==y:s.X<=x && s.Y<=y && s.X2>=x && s.Y2>=y);
                if(spawn!=null)return spawn;
            }
            if(!objects.Checked)return null;
            if(three)return viewport.PickObject(pixel);
            MapObject best=null;
            float limit=6/Math.Max(1,canvas.CellSize);
            limit*=limit;
            foreach(var o in Doc.Objects)
            {
                float dx=mouse.X-o.X/100,dy=mouse.Y-o.Y/100,d2=dx*dx+dy*dy;
                if(d2<limit){best=o;limit=d2;}
            }
            return best;
        }

        void Wire(Control view)
        {
            view.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left && Doc!=null)Try(()=>Start(view,e));};
            view.MouseMove+=(s,e)=>{if(Doc!=null && !busy)Try(()=>Drag(view,e));};
            view.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Left && gesture==view)Try(()=>Finish(view,e));};
            view.MouseLeave+=(s,e)=>{canvas.Radius=-1;canvas.Invalidate();viewport.Brush(PointF.Empty,-1);};
            view.MouseCaptureChanged+=(s,e)=>{
                if(gesture==view && !view.Capture && !busy)MouseCaptureEnd();
            };
        }
        bool PointAt(Control view,Point p,out PointF cell)
        {
            return view==canvas?canvas.Pick(p,out cell):viewport.Pick(p,out cell);
        }
        void MouseCaptureEnd()
        {
            if(gesture==null)return;
            var c=gesture;gesture=null;c.Capture=false;
            viewport.Area=canvas.Area=null;canvas.Invalidate();viewport.Invalidate();baseline=null;dragItem=null;
        }
        void Start(Control view,MouseEventArgs e)
        {
            if(!PointAt(view,e.Location,out origin))return;
            view.Focus();
            int x=(int)origin.X,y=(int)origin.Y,i=y*256+x;
            lastCell=new Point(x,y);
            bool shift=(ModifierKeys&Keys.Shift)!=0;
            boxGesture=brush.IsPaint && (shift || boxBrush.Checked) ||
                brush.Tool==MapTool.Select && shift || brush.Tool==MapTool.Object && (shift || scatter.Checked);
            if(brush.IsPaint && (ModifierKeys&Keys.Alt)!=0)
            {
                if(brush.Tool==MapTool.Light)brush.Tint=Doc.Light[i];
                else if(brush.Tool==MapTool.Tile || brush.Tool==MapTool.Blend)brush.Slot=Doc.Tile[i];
                else{brush.Elevation=Doc.Height[i];Choose(MapTool.Flatten);return;}
                Inspector();return;
            }
            if((brush.Tool==MapTool.Tile || brush.Tool==MapTool.Blend) && brush.Slot<0)
                throw new InvalidOperationException(T("请选择地表材质。","Select a tile first."));
            if(brush.Tool==MapTool.Object && modelSlot<0)
                throw new InvalidOperationException(T("请先导入或选择 BMD。","Select or import a BMD first."));
            if(boxGesture)
            {
                gesture=view;view.Capture=true;
                viewport.Area=canvas.Area=new Rectangle(x,y,1,1);
                return;
            }
            if(brush.Tool==MapTool.Select)
            {
                var found=FindItem(origin,e.Location);
                if(found!=selected){SetSelection(found);Inspector();}
                if(selected==null)return;
                if(e.Clicks==2){Properties(selected);return;}
                dragItem=selected;
            }
            else if(brush.Tool==MapTool.Object)
            {
                float a=center.Checked?x+.5f:origin.X,b=center.Checked?y+.5f:origin.Y;
                var m=Doc.Snapshot();var o=new MapObject{Type=modelSlot,X=a*100,Y=b*100,Z=m.Elevation(a,b)};
                m.Objects.Add(o);history.Commit(m);ApplyChange(false,o);return;
            }
            else if(brush.IsPaint)
            {
                var m=Doc.Snapshot();brush.Stamp(m,x,y);
                history.Commit(m);ApplyChange(false,null);
            }
            baseline=Doc;gesture=view;view.Capture=true;
            if(brush.IsArea)viewport.Area=canvas.Area=new Rectangle(x,y,1,1);
        }

        void Drag(Control view,MouseEventArgs e)
        {
            PointF cell;
            if(!PointAt(view,e.Location,out cell))
            {
                canvas.Radius=-1;canvas.Invalidate();viewport.Brush(PointF.Empty,-1);
                return;
            }
            var p=new Point((int)cell.X,(int)cell.Y);
            int i=p.Y*256+p.X;
            coords.Text=string.Format("X {0}   Y {1}    Z {2:0.#}    ATT {3:X2}    Tile {4}   ",p.X,p.Y,Doc.Height[i],Doc.Attr[i],Doc.Tile[i]);
            int r=brush.IsPaint && !boxBrush.Checked && !(boxGesture && gesture!=null)?brush.Radius:-1;
            if(view==viewport)viewport.Brush(cell,r);
            else{canvas.CursorCell=cell;canvas.Radius=r;if(r>=0)canvas.Invalidate();}
            if(gesture!=view)return;
            if(!boxGesture && brush.IsPaint && p!=lastCell)
            {
                brush.Line(Doc,lastCell,p,false);canvas.UpdateTerrain();viewport.RefreshScene(false);
            }
            else if(boxGesture || brush.IsArea)
            {
                viewport.Area=canvas.Area=Area(p);canvas.Invalidate();
                if(three)viewport.Invalidate();
            }
            else if(dragItem!=null)
            {
                float dx=cell.X-origin.X,dy=cell.Y-origin.Y;
                if(Doc==baseline)
                {
                    if(Math.Abs(dx)+Math.Abs(dy)<(dragItem is MapObject ? .04f : .5f))return;
                    var m=Doc.Snapshot();var item=Equivalent(Doc,selected,m);
                    history.Commit(m);ApplyChange(false,item);
                }
                MoveSelection(dragItem,selected,dx,dy);detail.Text=Describe(selected);canvas.Invalidate();viewport.Invalidate();
            }
            lastCell=p;
        }
        Rectangle Area(Point p)
        {
            int x=(int)origin.X,y=(int)origin.Y;
            return Rectangle.FromLTRB(Math.Min(x,p.X),Math.Min(y,p.Y),Math.Max(x,p.X)+1,Math.Max(y,p.Y)+1);
        }

        void Finish(Control view,MouseEventArgs e)
        {
            if(boxGesture || brush.IsArea || dragItem!=null || view==canvas)Drag(view,e);
            bool moved=dragItem!=null && baseline!=Doc;
            var a=Area(lastCell);
            MouseCaptureEnd();
            if(boxGesture){boxGesture=false;ApplyRegion(a);return;}
            if(moved)Inspector();
            if(!brush.IsArea && brush.Tool!=MapTool.Npc)return;
            var m=Doc.Snapshot();
            object result;
            if(brush.Tool==MapTool.Npc || brush.Tool==MapTool.Monsters)
            {
                bool npc=brush.Tool==MapTool.Npc;
                var spawn=new MapSpawn{Kind=npc?0:1,Type=npc?240:0,Direction=npc?3:-1,Count=npc?1:5,Radius=npc?0:3,
                    X=npc?(int)origin.X:a.Left,Y=npc?(int)origin.Y:a.Top,X2=npc?0:a.Right-1,Y2=npc?0:a.Bottom-1};
                m.Spawns.Add(spawn);result=spawn;
            }
            else
            {
                var gate=m.Gates.Single(g=>g.Id==m.EntryGate);
                if(brush.Tool!=MapTool.Entry)
                {
                    gate=new MapGate{Id=NextGate(m),Kind=brush.Tool==MapTool.Portal?1:2,
                        Target=brush.Tool==MapTool.Portal?m.EntryGate:0};
                    m.Gates.Add(gate);
                }
                gate.X=a.Left;gate.Y=a.Top;gate.X2=a.Right-1;gate.Y2=a.Bottom-1;
                result=gate;
            }
            if(!MapDialog.Properties(this,m,result,cfg))return;
            Commit(m,result,false);Choose(MapTool.Select);
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(Doc==null || busy || gesture!=null)return base.ProcessCmdKey(ref msg,keyData);
            switch(keyData)
            {
                case Keys.Control|Keys.S:Try(()=>Save(false));return true;
                case Keys.Control|Keys.Z:Try(()=>Step(true));return true;
                case Keys.Control|Keys.Y:Try(()=>Step(false));return true;
                case Keys.Control|Keys.D:Try(Duplicate);return true;
                case Keys.Escape:Try(()=>Choose(MapTool.Select));return true;
                case Keys.Delete:if(selected==null)break;Try(DeleteSelection);return true;
                case Keys.Enter:if(selected==null)break;Try(()=>Properties(selected));return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
    }
}
