using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace TitanDataStudio
{
    internal enum MmdPurpose { Npc, Equipment, Item }

    internal sealed partial class MmdModel
    {
        private struct BoundVertex
        {
            internal Vector3 World, WorldNormal, Local, LocalNormal;
            internal Vector2 UV;
            internal short Node;
            internal int Part;
        }

        private sealed class ExportBone
        {
            internal string Name;
            internal int Parent;
            internal Vector3 Offset, Rotation;
            internal bool Breathes;
        }

        private sealed class Batch
        {
            internal string Texture;
            internal readonly List<int> Vertices = new List<int>();
            internal readonly Dictionary<int, short> Local = new Dictionary<int, short>();
            internal readonly List<short> Corners = new List<short>();
            internal void Corner(int index)
            {
                short local;
                if (!Local.TryGetValue(index, out local))
                {
                    local = (short)Vertices.Count;
                    Local.Add(index, local); Vertices.Add(index);
                }
                Corners.Add(local);
            }
        }

        private static readonly string[] Parts = {"Helm", "Armor", "Pant", "Glove", "Boot"};
        // Smaller than the client's per-mesh scratch buffers. Splits duplicate boundary vertices.
        private const int MeshVertices = 1200, MeshTriangles = 1800, MaxMeshes = 50;

        internal static void ValidateOutput(string modelName, float targetHeight)
        {
            if (string.IsNullOrEmpty(modelName) || modelName.Length > 22 ||
                modelName.Any(c => !(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '-')))
                throw Error("模型基名须由 1–22 个英文字母、数字、下划线或连字符组成。", "Use 1–22 ASCII letters, digits, underscores or hyphens for the model name.");
            string device = modelName.ToUpperInvariant();
            if (device == "CON" || device == "PRN" || device == "AUX" || device == "NUL" ||
                (device.Length == 4 && device[3] >= '1' && device[3] <= '9' &&
                 (device.StartsWith("COM", StringComparison.Ordinal) || device.StartsWith("LPT", StringComparison.Ordinal))))
                throw Error("模型名使用了 Windows 保留的设备名。", "The model name is a reserved Windows device name.");
            if (!(targetHeight > 0 && targetHeight <= 10000)) throw Error("目标尺寸必须大于 0，且不超过 10,000。", "Invalid target model size.");
        }

        internal Dictionary<string, byte[]> Build(MmdPurpose purpose, string modelName, float targetHeight,
                                                   string[] textureNames, string clientRoot)
        {
            if (!Enum.IsDefined(typeof(MmdPurpose), purpose)) throw Error("未知的模型用途。", "Unknown model purpose.");
            ValidateOutput(modelName, targetHeight);
            if (textureNames == null || textureNames.Length != Materials.Length)
                throw Error("每个 PMX 材质都需要对应的输出贴图项。", "Expected one output texture name per PMX material.");
            Coordinates coordinates;
            var bound = MakeVertices(purpose, targetHeight, out coordinates);
            List<ExportBone> rig;
            if (purpose == MmdPurpose.Equipment) rig = BindEquipment(bound, clientRoot);
            else if (purpose == MmdPurpose.Npc) rig = BindCharacter(bound, coordinates);
            else rig = new List<ExportBone> {new ExportBone {Name = "Root", Parent = -1}};

            var batches = new List<Batch>[purpose == MmdPurpose.Equipment ? 5 : 1];
            for (int i = 0; i < batches.Length; ++i) batches[i] = new List<Batch>();
            int faceStart = 0;
            for (int m = 0; m < Materials.Length; ++m)
            {
                int end = faceStart + Materials[m].IndexCount;
                if (Materials[m].Diffuse.W > 0 && end > faceStart)
                {
                    string tex = textureNames[m];
                    if (string.IsNullOrWhiteSpace(tex) || tex.Length > 31 || tex.Any(c => c < 32 || c > 126) ||
                        Path.GetFileName(tex) != tex || tex.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw Error("客户端贴图名须为不超过 31 字节的 ASCII 文件名。", "Expected an ASCII client texture filename (31 bytes maximum).");
                    for (int t = faceStart; t < end; t += 3)
                    {
                        int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                        var va = bound[a]; var vb = bound[b]; var vc = bound[c];
                        int part = vb.Part == vc.Part ? vb.Part : va.Part;
                        var group = batches[part];
                        var batch = group.Count > 0 ? group[group.Count - 1] : null;
                        int triangles = Materials[m].DoubleSided ? 2 : 1;
                        if (batch == null || batch.Texture != tex || batch.Vertices.Count + 3 * triangles > MeshVertices ||
                            batch.Corners.Count + 3 * triangles > MeshTriangles * 3)
                        {
                            if (group.Count >= MaxMeshes) throw Error("网格数超过 MU 客户端上限，请简化几何体或合并材质。", "Too many meshes for the MU client. Simplify the source model or reduce materials.");
                            batch = new Batch {Texture = tex}; group.Add(batch);
                        }
                        // PMX is Y-up and left-handed. Match the MU front face to the imported normals.
                        Vector3 geometric = Vector3.Cross(vb.World - va.World, vc.World - va.World);
                        bool reverse = Vector3.Dot(geometric, va.WorldNormal + vb.WorldNormal + vc.WorldNormal) < 0;
                        int second = reverse ? c : b, third = reverse ? b : c;
                        batch.Corner(a); batch.Corner(second); batch.Corner(third);
                        // BMD has no per-material culling flag. Back faces use their own reversed normals.
                        if (Materials[m].DoubleSided)
                        {
                            batch.Corner(~a); batch.Corner(~third); batch.Corner(~second);
                        }
                    }
                }
                faceStart = end;
            }
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            for (int p = 0; p < batches.Length; ++p)
            {
                string name = (purpose == MmdPurpose.Equipment ? Parts[p] : "") + modelName;
                if (batches[p].Count == 0) throw Error("没有可见三角形的部件：" + name, "No visible triangles for " + name + ".");
                files.Add(name + ".bmd", WriteBmd(name, batches[p], bound, rig, purpose));
            }
            return files;
        }

        private static Vector3 MuAxes(Vector3 source)
        {
            return new Vector3(source.X, source.Z, source.Y);
        }

        private struct Coordinates
        {
            internal float Scale;
            internal Vector3 Origin;
            internal Vector3 ToWorld(Vector3 position) { return (MuAxes(position) - Origin) * Scale; }
        }

        private BoundVertex[] MakeVertices(MmdPurpose purpose, float size, out Coordinates coordinates)
        {
            var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
            // Hidden expression overlays and unused helper vertices do not set the model's size.
            int start = 0, visible = 0;
            foreach (var m in Materials)
            {
                int end = start + m.IndexCount;
                if (m.Diffuse.W > 0)
                    for (int t = start; t < end; ++t)
                    {
                        Vector3 v = MuAxes(vertices[indices[t]].Position);
                        min = Vector3.Min(min, v); max = Vector3.Max(max, v); ++visible;
                    }
                start = end;
            }
            if (visible == 0) throw Error("PMX 中没有可见的三角形。", "The PMX has no visible triangles.");
            var span = max - min;
            float extent = purpose == MmdPurpose.Item ? Math.Max(span.X, Math.Max(span.Y, span.Z)) : span.Z;
            if (extent < 0.00001f || float.IsInfinity(extent)) throw Error("可见模型在所选缩放方向上的尺寸无效。", "The visible model has no usable extent.");
            Vector3 origin = (min + max) * 0.5f;
            if (purpose != MmdPurpose.Item)
            {
                // Authored MMD character origin is normally between the feet. Preserve it for an asymmetric tail or pose.
                if (min.X <= 0 && max.X >= 0) origin.X = 0;
                if (min.Y <= 0 && max.Y >= 0) origin.Y = 0;
                origin.Z = min.Z;
            }
            coordinates = new Coordinates {Origin = origin, Scale = size / extent};
            var bound = new BoundVertex[vertices.Length];
            for (int i = 0; i < bound.Length; ++i)
            {
                var v = vertices[i];
                var normal = MuAxes(v.Normal);
                if (normal.LengthSquared() > 0.0000001f) normal = Vector3.Normalize(normal);
                var world = coordinates.ToWorld(v.Position);
                bound[i] = new BoundVertex {World = world, Local = world, WorldNormal = normal, LocalNormal = normal, UV = v.UV};
            }
            return bound;
        }

        private int FindJoint(params string[] names)
        {
            return Array.FindIndex(joints, j => names.Any(n =>
                n.Equals(j.Name, StringComparison.OrdinalIgnoreCase) || n.Equals(j.English, StringComparison.OrdinalIgnoreCase)));
        }

        private List<ExportBone> BindCharacter(BoundVertex[] bound, Coordinates coordinates)
        {
            var usage = new int[joints.Length];
            foreach (var v in vertices) if (v.Bone >= 0) ++usage[v.Bone];
            int chest = FindJoint("上半身", "upper body", "spine", "torso", "chest");
            int left = FindJoint("左腕", "arm_L", "left arm", "upper_arm.L");
            int right = FindJoint("右腕", "arm_R", "right arm", "upper_arm.R");
            // Reserve room in legacy bone-matrix arrays. Less-used helpers follow their nearest kept parent.
            var selected = Enumerable.Range(0, joints.Length).Where(i => usage[i] != 0 || i == left || i == right || i == chest)
                .OrderByDescending(i => i == chest || i == left || i == right).ThenByDescending(i => usage[i])
                .Take(95).ToArray();
            var keep = new HashSet<int>(selected);
            var mapping = new Dictionary<int, int>();
            var rig = new List<ExportBone> {new ExportBone {Name = "Root", Parent = -1}};
            var pending = new Stack<int>();
            foreach (int child in selected)
            {
                int j = child;
                while (j >= 0 && !mapping.ContainsKey(j))
                {
                    if (keep.Contains(j)) pending.Push(j);
                    j = joints[j].Parent;
                }
                int parent = j;
                while (pending.Count != 0)
                {
                    int source = pending.Pop();
                    var bone = new ExportBone {Name = BoneName(source), Breathes = source == chest,
                        Parent = parent < 0 ? 0 : mapping[parent],
                        Offset = coordinates.ToWorld(joints[source].Origin) -
                                 (parent < 0 ? Vector3.Zero : coordinates.ToWorld(joints[parent].Origin))};
                    mapping.Add(source, rig.Count);
                    rig.Add(bone);
                    parent = source;
                }
            }
            RestArm(left, FindJoint("左手首", "wrist_L", "left wrist", "hand.L"), mapping, rig);
            RestArm(right, FindJoint("右手首", "wrist_R", "right wrist", "hand.R"), mapping, rig);
            var nearest = new int[joints.Length];
            for (int i = 0; i < nearest.Length; ++i)
            {
                int j = i;
                while (j >= 0 && !mapping.ContainsKey(j)) j = joints[j].Parent;
                nearest[i] = j;
            }
            for (int i = 0; i < bound.Length; ++i)
            {
                int j = vertices[i].Bone < 0 ? -1 : nearest[vertices[i].Bone];
                if (j < 0) continue;
                bound[i].Node = (short)mapping[j];
                bound[i].Local -= coordinates.ToWorld(joints[j].Origin);
            }
            return rig;
        }

        private string BoneName(int index)
        {
            string name = joints[index].English;
            if (string.IsNullOrWhiteSpace(name)) name = joints[index].Name;
            if (name.Length > 31 || name.Any(c => c < 32 || c > 126)) return "Bone" + index;
            return name;
        }

        private void RestArm(int arm, int wrist, Dictionary<int, int> mapping, List<ExportBone> rig)
        {
            if (arm < 0 || wrist < 0) return;
            int ancestor = wrist;
            while (ancestor >= 0 && ancestor != arm) ancestor = joints[ancestor].Parent;
            if (ancestor != arm) return;
            var direction = MuAxes(joints[wrist].Origin - joints[arm].Origin);
            float spread = (float)Math.Atan2(Math.Abs(direction.X), -direction.Z);
            // An A/T rest pose is wide. Leave a small clearance between the hands and the hips.
            float lower = Math.Min(1.30f, Math.Max(0, spread - 0.34f));
            rig[mapping[arm]].Rotation.Y = Math.Sign(direction.X) * lower;
        }

        private static void Vector(BinaryWriter writer, Vector3 v)
        {
            writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z);
        }

        private static void Name(BinaryWriter writer, string value)
        {
            byte[] field = new byte[32];
            byte[] text = Encoding.ASCII.GetBytes(value);
            Buffer.BlockCopy(text, 0, field, 0, Math.Min(text.Length, 31));
            writer.Write(field);
        }

        private static byte[] WriteBmd(string name, List<Batch> batches, BoundVertex[] vertices,
                                       List<ExportBone> rig, MmdPurpose purpose)
        {
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(new byte[] {(byte)'B', (byte)'M', (byte)'D', 10});
                Name(w, name);
                var frames = purpose == MmdPurpose.Npc ? new short[] {9,9,2,2,2,2,2,2,2,2,2,2} : new short[] {1};
                w.Write((short)batches.Count); w.Write((short)rig.Count); w.Write((short)frames.Length);
                for (int i = 0; i < batches.Count; ++i) WriteMesh(w, batches[i], (short)i, vertices);
                foreach (short count in frames) { w.Write(count); w.Write(false); }
                foreach (var bone in rig)
                {
                    w.Write(bone.Name == null);
                    if (bone.Name == null) continue;
                    Name(w, bone.Name); w.Write((short)bone.Parent);
                    for (int a = 0; a < frames.Length; ++a)
                    {
                        for (int k = 0; k < frames[a]; ++k) Vector(w, bone.Offset);
                        for (int k = 0; k < frames[a]; ++k)
                        {
                            var r = bone.Rotation;
                            if (a < 2 && bone.Breathes) r.X += 0.018f * (float)Math.Sin(2 * Math.PI * k / (frames[a] - 1));
                            Vector(w, r);
                        }
                    }
                }
                return stream.ToArray();
            }
        }

        private static void WriteMesh(BinaryWriter w, Batch mesh, short textureIndex, BoundVertex[] vertices)
        {
            short n = (short)mesh.Vertices.Count;
            w.Write(n); w.Write(n); w.Write(n); w.Write((short)(mesh.Corners.Count / 3)); w.Write(textureIndex);
            foreach (int key in mesh.Vertices)
            {
                int i = key < 0 ? ~key : key;
                w.Write(vertices[i].Node); w.Write((short)0); Vector(w, vertices[i].Local);
            }
            for (short i = 0; i < n; ++i)
            {
                int key = mesh.Vertices[i];
                var v = vertices[key < 0 ? ~key : key];
                w.Write(v.Node); w.Write((short)0); Vector(w, key < 0 ? -v.LocalNormal : v.LocalNormal);
                w.Write(i); w.Write((short)0);
            }
            foreach (int key in mesh.Vertices)
            {
                var uv = vertices[key < 0 ? ~key : key].UV;
                w.Write(uv.X); w.Write(uv.Y);
            }
            var unused = new byte[38];
            for (int t = 0; t < mesh.Corners.Count; t += 3)
            {
                w.Write((byte)3); w.Write((byte)0);
                for (int field = 0; field < 3; ++field)
                {
                    w.Write(mesh.Corners[t]); w.Write(mesh.Corners[t + 1]); w.Write(mesh.Corners[t + 2]); w.Write((short)0);
                }
                w.Write(unused);
            }
            Name(w, mesh.Texture);
        }
    }
}
