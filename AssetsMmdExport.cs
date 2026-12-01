using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace TitanDataStudio
{
    internal static class MmdExport
    {
        internal sealed class Plan
        {
            internal readonly List<AssetInstall.Change> Changes = new List<AssetInstall.Change>();
            internal string[] Models;

            internal void Write()
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Models[0]));
                AssetInstall.Write(Changes);
            }
        }

        internal static float DefaultHeight(MmdPurpose purpose)
        {
            if (purpose == MmdPurpose.Equipment) return 180;
            return purpose == MmdPurpose.Item ? 30 : 140;
        }

        internal static Plan Prepare(string source, string directory, string modelName, MmdPurpose purpose, float height, string clientRoot)
        {
            if (String.IsNullOrWhiteSpace(directory))
                throw new ArgumentException(UiText.T("请选择输出目录。","Choose an output folder."));
            MmdModel.ValidateOutput(modelName,height);
            string input = Path.GetFullPath(source);
            string folder = Path.GetFullPath(directory);
            var model = MmdModel.Load(input);
            var plan = new Plan();
            var names = new string[model.Materials.Length];
            var baked = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Length; i++)
            {
                var material = model.Materials[i];
                if (material.IndexCount == 0 || material.Diffuse.W <= 0) continue;
                string path = TextureSource(Path.GetDirectoryName(input),material.Texture);
                Color tint = MaterialColor(material.Diffuse);
                string key = path + "|" + tint.ToArgb().ToString("X8",CultureInfo.InvariantCulture);
                if (!baked.TryGetValue(key,out names[i]))
                {
                    string extension;
                    byte[] texture = Bake(path,tint,out extension);
                    string stem = modelName + "_" + (baked.Count + 1).ToString("D2",CultureInfo.InvariantCulture);
                    names[i] = stem + AssetImages.Plain(extension);
                    AssetInstall.Add(plan.Changes,Path.Combine(folder,stem + extension),texture);
                    baked.Add(key,names[i]);
                }
            }
            var models = model.Build(purpose,modelName,height,names,clientRoot);
            plan.Models = models.Keys.Select(name => Path.Combine(folder,name)).ToArray();
            foreach (var output in models)
                AssetInstall.Add(plan.Changes,Path.Combine(folder,output.Key),output.Value);
            return plan;
        }

        private static string TextureSource(string directory, string relative)
        {
            if (String.IsNullOrEmpty(relative)) return null;
            string root = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0)
                throw new InvalidDataException(UiText.T("贴图必须位于 PMX 文件夹内：","Texture must be under the PMX folder: ") + relative);
            string path = Path.GetFullPath(Path.Combine(directory,relative));
            if (!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.T("贴图路径超出了 PMX 文件夹：","Texture path leaves the PMX folder: ") + relative);
            if (!File.Exists(path)) throw new FileNotFoundException(UiText.T("缺少 PMX 贴图：","Missing PMX texture: ") + path,path);
            for (string at = path; at.Length >= root.Length; at = Path.GetDirectoryName(at))
                if ((File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException(UiText.T("贴图路径包含重定向：","Texture path contains a redirect: ") + relative);
            return path;
        }

        private static int Channel(float factor)
        {
            if (Single.IsNaN(factor) || Single.IsInfinity(factor))
                throw new InvalidDataException(UiText.T("材质包含无效颜色。","Invalid material color."));
            return (int)(Math.Max(0,Math.Min(1,factor)) * 255 + 0.5f);
        }

        private static Color MaterialColor(Vector4 diffuse)
        {
            return Color.FromArgb(Channel(diffuse.W),Channel(diffuse.X),Channel(diffuse.Y),Channel(diffuse.Z));
        }

        private static int TextureSize(int size)
        {
            int power = 1;
            while (power < size && power < 1024) power *= 2;
            return power;
        }

        private static byte[] Bake(string path, Color tint, out string extension)
        {
            if (path == null)
            {
                extension = tint.A < 255 ? ".ozt" : ".ozj";
                using (var solid = AssetImages.BitmapFromPixels(8,8,Enumerable.Repeat(tint.ToArgb(),64).ToArray()))
                    return AssetImages.Convert(solid,extension);
            }
            using (var source = AssetImages.Read(path))
            {
                int width = TextureSize(source.Width), height = TextureSize(source.Height);
                int[] pixels;
                if (source.Width == width && source.Height == height) pixels = AssetImages.Pixels(source);
                else using (var resized = new Bitmap(width,height))
                using (var g = Graphics.FromImage(resized))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    using (var edges = new System.Drawing.Imaging.ImageAttributes())
                    {
                        edges.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(source,new Rectangle(0,0,width,height),0,0,source.Width,source.Height,GraphicsUnit.Pixel,edges);
                    }
                    pixels = AssetImages.Pixels(resized);
                }
                bool alpha = false;
                for (int i = 0; i < pixels.Length; ++i)
                {
                    uint rgba = unchecked((uint)pixels[i]);
                    int a = ((int)(rgba >> 24) * tint.A + 127) / 255;
                    int r = ((int)((rgba >> 16) & 255) * tint.R + 127) / 255;
                    int g = ((int)((rgba >> 8) & 255) * tint.G + 127) / 255;
                    int b = ((int)(rgba & 255) * tint.B + 127) / 255;
                    alpha |= a < 255;
                    pixels[i] = a << 24 | r << 16 | g << 8 | b;
                }
                extension = alpha ? ".ozt" : ".ozj";
                using (var bitmap = AssetImages.BitmapFromPixels(width,height,pixels))
                    return AssetImages.Convert(bitmap,extension);
            }
        }
    }
}
