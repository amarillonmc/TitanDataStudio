using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal static class ItemThumbnail
    {
        // The caller owns the bitmap. An unregistered or absent model has no thumbnail.
        internal static Bitmap Render(string clientRoot, int itemId, int size)
        {
            string path = AssetTools.ItemModelPath(clientRoot, itemId);
            if (!File.Exists(path)) return null;
            using (var source = new AssetScene(path, clientRoot).Render(size * 2, size * 2))
            {
                var result = new Bitmap(size, size);
                using (var graphics = Graphics.FromImage(result))
                {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(source, new Rectangle(0, 0, size, size));
                }
                return result;
            }
        }
    }

    internal sealed class ThumbnailList : ListView
    {
        internal event EventHandler ViewportChanged;

        internal ThumbnailList() { DoubleBuffered = true; }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // WM_SIZE, WM_KEYDOWN, WM_VSCROLL, WM_MOUSEWHEEL, LVM_ENSUREVISIBLE, LVM_SCROLL.
            switch (m.Msg)
            {
                case 0x0005: case 0x0100: case 0x0115: case 0x020A: case 0x1013: case 0x1014:
                    ViewportChanged?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
    }

    // Both lists share a bounded set of native image slots. Decode current rows serially off the UI thread.
    internal sealed class SetPartThumbnails : IDisposable
    {
        const int ImageSize = 32;
        const int CacheSize = 128;
        readonly string clientRoot;
        readonly ThumbnailList[] lists;
        readonly ImageList images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(ImageSize, ImageSize) };
        readonly Timer timer = new Timer { Interval = 70 };
        readonly Dictionary<int, int> imageSlots = new Dictionary<int, int>();
        readonly HashSet<int> unavailable = new HashSet<int>();
        Dictionary<int, List<ListViewItem>> visible = new Dictionary<int, List<ListViewItem>>();
        readonly Queue<int> pending = new Queue<int>();
        bool working, disposed;

        internal SetPartThumbnails(string clientRoot, params ThumbnailList[] lists)
        {
            this.clientRoot = clientRoot;
            this.lists = lists;
            foreach (var list in lists)
            {
                list.SmallImageList = images;
                list.ViewportChanged += OnViewportChanged;
            }
            timer.Tick += (s, e) => { timer.Stop(); UpdateVisible(); };
        }

        void OnViewportChanged(object sender, EventArgs e) { Schedule(); }

        internal void Schedule()
        {
            if (disposed) return;
            timer.Stop();
            timer.Start();
        }

        void UpdateVisible()
        {
            var next = new Dictionary<int, List<ListViewItem>>();
            var currentRows = new HashSet<ListViewItem>();
            pending.Clear();
            foreach (var list in lists)
            {
                if (!list.Visible || !list.IsHandleCreated || list.TopItem == null) continue;
                int first = list.TopItem.Index;
                for (int i = first; i < list.Items.Count; i++)
                {
                    var row = list.Items[i];
                    if (row.Bounds.Top >= list.ClientSize.Height) break;
                    int id = ((SetPart)row.Tag).Id;
                    List<ListViewItem> rows;
                    if (!next.TryGetValue(id, out rows))
                    {
                        rows = new List<ListViewItem>(2);
                        next.Add(id, rows);
                        if (!imageSlots.ContainsKey(id) && !unavailable.Contains(id)) pending.Enqueue(id);
                    }
                    rows.Add(row);
                    currentRows.Add(row);
                    int slot;
                    if (imageSlots.TryGetValue(id, out slot) && row.ImageIndex != slot) row.ImageIndex = slot;
                }
            }
            // Recycled image slots can never appear next to items already scrolled out of view.
            foreach (var rows in visible.Values)
                foreach (var row in rows)
                    if (!currentRows.Contains(row) && row.ListView != null && row.ImageIndex != -1) row.ImageIndex = -1;
            visible = next;
            if (!working) LoadVisible();
        }

        async void LoadVisible()
        {
            working = true;
            try
            {
                while (!disposed && !timer.Enabled && pending.Count > 0)
                {
                    int id = pending.Dequeue();
                    if (imageSlots.ContainsKey(id) || unavailable.Contains(id)) continue;
                    Bitmap image;
                    try { image = await Task.Run(() => ItemThumbnail.Render(clientRoot, id, ImageSize)); }
                    catch (Exception) { image = null; } // The selected item's large preview gives the specific decode error.
                    using (image)
                    {
                        if (disposed) return;
                        if (image == null) { unavailable.Add(id); continue; }
                        List<ListViewItem> rows;
                        if (!visible.TryGetValue(id, out rows)) continue;
                        int slot = Store(id, image);
                        foreach (var row in rows)
                            if (row.ListView != null) row.ImageIndex = slot;
                    }
                }
            }
            finally { working = false; }
        }

        int Store(int id, Bitmap image)
        {
            if (imageSlots.Count >= CacheSize)
            {
                foreach (var entry in imageSlots)
                {
                    if (visible.ContainsKey(entry.Key)) continue;
                    int slot = entry.Value;
                    imageSlots.Remove(entry.Key);
                    images.Images[slot] = image;
                    imageSlots.Add(id, slot);
                    return slot;
                }
            }
            int newSlot = images.Images.Count;
            images.Images.Add(image);
            imageSlots.Add(id, newSlot);
            return newSlot;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Dispose();
            foreach (var list in lists)
            {
                list.ViewportChanged -= OnViewportChanged;
                list.SmallImageList = null;
            }
            images.Dispose();
        }
    }
}
