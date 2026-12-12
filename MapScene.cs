using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Numerics;
using static TitanDataStudio.MapGL;

namespace TitanDataStudio
{
    internal sealed partial class MapViewport
    {
        sealed class Surface
        {
            internal int Id;
            internal float U = .25f, V = .25f;
            internal int Width, Height;
            internal byte[] Alpha;
        }
        sealed class Model
        {
            internal int List;
            internal Vector3 Min, Max;
            internal float Radius;
            internal List<Surface> Materials;
            internal List<AssetModel.Mesh> Meshes;
        }
        sealed class Sector
        {
            internal int List;
            internal Vector3 Center;
            internal float Radius;
            internal bool Dirty, GridReady;
        }
        struct Sample
        {
            internal byte Tile, Overlay, Blend, Attr;
            internal float Height;
            internal int Light;
        }
        readonly Dictionary<string, Surface> textures = new Dictionary<string, Surface>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, Model> models = new Dictionary<int, Model>();
        readonly Surface[] tiles = new Surface[256];
        readonly Sample[] samples = new Sample[65536];
        readonly Sector[] sectors = new Sector[256];

        void ClearCaches()
        {
            textures.Clear();
            models.Clear();
            Array.Clear(tiles, 0, tiles.Length);
            Array.Clear(sectors, 0, sectors.Length);
        }

        static int SwapRB(int p)
        {
            return (p & unchecked((int)0xff00ff00)) | ((p & 255) << 16) | ((p >> 16) & 255);
        }

        static int SizeForGL(int value)
        {
            int n = 1;
            while (n < value && n < 512) n <<= 1;
            return n;
        }

        Surface LoadTexture(string path)
        {
            Surface surface;
            if (string.IsNullOrEmpty(path)) return new Surface();
            if (textures.TryGetValue(path, out surface)) return surface;
            textures[path] = surface = new Surface();
            if (!File.Exists(path)) return surface;
            try
            {
                using (var source = AssetImages.Read(path))
                {
                    int w = SizeForGL(source.Width), h = SizeForGL(source.Height);
                    surface.U = 64f / source.Width;
                    surface.V = 64f / source.Height;
                    glGenTextures(1, out surface.Id);
                    glBindTexture(Texture, surface.Id);
                    glTexParameteri(Texture, MinFilter, Trilinear);
                    glTexParameteri(Texture, MagFilter, Linear);
                    for (int level = 0; ; ++level)
                    {
                        int[] pixels;
                        if (w == source.Width && h == source.Height) pixels = AssetImages.Pixels(source);
                        else using (var scaled = new Bitmap(source, w, h)) pixels = AssetImages.Pixels(scaled);
                        if (level == 0 && Array.Exists(pixels, p => (p >> 24) != -1))
                        {
                            surface.Width = w;
                            surface.Height = h;
                            surface.Alpha = Array.ConvertAll(pixels, p => (byte)(p >> 24));
                        }
                        for (int i = 0; i < pixels.Length; ++i) pixels[i] = SwapRB(pixels[i]);
                        glTexImage2D(Texture, level, Rgba, w, h, 0, Rgba, UnsignedByte, pixels);
                        if (w == 1 && h == 1) break;
                        w = Math.Max(1, w / 2);
                        h = Math.Max(1, h / 2);
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is InvalidDataException ||
                e is System.Runtime.InteropServices.ExternalException || e is UnauthorizedAccessException)
            {
                // A missing texture must not make the rest of the map uneditable.
                surface.Id = 0;
            }
            return surface;
        }

        static void Use(Surface surface)
        {
            if (surface.Id != 0) { glEnable(Texture); glBindTexture(Texture, surface.Id); }
            else glDisable(Texture);
        }

        // The editor can replace the whole document for undo. Retain the GL
        // lists of unchanged sectors; a border vertex affects up to four lists.
        void CheckTerrain()
        {
            for (int i = 0; i < samples.Length; ++i)
            {
                var s = samples[i];
                if (s.Height == map.Height[i] && s.Light == map.Light[i] && s.Tile == map.Tile[i] &&
                    s.Overlay == map.Overlay[i] && s.Blend == map.Blend[i] && s.Attr == map.Attr[i]) continue;
                int x = i & 255, y = i >> 8;
                for (int b = Math.Max(0, y - 1) >> 4; b <= y >> 4; ++b)
                    for (int a = Math.Max(0, x - 1) >> 4; a <= x >> 4; ++a)
                    {
                        Sector sector = sectors[b * 16 + a];
                        if (sector != null) sector.Dirty = true;
                    }
                ReadSample(i);
            }
        }

        void ReadSample(int i)
        {
            samples[i] = new Sample { Height = map.Height[i], Light = map.Light[i], Tile = map.Tile[i],
                Overlay = map.Overlay[i], Blend = map.Blend[i], Attr = map.Attr[i] };
        }

        void DrawScene(Camera camera)
        {
            if (sectors[0] == null)
            {
                for (int i = 0; i < samples.Length; ++i) ReadSample(i);
                for (int i = 0; i < sectors.Length; ++i) sectors[i] = new Sector { Dirty = true };
            }
            glDisable(AlphaTest);
            glDisable(Blend);
            if (ShowGrid)
            {
                glEnable(OffsetFill);
                glPolygonOffset(1, 2);
            }
            for (int i = 0; i < sectors.Length; ++i)
            {
                int sx = (i & 15) * 16, sy = i & 240;
                var sector = sectors[i];
                if (sector.Dirty)
                {
                    float low = float.MaxValue, high = float.MinValue;
                    for (int y = sy; y <= sy + 16; ++y)
                        for (int x = sx; x <= sx + 16; ++x)
                        {
                            float h = samples[Index(x, y)].Height;
                            low = Math.Min(low, h);
                            high = Math.Max(high, h);
                        }
                    sector.Center = new Vector3((sx + 8) * 100, (sy + 8) * 100, (high + low) * .5f);
                    sector.Radius = new Vector3(800, 800, (high - low) * .5f).Length();
                }
                if (!camera.InView(sector.Center, sector.Radius)) continue;
                if (sector.Dirty) BuildSector(sector, sx, sy);
                glCallList(sector.List);
                if (ShowAttr) glCallList(sector.List + 1);
                if (ShowGrid)
                {
                    if (!sector.GridReady) BuildGrid(sector, sx, sy);
                    glCallList(sector.List + 2);
                    if (ClientSize.Height * 100 > 7 * 2 * HalfAngle * distance) glCallList(sector.List + 3);
                }
            }
            if (ShowGrid) glDisable(OffsetFill);
            if (ShowObjects)
            {
                glEnable(AlphaTest);
                glAlphaFunc(Greater, .32f);
                foreach (var item in map.Objects)
                {
                    var pos = new Vector3(item.X, item.Y, item.Z);
                    Model model;
                    if (!models.TryGetValue(item.Type, out model))
                    {
                        if (!camera.InView(pos, 3000 * Math.Abs(item.Scale))) continue;
                        models[item.Type] = model = BuildModel(item.Type);
                    }
                    if (!camera.InView(pos, model.Radius * Math.Abs(item.Scale))) continue;
                    PushTransform(item);
                    if (model.List != 0) glCallList(model.List);
                    else
                    {
                        glDisable(Texture);
                        glColor4ub(245, 139, 60, 255);
                        Box(model.Min, model.Max);
                    }
                    glPopMatrix();
                }
            }
            glDisable(Texture);
            glDisable(AlphaTest);
            glDisable(DepthTest);
            DrawAnnotations();
        }

        void EnsureTile(int id)
        {
            if (tiles[id] == null)
                tiles[id] = id >= MapStorage.Tiles.Length ? new Surface() :
                    LoadTexture(map.WorldFile(MapStorage.Tiles[id] + ".ozj"));
        }

        static int Lists(int count)
        {
            int id = glGenLists(count);
            if (id == 0) throw new InvalidOperationException(UiText.T("显存不足。", "Insufficient graphics memory."));
            return id;
        }

        void BuildSector(Sector sector, int sx, int sy)
        {
            if (sector.List == 0) sector.List = Lists(4);
            sector.GridReady = false;
            // Textures must be uploaded outside the display list.
            for (int y = sy; y < sy + 16; ++y)
                for (int x = sx; x < sx + 16; ++x)
                {
                    var s = samples[Index(x, y)];
                    EnsureTile(s.Tile);
                    EnsureTile(s.Overlay);
                }
            glNewList(sector.List, Compile);
            for (int pass = 0; pass < 2; ++pass)
            {
                int current = -1;
                if (pass == 1) glEnable(Blend);
                for (int y = sy; y < sy + 16; ++y)
                    for (int x = sx; x < sx + 16; ++x)
                    {
                        var s = samples[Index(x, y)];
                        int id = pass == 1 ? s.Overlay : s.Tile;
                        if (pass == 1 && (id == 255 || id == s.Tile || tiles[id].Id == 0)) continue;
                        if (current != id)
                        {
                            if (current != -1) glEnd();
                            Use(tiles[id]);
                            glBegin(Triangles);
                            current = id;
                        }
                        Face(x, y, tiles[id], pass == 1);
                    }
                if (current != -1) glEnd();
            }
            glDisable(Blend);
            glEndList();

            glNewList(sector.List + 1, Compile);
            glDisable(Texture);
            glEnable(Blend);
            glBegin(Triangles);
            for (int y = sy; y < sy + 16; ++y)
                for (int x = sx; x < sx + 16; ++x)
                {
                    int attr = samples[Index(x, y)].Attr;
                    if ((attr & 4) != 0) glColor4ub(235, 65, 75, 146);
                    else if ((attr & 8) != 0) glColor4ub(183, 138, 255, 146);
                    else if ((attr & 1) != 0) glColor4ub(46, 218, 164, 146);
                    else continue;
                    Face(x, y, null, false);
                }
            glEnd();
            glDisable(Blend);
            glEndList();
            sector.Dirty = false;
        }

        // Grid lines follow sampled elevations. At overview scale only retain
        // the 16-cell sector boundaries so the surface remains legible.
        void BuildGrid(Sector sector, int sx, int sy)
        {
            for (int level = 0; level < 2; ++level)
            {
                glNewList(sector.List + 2 + level, Compile);
                glDisable(Texture);
                glEnable(Blend);
                glColor4ub(232, 247, 255, level == 0 ? (byte)100 : (byte)45);
                glBegin(Lines);
                for (int a = level; a <= 16; a += level == 0 ? 16 : 1)
                    for (int b = 0; b < 16; ++b)
                    {
                        if (a < 16 || (level == 0 && sx == 240))
                        {
                            GridVertex(sx + a, sy + b);
                            GridVertex(sx + a, sy + b + 1);
                        }
                        if (a < 16 || (level == 0 && sy == 240))
                        {
                            GridVertex(sx + b, sy + a);
                            GridVertex(sx + b + 1, sy + a);
                        }
                    }
                glEnd();
                glDisable(Blend);
                glEndList();
            }
            sector.GridReady = true;
        }

        void GridVertex(int x, int y)
        {
            glVertex3f(x * 100, y * 100, samples[Index(x, y)].Height);
        }

        void Face(int x, int y, Surface texture, bool blend)
        {
            float a = samples[Index(x, y)].Height, c = samples[Index(x + 1, y + 1)].Height;
            float shade = 1 + .21f * (float)Math.Tanh((a - c) * .014);
            Corner(x, y, texture, blend, shade);
            Corner(x + 1, y, texture, blend, shade);
            Corner(x + 1, y + 1, texture, blend, shade);
            Corner(x, y, texture, blend, shade);
            Corner(x + 1, y + 1, texture, blend, shade);
            Corner(x, y + 1, texture, blend, shade);
        }

        static byte Channel(int value, float shade)
        {
            return (byte)Math.Min(255, ((value & 255) * 1.06f + 32) * shade);
        }

        void Corner(int x, int y, Surface texture, bool blend, float shade)
        {
            var sample = samples[Index(x, y)];
            if (texture != null)
            {
                int color = sample.Light;
                if (texture.Id == 0) color = ((x + y) & 1) == 1 ? 0x685962 : 0x877b83;
                glColor4ub(Channel(color >> 16, shade), Channel(color >> 8, shade), Channel(color, shade),
                    blend ? sample.Blend : (byte)255);
                glTexCoord2f(x * texture.U, y * texture.V);
            }
            glVertex3f(x * 100, y * 100, sample.Height);
        }

        static void PushTransform(MapObject item)
        {
            glPushMatrix();
            glTranslatef(item.X, item.Y, item.Z);
            glRotatef(item.RZ, 0, 0, 1);
            glRotatef(item.RY, 0, 1, 0);
            glRotatef(item.RX, 1, 0, 0);
            glScalef(item.Scale, item.Scale, item.Scale);
        }

        string TexturePath(string name)
        {
            string file = Path.GetFileName(name);
            if (string.IsNullOrEmpty(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            string packed = Path.ChangeExtension(file, AssetImages.Packed(Path.GetExtension(file)));
            string path = map.ObjectFile(packed);
            return File.Exists(path) ? path : map.ObjectFile(file);
        }

        Model BuildModel(int type)
        {
            var placeholder = new Model { Min = new Vector3(-35, -35, 0), Max = new Vector3(35, 35, 85), Radius = 120 };
            string path = map.ObjectFile(MapStorage.ModelName(type));
            if (!File.Exists(path)) return placeholder;
            try
            {
                var model = AssetModel.Load(path);
                var pose = model.Pose(0, 0);
                var materials = new List<Surface>();
                Vector3 lo = new Vector3(float.MaxValue), hi = new Vector3(float.MinValue);
                foreach (var mesh in model.Meshes)
                {
                    materials.Add(LoadTexture(TexturePath(mesh.Texture)));
                    for (int i = 0; i < mesh.Positions.Length; ++i)
                    {
                        var p = mesh.Positions[i];
                        if (mesh.Nodes[i] >= 0) p = mesh.Positions[i] = Vector3.Transform(p, pose[mesh.Nodes[i]]);
                        lo = Vector3.Min(lo, p);
                        hi = Vector3.Max(hi, p);
                    }
                    for (int i = 0; i < mesh.Normals.Length; ++i)
                    {
                        int node = mesh.NormalNodes[i];
                        if (node >= 0 && node < pose.Length)
                            mesh.Normals[i] = Vector3.TransformNormal(mesh.Normals[i], pose[node]);
                    }
                }
                if (lo.X > hi.X) return placeholder;
                var result = new Model { Min = lo, Max = hi, List = Lists(1), Materials = materials, Meshes = model.Meshes,
                    Radius = Vector3.Max(Vector3.Abs(lo), Vector3.Abs(hi)).Length() };
                glNewList(result.List, Compile);
                for (int i = 0; i < model.Meshes.Count; ++i)
                {
                    var mesh = model.Meshes[i];
                    Use(materials[i]);
                    glBegin(Triangles);
                    foreach (var face in mesh.Faces)
                    {
                        Vertex(mesh, face.A, face.U, face.NormalA);
                        Vertex(mesh, face.B, face.V, face.NormalB);
                        Vertex(mesh, face.C, face.W, face.NormalC);
                    }
                    glEnd();
                    // Retain only the posed triangles and UV data needed for click picking.
                    mesh.Nodes = mesh.NormalNodes = null;
                    mesh.Normals = null;
                }
                glEndList();
                return result;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentException ||
                e is OverflowException || e is UnauthorizedAccessException || e is DllNotFoundException)
            {
                return placeholder;
            }
        }

        static void Vertex(AssetModel.Mesh mesh, int vertex, int tex, int normal)
        {
            var n = normal >= 0 && normal < mesh.Normals.Length ? mesh.Normals[normal] : Vector3.UnitZ;
            byte shade = (byte)(162 + 93 * Math.Min(1, Math.Abs(n.Z * .82f + n.X * .33f - n.Y * .46f)));
            glColor4ub(shade, shade, shade, 255);
            var uv = mesh.UV[tex];
            var p = mesh.Positions[vertex];
            glTexCoord2f(uv.X, uv.Y);
            glVertex3f(p.X, p.Y, p.Z);
        }

        static void Box(Vector3 lo, Vector3 hi)
        {
            glBegin(Lines);
            for (int i = 0; i < 8; ++i)
            {
                float x = (i & 1) == 0 ? lo.X : hi.X;
                float y = (i & 2) == 0 ? lo.Y : hi.Y;
                float z = (i & 4) == 0 ? lo.Z : hi.Z;
                if ((i & 1) == 0) { glVertex3f(x, y, z); glVertex3f(hi.X, y, z); }
                if ((i & 2) == 0) { glVertex3f(x, y, z); glVertex3f(x, hi.Y, z); }
                if ((i & 4) == 0) { glVertex3f(x, y, z); glVertex3f(x, y, hi.Z); }
            }
            glEnd();
        }

        void Ground(float x, float y)
        {
            glVertex3f(x * 100, y * 100, HeightAt(x, y) + 4);
        }

        void Mark(int x, int y, int x2, int y2, bool active)
        {
            if (active)
            {
                glEnable(Blend);
                glColor4ub(245, 249, 253, 55);
                glBegin(Triangles);
                Ground(x, y); Ground(x2 + 1, y); Ground(x2 + 1, y2 + 1);
                Ground(x, y); Ground(x2 + 1, y2 + 1); Ground(x, y2 + 1);
                glEnd();
                glDisable(Blend);
                glLineWidth(3);
                glColor4ub(255, 255, 255, 255);
            }
            glBegin(Loop);
            Ground(x, y); Ground(x2 + 1, y); Ground(x2 + 1, y2 + 1); Ground(x, y2 + 1);
            glEnd();
            float u = (x + x2 + 1) * .5f, v = (y + y2 + 1) * .5f;
            glBegin(Lines);
            Ground(u, v);
            glVertex3f(u * 100, v * 100, HeightAt(u, v) + 170);
            glEnd();
            if (active) glLineWidth(2);
        }

        void DrawAnnotations()
        {
            glLineWidth(2);
            if (ShowMarkers)
            {
                foreach (var gate in map.Gates)
                {
                    if (gate.Id == map.EntryGate) glColor4ub(97, 234, 173, 255);
                    else glColor4ub(90, 201, 255, 255);
                    Mark(gate.X, gate.Y, gate.X2, gate.Y2, gate == Selected);
                }
                foreach (var spawn in map.Spawns)
                {
                    if (spawn.Kind == 0)
                    {
                        glColor4ub(255, 216, 79, 255);
                        Mark(spawn.X, spawn.Y, spawn.X, spawn.Y, spawn == Selected);
                    }
                    else
                    {
                        glColor4ub(255, 102, 122, 255);
                        Mark(spawn.X, spawn.Y, spawn.X2, spawn.Y2, spawn == Selected);
                    }
                }
            }
            if (Selected is MapObject item && ShowObjects)
            {
                Model model;
                if (models.TryGetValue(item.Type, out model))
                {
                    glColor4ub(255, 221, 80, 255);
                    glBegin(Lines);
                    glVertex3f(item.X, item.Y, item.Z);
                    Ground(item.X / 100, item.Y / 100);
                    glEnd();
                    PushTransform(item);
                    Box(model.Min, model.Max);
                    // The local axes show orientation while turning or moving objects.
                    float axis = Math.Max(70, (model.Max - model.Min).Length() * .32f);
                    glBegin(Lines);
                    glColor4ub(252, 92, 83, 255);
                    glVertex3f(0, 0, 0); glVertex3f(axis, 0, 0);
                    glColor4ub(97, 234, 173, 255);
                    glVertex3f(0, 0, 0); glVertex3f(0, axis, 0);
                    glColor4ub(90, 201, 255, 255);
                    glVertex3f(0, 0, 0); glVertex3f(0, 0, axis);
                    glEnd();
                    glPopMatrix();
                }
            }
            if (Area.HasValue)
            {
                var area = Area.Value;
                Mark(area.Left, area.Top, area.Right - 1, area.Bottom - 1, true);
            }
            else if (brushRadius >= 0)
            {
                float x = (float)Math.Floor(brush.X) + .5f, y = (float)Math.Floor(brush.Y) + .5f;
                for (int pass = 0; pass < 2; ++pass)
                {
                    if (pass == 0) { glColor4ub(16, 25, 30, 255); glLineWidth(4); }
                    else { glColor4ub(246, 245, 192, 255); glLineWidth(2); }
                    glBegin(Loop);
                    for (int i = 0; i < 64; ++i)
                    {
                        double t = i * Math.PI / 32;
                        Ground(x + (float)Math.Cos(t) * (brushRadius + .5f), y + (float)Math.Sin(t) * (brushRadius + .5f));
                    }
                    glEnd();
                }
            }
            glLineWidth(1);
        }
    }
}
