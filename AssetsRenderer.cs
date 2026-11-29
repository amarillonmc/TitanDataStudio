using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Numerics;

namespace TitanDataStudio
{
    internal sealed class AssetScene
    {
        private sealed class Texture
        {
            internal int Width, Height;
            internal int[] Pixels;
        }
        private readonly Dictionary<string,Texture> textures = new Dictionary<string,Texture>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Missing = new List<string>();
        internal readonly AssetModel Model;
        internal int Action, Frame, Level;
        internal float Yaw = -0.45f, Tilt = 0.18f, Zoom = 1;
        internal Color Glow = Color.FromArgb(115,155,240);
        internal bool UseGlow = true;

        internal AssetScene(string path, string clientRoot)
        {
            Model = AssetModel.Load(path);
            foreach (var mesh in Model.Meshes)
            {
                if (textures.ContainsKey(mesh.Texture)) continue;
                string resolved = AssetImages.TexturePath(Path.GetDirectoryName(path), mesh.Texture, clientRoot);
                Texture texture = null;
                if (resolved != null)
                {
                    try
                    {
                        using (var bitmap = AssetImages.Read(resolved))
                            texture = new Texture {Width=bitmap.Width, Height=bitmap.Height, Pixels=AssetImages.Pixels(bitmap)};
                    }
                    catch (Exception e) when (e is ArgumentException || e is IOException || e is OutOfMemoryException)
                    { Missing.Add(mesh.Texture + UiText.T("（贴图解码失败）", " (texture decoding failed)")); }
                }
                else Missing.Add(mesh.Texture);
                textures.Add(mesh.Texture, texture);
            }
        }

        internal Bitmap Render(int width, int height)
        {
            var poses = Model.Pose(Action, Frame);
            var positions = new List<Vector3[]>();
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var view = Matrix4x4.CreateRotationZ(Yaw) * Matrix4x4.CreateRotationX(-1.5707963f + Tilt);
            foreach (var mesh in Model.Meshes)
            {
                var projected = new Vector3[mesh.Positions.Length];
                for (int i = 0; i < projected.Length; ++i)
                {
                    var p = mesh.Positions[i];
                    if (mesh.Nodes[i] >= 0) p = Vector3.Transform(p, poses[mesh.Nodes[i]]);
                    p = projected[i] = Vector3.Transform(p, view);
                    min = Vector3.Min(min,p);
                    max = Vector3.Max(max,p);
                }
                positions.Add(projected);
            }
            Vector3 center = (min+max)*0.5f;
            float scale = Zoom * 0.82f * Math.Min(width / Math.Max(max.X-min.X,0.01f),height / Math.Max(max.Y-min.Y,0.01f));
            int count = checked(width*height);
            var pixels = new int[count];
            var depth = new float[count];
            for (int y = 0; y < height; ++y)
            {
                int shade = 20 + (height-y) * 16 / height;
                int color = unchecked((int)0xff000000) | (shade-4)<<16 | shade<<8 | (shade+7);
                for (int x = 0; x < width; ++x) { pixels[y*width+x] = color; depth[y*width+x] = float.NegativeInfinity; }
            }
            for (int m = 0; m < positions.Count; ++m)
            {
                var verts = positions[m];
                for (int i = 0; i < verts.Length; ++i)
                {
                    var v = (verts[i]-center)*scale;
                    verts[i] = new Vector3(v.X + width*0.5f,height*0.5f-v.Y,v.Z);
                }
                var mesh = Model.Meshes[m];
                var texture = textures[mesh.Texture];
                var light = new float[mesh.Normals.Length];
                var direction = new Vector3(-0.38f,0.60f,0.70f);
                for (int i = 0; i < light.Length; ++i)
                {
                    Vector3 n = mesh.Normals[i];
                    int node = mesh.NormalNodes[i];
                    if (node >= 0 && node < poses.Length) n = Vector3.TransformNormal(n,poses[node]);
                    n = Vector3.TransformNormal(n,view);
                    float len = n.LengthSquared();
                    light[i] = len > 1e-10f ? Math.Abs(Vector3.Dot(n,direction))/(float)Math.Sqrt(len) : 0.4f;
                }
                foreach (var face in mesh.Faces)
                {
                    var intensities = new Vector3(Intensity(light,face.NormalA),Intensity(light,face.NormalB),Intensity(light,face.NormalC));
                    DrawFace(pixels,depth,width,height,verts[face.A],verts[face.B],verts[face.C],
                        mesh.UV[face.U],mesh.UV[face.V],mesh.UV[face.W],texture,intensities);
                }
            }
            return AssetImages.BitmapFromPixels(width,height,pixels);
        }

        private static float Intensity(float[] light, int i)
        { return i >= 0 && i < light.Length ? light[i] : 0.5f; }

        private static int Lerp(int a,int b,int weight)
        {
            uint wa=(uint)(256-weight), wb=(uint)weight;
            const uint mask=0x00ff00ff;
            uint lo=((((uint)a&mask)*wa+((uint)b&mask)*wb)>>8)&mask;
            uint hi=((((uint)a>>8&mask)*wa+((uint)b>>8&mask)*wb)>>8)&mask;
            return unchecked((int)(lo|(hi<<8)));
        }

        private static int Sample(Texture tex,float u,float v)
        {
            float x=(float)(u-Math.Floor(u))*tex.Width-0.5f, y=(float)(v-Math.Floor(v))*tex.Height-0.5f;
            int ix=(int)Math.Floor(x), iy=(int)Math.Floor(y);
            int fx=(int)((x-ix)*256), fy=(int)((y-iy)*256);
            if(ix<0)ix+=tex.Width;
            if(iy<0)iy+=tex.Height;
            int ix1=ix+1==tex.Width?0:ix+1, iy1=iy+1==tex.Height?0:iy+1;
            int row0=iy*tex.Width,row1=iy1*tex.Width;
            return Lerp(Lerp(tex.Pixels[row0+ix],tex.Pixels[row0+ix1],fx),
                Lerp(tex.Pixels[row1+ix],tex.Pixels[row1+ix1],fx),fy);
        }

        private void DrawFace(int[] pixels, float[] depth, int width, int height, Vector3 a, Vector3 b, Vector3 c,
            Vector2 uvA, Vector2 uvB, Vector2 uvC, Texture tex, Vector3 light)
        {
            var ab = b-a;
            var ac = c-a;
            float det = ab.X*ac.Y - ab.Y*ac.X;
            if (Math.Abs(det) < 0.0001f) return;
            float inv = 1/det;
            int x0 = Math.Max(0,(int)Math.Floor(Math.Min(a.X,Math.Min(b.X,c.X))));
            int y0 = Math.Max(0,(int)Math.Floor(Math.Min(a.Y,Math.Min(b.Y,c.Y))));
            int x1 = Math.Min(width-1,(int)Math.Ceiling(Math.Max(a.X,Math.Max(b.X,c.X))));
            int y1 = Math.Min(height-1,(int)Math.Ceiling(Math.Max(a.Y,Math.Max(b.Y,c.Y))));
            float deltaB = light.Y-light.X, deltaC = light.Z-light.X;
            float effect = UseGlow ? Level/15f : 0;
            var uvAB = uvB-uvA;
            var uvAC = uvC-uvA;
            for (int y = y0; y <= y1; ++y)
            {
                int index = y*width+x0;
                float dy = y+0.5f-a.Y;
                for (int x = x0; x <= x1; ++x, ++index)
                {
                    float dx = x+0.5f-a.X;
                    float v = (dx*ac.Y - dy*ac.X)*inv, w = (ab.X*dy-ab.Y*dx)*inv;
                    if (v < 0 || w < 0 || v+w > 1) continue;
                    float z = a.Z + v*ab.Z + w*ac.Z;
                    if (z <= depth[index]) continue;
                    int pixel = unchecked((int)0xffb8bdc4);
                    if (tex != null)
                    {
                        float u = uvA.X + v*uvAB.X + w*uvAC.X;
                        float t = uvA.Y + v*uvAB.Y + w*uvAC.Y;
                        pixel = Sample(tex,u,t);
                    }
                    int alpha = (int)((uint)pixel >> 24);
                    if (alpha < 64) continue;
                    float lambert = light.X + v*deltaB + w*deltaC;
                    float lighting = 0.68f + 0.40f * lambert;
                    float squared = lambert * lambert;
                    float strength = effect * (0.16f + 0.58f * squared * squared * lambert);
                    int red   = Math.Min(255,(int)(((pixel>>16)&255)*lighting + Glow.R*strength));
                    int green = Math.Min(255,(int)(((pixel>>8)&255)*lighting + Glow.G*strength));
                    int blue  = Math.Min(255,(int)((pixel&255)*lighting + Glow.B*strength));
                    depth[index] = z;
                    pixels[index] = unchecked((int)0xff000000) | red<<16 | green<<8 | blue;
                }
            }
        }
    }
}
