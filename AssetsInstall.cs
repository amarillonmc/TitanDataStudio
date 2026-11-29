using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    internal static class AssetInstall
    {
        internal sealed class Change
        {
            internal string Path, Temp, Backup;
            internal byte[] Bytes, Before;
            internal bool Done, TempCreated;
        }

        internal static bool InModelDirectory(string path, string clientRoot)
        {
            return new[]{"Item","Player","Monster","NPC"}.Any(folder => Path.GetFullPath(path).StartsWith(
                Path.GetFullPath(Path.Combine(clientRoot,"Data",folder)) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));
        }

        internal static List<Change> Prepare(string source, string target, string clientRoot)
        {
            if (!InModelDirectory(target,clientRoot) || !Path.GetExtension(target).Equals(".bmd",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.T("请选择当前客户端 Data 下的 Item、Player、NPC 或 Monster 目录及 .bmd 文件名。", "Choose a .bmd filename under Item, Player, NPC, or Monster in the current client's Data folder."));
            var model = AssetModel.Load(source);
            var result = new List<Change>();
            string srcDir = Path.GetDirectoryName(source), dstDir = Path.GetDirectoryName(target);
            CheckModelDestination(target,clientRoot);
            foreach (string tex in model.Meshes.Select(m => m.Texture).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (String.IsNullOrWhiteSpace(tex) || Path.GetFileName(tex) != tex || tex.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException(UiText.T("模型贴图名不能直接作为客户端文件名：", "Invalid client filename for the model texture: ") + tex);
                var resolved = AssetImages.TexturePath(srcDir, tex, clientRoot);
                if (resolved == null) throw new FileNotFoundException(UiText.T("导入前请补齐引用的贴图：", "A referenced texture is missing. Add it before importing: ") + tex);
                string ext = AssetImages.Packed(Path.GetExtension(tex));
                string destination = Path.Combine(dstDir,Path.ChangeExtension(tex,ext));
                CheckModelDestination(destination,clientRoot);
                bool alreadyPacked = Path.GetExtension(resolved).Equals(ext,StringComparison.OrdinalIgnoreCase);
                if (alreadyPacked && Path.GetFullPath(resolved).Equals(Path.GetFullPath(destination),StringComparison.OrdinalIgnoreCase)) continue;
                byte[] bytes = alreadyPacked ? File.ReadAllBytes(resolved) : AssetImages.Convert(resolved,ext);
                Add(result, destination, bytes);
            }
            Add(result, target, File.ReadAllBytes(source));
            return result;
        }

        private static void CheckModelDestination(string file, string root)
        {
            // Do not let a nested junction or a destination symlink redirect an import
            // beyond the configured client. The chosen client root itself may be a mount.
            string boundary = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            string at = Path.GetFullPath(file);
            if (!InModelDirectory(at,root)) throw new IOException(UiText.T("目标文件在客户端模型目录之外：", "The destination is outside the client model folders: ") + at);
            while (!at.Equals(boundary,StringComparison.OrdinalIgnoreCase))
            {
                if ((File.Exists(at) || Directory.Exists(at)) && (File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(UiText.T("模型导入目标包含文件系统重定向：", "The model import destination contains a redirected folder or file: ") + at);
                at = Path.GetDirectoryName(at);
                if (at == null) throw new IOException(UiText.T("无法确定客户端目录边界。", "Could not resolve the client folder."));
            }
        }

        internal static void Add(List<Change> changes, string destination, byte[] bytes)
        {
            var duplicate = changes.FirstOrDefault(c => c.Path.Equals(destination,StringComparison.OrdinalIgnoreCase));
            if (duplicate != null)
            {
                if (!duplicate.Bytes.SequenceEqual(bytes)) throw new IOException(UiText.T("两个资源使用了同一目标文件名：", "Two assets have the same destination filename: ") + destination);
                return;
            }
            var original = File.Exists(destination) ? File.ReadAllBytes(destination) : null;
            if (original == null || !original.SequenceEqual(bytes))
                changes.Add(new Change {Path=destination, Bytes=bytes, Before=original});
        }

        internal static void Write(List<Change> changes)
        {
            // Commit textures before the referencing model. Backups of replaced resources
            // remain next to the originals; a failed operation restores earlier changes.
            string token = "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0,8);
            try
            {
                foreach (var c in changes)
                {
                    c.Temp = c.Path + token + ".tmp";
                    c.Backup = c.Path + token + ".bak";
                    using (var stream = new FileStream(c.Temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    { c.TempCreated=true; stream.Write(c.Bytes,0,c.Bytes.Length); stream.Flush(true); }
                }
                foreach (var c in changes)
                {
                    if (c.Before == null) File.Move(c.Temp,c.Path);
                    else
                    {
                        if (!File.ReadAllBytes(c.Path).SequenceEqual(c.Before)) throw new IOException(UiText.T("资源已被其他程序修改：", "Another program changed the asset: ") + c.Path);
                        File.Replace(c.Temp,c.Path,c.Backup);
                    }
                    c.Done = true;
                    if (c.Before != null && !File.ReadAllBytes(c.Backup).SequenceEqual(c.Before))
                        throw new IOException(UiText.T("写入时资源已变化：", "The asset changed while it was being saved: ") + c.Path);
                }
            }
            catch
            {
                foreach (var c in Enumerable.Reverse(changes).Where(item => item.Done))
                {
                    if (!File.ReadAllBytes(c.Path).SequenceEqual(c.Bytes)) throw new IOException(UiText.T("回滚期间检测到外部修改，请核对：", "Another program changed the file during rollback. Check: ") + c.Path + UiText.T("，备份：", ". Backup: ") + c.Backup);
                    if (c.Before == null) File.Delete(c.Path);
                    else File.Replace(c.Backup,c.Path,null);
                }
                throw;
            }
            finally
            {
                foreach (var c in changes)
                    if (c.TempCreated && File.Exists(c.Temp)) File.Delete(c.Temp);
            }
        }
    }
}
