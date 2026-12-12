using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace TitanDataStudio
{
    // The Windows OpenGL 1.1 ABI is sufficient for the fixed function MU scene.
    // No DLLs from the game directory are used for rendering.
    internal static class MapGL
    {
        const string GL = "opengl32.dll";
        internal const int Texture = 0x0DE1, Blend = 0x0BE2, DepthTest = 0x0B71, AlphaTest = 0x0BC0,
            Projection = 0x1701, ModelView = 0x1700, Rgba = 0x1908, UnsignedByte = 0x1401,
            SrcAlpha = 0x0302, OneMinusSrcAlpha = 0x0303, Lequal = 0x0203, Greater = 0x0204,
            Triangles = 4, Lines = 1, Loop = 2, Compile = 0x1300, ColorDepth = 0x4100,
            MinFilter = 0x2801, MagFilter = 0x2800, Linear = 0x2601, Trilinear = 0x2703, OffsetFill = 0x8037;

        [StructLayout(LayoutKind.Sequential, Size = 40)]
        struct PixelFormat
        {
            public ushort Size, Version;
            public uint Flags;
            public byte PixelType, ColorBits, RedBits, RedShift, GreenBits, GreenShift, BlueBits, BlueShift,
                AlphaBits, AlphaShift, AccumBits, AccumRed, AccumGreen, AccumBlue, AccumAlpha, DepthBits;
        }
        [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int ChoosePixelFormat(IntPtr dc, ref PixelFormat format);
        [DllImport("gdi32.dll")] static extern int GetPixelFormat(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool SetPixelFormat(IntPtr dc, int index, ref PixelFormat format);
        [DllImport("gdi32.dll")] internal static extern bool SwapBuffers(IntPtr dc);
        [DllImport(GL)] static extern IntPtr wglCreateContext(IntPtr dc);
        [DllImport(GL)] internal static extern bool wglMakeCurrent(IntPtr dc, IntPtr rc);
        [DllImport(GL)] internal static extern bool wglDeleteContext(IntPtr rc);

        internal static IntPtr Open(IntPtr dc)
        {
            if (dc == IntPtr.Zero) return IntPtr.Zero;
            if (GetPixelFormat(dc) == 0)
            {
                // PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER
                var pf = new PixelFormat { Size = 40, Version = 1, Flags = 0x25, ColorBits = 24, DepthBits = 24 };
                int index = ChoosePixelFormat(dc, ref pf);
                if (index == 0 || !SetPixelFormat(dc, index, ref pf)) return IntPtr.Zero;
            }
            return wglCreateContext(dc);
        }

        [DllImport(GL)] internal static extern void glViewport(int x, int y, int width, int height);
        [DllImport(GL)] internal static extern void glMatrixMode(int mode);
        [DllImport(GL)] internal static extern void glLoadIdentity();
        [DllImport(GL)] internal static extern void glLoadMatrixf(ref Matrix4x4 matrix);
        [DllImport(GL)] internal static extern void glFrustum(double left, double right, double bottom, double top, double near, double far);
        [DllImport(GL)] internal static extern void glPushMatrix();
        [DllImport(GL)] internal static extern void glPopMatrix();
        [DllImport(GL)] internal static extern void glTranslatef(float x, float y, float z);
        [DllImport(GL)] internal static extern void glScalef(float x, float y, float z);
        [DllImport(GL)] internal static extern void glRotatef(float angle, float x, float y, float z);
        [DllImport(GL)] internal static extern void glEnable(int cap);
        [DllImport(GL)] internal static extern void glDisable(int cap);
        [DllImport(GL)] internal static extern void glClearColor(float r, float g, float b, float a);
        [DllImport(GL)] internal static extern void glClear(int mask);
        [DllImport(GL)] internal static extern void glBlendFunc(int src, int dst);
        [DllImport(GL)] internal static extern void glDepthFunc(int func);
        [DllImport(GL)] internal static extern void glPolygonOffset(float factor, float units);
        [DllImport(GL)] internal static extern void glAlphaFunc(int func, float value);
        [DllImport(GL)] internal static extern void glBegin(int mode);
        [DllImport(GL)] internal static extern void glEnd();
        [DllImport(GL)] internal static extern void glColor4ub(byte r, byte g, byte b, byte a);
        [DllImport(GL)] internal static extern void glVertex3f(float x, float y, float z);
        [DllImport(GL)] internal static extern void glTexCoord2f(float u, float v);
        [DllImport(GL)] internal static extern void glLineWidth(float width);
        [DllImport(GL)] internal static extern int glGenLists(int count);
        [DllImport(GL)] internal static extern void glNewList(int id, int mode);
        [DllImport(GL)] internal static extern void glEndList();
        [DllImport(GL)] internal static extern void glCallList(int id);
        [DllImport(GL)] internal static extern void glGenTextures(int count, out int texture);
        [DllImport(GL)] internal static extern void glBindTexture(int target, int texture);
        [DllImport(GL)] internal static extern void glTexParameteri(int target, int parameter, int value);
        [DllImport(GL)] internal static extern void glTexImage2D(int target, int level, int components, int width,
            int height, int border, int format, int type, [In] int[] pixels);
        [DllImport(GL)] internal static extern void glReadPixels(int x, int y, int width, int height, int format,
            int type, [Out] int[] pixels);
    }
}
