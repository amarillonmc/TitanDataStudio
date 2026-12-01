using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace TitanDataStudio
{
    internal sealed partial class MmdModel
    {
        private struct Attachment
        {
            internal int Part, Node;
            internal Vector3 World;
        }

        private List<ExportBone> BindEquipment(BoundVertex[] bound, string clientRoot)
        {
            if (string.IsNullOrWhiteSpace(clientRoot))
                throw Error("请选择含有 Male01 五件装备模板的 MU 客户端。", "Select the MU client containing the five Male01 equipment templates.");
            var models = new AssetModel[Parts.Length];
            for (int p = 0; p < models.Length; ++p)
                models[p] = AssetModel.Load(Path.Combine(clientRoot, "Data", "Player", Parts[p] + "Male01.bmd"));

            var reference = models[1]; // ArmorMale01 has the upright bind pose.
            if (reference.BoneCount == 0 || reference.BoneCount > 128)
                throw Error("装备模板的骨架不受支持。", "Unsupported MU equipment template skeleton.");
            var pose = reference.Pose(0, 0);
            var inverse = new Matrix4x4[pose.Length];
            var rig = new List<ExportBone>();
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pose.Length; ++i)
            {
                var b = new ExportBone();
                b.Name = reference.RestBone(i, out b.Parent, out b.Offset, out b.Rotation);
                rig.Add(b);
                if (b.Name == null) continue;
                byName[b.Name] = i;
                if (!Matrix4x4.Invert(pose[i], out inverse[i])) throw Error("装备模板的绑定矩阵不可逆。", "Singular equipment bind transform.");
            }
            // Some pieces store an inventory pose. Transform their local geometry with the same
            // upright skeleton before sampling surfaces or classifying seams.
            var surface = new List<Attachment>();
            for (int p = 0; p < models.Length; ++p)
            {
                var model = models[p];
                var nodes = new int[model.BoneCount];
                for (int i = 0; i < nodes.Length; ++i)
                {
                    int parent; Vector3 t, r;
                    string name = model.RestBone(i, out parent, out t, out r);
                    int node;
                    nodes[i] = name != null && byName.TryGetValue(name, out node) ? node : -1;
                }
                foreach (var mesh in model.Meshes)
                    for (int i = 0; i < mesh.Positions.Length; ++i)
                    {
                        int j = mesh.Nodes[i] < 0 ? -1 : nodes[mesh.Nodes[i]];
                        if (j >= 0)
                            surface.Add(new Attachment {Part = p, Node = j, World = Vector3.Transform(mesh.Positions[i], pose[j])});
                    }
            }
            if (surface.Count == 0) throw Error("装备模板没有可用的表面顶点。", "No equipment template surface vertices.");
            var known = new Attachment?[joints.Length];
            for (int i = 0; i < known.Length; ++i) known[i] = StandardAttachment(joints[i], byName);
            var inherited = new Attachment?[known.Length];
            for (int i = 0; i < inherited.Length; ++i)
            {
                int parent = i;
                while (parent >= 0 && !known[parent].HasValue) parent = joints[parent].Parent;
                if (parent >= 0) inherited[i] = known[parent];
            }
            for (int i = 0; i < bound.Length; ++i)
            {
                int bone = vertices[i].Bone;
                var fixedPoint = bone < 0 ? null : inherited[bone];
                var attachment = fixedPoint ?? Nearest(bound[i].World, surface);
                bound[i].Part = attachment.Part;
                bound[i].Node = (short)attachment.Node;
                bound[i].Local = Vector3.Transform(bound[i].World, inverse[attachment.Node]);
                bound[i].LocalNormal = Vector3.TransformNormal(bound[i].WorldNormal, inverse[attachment.Node]);
            }
            return rig;
        }

        private static Attachment Nearest(Vector3 position, List<Attachment> surface)
        {
            float distance = float.PositiveInfinity;
            Attachment nearest = surface[0];
            foreach (var sample in surface)
            {
                float d = Vector3.DistanceSquared(position, sample.World);
                if (d < distance) { nearest = sample; distance = d; }
            }
            return nearest;
        }

        private static Attachment? StandardAttachment(Joint joint, Dictionary<string, int> byName)
        {
            // A joint's children inherit its attachment. Ribbons, ears, hair and fingers then
            // follow their anatomical parent even where another body surface is closer.
            string name = joint.Name, target = null;
            int part = 1;
            switch (name)
            {
                case "頭": target = "Head"; part = 0; break;
                case "首": target = "Neck"; break;
                case "上半身": target = "Spine"; break;
                case "上半身2": case "上半身２": target = "Spine1"; break;
                case "下半身": case "腰": target = "Pelvis"; part = 2; break;
            }
            if (name.StartsWith("左", StringComparison.Ordinal) || name.StartsWith("右", StringComparison.Ordinal))
            {
                string side = name[0] == '左' ? "L " : "R ";
                switch (name.Substring(1))
                {
                    case "肩": target = side + "Clavicle"; break;
                    case "腕": case "腕捩": target = side + "UpperArm"; break;
                    case "ひじ": case "肘": target = side + "Forearm"; part = 3; break;
                    case "手首": target = side + "Hand"; part = 3; break;
                    case "足": target = side + "Thigh"; part = 2; break;
                    case "ひざ": case "膝": target = side + "Calf"; part = 2; break;
                    case "足首": target = side + "Foot"; part = 4; break;
                    case "つま先": target = side + "Toe0"; part = 4; break;
                }
            }
            int node;
            if (target != null && byName.TryGetValue("Bip01 " + target, out node))
                return new Attachment {Part = part, Node = node};
            return null;
        }
    }
}
