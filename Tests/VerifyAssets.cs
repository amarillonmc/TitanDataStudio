using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal static class VerifyAssets
    {
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);

        static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }

        static void CheckAssetLanguages(string client,string scratch,string source)
        {
            // Use a model with a user-supplied, non-English filename in both interface languages.
            string model=Path.Combine(scratch,"模型-Test.bmd");
            File.Copy(source,model);
            string invalid=Path.Combine(scratch,"invalid.bmd");
            File.WriteAllBytes(invalid,new byte[32]);
            var desktop=CreateDesktop("TitanAssets-"+Guid.NewGuid().ToString("N"),IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
            if(desktop==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            Exception failure=null;
            var thread=new Thread(()=>{
                try {
                    if(!SetThreadDesktop(desktop))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    foreach(bool english in new[]{true,false}){
                        UiText.English=english;
                        using(var form=new AssetWindow(client,model,0)){
                            form.Show();Application.DoEvents();
                            var controls=Descendants(form).ToList();
                            Check(form.Visible && form.Text==(english?"Client Models and Images":"客户端模型与图片"),"Model window title");
                            var status=controls.OfType<Label>().Single(l=>l.Text.Contains("模型-Test.bmd") && l.Text.Contains("BMD 0x"));
                            Check(status.Text.Contains(english?"Triangles:":"三角面") && status.Text.Contains(english?"Bones:":"骨骼"),"Model summary");
                            Check(controls.OfType<PictureBox>().Any(p=>p.Visible&&p.Image!=null),"Rendered model preview");
                            Check(controls.OfType<Button>().Any(b=>b.Visible&&b.Text==(english?"Import to client…":"导入到客户端…")),"Import button");
                            Check(controls.OfType<Button>().Any(b=>b.Visible&&b.Text==(english?"Convert MMD…":"转换 MMD…")),"MMD conversion button");
                            Check(controls.OfType<ComboBox>().Single().Items.Contains(english?"Monsters":"怪物 · Monster"),"Model category captions");
                            var tabs=controls.OfType<TabControl>().Single();
                            tabs.SelectedIndex=1;Application.DoEvents();
                            Check(tabs.SelectedTab.Text==(english?"Image conversion":"图片转换"),"Image tab");
                            Check(controls.OfType<Button>().Any(b=>b.Visible&&b.Text==(english?"Open image…":"打开图片…")),"Open image button");
                            form.Close();
                        }
                        using(var convert=new MmdExportDialog(Path.ChangeExtension(model,".pmx"),client,MmdPurpose.Npc)){
                            convert.Show();Application.DoEvents();
                            var fields=Descendants(convert).ToList();
                            var modes=fields.OfType<ComboBox>().Single();
                            var height=fields.OfType<NumericUpDown>().Single();
                            Check(modes.Items.Count==3 && height.Value==140 && modes.Text==(english?"NPC / monster":"NPC / 怪物"),"NPC export defaults");
                            modes.SelectedIndex=1;
                            Check(height.Value==180 && fields.OfType<TextBox>().Any(b=>b.Text=="Male100"),"Equipment export defaults");
                            modes.SelectedIndex=2;
                            Check(height.Value==30 && modes.Text==(english?"Single item":"单件物品"),"Item export defaults");
                            convert.Close();
                        }
                        try {AssetModel.Load(invalid);throw new Exception("Invalid model unexpectedly accepted");}
                        catch(InvalidDataException e){Check(e.Message==(english?"Missing BMD model signature.":"文件没有 BMD 模型标识。"),"Localized model error");}
                    }
                }catch(Exception e){failure=e;}
            }){IsBackground=true};
            bool previous=UiText.English;
            try{
                thread.SetApartmentState(ApartmentState.STA);thread.Start();
                if(!thread.Join(TimeSpan.FromSeconds(20)))throw new TimeoutException("Asset language UI tests timed out");
                if(failure!=null)throw new InvalidOperationException("Asset language UI",failure);
            }finally{UiText.English=previous;CloseDesktop(desktop);}
        }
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
            VerifyMmd.Run(client,scratch,args.Length > 3 ? args[3] : null);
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
            CheckAssetLanguages(client,scratch,source);
            Console.WriteLine("Texture round trips, import rollback, missing textures and model/image windows in English and Chinese passed.");
        }
    }
}
