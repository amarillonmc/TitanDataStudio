using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    public sealed partial class MapDocument
    {
        internal MapDocument Snapshot()
        {
            // Imported files and the original source are immutable for this session.
            var result = (MapDocument)MemberwiseClone();
            result.Attr = (byte[])Attr.Clone();
            result.Tile = (byte[])Tile.Clone();
            result.Overlay = (byte[])Overlay.Clone();
            result.Blend = (byte[])Blend.Clone();
            result.Height = (float[])Height.Clone();
            result.Light = (int[])Light.Clone();
            result.Assets = new Dictionary<string,string>(Assets,StringComparer.OrdinalIgnoreCase);
            result.Objects = Objects.Select(o=>o.Copy()).ToList();
            result.Gates = Gates.Select(g=>g.Copy()).ToList();
            result.Spawns = Spawns.Select(s=>s.Copy()).ToList();
            return result;
        }

        internal float Quantize(float z)
        {
            return Height24 ? (float)Math.Round(Math.Min(16776715,Math.Max(-500,z))) :
                (float)Math.Round(Math.Min(255,Math.Max(0,z/1.5f))) * 1.5f;
        }

        internal float Elevation(float x,float y)
        {
            x=Math.Min(255,Math.Max(0,x)); y=Math.Min(255,Math.Max(0,y));
            int a=(int)x,b=(int)y,i=b*256+a,u=a<255?1:0,v=b<255?256:0;
            float dx=x-a,dy=y-b;
            // Same diagonal as the two OpenGL terrain triangles and the hit test.
            return dx>=dy ? Height[i]*(1-dx)+Height[i+u]*(dx-dy)+Height[i+u+v]*dy :
                Height[i]*(1-dy)+Height[i+v]*(dy-dx)+Height[i+u+v]*dx;
        }
    }

    // One history entry per gesture, even when it crosses many terrain cells.
    internal sealed class MapHistory
    {
        readonly List<MapDocument> undo = new List<MapDocument>(), redo = new List<MapDocument>();
        internal bool CanUndo {get {return undo.Count!=0;}}
        internal bool CanRedo {get {return redo.Count!=0;}}
        internal MapDocument Current {get; private set;}
        internal MapDocument Saved {get; private set;}
        internal bool Dirty {get {return Current!=Saved;}}
        internal void Reset(MapDocument document,bool saved)
        {
            undo.Clear(); redo.Clear(); Current=document; Saved=saved?document:null;
        }
        internal void MarkSaved() { Saved=Current; }
        internal void Commit(MapDocument changed)
        {
            undo.Add(Current);
            if(undo.Count>24)undo.RemoveAt(0);
            redo.Clear(); Current=changed;
        }
        internal void Step(bool backward)
        {
            var from=backward?undo:redo;
            if(from.Count==0)return;
            (backward?redo:undo).Add(Current);
            Current=from[from.Count-1];from.RemoveAt(from.Count-1);
        }
    }

    internal enum MapTool
    {
        Select, Raise, Lower, Flatten, Smooth, Tile, Blend, Light,
        Walk, Block, Wall, Safe, Object, Npc, Monsters, Entry, Gate, Portal
    }

    internal sealed class MapBrush
    {
        internal int Radius=3, Strength=60, Slot;
        internal float Elevation;
        internal int Tint=Color.White.ToArgb();
        internal MapTool Tool;
        internal bool IsPaint {get {return Tool>=MapTool.Raise && Tool<=MapTool.Safe;}}
        internal bool IsArea {get {return Tool>=MapTool.Monsters;}}

        internal void Line(MapDocument map,Point start,Point end,bool first)
        {
            int dx=end.X-start.X,dy=end.Y-start.Y,steps=Math.Max(1,Math.Max(Math.Abs(dx),Math.Abs(dy)));
            for(int i=first?0:1;i<=steps;i++)
            {
                Stamp(map,start.X+(int)Math.Round((double)dx*i/steps),start.Y+(int)Math.Round((double)dy*i/steps));
                if(dx==0 && dy==0)break;
            }
        }

        internal void Stamp(MapDocument map,int x,int y)
        {
            int r=Radius;
            // Keep smoothing independent of iteration direction.
            int w=2*r+1;
            var smooth=Tool==MapTool.Smooth ? new float[w*w] : null;
            if(smooth!=null)
                for(int b=Math.Max(0,y-r);b<=Math.Min(255,y+r);b++)
                for(int a=Math.Max(0,x-r);a<=Math.Min(255,x+r);a++)
                {
                    float sum=0; int n=0;
                    for(int yy=Math.Max(b-1,0);yy<=Math.Min(255,b+1);yy++)
                    for(int xx=Math.Max(a-1,0);xx<=Math.Min(255,a+1);xx++)
                    {sum+=map.Height[yy*256+xx]; n++;}
                    smooth[(b-y+r)*w+a-x+r]=sum/n;
                }
            for(int b=Math.Max(0,y-r);b<=Math.Min(255,y+r);b++)
            for(int a=Math.Max(0,x-r);a<=Math.Min(255,x+r);a++)
            {
                int dist=(b-y)*(b-y)+(a-x)*(a-x);
                if(dist>r*r)continue;
                int i=b*256+a;
                float k=(float)(Strength*.01*(1-Math.Sqrt(dist)/(r+1))), z=map.Height[i];
                switch(Tool)
                {
                    case MapTool.Raise: case MapTool.Lower:
                        map.Height[i]=map.Quantize(z+Math.Max(1.5f,k*15)*(Tool==MapTool.Raise?1:-1));break;
                    case MapTool.Flatten:map.Height[i]=map.Quantize(Elevation);break;
                    case MapTool.Smooth:map.Height[i]=map.Quantize(z+(smooth[(b-y+r)*w+a-x+r]-z)*k);break;
                    case MapTool.Tile:map.Tile[i]=(byte)Slot;map.Overlay[i]=255;map.Blend[i]=0;break;
                    case MapTool.Blend:
                        if(map.Overlay[i]!=Slot){map.Overlay[i]=(byte)Slot;map.Blend[i]=0;}
                        map.Blend[i]=(byte)Math.Min(255,map.Blend[i]+Math.Max(1,(int)Math.Round(k*255)));break;
                    case MapTool.Light:map.Light[i]=Mix(map.Light[i],Tint,k);break;
                    // Do not change unrelated ATT flags.
                    case MapTool.Walk: map.Attr[i]&=0xf2;break;
                    case MapTool.Safe: map.Attr[i]=(byte)((map.Attr[i]&0xf2)|1);break;
                    case MapTool.Block:map.Attr[i]=(byte)((map.Attr[i]&0xf2)|4);break;
                    case MapTool.Wall: map.Attr[i]=(byte)((map.Attr[i]&0xf2)|8);break;
                }
            }
        }
        internal static int Mix(int a,int b,float t)
        {
            int c=unchecked((int)0xff000000);
            for(int s=0;s<24;s+=8)c|=(int)Math.Round(((a>>s)&255)*(1-t)+((b>>s)&255)*t)<<s;
            return c;
        }
    }

    internal enum MapLayer { Height, Light, Attr, Tile, Overlay, Blend }
    internal static class MapLayers
    {
        // Lossless RGB-packed 24-bit heights. All other scalar planes are grey.
        internal static Bitmap Image(MapDocument m,MapLayer layer)
        {
            int[] p=new int[65536];
            for(int i=0;i<p.Length;i++)
            {
                int value;
                switch(layer)
                {
                    case MapLayer.Height:value=m.Height24?(int)m.Height[i]+500:(int)Math.Round(m.Height[i]/1.5)*65793;break;
                    case MapLayer.Light:value=m.Light[i];break;
                    case MapLayer.Tile:value=m.Tile[i]*65793;break;
                    case MapLayer.Overlay:value=m.Overlay[i]*65793;break;
                    case MapLayer.Blend:value=m.Blend[i]*65793;break;
                    default:value=m.Attr[i]*65793;break;
                }
                p[i]=value|unchecked((int)0xff000000);
            }
            return AssetImages.BitmapFromPixels(256,256,p);
        }

        internal static void Import(MapDocument m,MapLayer layer,string path)
        {
            using(var image=AssetImages.Read(path))
            {
                if(image.Width!=256 || image.Height!=256)throw new InvalidDataException(UiText.T("图层必须是 256 × 256。","Use a 256 × 256 image."));
                var pixels=AssetImages.Pixels(image);
                // A 256 x 256 layer often refers to the same file thousands of times.
                var tiles=new HashSet<byte>();
                for(int i=0;i<pixels.Length;i++)
                {
                    int c=pixels[i]&0xffffff;
                    byte v=(byte)(c>>16);
                    if(layer!=MapLayer.Light && !(layer==MapLayer.Height && m.Height24) && c!=v*65793)
                        throw new InvalidDataException(UiText.T("请使用灰度图。","A grayscale image is required."));
                    switch(layer)
                    {
                        case MapLayer.Height:m.Height[i]=m.Height24?c-500:v*1.5f;break;
                        case MapLayer.Light:m.Light[i]=Color.FromArgb(255,Color.FromArgb(c)).ToArgb();break;
                        case MapLayer.Attr:
                            if((v&2)!=0)throw new InvalidDataException(UiText.T("ATT 不能包含临时占用位 2。","ATT cannot contain occupancy bit 2."));
                            m.Attr[i]=v;break;
                        case MapLayer.Tile:case MapLayer.Overlay:
                            if(v!=255 && tiles.Add(v) && (v>=MapStorage.Tiles.Length || !File.Exists(m.WorldFile(MapStorage.Tiles[v]+".ozj"))))
                                throw new InvalidDataException(UiText.T("缺少地表纹理 #","Missing tile #")+v);
                            (layer==MapLayer.Tile?m.Tile:m.Overlay)[i]=v;break;
                        default:m.Blend[i]=v;break;
                    }
                }
            }
        }
    }
}
