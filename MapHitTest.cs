using System;
using System.Drawing;
using System.Numerics;

namespace TitanDataStudio
{
    internal sealed partial class MapViewport
    {
        // Intersect only on clicks. No picking pass or framebuffer readback
        // is needed while moving the camera or editing the terrain.
        internal MapObject PickObject(Point pixel)
        {
            if (!ShowObjects || map == null || Error != null || !ClientRectangle.Contains(pixel)) return null;
            if (rc == IntPtr.Zero) Render(false);
            var camera = CameraForView();
            var ray = ScreenRay(camera, pixel.X + .5f, pixel.Y + .5f);
            float best = Math.Min(Far, GroundHit(camera, ray)), length2 = ray.LengthSquared();
            MapObject selected = null;
            foreach (var item in map.Objects)
            {
                Model model;
                if (!models.TryGetValue(item.Type, out model) || item.Scale == 0) continue;
                Vector3 p = camera.Eye - new Vector3(item.X, item.Y, item.Z);
                float radius = model.Radius * Math.Abs(item.Scale);
                float t = Math.Max(camera.Near, Math.Min(-Vector3.Dot(p, ray) / length2, best));
                if ((p + ray * t).LengthSquared() > radius * radius) continue;

                // Invert the transform in PushTransform without normalizing the
                // local ray, so distances stay comparable across scaled instances.
                const float f = -(float)Math.PI / 180;
                var inv = Matrix4x4.CreateRotationZ(item.RZ * f) * Matrix4x4.CreateRotationY(item.RY * f)
                    * Matrix4x4.CreateRotationX(item.RX * f);
                Vector3 origin = Vector3.TransformNormal(p, inv) / item.Scale;
                Vector3 direction = Vector3.TransformNormal(ray, inv) / item.Scale;
                float start = camera.Near, end = best;
                if (!Slab(origin.X, direction.X, model.Min.X, model.Max.X, ref start, ref end) ||
                    !Slab(origin.Y, direction.Y, model.Min.Y, model.Max.Y, ref start, ref end) ||
                    !Slab(origin.Z, direction.Z, model.Min.Z, model.Max.Z, ref start, ref end)) continue;
                if (model.List == 0)
                {
                    // Allow missing-model boxes to be selected and repaired.
                    best = start;
                    selected = item;
                    continue;
                }
                for (int i = 0; i < model.Meshes.Count; ++i)
                {
                    var mesh = model.Meshes[i];
                    var surface = model.Materials[i];
                    foreach (var face in mesh.Faces)
                    {
                        Vector3 a = mesh.Positions[face.A], ab = mesh.Positions[face.B] - a, ac = mesh.Positions[face.C] - a;
                        var h = Vector3.Cross(direction, ac);
                        float det = Vector3.Dot(ab, h);
                        if (Math.Abs(det) < 1e-8f) continue;
                        Vector3 delta = origin - a;
                        float u = Vector3.Dot(delta, h) / det;
                        if (u < 0 || u > 1) continue;
                        var q = Vector3.Cross(delta, ab);
                        float v = Vector3.Dot(direction, q) / det;
                        if (v < 0 || u + v > 1) continue;
                        float depth = Vector3.Dot(ac, q) / det;
                        if (!(depth >= camera.Near && depth <= best)) continue;
                        if (surface.Alpha != null && !Opaque(surface, mesh.UV[face.U] * (1 - u - v) +
                            mesh.UV[face.V] * u + mesh.UV[face.W] * v)) continue;
                        best = depth;
                        selected = item;
                    }
                }
            }
            return selected;
        }

        static bool Slab(float origin, float direction, float lo, float hi, ref float start, ref float end)
        {
            if (direction == 0) return origin >= lo && origin <= hi;
            float a = (lo - origin) / direction, b = (hi - origin) / direction;
            start = Math.Max(start, Math.Min(a, b));
            end = Math.Min(end, Math.Max(a, b));
            return end >= start;
        }

        static bool Opaque(Surface texture, Vector2 uv)
        {
            int w = texture.Width, h = texture.Height;
            double x = (uv.X - Math.Floor(uv.X)) * w - .5, y = (uv.Y - Math.Floor(uv.Y)) * h - .5;
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
            double u = x - i, v = y - j;
            int a = i & (w - 1), b = (i + 1) & (w - 1), row = (j & (h - 1)) * w, next = ((j + 1) & (h - 1)) * w;
            var alpha = texture.Alpha;
            return ((1 - u) * alpha[row + a] + u * alpha[row + b]) * (1 - v) +
                   ((1 - u) * alpha[next + a] + u * alpha[next + b]) * v > 255 * .32;
        }
    }
}
