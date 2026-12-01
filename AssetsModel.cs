using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace TitanDataStudio
{
    internal sealed class AssetModel
    {
        internal sealed class Mesh
        {
            internal Vector3[] Positions;
            internal short[] Nodes;
            internal Vector3[] Normals;
            internal short[] NormalNodes;
            internal Vector2[] UV;
            internal readonly List<Face> Faces = new List<Face>();
            internal string Texture;
        }

        internal struct Face
        {
            internal int A, B, C, U, V, W, NormalA, NormalB, NormalC;
            internal Face(int a, int b, int c, int u, int v, int w, int na, int nb, int nc)
            {
                A = a; B = b; C = c; U = u; V = v; W = w;
                NormalA=na; NormalB=nb; NormalC=nc;
            }
        }

        private sealed class Bone
        {
            internal int Parent = -1;
            internal int Track;
            internal bool Dummy;
        }

        internal readonly List<Mesh> Meshes = new List<Mesh>();
        internal int[] Frames;
        internal string Name;
        internal int Version;
        internal int BoneCount { get { return bones.Length; } }
        private Bone[] bones;
        private int[] trackStart;
        private byte[] data;

        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
        [DllImport("TitanModelCodec.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int DecodeModel14([In, Out] byte[] bytes, int size);

        private sealed class Reader
        {
            internal byte[] Bytes;
            internal int Pos;
            internal void Need(int n)
            {
                if (n < 0 || n > Bytes.Length - Pos)
                    throw new InvalidDataException(UiText.T("模型数据被截断，偏移 0x", "Truncated model data at offset 0x") + Pos.ToString("X"));
            }
            internal void Skip(int n) { Need(n); Pos += n; }
            internal int Byte() { Need(1); return Bytes[Pos++]; }
            internal short Short() { Need(2); short n = BitConverter.ToInt16(Bytes, Pos); Pos += 2; return n; }
            internal int Count(int max)
            {
                int n = Short();
                if (n < 0 || n > max) throw new InvalidDataException(UiText.T("模型记录数无效，偏移 0x", "Invalid model record count at offset 0x") + (Pos-2).ToString("X"));
                return n;
            }
            internal float Float()
            {
                Need(4);
                float v = BitConverter.ToSingle(Bytes, Pos);
                Pos += 4;
                if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException(UiText.T("模型坐标无效。", "Invalid model coordinate."));
                return v;
            }
            internal string String32()
            {
                Need(32);
                int length = Array.IndexOf(Bytes, (byte)0, Pos, 32);
                string text = Encoding.GetEncoding(1252).GetString(Bytes, Pos, length < 0 ? 32 : length-Pos);
                Pos += 32;
                return text;
            }
        }

        internal static AssetModel Load(string path)
        {
            if (new FileInfo(path).Length > 128 * 1024 * 1024) throw new InvalidDataException(UiText.T("模型超过 128 MiB。", "The model exceeds 128 MiB."));
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 8 || b[0] != 'B' || b[1] != 'M' || b[2] != 'D')
                throw new InvalidDataException(UiText.T("文件没有 BMD 模型标识。", "Missing BMD model signature."));
            var model = new AssetModel {Version = b[3]};
            var r = new Reader {Bytes = b, Pos = 4};
            if (model.Version == 12 || model.Version == 14)
            {
                if (BitConverter.ToInt32(b, 4) != b.Length - 8) throw new InvalidDataException(UiText.T("BMD 加密区长度与文件长度不符。", "The encrypted BMD block length does not match the file length."));
                if (model.Version == 14)
                {
                    byte[] cipher = new byte[b.Length-8];
                    Buffer.BlockCopy(b, 8, cipher, 0, cipher.Length);
                    if (DecodeModel14(cipher, cipher.Length) == 0) throw new InvalidDataException(UiText.T("模型 0x0E 解码失败。", "Could not decode the version 0x0E model."));
                    r.Bytes = cipher;
                    r.Pos = 34;
                }
                else
                {
                    byte[] key = {209,115,82,246,210,154,203,39,62,175,89,49,55,179,231,162};
                    int rolling = 94;
                    for (int i = 8; i < b.Length; ++i)
                    {
                        byte enc = b[i];
                        b[i] = unchecked((byte)((enc ^ key[(i-8) & 15]) - rolling));
                        rolling = enc + 61;
                    }
                    r.Pos = 8;
                }
            }
            else if (model.Version != 10) throw new InvalidDataException(UiText.T("不支持的模型版本 0x", "Unsupported model version 0x") + model.Version.ToString("X2"));
            model.Name = r.String32();
            int meshCount = r.Count(1024), boneCount = r.Count(4096), actionCount = r.Count(4096);
            for (int index = 0; index < meshCount; index++) model.Meshes.Add(ReadMesh(r, boneCount));
            model.Frames = new int[actionCount];
            model.trackStart = new int[actionCount];
            int trackSize = 0;
            for (int i = 0; i < actionCount; ++i)
            {
                int n = model.Frames[i] = r.Count(short.MaxValue);
                model.trackStart[i] = trackSize;
                trackSize = checked(trackSize + 24*n);
                if (r.Byte() != 0) r.Skip(12*n);
            }
            model.bones = new Bone[boneCount];
            for (int i = 0; i < boneCount; ++i)
            {
                var bone = model.bones[i] = new Bone {Dummy = r.Byte() != 0};
                if (bone.Dummy) continue;
                r.Skip(32);
                bone.Parent = r.Short();
                if (bone.Parent < -1 || bone.Parent >= boneCount) throw new InvalidDataException(UiText.T("模型骨骼父节点无效。", "Invalid parent bone in the model."));
                bone.Track = r.Pos;
                r.Skip(trackSize);
            }
            model.data = r.Bytes;
            return model;
        }

        private static Mesh ReadMesh(Reader r, int bones)
        {
            int vertices = r.Count(short.MaxValue), normals = r.Count(short.MaxValue);
            int uv = r.Count(short.MaxValue), faces = r.Count(short.MaxValue);
            r.Skip(2); // material index; filename follows this mesh's faces
            r.Need(checked(vertices*16 + normals*20 + uv*8 + faces*64 + 32));
            var m = new Mesh { Positions = new Vector3[vertices], Nodes = new short[vertices], UV = new Vector2[uv] };
            for (int i = 0; i < vertices; ++i)
            {
                m.Nodes[i] = r.Short();
                if (m.Nodes[i] < -1 || m.Nodes[i] >= bones) throw new InvalidDataException(UiText.T("模型顶点骨骼索引越界。", "A vertex refers to a bone outside the model."));
                r.Skip(2);
                m.Positions[i] = new Vector3(r.Float(), r.Float(), r.Float());
            }
            m.Normals = new Vector3[normals]; m.NormalNodes = new short[normals];
            for (int i = 0; i < normals; ++i)
            {
                m.NormalNodes[i] = r.Short();
                r.Skip(2);
                m.Normals[i] = new Vector3(r.Float(),r.Float(),r.Float());
                r.Skip(4);
            }
            for (int i = 0; i < uv; ++i) m.UV[i] = new Vector2(r.Float(), r.Float());
            int[] vi = new int[4], ti = new int[4], ni = new int[4];
            for (int i = 0; i < faces; ++i)
            {
                int end = r.Pos + 64;
                int sides = r.Byte();
                r.Skip(1);
                for (int j = 0; j < 4; ++j) vi[j] = r.Short();
                for (int j = 0; j < 4; ++j) ni[j] = r.Short();
                for (int j = 0; j < 4; ++j) ti[j] = r.Short();
                r.Pos = end;
                if (sides != 3 && sides != 4) throw new InvalidDataException(UiText.T("模型多边形边数无效。", "Invalid number of sides in a model face."));
                for (int j = 0; j < sides; ++j)
                    if (vi[j] < 0 || vi[j] >= vertices || ti[j] < 0 || ti[j] >= uv)
                        throw new InvalidDataException(UiText.T("模型面片索引越界。", "Model face index out of range."));
                m.Faces.Add(new Face(vi[0], vi[1], vi[2], ti[0], ti[1], ti[2],ni[0],ni[1],ni[2]));
                if (sides == 4) m.Faces.Add(new Face(vi[0], vi[2], vi[3], ti[0], ti[2], ti[3],ni[0],ni[2],ni[3]));
            }
            m.Texture = r.String32();
            return m;
        }

        internal Matrix4x4[] Pose(int action, int frame)
        {
            var result = new Matrix4x4[bones.Length];
            var done = new byte[bones.Length];
            for (int i = 0; i < bones.Length; ++i)
            {
                var b = bones[i];
                result[i] = Matrix4x4.Identity;
                if (b.Dummy || Frames.Length == 0 || Frames[action] == 0) continue;
                int at = b.Track + trackStart[action] + frame * 12;
                var p = VectorAt(at);
                var a = VectorAt(at + Frames[action] * 12);
                result[i] = Matrix4x4.CreateRotationX(a.X) * Matrix4x4.CreateRotationY(a.Y) *
                    Matrix4x4.CreateRotationZ(a.Z) * Matrix4x4.CreateTranslation(p);
            }
            // Use an explicit stack, including for malformed cyclic hierarchies.
            var stack = new Stack<int>();
            for (int i = 0; i < bones.Length; ++i)
            {
                int at = i;
                while (at >= 0 && done[at] == 0)
                {
                    done[at] = 1; stack.Push(at); at = bones[at].Parent;
                }
                if (at >= 0 && done[at] == 1) throw new InvalidDataException(UiText.T("模型骨骼形成循环。", "The model's bone hierarchy contains a cycle."));
                while (stack.Count != 0)
                {
                    int j = stack.Pop(), parent = bones[j].Parent;
                    if (parent >= 0) result[j] *= result[parent];
                    done[j] = 2;
                }
            }
            return result;
        }

        // The equipment exporter reuses the client's named, numbered skeleton and rest transforms.
        internal string RestBone(int index, out int parent, out Vector3 position, out Vector3 rotation)
        {
            var bone = bones[index];
            parent = bone.Parent;
            position = rotation = Vector3.Zero;
            if (bone.Dummy) return null;
            if (Frames.Length == 0 || Frames[0] == 0)
                throw new InvalidDataException(UiText.T("装备模板没有可用的参考姿势。", "A reference equipment model needs a rest pose."));
            position = VectorAt(bone.Track);
            rotation = VectorAt(bone.Track + Frames[0] * 12);
            return new Reader { Bytes = data, Pos = bone.Track - 34 }.String32();
        }

        private Vector3 VectorAt(int at)
        {
            return new Vector3(BitConverter.ToSingle(data, at), BitConverter.ToSingle(data, at+4), BitConverter.ToSingle(data, at+8));
        }
    }
}
