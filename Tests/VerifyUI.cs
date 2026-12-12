using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal static partial class VerifyUI
    {
        // Open the test windows on a private desktop. The user's desktop stays active.
        [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr devMode,int flags,uint access,IntPtr attributes);
        [DllImport("user32")] static extern bool CloseDesktop(IntPtr desktop);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Startup
        {
            public int Size;
            public string Reserved,Desktop,Title;
            public int X,Y,Width,Height,CharsX,CharsY,Fill,Flags;
            public short Show,Padding;
            public IntPtr Reserved2,Input,Output,Error;
        }
        [StructLayout(LayoutKind.Sequential)] struct ProcessInfo
        { public IntPtr Process,Thread; public int Id,ThreadId; }
        [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateProcess(string app,System.Text.StringBuilder line,IntPtr psa,IntPtr tsa,bool inherit,uint flags,
            IntPtr environment,string cwd,ref Startup startup,out ProcessInfo pi);
        [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
        [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr process,out int code);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);

        static string client, server, ini;
        static int result=1;
        static string stage;

        [STAThread]
        static int Main(string[] args)
        {
            if(args.Length==3)return Launch(args);
            string scratch=args[2],log=Path.Combine(scratch,"ui.log");
            var writer=new StreamWriter(log){AutoFlush=true}; Console.SetError(writer); Console.SetOut(writer);
            try
            {
                Setup(args[0],args[1],scratch);
                FileBatch.History=Path.Combine(scratch,"History");
                stage="starting from a blank config";
                using(var watchdog=new System.Threading.Timer(_=>{
                    Console.Error.WriteLine("Timed out at "+stage);Environment.Exit(2);
                },null,60000,System.Threading.Timeout.Infinite))
                {
                    EventHandler idle=null;
                    idle=(s,e)=>{
                        var form=Application.OpenForms.OfType<Studio>().FirstOrDefault();
                        if(form==null || !form.Visible)return;
                        Application.Idle-=idle;
                        try { Exercise(form);ExerciseMap(args[0],args[1],scratch,form);result=0;form.Close(); }
                        catch(Exception ex){ Console.Error.WriteLine(stage+": "+ex);Environment.Exit(1); }
                    };
                    Application.Idle+=idle;
                    typeof(Program).GetMethod("Main",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{new[]{"--config",ini}});
                }
                return result;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally {writer.Dispose();}
        }

        static int Launch(string[] args)
        {
            string name="TitanStudioTest"+Guid.NewGuid().ToString("N");
            IntPtr desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
            try
            {
                if(desktop==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                string exe=Assembly.GetExecutingAssembly().Location;
                var line=new System.Text.StringBuilder(String.Join(" ",new[]{exe}.Concat(args).Select(s=>"\""+s.TrimEnd('\\')+"\""))+" child");
                var startup=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Desktop=name};
                ProcessInfo pi;
                if(!CreateProcess(exe,line,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,null,ref startup,out pi))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    WaitForSingleObject(pi.Process,80000);
                    int code;GetExitCodeProcess(pi.Process,out code);
                    string log=Path.Combine(args[2],"ui.log");
                    if(File.Exists(log))Console.Write(File.ReadAllText(log));
                    return code;
                }
                finally{CloseHandle(pi.Thread);CloseHandle(pi.Process);}
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{if(desktop!=IntPtr.Zero)CloseDesktop(desktop);}
        }

        static void Copy(string source,string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            if(!File.Exists(dest)) File.Copy(source,dest);
        }

        static void Setup(string liveClient,string liveServer,string scratch)
        {
            client=Path.Combine(scratch,"Client");
            server=Path.Combine(scratch,"Server");
            ini=Path.Combine(scratch,"ui.ini");
            File.WriteAllText(ini,"Language=Chn\nCodePage.Server=936\n");
            foreach(string lang in new[]{"Chn","Eng"})
            foreach(string table in new[]{"Item","ItemTooltip","ItemLevelTooltip","ItemTooltipText","ItemSetType","ItemSetOption","ItemAddOption","Text"})
                Copy(Catalog.ClientPath(liveClient,lang,table),Catalog.ClientPath(client,lang,table));
            foreach(string kind in new[]{"Item","ItemSetType","ItemSetOption"})
                Copy(ServerTables.Resolve(kind,liveServer),ServerTables.Resolve(kind,server));
            var assignments=Catalog.Load("ItemSetType",Catalog.ClientPath(client,"Chn","ItemSetType"),System.Text.Encoding.Default);
            var existing=assignments.Rows.Where(p=>p.Value["SetA"]=="1" || p.Value["SetB"]=="1").Select(p=>p.Key);
            string root=liveClient.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
            foreach(int itemId in Enumerable.Range(0,14).Union(existing))
            {
                string model=AssetTools.ItemModelPath(liveClient,itemId);
                if(!File.Exists(model))continue;
                Copy(model,Path.Combine(client,model.Substring(root.Length)));
                foreach(var texture in AssetModel.Load(model).Meshes.Select(m=>m.Texture).Distinct())
                {
                    string path=AssetImages.TexturePath(Path.GetDirectoryName(model),texture,liveClient);
                    if(path!=null)Copy(path,Path.Combine(client,path.Substring(root.Length)));
                }
            }
        }

        static IEnumerable<T> Find<T>(Control control) where T:Control
        {
            foreach(Control child in control.Controls)
            {
                if(child is T)yield return (T)child;
                foreach(var nested in Find<T>(child))yield return nested;
            }
        }

        static Button Button(Control form,string caption)
        {return Find<Button>(form).Single(b=>b.Text==caption);}
        static T Named<T>(Control form,string name) where T:Control
        {return Find<T>(form).Single(c=>c.Name==name);}
        static void Check(bool value,string message)
        { if(!value)throw new Exception(message); }

        static void WaitFor(Func<bool> ready,string message)
        {
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(!ready() && elapsed.ElapsedMilliseconds<5000)
            { Application.DoEvents();System.Threading.Thread.Sleep(10); }
            Check(ready(),message);
        }

        static void Snapshot(Form form,string name)
        {
            using(var bitmap=new Bitmap(form.Width,form.Height))
            {
                form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                bitmap.Save(Path.Combine(Path.GetDirectoryName(ini),name+".png"));
            }
        }

        static void Modal(Studio studio,string caption,Func<Form,bool> match,Action<Form> inspect)
        {
            Exception failure=null;
            bool seen=false;
            using(var timer=new Timer{Interval=45})
            {
                timer.Tick+=(s,e)=>{
                    var f=Application.OpenForms.Cast<Form>().FirstOrDefault(match);
                    if(f==null || !f.Visible)return;
                    timer.Stop();seen=true;
                    try{inspect(f);}
                    catch(Exception ex){failure=ex;}
                    if(f.Visible)f.Close();
                };
                timer.Start();
                Button(studio,caption).PerformClick();
            }
            if(failure!=null)throw failure;
            Check(seen,"Modal window did not open from "+caption);
        }

        static void ExerciseInterfaceLanguage(Studio main,int oldWidth,int savedWidth)
        {
            stage="switching interface language with an unsaved edit";
            var ui=Named<ComboBox>(main,"interfaceLanguage");var data=Named<ComboBox>(main,"dataLanguage");
            var tree=Find<TreeView>(main).Single();var grid=Find<DataGridView>(main).Single();
            var list=Find<ListView>(main).Single();
            Func<DataGridViewRow> width=()=>grid.Rows.Cast<DataGridViewRow>().Single(r=>((Field)r.Tag).Key=="Width");
            grid.CurrentCell=width().Cells[1];grid.BeginEdit(true);
            ((TextBox)grid.EditingControl).Text=oldWidth.ToString();grid.NotifyCurrentCellDirty(true);
            ui.SelectedItem="English";Application.DoEvents();
            Check(new Settings(ini).EnglishInterface && (string)data.SelectedItem=="Chn","Interface preference changed data language.");
            Check(tree.Nodes[0].Text=="Client and server" && tree.Nodes.Find("Item",true)[0].Text=="Item properties" &&
                grid.Columns[0].HeaderText=="Field" && grid.Columns[1].HeaderText=="Client","English captions were not refreshed.");
            Check(width().Cells[0].Value.ToString()=="Inventory width" && width().Cells[1].Value.ToString()==oldWidth.ToString(),"Draft or cached field caption lost.");
            Check(list.Items.Count==1 && list.Items[0].Selected && list.Items[0].SubItems[1].Text=="波刃剑" &&
                list.Items[0].SubItems[2].Text=="Both","Selection, game text or source column changed.");
            Check(new Work(new Settings(ini)).Get("Item","Chn").Rows[0]["Width"]==savedWidth.ToString(),"Changing the interface saved game data.");
            stage="opening the English tooltip";
            Modal(main,"Preview tooltip",f=>f is ItemTipWindow,f=>{
                Check(f.Text.StartsWith("Item tooltip") && Find<Label>(f).Any(l=>l.Text=="Character level"),"English tooltip controls missing.");
                Check(Find<RichTextBox>(f).Single().Text.Contains("波刃剑"),"Tooltip used the interface language instead of the BMD language.");
            });
            stage="choosing the BMD language and English set picker";
            data.SelectedItem="Eng";
            Check(tree.Nodes[0].Text=="Client and server" && list.Items[0].SubItems[1].Text=="Kris","Data language changed the interface.");
            data.SelectedItem="Chn";tree.SelectedNode=tree.Nodes.Find("ItemSetOption",true).Single();
            var set=list.Items.Cast<ListViewItem>().Single(x=>x.Text=="1");set.Selected=true;set.Focused=true;Application.DoEvents();
            Check(Button(main,"Choose parts…").Visible,"Set overview did not switch to English.");
            Modal(main,"Choose parts…",f=>f is SetPartsForm,f=>{
                Check(Named<ListView>(f,"candidateList").Columns[1].Text=="Item" && Button(f,"Apply").Visible,"Set picker captions not localized.");
                Check(Named<ComboBox>(f,"itemGroup").Items[1].ToString()=="0 · Swords","Set categories not localized.");
            });
            using(var reopened=new Studio(new Settings(ini))){
                Check(Named<ComboBox>(reopened,"interfaceLanguage").SelectedItem.ToString()=="English" &&
                    Find<TreeView>(reopened).Single().Nodes[0].Text=="Client and server","Reopened editor did not use its saved interface language.");
            }
            ui.SelectedItem="简体中文";tree.SelectedNode=tree.Nodes.Find("Item",true).Single();
            var search=Find<TextBox>(main).Single(t=>t.GetType()==typeof(TextBox));search.Text="0/0";
            Check(!new Settings(ini).EnglishInterface && width().Cells[0].Value.ToString()=="背包宽" &&
                width().Cells[1].Value.ToString()==oldWidth.ToString(),"Switching back lost cached Chinese fields or draft.");
            grid.CurrentCell=width().Cells[1];grid.BeginEdit(true);((TextBox)grid.EditingControl).Text=savedWidth.ToString();
            grid.NotifyCurrentCellDirty(true);Button(main,"保存全部").PerformClick();Application.DoEvents();
            stage="opening English settings with a clean workspace";
            ui.SelectedItem="English";
            Modal(main,"Data folders…",f=>f.Text=="Data folders and encoding",f=>Check(Button(f,"Apply").Enabled,"Settings dialog not localized."));
            ui.SelectedItem="简体中文";
        }

        static void Exercise(Studio main)
        {
            stage="choosing data roots";
            Modal(main,"数据目录…",f=>f.Text=="数据目录与编码",f=>{
                var boxes=Find<TextBox>(f).OrderBy(x=>x.Top).ToArray();
                boxes[0].Text=client;boxes[1].Text=server;boxes[2].Text="936";
                Button(f,"应用").PerformClick();
            });
            Check(new Settings(ini).Get("ClientRoot")==client,"The settings dialog did not persist roots.");
            var languages=Find<ComboBox>(main).Single(c=>c.Items.Contains("Eng"));
            var list=Find<ListView>(main).Single();
            var grid=Find<DataGridView>(main).Single();
            Check(languages.SelectedItem.ToString()=="Chn" && list.Items.Count>0,"Chinese table did not load.");

            stage="switching languages";
            languages.SelectedItem="Eng";
            Check(list.Items[0].SubItems[1].Text=="Kris","English item 0/0 is not Kris.");
            languages.SelectedItem="Chn";
            var search=Find<TextBox>(main).Single(c=>c.GetType()==typeof(TextBox));
            search.Text="0/0";
            var kris=list.Items.Cast<ListViewItem>().Single(x=>x.Text.StartsWith("0/0 "));
            kris.Selected=true;
            Check(kris.SubItems[1].Text=="波刃剑","Chinese item 0/0 did not return.");

            stage="editing a shared cell";
            var row=grid.Rows.Cast<DataGridViewRow>().Single(x=>((Field)x.Tag).Key=="Width");
            int old=int.Parse(row.Cells[1].Value.ToString()), changed=old==2?3:2;
            grid.Focus(); grid.CurrentCell=row.Cells[1];grid.BeginEdit(true);
            var editor=(TextBox)grid.EditingControl;
            editor.SelectAll(); editor.SelectedText=changed.ToString();
            grid.NotifyCurrentCellDirty(true);
            stage="Ctrl+S while the first edited cell still has focus";
            Check(grid.IsCurrentCellInEditMode,"The editor lost focus before Ctrl+S.");
            var saveKey=new KeyEventArgs(Keys.Control|Keys.S);
            typeof(Control).GetMethod("OnKeyDown",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,new object[]{saveKey});
            Application.DoEvents();
            Check(saveKey.SuppressKeyPress,"The window did not handle Ctrl+S.");
            stage="saving, reloading persisted client and server tables";
            var check=new Work(new Settings(ini));
            Check(check.Get("Item","Chn").Rows[0]["Width"]==changed.ToString(),"Chinese BMD did not persist.");
            Check(check.Get("Item","Chn",true).Rows[0]["Width"]==changed.ToString(),"The server table did not persist.");
            Check(check.Get("Item","Eng").Rows[0]["Width"]==old.ToString(),"English changed without multilingual sync.");
            Snapshot(main,"main");
            ExerciseInterfaceLanguage(main,old,changed);

            stage="opening and changing tooltip state";
            Modal(main,"Tooltip 预览",f=>f is ItemTipWindow,f=>{
                var tip=Find<RichTextBox>(f).Single();
                Check(tip.Text.Contains("波刃剑") && tip.Text.Trim().Split('\n').Length>1,"Tooltip is empty or missing item name.");
                var level=Find<NumericUpDown>(f).Single(x=>x.Maximum==15);
                string before=tip.Text;level.Value=9;
                Check(tip.Text!=before,"Tooltip did not respond to level change.");
                Snapshot(f,"tooltip");
            });
            stage="opening the selected item model";
            Modal(main,"物品模型…",f=>f is AssetWindow,f=>{
                var picture=Find<PictureBox>(f).FirstOrDefault(p=>p.Visible && p.Image!=null);
                Check(picture!=null && picture.Image.Width>100 && picture.Width>f.ClientSize.Width/2,"Selected item preview did not occupy the main canvas.");
                Check(Find<Label>(f).Any(l=>l.Text.Contains("Sword01.bmd")),"The model was not bound to Sword01.");
                Snapshot(f,"model");
            });
            ExerciseSets(main);
            Console.WriteLine("WinForms startup, directory configuration, language switching, shared-cell edit, dual save/reload, Tooltip and item model dialogs passed.");
        }

        static void NewSet(Studio main,int id,Action<Form> pick)
        {
            // The normal toolbar entry opens the ID dialog and then the parts dialog.
            using(var first=new Timer{Interval=45})
            {
                first.Tick+=(s,e)=>{
                    var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="新增套装方案" && !(f is SetPartsForm));
                    if(dialog==null)return;
                    first.Stop();
                    Find<TextBox>(dialog).Single().Text=id.ToString();
                    Button(dialog,"新增").PerformClick();
                };
                first.Start();
                Modal(main,"新增…",f=>f is SetPartsForm,pick);
            }
        }

        static void SelectPart(Form form,string listName,string item)
        {
            var list=Named<ListView>(form,listName);
            list.Focus();
            foreach(ListViewItem old in list.SelectedItems.Cast<ListViewItem>().ToArray())old.Selected=false;
            var chosen=list.Items.Cast<ListViewItem>().Single(p=>p.Text==item);
            chosen.Selected=true;chosen.Focused=true;chosen.EnsureVisible();
            Application.DoEvents();
        }

        static void ExerciseSets(Studio main)
        {
            var files=new Work(new Settings(ini));
            var clientSets=files.Get("ItemSetOption","Chn");var serverSets=files.Get("ItemSetOption","Chn",true);
            var clientParts=files.Get("ItemSetType","Chn");var serverParts=files.Get("ItemSetType","Chn",true);
            int id=Enumerable.Range(1,63).First(i=>!clientSets.Rows.ContainsKey(i) && !serverSets.Rows.ContainsKey(i)
                && !new[]{clientParts,serverParts}.Any(t=>t.Rows.Values.Any(r=>r["SetA"]==i.ToString() || r["SetB"]==i.ToString())));
            var tree=Find<TreeView>(main).Single();tree.SelectedNode=tree.Nodes.Find("ItemSetOption",true).Single();
            var list=Find<ListView>(main).Single();
            stage="opening a real non-first member from its thumbnail";
            var original=list.Items.Cast<ListViewItem>().Single(p=>p.Text=="1");
            original.Selected=true;original.Focused=true;original.EnsureVisible();
            Application.DoEvents();
            var tiles=Find<Button>(main).Where(b=>b.Visible && b.Tag is int).ToArray();
            var armor=tiles.Single(b=>b.Text.Contains("8/5") && (int)b.Tag==8*512+5);
            Check(armor!=tiles.First() && tiles.Length>1,"Known armor missing or incorrectly ordered in the set overview.");
            WaitFor(()=>tiles.Where(b=>File.Exists(AssetTools.ItemModelPath(client,(int)b.Tag))).All(b=>b.Image!=null),
                "The original set's item thumbnails did not finish rendering.");
            Check(armor.Image!=null,"The armor thumbnail is empty.");
            var choose=Button(main,"选择部件…");
            Check(main.RectangleToScreen(main.ClientRectangle).Contains(choose.RectangleToScreen(choose.ClientRectangle)),
                "The choose-parts button is outside the visible main window.");
            Snapshot(main,"set-overview");
            Modal(main,armor.Text,f=>f is SetPartsForm,f=>{
                var members=Named<ListView>(f,"memberList");
                var selected=members.SelectedItems.Cast<ListViewItem>().Single();
                Check(selected.Text=="8/5" && selected.Index>0,"Clicking the armor thumbnail did not select its member row.");
                string model=Path.GetFileName(AssetTools.ItemModelPath(client,(int)armor.Tag));
                WaitFor(()=>Named<PictureBox>(f,"partPreview").Image!=null && Find<Label>(f).Any(l=>l.Text.Contains(model)),
                    "Selected armor model did not finish rendering.");
                var candidates=Named<ListView>(f,"candidateList");
                var visible=candidates.Items.Cast<ListViewItem>().Take(8).Concat(members.Items.Cast<ListViewItem>())
                    .Where(p=>File.Exists(AssetTools.ItemModelPath(client,((SetPart)p.Tag).Id))).ToArray();
                WaitFor(()=>selected.ImageIndex>=0 && visible.All(p=>p.ImageIndex>=0),
                    "The part selector did not render the visible catalog and member thumbnails.");
                Snapshot(f,"set-editor");
                var scrolled=candidates.Items[12];scrolled.EnsureVisible();
                WaitFor(()=>scrolled.ImageIndex>=0,"Scrolling the catalog did not render the newly visible sword.");
                Named<Button>(f,"cancelParts").PerformClick();
            });
            stage="cancelling set creation from the ID prompt";
            Modal(main,"新增…",f=>f.Text=="新增套装方案",f=>Button(f,"取消").PerformClick());
            Check(!main.Text.EndsWith("*") && !list.Items.Cast<ListViewItem>().Any(p=>p.Text==id.ToString()),"Cancelled ID prompt created a set.");
            stage="cancelling set creation from the parts picker";
            NewSet(main,id,f=>{
                Named<TextBox>(f,"itemSearch").Text="波刃剑";
                SelectPart(f,"candidateList","0/0");Named<Button>(f,"addPart").PerformClick();
                Check(Named<ListView>(f,"memberList").Items.Cast<ListViewItem>().Any(p=>p.Text=="0/0"),"Addition missing from draft.");
                Named<Button>(f,"cancelParts").PerformClick();
            });
            Check(!main.Text.EndsWith("*") && !list.Items.Cast<ListViewItem>().Any(p=>p.Text==id.ToString()),"Cancelled creation leaked into the workspace.");

            stage="creating and saving a set with a selected item";
            NewSet(main,id,f=>{
                Named<TextBox>(f,"clientSetName").Text="界面套装";
                Named<TextBox>(f,"serverSetName").Text="UI set";
                Named<ComboBox>(f,"itemGroup").SelectedIndex=1;
                Named<TextBox>(f,"itemSearch").Text="0/0";
                SelectPart(f,"candidateList","0/0");Named<Button>(f,"addPart").PerformClick();
                SelectPart(f,"memberList","0/0");
                var canvas=Named<PictureBox>(f,"partPreview");
                WaitFor(()=>canvas.Image!=null && Find<Label>(f).Any(l=>l.Text.Contains("Sword01.bmd")),"The picker did not render the selected item's model.");
                Snapshot(f,"set-parts");
                Named<Button>(f,"applyParts").PerformClick();
            });
            Check(main.Text.EndsWith("*"),"The new scheme and members were not staged.");
            Check(new[]{clientSets,serverSets,clientParts,serverParts}.All(t=>t.Original.SequenceEqual(File.ReadAllBytes(t.Path))),"The modal saved files early.");
            Button(main,"保存全部").PerformClick();files.Clear();
            foreach(bool gs in new[]{false,true})
            {
                Check(files.Get("ItemSetOption","Chn",gs).Rows[id]["Name"]==(gs?"UI set":"界面套装"),"Set name did not persist.");
                Check(files.Get("ItemSetType","Chn",gs).Rows[0]["SetA"]==id.ToString(),"Chosen part did not persist.");
            }
            stage="cancelling and applying changes to an existing set's parts";
            foreach(bool cancel in new[]{true,false})
            {
                Modal(main,"选择部件…",f=>f is SetPartsForm,f=>{
                    SelectPart(f,"memberList","0/0");Named<Button>(f,"removePart").PerformClick();
                    Named<Button>(f,cancel?"cancelParts":"applyParts").PerformClick();
                });
                Check(main.Text.EndsWith("*")==!cancel,"Editing an existing set produced an incorrect dirty state.");
            }
            Button(main,"保存全部").PerformClick();files.Clear();
            foreach(bool gs in new[]{false,true})
                Check(!files.Get("ItemSetType","Chn",gs).Rows.ContainsKey(0),"Last membership survived removal.");
            Console.WriteLine("WinForms set creation, search, member selection, edit, cancellation and paired save/reload passed.");
        }
    }
}
