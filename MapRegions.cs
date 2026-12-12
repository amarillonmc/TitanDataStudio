using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;
using static TitanDataStudio.UiText;

namespace TitanDataStudio
{
    internal sealed partial class MapEditor
    {
        readonly CheckBox boxBrush=new CheckBox{AutoSize=true,Text=T("矩形绘制   Shift","Rectangle   Shift")};
        readonly CheckBox scatter=new CheckBox{AutoSize=true,Text=T("框选批量散布   Shift","Scatter in area   Shift")};
        bool boxGesture;

        void ApplyRegion(Rectangle area)
        {
            if(brush.Tool==MapTool.Select){BatchObjects(area);return;}
            var next=Doc.Snapshot();
            if(brush.Tool==MapTool.Object)
            {
                int count=MapScatter.Place(this,next,modelSlot,area);
                if(count<=0)return;
                status.Text=T("放置物件  ","Objects placed  ")+count;
            }
            else
            {
                var stamp=new MapBrush{Tool=brush.Tool,Slot=brush.Slot,Elevation=brush.Elevation,Tint=brush.Tint,Strength=brush.Strength,Radius=0};
                for(int y=area.Top;y<area.Bottom;y++)
                for(int x=area.Left;x<area.Right;x++)
                {
                    if(stamp.Tool==MapTool.Smooth)
                    {
                        float sum=0;int n=0;
                        for(int j=Math.Max(0,y-1);j<=Math.Min(y+1,255);j++)
                        for(int i=Math.Max(0,x-1);i<=Math.Min(x+1,255);i++)
                        {sum+=Doc.Height[j*256+i];n++;}
                        float z=Doc.Height[y*256+x];
                        next.Height[y*256+x]=next.Quantize(z+(sum/n-z)*brush.Strength/100f);
                    }
                    else stamp.Stamp(next,x,y);
                }
            }
            Commit(next,null,false);
        }

        void BatchObjects(Rectangle area)
        {
            var next=Doc.Snapshot();
            var items=next.Objects.Where(o=>area.Contains((int)Math.Floor(o.X/100),(int)Math.Floor(o.Y/100))).ToList();
            if(items.Count==0){status.Text=T("区域内没有物件中心。","No object origins in the area.");return;}
            int mode=0,dx=0,dy=0,dz=0,degrees=0,scale=100;
            using(var f=new MapDialog(T("批量编辑物件","Edit objects")+"  ·  "+items.Count))
            {
                f.Choice(T("操作","Action"),new[]{T("移动 / 旋转 / 缩放","Move / rotate / scale"),T("复制后变换","Duplicate & transform"),
                    T("贴地","Snap to terrain"),T("删除","Delete")},v=>mode=v);
                f.Number(T("X 偏移（格）","X offset (cells)"),0,-255,255,v=>dx=v);
                f.Number(T("Y 偏移（格）","Y offset (cells)"),0,-255,255,v=>dy=v);
                f.Number(T("Z 偏移（MU）","Z offset (MU)"),0,-100000,100000,v=>dz=v);
                f.Number(T("绕中心旋转 °","Group angle °"),0,-360,360,v=>degrees=v);
                f.Number(T("整体缩放 %","Group scale %"),100,1,1000,v=>scale=v);
                f.Hint(T("以框选中心为轴。贴地与删除忽略变换参数，碰撞属性单独绘制。","Transforms use the selection center. Ground and delete ignore transforms. Collision is independent."));
                if(!f.Confirm(this))return;
            }
            float cx=(area.Left+area.Right)*50,cy=(area.Top+area.Bottom)*50;
            var rotation=Matrix3x2.CreateRotation((float)(degrees*Math.PI/180));
            if(mode==3)
            {
                var remove=new System.Collections.Generic.HashSet<MapObject>(items);
                next.Objects.RemoveAll(remove.Contains);
            }
            else foreach(var source in items)
            {
                if(mode==2){source.Z=next.Elevation(source.X/100,source.Y/100);continue;}
                MapObject o=source;
                if(mode==1){o=source.Copy();next.Objects.Add(o);}
                var p=Vector2.Transform(new Vector2(o.X-cx,o.Y-cy)*(scale/100f),rotation);
                o.X=cx+p.X+dx*100;o.Y=cy+p.Y+dy*100;
                if(o.X<0 || o.Y<0 || o.X>=25600 || o.Y>=25600)
                    throw new InvalidDataException(T("变换后有物件超出地图。","The transformed group extends outside the map."));
                o.Z+=dz;o.RZ=(o.RZ+degrees)%360;o.Scale*=scale/100f;
            }
            if(next.Objects.Count>65535)throw new InvalidDataException(T("场景物件超过上限。","Too many objects."));
            Commit(next,null,false);
            status.Text=T("已处理物件  ","Objects edited  ")+items.Count;
        }

        // Estimate the footprint from a low horizontal band. Keep paths, doors
        // and open arches editable by making the result a regular ATT stroke.
        void Footprint(MapObject obj)
        {
            var model=AssetModel.Load(Doc.ObjectFile(MapStorage.ModelName(obj.Type)));
            var pose=model.Pose(0,0);
            float deg=(float)Math.PI/180;
            var transform=Matrix4x4.CreateScale(obj.Scale)*Matrix4x4.CreateRotationX(obj.RX*deg)*
                Matrix4x4.CreateRotationY(obj.RY*deg)*Matrix4x4.CreateRotationZ(obj.RZ*deg);
            var vertices=model.Meshes.SelectMany(mesh=>mesh.Positions.Select((v,i)=>{
                int node=mesh.Nodes[i];
                if(node>=0 && node<pose.Length)v=Vector3.Transform(v,pose[node]);
                return Vector3.Transform(v,transform);
            })).ToArray();
            if(vertices.Length==0)return;
            float bottom=vertices.Min(v=>v.Z);
            float cutoff=bottom+Math.Max(25,(vertices.Max(p=>p.Z)-bottom)*.16f);
            var points=vertices.Where(v=>v.Z<=cutoff).ToArray();
            int x1=Math.Max(0,(int)Math.Floor((obj.X+points.Min(p=>p.X))/100));
            int x2=Math.Min(255,(int)Math.Floor((obj.X+points.Max(p=>p.X))/100));
            int y1=Math.Max(0,(int)Math.Floor((obj.Y+points.Min(p=>p.Y))/100));
            int y2=Math.Min(255,(int)Math.Floor((obj.Y+points.Max(p=>p.Y))/100));
            if(x1>x2 || y1>y2)return;
            if(MessageBox.Show(this,T("按模型底部估算矩形阻挡范围，写入 ATT 4？","Paint the estimated base rectangle as ATT 4?")+
                "\n("+x1+", "+y1+") – ("+x2+", "+y2+")",Text,MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            var m=Doc.Snapshot();
            for(int y=y1;y<=y2;y++)
            for(int x=x1;x<=x2;x++)
                m.Attr[256*y+x]=(byte)((m.Attr[256*y+x]&0xf2)|4);
            attr.Checked=true;Layers();
            Commit(m,Equivalent(Doc,obj,m),false);
        }
    }
}
