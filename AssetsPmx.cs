using System;
using System.IO;
using System.Numerics;
using System.Text;

namespace TitanDataStudio
{
    internal sealed partial class MmdModel
    {
        internal sealed class Material
        {
            internal string Name, Texture;
            internal Vector4 Diffuse;
            internal int IndexCount;
            internal bool DoubleSided;
        }

        private struct Vertex
        {
            internal Vector3 Position, Normal;
            internal Vector2 UV;
            internal int Bone;
        }

        private sealed class Joint
        {
            internal string Name, English;
            internal int Parent;
            internal Vector3 Origin;
        }

        private Vertex[] vertices;
        private int[] indices;
        private Joint[] joints;
        internal Material[] Materials { get; private set; }

        internal static MmdModel Load(string pmxPath)
        {
            using (var stream = File.OpenRead(pmxPath))
            using (var reader = new PmxReader(stream))
            {
                if (stream.Length > 128L * 1024 * 1024) throw Error("PMX 文件超过 128 MiB。", "PMX exceeds 128 MiB.");
                try { return reader.ReadModel(); }
                catch (EndOfStreamException ex)
                {
                    throw new InvalidDataException(UiText.T("PMX 数据被截断。", "Truncated PMX record."), ex);
                }
                catch (DecoderFallbackException ex)
                {
                    throw new InvalidDataException(UiText.T("PMX 字符串编码无效。", "Malformed PMX text."), ex);
                }
            }
        }

        private static InvalidDataException Error(string chinese, string english)
        {
            return new InvalidDataException(UiText.T(chinese, english));
        }

        private sealed class PmxReader : BinaryReader
        {
            private Encoding encoding;
            private int vertexWidth, textureWidth, boneWidth, extraUV;
            private bool pmx21;
            private int highestSkinBone = -1;
            internal PmxReader(Stream input) : base(input) { }

            private void Skip(long bytes)
            {
                if (bytes < 0 || bytes > BaseStream.Length - BaseStream.Position)
                    throw new EndOfStreamException("Truncated PMX record.");
                BaseStream.Position += bytes;
            }

            private int Count(int max, int minBytes)
            {
                int n = ReadInt32();
                if (n < 0 || n > max || (long)n * minBytes > BaseStream.Length - BaseStream.Position)
                    throw Error("PMX 记录数无效，偏移 " + (BaseStream.Position - 4), "Invalid PMX record count at " + (BaseStream.Position - 4));
                return n;
            }

            private string Text()
            {
                int n = Count(4 * 1024 * 1024, 1);
                return encoding.GetString(ReadBytes(n));
            }

            private float Number()
            {
                float v = ReadSingle();
                if (float.IsNaN(v) || float.IsInfinity(v)) throw Error("PMX 坐标或权重含有无效数值。", "Non-finite PMX coordinate or weight.");
                return v;
            }

            private Vector3 Vector() { return new Vector3(Number(), Number(), Number()); }

            private int Width()
            {
                int w = ReadByte();
                if (w != 1 && w != 2 && w != 4) throw Error("PMX 索引字节数无效。", "Invalid PMX index width.");
                return w;
            }

            private int Index(int width, bool unsigned = false)
            {
                if (width == 1) return unsigned ? (int)ReadByte() : ReadSByte();
                if (width == 2) return unsigned ? (int)ReadUInt16() : ReadInt16();
                return ReadInt32();
            }

            internal MmdModel ReadModel()
            {
                if (ReadUInt32() != 0x20584d50) throw Error("文件没有 PMX 模型标识。", "Expected a PMX model.");
                float version = Number();
                pmx21 = version == 2.1f;
                if (version != 2.0f && !pmx21) throw Error("目前支持 PMX 2.0 和 2.1。", "Supported PMX versions: 2.0 and 2.1.");
                int header = ReadByte();
                if (header < 8) throw Error("PMX 文件头不完整。", "Incomplete PMX header.");
                int codec = ReadByte();
                if (codec > 1) throw Error("PMX 文本编码无效。", "Invalid PMX text encoding.");
                encoding = codec == 0 ? (Encoding)new UnicodeEncoding(false, false, true) : new UTF8Encoding(false, true);
                extraUV = ReadByte();
                if (extraUV > 4) throw Error("PMX 附加 UV 数量无效。", "Invalid PMX additional UV count.");
                vertexWidth = Width(); textureWidth = Width(); Width(); boneWidth = Width(); Width(); Width();
                Skip(header - 8);
                for (int i = 0; i < 4; ++i) Text(); // names and comments
                var model = new MmdModel();
                model.vertices = new Vertex[Count(1000000, 38)];
                var bones = new int[4];
                for (int i = 0; i < model.vertices.Length; ++i)
                {
                    var v = new Vertex {Position = Vector(), Normal = Vector(), UV = new Vector2(Number(), Number())};
                    Skip(16 * extraUV);
                    v.Bone = ReadSkin(bones);
                    Skip(4); // edge scale
                    model.vertices[i] = v;
                }
                model.indices = new int[Count(3000000, vertexWidth)];
                for (int i = 0; i < model.indices.Length; ++i)
                {
                    int index = Index(vertexWidth, true);
                    if (index < 0 || index >= model.vertices.Length) throw Error("PMX 面片引用的顶点越界。", "PMX face vertex out of range.");
                    model.indices[i] = index;
                }
                var textures = new string[Count(65535, 4)];
                for (int i = 0; i < textures.Length; ++i) textures[i] = Text();
                model.Materials = new Material[Count(16384, 80)];
                int remaining = model.indices.Length;
                for (int i = 0; i < model.Materials.Length; ++i)
                {
                    var m = new Material {Name = Text()};
                    Text();
                    m.Diffuse = new Vector4(Number(), Number(), Number(), Number());
                    Skip(12 + 4 + 12); // specular, shininess, ambient
                    m.DoubleSided = (ReadByte() & 1) != 0;
                    Skip(16 + 4); // outline
                    int tex = Index(textureWidth);
                    if (tex < -1 || tex >= textures.Length) throw Error("PMX 材质引用的贴图越界。", "PMX material texture out of range.");
                    m.Texture = tex < 0 ? null : textures[tex];
                    Skip(textureWidth + 1); // sphere map
                    int shared = ReadByte();
                    if (shared > 1) throw Error("PMX 卡通着色贴图标记无效。", "Invalid PMX toon flag.");
                    Skip(shared == 1 ? 1 : textureWidth);
                    Text(); // memo
                    m.IndexCount = ReadInt32();
                    if (m.IndexCount < 0 || m.IndexCount > remaining || m.IndexCount % 3 != 0)
                        throw Error("PMX 材质对应的三角形范围无效。", "Invalid PMX material triangle range.");
                    remaining -= m.IndexCount;
                    model.Materials[i] = m;
                }
                if (remaining != 0) throw Error("PMX 材质未覆盖全部面片。", "PMX materials do not cover the face table.");
                model.joints = new Joint[Count(16384, 26)];
                for (int i = 0; i < model.joints.Length; ++i)
                    model.joints[i] = ReadJoint(model.joints.Length);
                if (highestSkinBone >= model.joints.Length) throw Error("PMX 顶点引用的骨骼越界。", "PMX vertex bone out of range.");
                // Morphs, display frames and physics follow the bone table. MU uses the rest mesh.
                model.ValidateHierarchy();
                return model;
            }

            private int ReadSkin(int[] bones)
            {
                int type = ReadByte();
                if (type > 4 || (type == 4 && !pmx21)) throw Error("PMX 顶点使用了未知的蒙皮方式。", "Unknown PMX vertex deformation mode.");
                if (type == 0) return SkinIndex();
                int n = type == 1 || type == 3 ? 2 : 4;
                for (int i = 0; i < n; ++i) bones[i] = SkinIndex();
                // MU has one bone per vertex. Select the greatest non-zero influence.
                if (n == 2)
                {
                    float first = Number();
                    if (first < -0.0001f || first > 1.0001f) throw Error("PMX 顶点的蒙皮权重无效。", "Invalid PMX skin weight.");
                    if (type == 3) Skip(36); // SDEF C, R0, R1
                    return bones[1] < 0 || (bones[0] >= 0 && first >= 0.5f) ? bones[0] : bones[1];
                }
                float best = 0;
                int result = -1;
                for (int i = 0; i < n; ++i)
                {
                    float weight = Number();
                    if (weight < -0.0001f || weight > 1.0001f) throw Error("PMX 顶点的蒙皮权重无效。", "Invalid PMX skin weight.");
                    if (weight > best && bones[i] >= 0) { best = weight; result = bones[i]; }
                }
                return result;
            }

            private int SkinIndex()
            {
                int bone = Index(boneWidth);
                if (bone < -1) throw Error("PMX 顶点引用的骨骼越界。", "PMX vertex bone out of range.");
                highestSkinBone = Math.Max(highestSkinBone, bone);
                return bone;
            }

            private Joint ReadJoint(int count)
            {
                var bone = new Joint {Name = Text(), English = Text(), Origin = Vector(), Parent = Index(boneWidth)};
                if (bone.Parent < -1 || bone.Parent >= count) throw Error("PMX 父骨骼索引越界。", "PMX parent bone out of range.");
                Skip(4);
                int flags = ReadUInt16();
                Skip((flags & 1) != 0 ? boneWidth : 12);
                if ((flags & 0x300) != 0) Skip(boneWidth + 4);
                if ((flags & 0x400) != 0) Skip(12);
                if ((flags & 0x800) != 0) Skip(24);
                if ((flags & 0x2000) != 0) Skip(4);
                if ((flags & 0x20) != 0)
                {
                    Skip(boneWidth + 8);
                    int links = Count(16384, boneWidth + 1);
                    for (int i = 0; i < links; ++i)
                    {
                        Skip(boneWidth);
                        int limited = ReadByte();
                        if (limited > 1) throw Error("PMX 反向运动学限制标记无效。", "Invalid PMX IK limit flag.");
                        if (limited != 0) Skip(24);
                    }
                }
                return bone;
            }
        }

        private void ValidateHierarchy()
        {
            var visiting = new byte[joints.Length];
            for (int i = 0; i < joints.Length; ++i)
            {
                int j = i;
                while (j >= 0 && visiting[j] == 0) { visiting[j] = 1; j = joints[j].Parent; }
                if (j >= 0 && visiting[j] == 1) throw Error("PMX 的骨骼父子关系形成循环。", "Cycle in PMX bone hierarchy.");
                j = i;
                while (j >= 0 && visiting[j] == 1) { visiting[j] = 2; j = joints[j].Parent; }
            }
        }
    }
}
