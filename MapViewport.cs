using System;
using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using static TitanDataStudio.MapGL;

namespace TitanDataStudio
{
    internal sealed partial class MapViewport : Control
    {
        MapDocument map;
        internal object Selected;
        internal Rectangle? Area;
        internal bool ShowObjects = true, ShowAttr, ShowMarkers = true, ShowGrid;
        internal string Error { get; private set; }
        IntPtr dc, rc;
        PointF focus, brush;
        int brushRadius = -1;
        const float HalfAngle = .40f; // tan(vertical field of view / 2)
        const float Far = 95000;
        float distance, yaw, elevation, focusHeight;
        Point last;
        MouseButtons dragging;
        bool pan;

        internal MapViewport()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.Opaque | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(25, 34, 45);
            Cursor = Cursors.Cross;
        }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ClassStyle |= 0x20; return p; } // CS_OWNDC
        }

        internal void Bind(MapDocument document)
        {
            Selected = null;
            Area = null;
            brushRadius = -1;
            yaw = -.53f;
            elevation = .97f;
            distance = 4200;
            focus = new PointF(128, 128);
            if (document != null)
                foreach (var gate in document.Gates)
                    if (gate.Id == document.EntryGate)
                    {
                        focus = new PointF((gate.X + gate.X2 + 1) * .5f, (gate.Y + gate.Y2 + 1) * .5f);
                        break;
                    }
            UpdateDocument(document, true);
            FocusAt(focus.X, focus.Y);
        }

        internal void UpdateDocument(MapDocument document, bool assets)
        {
            map = document;
            RefreshScene(assets);
        }

        internal void RefreshScene(bool assets)
        {
            if (assets || Error != null || map == null)
            {
                DropScene();
                Error = null;
            }
            else CheckTerrain();
            Invalidate();
        }

        internal void Brush(PointF center, int radius)
        {
            if (brushRadius == radius && (radius < 0 || brush == center)) return;
            brush = center;
            brushRadius = radius;
            Invalidate();
        }

        internal void FocusAt(float x, float y)
        {
            focus = new PointF(Math.Max(0, Math.Min(255.999f, x)), Math.Max(0, Math.Min(255.999f, y)));
            // Sculpting under the camera target must not move the camera mid-stroke.
            focusHeight = HeightAt(focus.X, focus.Y);
            Invalidate();
        }

        // All rendering resources belong to this context. A document/resource
        // change frees all display lists and textures together, including on error.
        void DropScene()
        {
            if (rc != IntPtr.Zero) { wglDeleteContext(rc); rc = IntPtr.Zero; }
            ClearCaches();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            DropScene();
            if (dc != IntPtr.Zero) { ReleaseDC(Handle, dc); dc = IntPtr.Zero; }
            base.OnHandleDestroyed(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (map == null) { e.Graphics.Clear(BackColor); return; }
            if (Error == null) Render(false);
            if (Error == null) return;
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, Error, Font, ClientRectangle, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }

        internal Bitmap CaptureFrame() { return Render(true); }

        Bitmap Render(bool capture)
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (map == null || w < 1 || h < 1 || IsDisposed) return null;
            try
            {
                if (dc == IntPtr.Zero) dc = GetDC(Handle);
                if (rc == IntPtr.Zero) rc = MapGL.Open(dc);
                if (rc == IntPtr.Zero || !wglMakeCurrent(dc, rc))
                    throw new InvalidOperationException(UiText.T("无法创建 OpenGL 上下文。", "Cannot create an OpenGL context."));
                try
                {
                    var camera = CameraForView();
                    glViewport(0, 0, w, h);
                    glMatrixMode(Projection);
                    glLoadIdentity();
                    double top = camera.Near * HalfAngle, side = camera.Near * camera.HalfWidth;
                    glFrustum(-side, side, -top, top, camera.Near, Far);
                    glMatrixMode(ModelView);
                    var view = Matrix4x4.CreateLookAt(camera.Eye, camera.Target, Vector3.UnitZ);
                    glLoadMatrixf(ref view);
                    glClearColor(BackColor.R / 255f, BackColor.G / 255f, BackColor.B / 255f, 1);
                    glClear(MapGL.ColorDepth);
                    glEnable(DepthTest);
                    glDepthFunc(Lequal);
                    glBlendFunc(SrcAlpha, OneMinusSrcAlpha);
                    DrawScene(camera);
                    int[] frame = null;
                    if (capture)
                    {
                        frame = new int[checked(w * h)];
                        glReadPixels(0, 0, w, h, Rgba, UnsignedByte, frame);
                    }
                    if (!SwapBuffers(dc)) throw new InvalidOperationException("SwapBuffers");
                    Error = null;
                    if (frame == null) return null;
                    var pixels = new int[frame.Length];
                    for (int y = 0; y < h; ++y)
                        for (int x = 0; x < w; ++x)
                            pixels[y * w + x] = SwapRB(frame[(h - 1 - y) * w + x]) | unchecked((int)0xff000000);
                    return AssetImages.BitmapFromPixels(w, h, pixels);
                }
                finally { wglMakeCurrent(IntPtr.Zero, IntPtr.Zero); }
            }
            catch (Exception ex)
            {
                Error = UiText.T("3D 预览不可用。可切回二维视图继续编辑。", "3D preview unavailable. Switch to 2D to continue editing.")
                    + Environment.NewLine + ex.Message;
                DropScene();
                return null;
            }
        }

        struct Camera
        {
            internal Vector3 Eye, Target, Forward, Right, Up;
            internal float Near, HalfWidth;
            internal bool InView(Vector3 p, float radius)
            {
                Vector3 v = p - Eye;
                float depth = Vector3.Dot(v, Forward);
                return depth + radius >= Near && depth - radius <= Far &&
                    Math.Abs(Vector3.Dot(v, Right)) <= depth * HalfWidth + radius * (1 + HalfWidth) &&
                    Math.Abs(Vector3.Dot(v, Up)) <= depth * HalfAngle + radius * (1 + HalfAngle);
            }
        }

        Camera CameraForView()
        {
            var camera = new Camera();
            camera.Right = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0);
            camera.Forward = Vector3.Cross(Vector3.UnitZ, camera.Right) * (float)Math.Cos(elevation)
                - Vector3.UnitZ * (float)Math.Sin(elevation);
            camera.Up = Vector3.Cross(camera.Right, camera.Forward);
            camera.Target = new Vector3(focus.X * 100, focus.Y * 100, focusHeight);
            camera.Eye = camera.Target - camera.Forward * distance;
            camera.Near = Math.Max(4, distance * .003f);
            camera.HalfWidth = HalfAngle * ClientSize.Width / Math.Max(1, ClientSize.Height);
            return camera;
        }

        static int Index(int x, int y) { return Math.Min(255, y) * 256 + Math.Min(255, x); }
        float HeightAt(float x, float y)
        {
            return map==null ? 0 : map.Elevation(x,y);
        }

        Vector3 ScreenRay(Camera camera, float x, float y)
        {
            return camera.Forward + camera.Right * ((2f * x / ClientSize.Width - 1) * camera.HalfWidth)
                + camera.Up * ((1 - 2f * y / ClientSize.Height) * HalfAngle);
        }

        internal bool Pick(Point mouse, out PointF cell)
        {
            cell = PointF.Empty;
            if (map == null || Error != null || !ClientRectangle.Contains(mouse)) return false;
            var camera = CameraForView();
            Vector3 direction = ScreenRay(camera, mouse.X, mouse.Y);
            float t = GroundHit(camera, direction);
            if (t > Far) return false;
            var pos = (camera.Eye + direction * t) / 100;
            cell = new PointF(Math.Max(0, Math.Min(255.999f, pos.X)), Math.Max(0, Math.Min(255.999f, pos.Y)));
            return true;
        }

        // Traverse only the cells touched by the screen ray. Both plane tests
        // use the A-C diagonal used for drawing, including on steep hills.
        float GroundHit(Camera camera, Vector3 direction)
        {
            Vector3 p = camera.Eye / 100;
            float start = camera.Near / 100, stop = Far / 100;
            if (!Clip(p.X, direction.X, ref start, ref stop) || !Clip(p.Y, direction.Y, ref start, ref stop)) return float.PositiveInfinity;
            int x = Math.Max(0, Math.Min(255, (int)(p.X + direction.X * start)));
            int y = Math.Max(0, Math.Min(255, (int)(p.Y + direction.Y * start)));
            int sx = Math.Sign(direction.X), sy = Math.Sign(direction.Y);
            while (x >= 0 && x < 256 && y >= 0 && y < 256 && start <= stop)
            {
                float tx = sx == 0 ? float.PositiveInfinity : (x + (sx > 0 ? 1 : 0) - p.X) / direction.X;
                float ty = sy == 0 ? float.PositiveInfinity : (y + (sy > 0 ? 1 : 0) - p.Y) / direction.Y;
                float end = Math.Min(stop, Math.Min(tx, ty));
                float a = map.Height[Index(x, y)] / 100, b = map.Height[Index(x + 1, y)] / 100;
                float c = map.Height[Index(x + 1, y + 1)] / 100, d = map.Height[Index(x, y + 1)] / 100;
                Vector3 local = p - new Vector3(x, y, a);
                float t = Math.Min(Hit(local, direction, b - a, c - b, true, start, end),
                    Hit(local, direction, c - d, d - a, false, start, end));
                if (t <= stop) return t * 100;
                if (end >= stop) break;
                if (tx <= ty) x += sx;
                if (ty <= tx) y += sy;
                start = end;
            }
            return float.PositiveInfinity;
        }

        static float Hit(Vector3 local, Vector3 ray, float dx, float dy, bool first, float start, float stop)
        {
            float t = (dx * local.X + dy * local.Y - local.Z) / (ray.Z - dx * ray.X - dy * ray.Y);
            if (!(t >= start - .00005f && t <= stop + .00005f)) return float.PositiveInfinity;
            float delta = local.X - local.Y + t * (ray.X - ray.Y);
            return (first ? delta >= -.00005f : delta <= .00005f) ? t : float.PositiveInfinity;
        }

        static bool Clip(float p, float d, ref float start, ref float stop)
        {
            if (d == 0) return p >= 0 && p <= 256;
            float a = -p / d, b = (256 - p) / d;
            start = Math.Max(start, Math.Min(a, b));
            stop = Math.Min(stop, Math.Max(a, b));
            return start <= stop;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
            {
                dragging = e.Button;
                pan = e.Button == MouseButtons.Middle || (ModifierKeys & Keys.Shift) != 0;
                last = e.Location;
                Capture = true;
                Cursor = pan ? Cursors.SizeAll : Cursors.Hand;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging != MouseButtons.None)
            {
                int dx = e.X - last.X, dy = e.Y - last.Y;
                last = e.Location;
                if (pan)
                {
                    var camera = CameraForView();
                    float unit = 2 * HalfAngle * distance / (100 * Math.Max(1, ClientSize.Height));
                    var offset = (-dx * camera.Right + dy * Vector3.Cross(Vector3.UnitZ, camera.Right)
                        / (float)Math.Sin(elevation)) * unit;
                    FocusAt(focus.X + offset.X, focus.Y + offset.Y);
                }
                else
                {
                    yaw -= .008f * dx;
                    elevation = Math.Max(.27f, Math.Min(1.565f, elevation + .008f * dy));
                    Invalidate();
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == dragging) Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) { dragging = MouseButtons.None; Cursor = Cursors.Cross; }
            base.OnMouseCaptureChanged(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            PointF before, after;
            bool anchored = Pick(e.Location, out before);
            distance = Math.Max(350, Math.Min(54000, distance * (float)Math.Pow(.84, e.Delta / 120.0)));
            if (anchored && Pick(e.Location, out after))
                FocusAt(focus.X + before.X - after.X, focus.Y + before.Y - after.Y);
            Invalidate();
            base.OnMouseWheel(e);
        }
    }
}
