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
    internal static class VerifyUI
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
                        try { Exercise(form);result=0;form.Close(); }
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
            Copy(ServerTables.Resolve("Item",liveServer),ServerTables.Resolve("Item",server));
            foreach(string asset in new[]{"Data/Item/Sword01.bmd","Data/Item/sword02.OZJ"})
                Copy(Path.Combine(liveClient,asset),Path.Combine(client,asset));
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
        static void Check(bool value,string message)
        { if(!value)throw new Exception(message); }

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
            Console.WriteLine("WinForms startup, directory configuration, language switching, shared-cell edit, dual save/reload, Tooltip and item model dialogs passed.");
        }
    }
}
