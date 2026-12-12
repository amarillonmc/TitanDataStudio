using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using static TitanDataStudio.UiText;

namespace TitanDataStudio
{
    internal static class MapScatter
    {
        static int Capacity(MapDocument map)
        {
            return Math.Max(0, ushort.MaxValue - map.Objects.Count - (map.Source?.Reserved.Count ?? 0));
        }

        internal static int Place(IWin32Window owner, MapDocument copy, int modelSlot, Rectangle cellBounds)
        {
            if (modelSlot < 0 || modelSlot >= 160 || !File.Exists(copy.ObjectFile(MapStorage.ModelName(modelSlot))))
                throw new InvalidDataException(T("请先选择或导入一个有效的物件模型。", "Select or import a valid object model first."));
            var area = Rectangle.Intersect(cellBounds, new Rectangle(0, 0, 256, 256));
            int capacity = Math.Min(Capacity(copy), area.Width * area.Height);
            if (capacity == 0) return 0;
            int density = 12, limit = Math.Min(250, capacity), spacing = 220;
            int minScale = 85, maxScale = 120, minAngle = 0, maxAngle = 360, seed = Environment.TickCount & int.MaxValue;
            using (var dialog = new MapDialog(T("批量散布物件", "Scatter objects")))
            {
                dialog.Hint(string.Format(T("物件 {0}   ·   {1} × {2} 格\n按可用格数计算密度，1 格为 100 MU。",
                    "Object {0}   ·   {1} × {2} cells\nDensity uses available cells. One cell equals 100 MU."),
                    modelSlot, area.Width, area.Height));
                dialog.Number(T("密度 %", "Density %"), density, 1, 100, v => density = v);
                dialog.Number(T("数量上限", "Maximum count"), limit, 1, capacity, v => limit = v);
                dialog.Number(T("最小间距 (MU)", "Min. spacing (MU)"), spacing, 50, 3200, v => spacing = v);
                dialog.Number(T("最小缩放 %", "Min. scale %"), minScale, 1, 1000, v => minScale = v);
                dialog.Number(T("最大缩放 %", "Max. scale %"), maxScale, 1, 1000, v => maxScale = v);
                dialog.Number(T("最小旋转角度", "Min. rotation (°)"), minAngle, -360, 360, v => minAngle = v);
                dialog.Number(T("最大旋转角度", "Max. rotation (°)"), maxAngle, -360, 360, v => maxAngle = v);
                dialog.Number(T("随机种子", "Random seed"), seed, 0, int.MaxValue, v => seed = v);
                dialog.Hint(T("跳过阻挡格、安全区、传送门、NPC 和已占用格。间距按物件中心计算，空间不足时会减少数量。",
                    "Skips blocked, safe, gate, NPC and occupied cells. Center spacing can reduce the count."));
                if (!dialog.Confirm(owner)) return 0;
            }
            return Apply(copy, modelSlot, area, density, limit, spacing, minScale, maxScale, minAngle, maxAngle, seed);
        }

        // Try each candidate once, even when the requested spacing cannot fit.
        internal static int Apply(MapDocument map, int modelSlot, Rectangle cells, int density, int limit,
            int spacing, int minScale, int maxScale, int minAngle, int maxAngle, int seed)
        {
            if (modelSlot < 0 || modelSlot >= 160 || density < 1 || density > 100 || spacing < 50 || spacing > 3200 ||
                minScale < 1 || maxScale > 1000 || minScale > maxScale || minAngle < -360 || maxAngle > 360 || minAngle > maxAngle)
                throw new InvalidDataException(T("请检查散布参数。最小值不能大于最大值。",
                    "Check scatter settings. The minimum cannot exceed the maximum."));
            limit = Math.Min(limit, Capacity(map));
            var area = Rectangle.Intersect(cells, new Rectangle(0, 0, 256, 256));
            if (limit <= 0 || area.Width <= 0 || area.Height <= 0) return 0;
            var blocked = new bool[65536];
            foreach (var gate in map.Gates)
                for (int y = Math.Max(area.Top, gate.Y); y < area.Bottom && y <= gate.Y2; ++y)
                    for (int x = Math.Max(area.Left, gate.X); x < area.Right && x <= gate.X2; ++x)
                        blocked[y * 256 + x] = true;
            foreach (var spawn in map.Spawns)
                if (spawn.Kind == 0 && area.Contains(spawn.X, spawn.Y)) blocked[spawn.Y * 256 + spawn.X] = true;

            // Buckets are one minimum spacing wide, so nine buckets cover a
            // candidate's entire exclusion disk. Keep nearby off-map pivots too.
            // With a 50 MU minimum, at most 510 buckets span either axis.
            const int stride = 1024;
            var buckets = new Dictionary<int, List<MapObject>>();
            Point Bucket(float x, float y)
            {
                return new Point((int)Math.Floor((double)x / spacing), (int)Math.Floor((double)y / spacing));
            }
            void Register(MapObject item)
            {
                var p = Bucket(item.X, item.Y);
                int key = p.Y * stride + p.X;
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<MapObject>();
                list.Add(item);
            }
            bool Available(float x, float y)
            {
                var p = Bucket(x, y);
                for (int a = p.X - 1; a <= p.X + 1; ++a)
                    for (int b = p.Y - 1; b <= p.Y + 1; ++b)
                    {
                        if (!buckets.TryGetValue(b * stride + a, out var list)) continue;
                        foreach (var other in list)
                        {
                            double dx = (double)x - other.X, dy = (double)y - other.Y;
                            if (dx * dx + dy * dy < spacing * spacing) return false;
                        }
                    }
                return true;
            }
            foreach (var item in map.Objects)
            {
                if (item.X < area.Left * 100 - spacing || item.X > area.Right * 100 + spacing ||
                    item.Y < area.Top * 100 - spacing || item.Y > area.Bottom * 100 + spacing) continue;
                Register(item);
                int x = (int)Math.Floor(item.X / 100), y = (int)Math.Floor(item.Y / 100);
                if (area.Contains(x, y)) blocked[y * 256 + x] = true;
            }
            var candidates = new List<int>();
            for (int y = area.Top; y < area.Bottom; ++y)
                for (int x = area.Left; x < area.Right; ++x)
                {
                    int i = y * 256 + x;
                    if (!blocked[i] && (map.Attr[i] & 15) == 0) candidates.Add(i);
                }
            int target = Math.Min(limit, (candidates.Count * density + 99) / 100);
            var random = new Random(seed);
            int placed = 0;
            for (int n = candidates.Count; n > 0 && placed < target; --n)
            {
                int index = random.Next(n), cell = candidates[index];
                candidates[index] = candidates[n - 1];
                float x = (float)((cell % 256) * 100 + 10 + 80 * random.NextDouble());
                float y = (float)((cell / 256) * 100 + 10 + 80 * random.NextDouble());
                if (!Available(x, y)) continue;
                var item = new MapObject
                {
                    Type = modelSlot, X = x, Y = y, Z = map.Elevation(x / 100, y / 100),
                    Scale = (float)((minScale + random.NextDouble() * (maxScale - minScale)) / 100),
                    RZ = (float)(minAngle + random.NextDouble() * (maxAngle - minAngle))
                };
                map.Objects.Add(item);
                Register(item);
                ++placed;
            }
            return placed;
        }
    }
}
