using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace TitanDataStudio
{
    internal static class AssetImages
    {
        internal static string Plain(string ext)
        {
            switch (ext.ToLowerInvariant())
            {
                case ".ozj": case ".jpeg": return ".jpg";
                case ".ozt": return ".tga";
                case ".ozb": return ".bmp";
                default: return ext.ToLowerInvariant();
            }
        }

        internal static string Packed(string ext)
        {
            switch (Plain(ext))
            {
                case ".jpg": return ".ozj";
                case ".tga": return ".ozt";
                case ".bmp": return ".ozb";
                default: return ext;
            }
        }

        private static int Prefix(string ext)
        {
            switch (ext.ToLowerInvariant())
            {
                case ".ozj": return 24;
                case ".ozt": case ".ozb": return 4;
                default: return 0;
            }
        }

        private static byte[] Payload(string path)
        {
            if (new FileInfo(path).Length > 128 * 1024 * 1024) throw new InvalidDataException(UiText.T("图片文件超过 128 MiB。", "The image exceeds 128 MiB."));
            byte[] bytes = File.ReadAllBytes(path);
            int prefix = Prefix(Path.GetExtension(path));
            if (prefix == 0) return bytes;
            if (bytes.Length < prefix + 8) throw new InvalidDataException(UiText.T("客户端图片缺少完整文件头。", "The client image header is incomplete."));
            var payload = new byte[bytes.Length-prefix];
            Buffer.BlockCopy(bytes, prefix, payload, 0, payload.Length);
            return payload;
        }

        private static int PixelCount(int width, int height)
        {
            long count = (long)width * height;
            if (width < 1 || height < 1 || count > 16777216) throw new InvalidDataException(UiText.T("图片尺寸无效或超过 1600 万像素。", "Invalid image dimensions or more than 16 megapixels."));
            return (int)count;
        }

        internal static Bitmap Read(string path)
        {
            return Decode(Payload(path), Plain(Path.GetExtension(path)));
        }

        private static Bitmap Decode(byte[] bytes, string ext)
        {
            // A few assets in this pack have a TGA payload under an OZJ filename.
            if (ext == ".tga" || (bytes.Length >= 18 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 2))
                return DecodeTga(bytes);
            using (var stream = new MemoryStream(bytes))
            using (Image image = Image.FromStream(stream, false, true))
            {
                PixelCount(image.Width, image.Height);
                if (image is Bitmap)
                    return BitmapFromPixels(image.Width,image.Height,Pixels((Bitmap)image));
                var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(image, 0, 0);
                }
                return bitmap;
            }
        }

        private static Bitmap DecodeTga(byte[] bytes)
        {
            if (bytes.Length < 18 || bytes[1] != 0 || (bytes[2] != 2 && bytes[2] != 10) ||
                (bytes[16] != 24 && bytes[16] != 32) || (bytes[17] & 192) != 0)
                throw new InvalidDataException(UiText.T("仅支持未索引的 24/32 位 TGA（原始或 RLE）。", "Use a 24-bit or 32-bit true-color TGA, either uncompressed or RLE."));
            int width = BitConverter.ToUInt16(bytes, 12), height = BitConverter.ToUInt16(bytes, 14);
            int[] pixels = new int[PixelCount(width, height)];
            bool top = (bytes[17] & 32) != 0, right = (bytes[17] & 16) != 0;
            int pos = 18 + bytes[0], outPos = 0, bpp = bytes[16] / 8;
            while (outPos < pixels.Length)
            {
                int run = 1;
                bool repeat = false;
                if (bytes[2] == 10)
                {
                    if (pos >= bytes.Length) throw new EndOfStreamException(UiText.T("TGA RLE 包头缺失。", "Missing TGA RLE packet header."));
                    int header = bytes[pos++];
                    repeat = header >= 128;
                    run = (header & 127) + 1;
                }
                if (run > pixels.Length - outPos) throw new InvalidDataException(UiText.T("TGA RLE 超出图片边界。", "The TGA RLE run extends past the end of the image."));
                int color = 0;
                for (int i = 0; i < run; ++i, ++outPos)
                {
                    if (i == 0 || !repeat)
                    {
                        if (pos > bytes.Length-bpp) throw new EndOfStreamException(UiText.T("TGA 像素数据缺失。", "Missing TGA pixel data."));
                        int alpha = bpp == 4 ? bytes[pos+3] : 255;
                        color = alpha << 24 | bytes[pos+2] << 16 | bytes[pos+1] << 8 | bytes[pos];
                        pos += bpp;
                    }
                    int x = outPos % width, y = outPos / width;
                    pixels[(top ? y : height-y-1)*width + (right ? width-x-1 : x)] = color;
                }
            }
            return BitmapFromPixels(width, height, pixels);
        }

        internal static Bitmap BitmapFromPixels(int width, int height, int[] pixels)
        {
            var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var locked = image.LockBits(new Rectangle(0,0,width,height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels, 0, locked.Scan0, pixels.Length); }
            finally { image.UnlockBits(locked); }
            return image;
        }

        internal static int[] Pixels(Bitmap bitmap)
        {
            var result = new int[PixelCount(bitmap.Width, bitmap.Height)];
            var locked = bitmap.LockBits(new Rectangle(0,0,bitmap.Width,bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < bitmap.Height; ++row)
                    Marshal.Copy(IntPtr.Add(locked.Scan0, row*locked.Stride), result, row*bitmap.Width, bitmap.Width);
            }
            finally { bitmap.UnlockBits(locked); }
            return result;
        }

        private static byte[] Encode(Bitmap bitmap, string format)
        {
            using (var stream = new MemoryStream())
            {
                if (format == ".tga")
                {
                    var header = new byte[18];
                    header[2] = 2;
                    Buffer.BlockCopy(BitConverter.GetBytes((ushort)bitmap.Width), 0, header, 12, 2);
                    Buffer.BlockCopy(BitConverter.GetBytes((ushort)bitmap.Height), 0, header, 14, 2);
                    header[16] = 32; header[17] = 8; // MAIN reads scanlines from the bottom
                    stream.Write(header,0,18);
                    var pixels = Pixels(bitmap);
                    var row = new byte[bitmap.Width*4];
                    for (int y = bitmap.Height-1; y >= 0; --y)
                    {
                        Buffer.BlockCopy(pixels, y*row.Length, row, 0, row.Length);
                        stream.Write(row,0,row.Length);
                    }
                }
                else if (format == ".jpg") bitmap.Save(stream, ImageFormat.Jpeg);
                else if (format == ".bmp") bitmap.Save(stream, ImageFormat.Bmp);
                else if (format == ".png") bitmap.Save(stream, ImageFormat.Png);
                else throw new InvalidDataException(UiText.T("未知的图片输出格式 ", "Unknown image output format: ") + format);
                return stream.ToArray();
            }
        }

        internal static byte[] Convert(string input, string outputExtension)
        {
            string from = Plain(Path.GetExtension(input)), to = Plain(outputExtension);
            var payload = Payload(input);
            using (var bitmap = Decode(payload, from))
            {
                bool jpeg = payload.Length > 2 && payload[0] == 255 && payload[1] == 216;
                if (from != to || (to == ".jpg" && !jpeg)) payload = Encode(bitmap,to);
            }
            return Pack(payload,outputExtension);
        }

        internal static byte[] Convert(Bitmap bitmap, string outputExtension)
        {
            return Pack(Encode(bitmap,Plain(outputExtension)),outputExtension);
        }

        private static byte[] Pack(byte[] payload, string outputExtension)
        {
            int prefix = Prefix(outputExtension);
            if (prefix == 0) return payload;
            if (payload.Length < prefix) throw new InvalidDataException(UiText.T("图片数据过短。", "The image data is too short."));
            var result = new byte[prefix + payload.Length];
            Buffer.BlockCopy(payload, 0, result, 0, prefix);
            Buffer.BlockCopy(payload, 0, result, prefix, payload.Length);
            return result;
        }

        internal static string TexturePath(string modelDir, string texture, string clientRoot)
        {
            if (String.IsNullOrWhiteSpace(texture) || texture.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            string safe = Path.GetFileName(texture.Replace('/', Path.DirectorySeparatorChar));
            if (String.IsNullOrEmpty(safe) || safe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            string packed = Path.ChangeExtension(safe, Packed(Path.GetExtension(safe)));
            string[] directories = {modelDir, Path.Combine(clientRoot,"Data","Player"), Path.Combine(clientRoot,"Data","Item"),
                Path.Combine(clientRoot,"Data","Monster"), Path.Combine(clientRoot,"Data","NPC"), Path.Combine(clientRoot,"Data","Effect")};
            foreach (string dir in directories)
                foreach (string file in new[]{packed, safe})
                {
                    string path = Path.Combine(dir,file);
                    if (File.Exists(path)) return path;
                }
            return null;
        }
    }
}
