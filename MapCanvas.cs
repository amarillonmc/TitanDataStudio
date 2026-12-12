using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal sealed class MapCanvas : Control
    {
        internal MapDocument Map;
        internal object Selected;
        internal bool ShowObjects=true,ShowAttr=true,ShowMarkers=true,ShowGrid;
        internal PointF CursorCell=new PointF(-1,-1);
        internal int Radius=-1;
        internal Rectangle? Area;
        internal int Mode;
        Bitmap terrain;
        float zoom=1,centerX=128,centerY=128;
        Point? pan;
        readonly Dictionary<int,int[]> textures=new Dictionary<int,int[]>();
        internal float CellSize {get {return Math.Max(1,Math.Min(Width-24,Height-24)/256f)*zoom;}}
        float LeftEdge {get{return Width*.5f-centerX*CellSize;}}
        float TopEdge {get{return Height*.5f-centerY*CellSize;}}

        internal MapCanvas()
        {
            Name="mapCanvas"; Dock=DockStyle.Fill;
            BackColor=Color.FromArgb(22,31,42);Cursor=Cursors.Cross;
            DoubleBuffered=true;ResizeRedraw=true;
        }

        internal void Bind(MapDocument map)
        {
            Map=map; Selected=null; Area=null; ResetView();UpdateTerrain(true);
        }
        internal void ResetView() {zoom=1;FocusAt(128,128);}
        internal void FocusAt(float x,float y) {centerX=x;centerY=y;Invalidate();}
        internal void UpdateTerrain(bool assets=false)
        {
            if(assets)textures.Clear();
            if(terrain!=null)terrain.Dispose();
            terrain=null;Invalidate();
        }

        internal bool Pick(Point p,out PointF cell)
        {
            cell=new PointF((p.X-LeftEdge)/CellSize,(p.Y-TopEdge)/CellSize);
            return cell.X>=0 && cell.Y>=0 && cell.X<256 && cell.Y<256;
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            PointF was;Pick(e.Location,out was);
            zoom=Math.Min(32,Math.Max(.6f,zoom*(float)Math.Pow(1.25,e.Delta/120.0)));
            centerX=Clamp(was.X-(e.X-Width*.5f)/CellSize);
            centerY=Clamp(was.Y-(e.Y-Height*.5f)/CellSize);
            Invalidate();base.OnMouseWheel(e);
        }
        static float Clamp(float v){return Math.Max(0,Math.Min(256,v));}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if(e.Button==MouseButtons.Right || e.Button==MouseButtons.Middle)
            {pan=e.Location;Capture=true;Cursor=Cursors.SizeAll;}
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(pan.HasValue)
            {
                centerX=Clamp(centerX-(e.X-pan.Value.X)/CellSize);
                centerY=Clamp(centerY-(e.Y-pan.Value.Y)/CellSize);
                pan=e.Location;Invalidate();
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture){pan=null;Cursor=Cursors.Cross;}
            base.OnMouseCaptureChanged(e);
        }

        void ReadTiles()
        {
            for(int i=0;i<MapStorage.Tiles.Length;i++)
            {
                if(textures.ContainsKey(i))continue;
                int[] pixels=Enumerable.Repeat(Color.FromArgb(89,82,92).ToArgb(),256).ToArray();
                string path=Map.WorldFile(MapStorage.Tiles[i]+".ozj");
                if(File.Exists(path))
                {
                    try
                    {
                        using(var image=AssetImages.Read(path))
                        using(var small=new Bitmap(image,16,16))pixels=AssetImages.Pixels(small);
                    }
                    catch(Exception ex) when(ex is IOException || ex is ArgumentException || ex is OutOfMemoryException){}
                }
                textures[i]=pixels;
            }
        }

        internal Bitmap RenderMap(bool attr,int mode,int scale)
        {
            ReadTiles();
            int side=256*scale;
            var pixels=new int[side*side];
            float low=Map.Height.Min(),range=Math.Max(1,Map.Height.Max()-low);
            for(int i=0;i<65536;i++)
            {
                int x=i&255,y=i>>8;
                int[] a,b;
                if(!textures.TryGetValue(Map.Tile[i],out a))a=textures[0];
                if(!textures.TryGetValue(Map.Overlay[i],out b))b=null;
                float mix=Map.Blend[i]/255f;
                int l=Map.Light[i],f=Map.Attr[i];
                float slope=(Map.Height[i]-Map.Height[Math.Max(y-1,0)*256+Math.Max(0,x-1)])*.004f;
                float shade=Math.Min(1.4f,Math.Max(.56f,1+slope))/225f;
                int tint=(f&4)!=0?0xff514b:(f&8)!=0?0xb78aff:(f&1)!=0?0x2def9a:0;
                for(int v=0;v<scale;v++)
                for(int u=0;u<scale;u++)
                {
                    int uv=((x*4+u*4/scale)&15)+16*((y*4+v*4/scale)&15);
                    int c=b==null||mix==0?a[uv]:MapBrush.Mix(a[uv],b[uv],mix);
                    if(mode==1)c=(int)(35+(Map.Height[i]-low)/range*220)*65793;
                    else if(mode==2)c=l;
                    else
                    {
                        int red=Math.Min(255,(int)(((c>>16)&255)*((l>>16)&255)*shade));
                        int green=Math.Min(255,(int)(((c>>8)&255)*((l>>8)&255)*shade));
                        int blue=Math.Min(255,(int)((c&255)*(l&255)*shade));
                        c=(red<<16)|(green<<8)|blue;
                    }
                    if(attr && tint!=0)c=MapBrush.Mix(c,tint,.58f);
                    pixels[(y*scale+v)*side+x*scale+u]=unchecked((int)0xff000000)|c;
                }
            }
            return AssetImages.BitmapFromPixels(side,side,pixels);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if(Map==null)return;
            Graphics g=e.Graphics;
            float s=CellSize,x=LeftEdge,y=TopEdge,d=s*256;
            if(terrain==null)terrain=RenderMap(ShowAttr,Mode,2);
            g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(terrain,new RectangleF(x,y,d,d));
            g.SetClip(new RectangleF(x,y,d,d));
            if(ShowGrid)
            {
                using(var major=new Pen(Color.FromArgb(65,255,255,255)))
                using(var minor=new Pen(Color.FromArgb(32,255,255,255)))
                for(int i=0;i<=256;i+=s>=9?1:16)
                {
                    Pen pen=i%16==0?major:minor;
                    g.DrawLine(pen,x+i*s,y,x+i*s,y+d);
                    g.DrawLine(pen,x,y+i*s,x+d,y+i*s);
                }
            }
            if(ShowObjects)
            {
                float dot=Math.Min(6,Math.Max(2,s*.32f));
                using(var brush=new SolidBrush(Color.FromArgb(190,255,236,191)))
                foreach(var obj in Map.Objects)
                {
                    float cx=x+obj.X*s/100,cy=y+obj.Y*s/100;
                    if(cx<0 || cy<0 || cx>Width || cy>Height)continue;
                    g.FillRectangle(Brushes.Black,cx-dot/2-1,cy-dot/2-1,dot+2,dot+2);
                    g.FillRectangle(brush,cx-dot/2,cy-dot/2,dot,dot);
                }
            }
            if(ShowMarkers)
            {
                foreach(var spawn in Map.Spawns)
                    Box(g,spawn.X,spawn.Y,spawn.Kind==0?spawn.X:spawn.X2,spawn.Kind==0?spawn.Y:spawn.Y2,
                        spawn.Kind==0?Color.Gold:Color.Coral,spawn.Type.ToString(),spawn==Selected);
                foreach(var gate in Map.Gates)
                    Box(g,gate.X,gate.Y,gate.X2,gate.Y2,gate.Id==Map.EntryGate?Color.Lime:Color.Cyan,
                        "#"+gate.Id+(gate.Target>0?" → "+gate.Target:""),gate==Selected);
            }
            if(Selected is MapObject)
            {
                var obj=(MapObject)Selected;
                float px=x+s*obj.X/100,py=y+s*obj.Y/100;
                using(var pen=new Pen(Color.Yellow,2))
                {g.DrawEllipse(pen,px-8,py-8,16,16);g.DrawLine(pen,px-12,py,px+12,py);g.DrawLine(pen,px,py-12,px,py+12);}
            }
            if(Area.HasValue)
            {
                var a=Area.Value;Box(g,a.Left,a.Top,a.Right-1,a.Bottom-1,Color.White,"",true);
            }
            else if(CursorCell.X>=0 && Radius>=0)
            {
                float px=x+((int)CursorCell.X-Radius)*s,py=y+((int)CursorCell.Y-Radius)*s;
                float size=(2*Radius+1)*s;
                g.DrawEllipse(Pens.Black,px-1,py-1,size+2,size+2);
                g.DrawEllipse(Pens.White,px,py,size,size);
            }
            g.ResetClip();
            g.DrawRectangle(Pens.SlateGray,x,y,d,d);
        }
        void Box(Graphics g,int x,int y,int x2,int y2,Color color,string label,bool selected)
        {
            float s=CellSize,w=Math.Max(5,(x2-x+1)*s),h=Math.Max(5,(y2-y+1)*s);
            float a=LeftEdge+(x+x2+1)*s/2-w/2,b=TopEdge+(y+y2+1)*s/2-h/2;
            if(a>Width || b>Height || a+w<0 || b+h<0)return;
            using(var fill=new SolidBrush(Color.FromArgb(64,color)))
            using(var pen=new Pen(selected?Color.White:color,selected?3:1.5f))
            {g.FillRectangle(fill,a,b,w,h);g.DrawRectangle(pen,a,b,w,h);}
            if((s>=7 || selected) && label!="")
            {
                var size=g.MeasureString(label,Font);
                g.FillRectangle(Brushes.Black,a,b-size.Height,size.Width,size.Height);
                g.DrawString(label,Font,Brushes.White,a,b-size.Height);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && terrain!=null)terrain.Dispose();
            base.Dispose(disposing);
        }
    }
}
