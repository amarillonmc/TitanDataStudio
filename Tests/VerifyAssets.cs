using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    internal static class VerifyAssets
    {
        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        static void ExpectIO(Action attempted, string message)
        {
            try { attempted(); }
            catch (IOException) { return; }
            throw new Exception(message);
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { Run(args); return 0; }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        static void Run(string[] args)
        {
            string client = args[0], scratch = args[1], data = Path.Combine(client,"Data");
            if (args[2] == "1")
            {
                int count=0, tables=0;
                foreach (string dir in new[]{"Item","Player","NPC","Monster"})
                foreach (string path in Directory.GetFiles(Path.Combine(data,dir),"*.bmd",SearchOption.AllDirectories))
                {
                    using (var reader=new BinaryReader(File.OpenRead(path)))
                    {
                        if (reader.ReadByte()!='B' || reader.ReadByte()!='M' || reader.ReadByte()!='D') { ++tables; continue; }
                    }
                    AssetModel.Load(path).Pose(0,0);
                    ++count;
                }
                Console.WriteLine("Parsed and posed {0} BMD models. Skipped {1} non-model BMDs.",count,tables);
            }
            foreach (string relative in new[]{"Item/Sword01.bmd","Item/Potion01.bmd","NPC/barnert.bmd","Monster/Monster01.bmd","Player/ArmorMale01.bmd","Item/attgempiece.bmd"})
            {
                var scene = new AssetScene(Path.Combine(data,relative),client);
                using (var bitmap = scene.Render(440,420))
                {
                    var pixels=AssetImages.Pixels(bitmap);
                    Check(pixels.Where((p,i)=>p!=pixels[i/440*440]).Count()>100,"Blank model "+relative);
                    bitmap.Save(Path.Combine(scratch,Path.GetFileNameWithoutExtension(relative)+".png"));
                    scene.Level=15;
                    using (var lit=scene.Render(440,420))
                        Check(!AssetImages.Pixels(lit).SequenceEqual(pixels),"Glow did not change rendering.");
                }
                if (scene.Model.Frames.Length>0 && scene.Model.Frames[0]>1)
                {
                    scene.Frame=1;
                    using (var animated=scene.Render(320,300)) Check(animated.Width==320,"Animation frame failed.");
                }
                Console.WriteLine("{0}: version {1:X2}, {2} meshes, {3} unresolved textures",relative,scene.Model.Version,scene.Model.Meshes.Count,scene.Missing.Count);
            }
            foreach(string relative in new[]{"Item/sword02.ozj","Item/pot3.ozt","World1/TerrainHeight.ozb"})
            {
                string original=Path.Combine(data,relative), ext=Path.GetExtension(original);
                string plain=Path.Combine(scratch,Path.ChangeExtension(Path.GetFileName(original),AssetImages.Plain(ext)));
                File.WriteAllBytes(plain,AssetImages.Convert(original,Path.GetExtension(plain)));
                byte[] packed=AssetImages.Convert(plain,ext), baseline=File.ReadAllBytes(original);
                int prefix=ext==".ozj"?24:4;
                Check(packed.Skip(prefix).SequenceEqual(baseline.Skip(prefix)),"Changed texture payload "+relative);
                string png=Path.ChangeExtension(plain,".png");
                File.WriteAllBytes(png,AssetImages.Convert(original,".png"));
                string tga=Path.ChangeExtension(plain,".test.ozt");
                File.WriteAllBytes(tga,AssetImages.Convert(png,".ozt"));
                using (var before=AssetImages.Read(original))
                using (var after=AssetImages.Read(tga))
                    Check(AssetImages.Pixels(before).SequenceEqual(AssetImages.Pixels(after)),"Changed alpha or scanline order "+relative);
            }

            string isolated=Path.Combine(scratch,"isolated");
            string targetDir=Directory.CreateDirectory(Path.Combine(isolated,"Data","Item")).FullName;
            bool mapped;
            Check(AssetTools.ItemModelPath(client,8*512+62,out mapped).EndsWith(@"LuckyItem\62\new_Armor01.bmd") && mapped,"Lucky armor slot.");
            Check(AssetTools.ItemModelPath(client,22,out mapped).EndsWith(@"Item\HDK_Sword.bmd") && mapped,"Nonsequential sword slot.");
            Check(AssetTools.ItemModelPath(client,39,out mapped).EndsWith(@"Item\Sword40.bmd") && mapped,"DLL override sword slot.");
            AssetTools.ItemModelPath(client,30,out mapped);
            Check(!mapped,"Unverified item path marked as a confirmed import target.");
            string glowPath=Path.Combine(isolated,"Data","glow.gld");
            byte[] current=File.ReadAllBytes(Path.Combine(data,"glow.gld"));File.WriteAllBytes(glowPath,current);
            ushort first=BitConverter.ToUInt16(current,5);
            int missingId=Enumerable.Range(0,8192).First(id=>!Enumerable.Range(0,(current.Length-5)/14).Any(n=>BitConverter.ToUInt16(current,5+14*n)==id));
            AssetTools.SaveGlow(isolated,missingId,Color.Aquamarine);
            byte[] appended=File.ReadAllBytes(glowPath);
            Check(appended.Length==current.Length+14 && appended.Take(current.Length).SequenceEqual(current),"Glow append changed existing records.");
            AssetTools.SaveGlow(isolated,first,Color.DarkOrange);
            Check(File.ReadAllBytes(glowPath).Length==appended.Length && AssetTools.GlowColor(isolated,first).Value.ToArgb()==Color.DarkOrange.ToArgb()
                && AssetTools.GlowColor(isolated,missingId).Value.ToArgb()==Color.Aquamarine.ToArgb(),"Single-item glow edit/read failed.");
            string source=Path.Combine(data,"Item/Potion01.bmd"), target=Path.Combine(targetDir,"Potion999.bmd");
            var changes=AssetInstall.Prepare(source,target,isolated);
            Check(changes.Count==3 && !Directory.EnumerateFiles(targetDir).Any(),"Preview modified destination.");
            // Force a conflict on the final move after one replaced and one new texture.
            string existing=changes[0].Path;
            File.WriteAllText(existing,"previous texture");
            changes=AssetInstall.Prepare(source,target,isolated);
            File.WriteAllText(target,"concurrent model");
            ExpectIO(()=>AssetInstall.Write(changes),"Expected final model collision.");
            Check(File.ReadAllText(existing)=="previous texture" && File.ReadAllText(target)=="concurrent model" &&
                Directory.GetFiles(targetDir).Length==2,"Import did not restore files after a collision.");

            AssetInstall.Write(AssetInstall.Prepare(source,target,isolated));
            Check(new AssetScene(target,isolated).Missing.Count==0,"Imported model is missing textures.");
            Check(AssetInstall.Prepare(source,target,isolated).Count==0,"Repeated import changed matching files.");
            Check(!AssetInstall.InModelDirectory(Path.Combine(targetDir,"..","..","escape.bmd"),isolated),"Target escape accepted.");
            string loose=Directory.CreateDirectory(Path.Combine(scratch,"loose")).FullName;
            string missing=Path.Combine(loose,"Missing.bmd");
            File.Copy(source,missing);
            Check(new AssetScene(missing,loose).Missing.Count==2,"Missing textures were not listed.");
            ExpectIO(()=>AssetInstall.Prepare(missing,Path.Combine(loose,"Data","Item","x.bmd"),loose),"Import accepted a missing texture.");
            using (var window=new AssetWindow(client,null,null)) window.CreateControl();
            Console.WriteLine("Texture round trips, import rollback, idempotence, missing textures and WinForms construction passed.");
        }
    }
}
