using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TitanDataStudio
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length != 0 && args[0] == "--convert-mmd") return ConvertMmd(args);
            if (args.Length != 0 && args[0] == "--map") return MapCommands.Run(args);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var path=args.Length==2 && args[0]=="--config"?args[1]:Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TitanDataStudio.ini");
            try {var cfg=new Settings(path);UiText.English=cfg.EnglishInterface;FileBatch.Recover(); Application.Run(new Studio(cfg));}
            catch(Exception e) {MessageBox.Show(e.Message,"Titan Data Studio",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
            return 0;
        }

        private static int ConvertMmd(string[] args)
        {
            // A WinExe can receive redirected streams without an attached Windows console.
            // Use UTF-8 explicitly so Japanese source names and Chinese paths survive piping.
            var utf8 = new UTF8Encoding(false);
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),utf8) {AutoFlush=true});
            Console.SetError(new StreamWriter(Console.OpenStandardError(),utf8) {AutoFlush=true});
            try
            {
                var config = new Settings(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TitanDataStudio.ini"));
                UiText.English = config.EnglishInterface;
                MmdPurpose mode;
                if (args.Length < 5 || args.Length > 7 || !Enum.TryParse(args[1],true,out mode) ||
                    !mode.ToString().Equals(args[1],StringComparison.OrdinalIgnoreCase) || !Enum.IsDefined(typeof(MmdPurpose),mode))
                    throw new ArgumentException("TitanDataStudio.exe --convert-mmd npc|equipment|item <model.pmx> <output-folder> <basename> [size] [client-root]");
                float height = MmdExport.DefaultHeight(mode);
                if (args.Length >= 6 && !float.TryParse(args[5],NumberStyles.Float,CultureInfo.InvariantCulture,out height))
                    throw new ArgumentException(UiText.T("尺寸必须是数值，例如 140 或 32.5。","Size must be a number, such as 140 or 32.5."));
                var plan = MmdExport.Prepare(args[2],args[3],args[4],mode,height,args.Length == 7 ? args[6] : config.Root("ClientRoot"));
                var conflict = plan.Changes.FirstOrDefault(c => c.Before != null);
                if (conflict != null) throw new IOException(UiText.T("输出文件已存在且内容不同，请选择其他目录或使用图形界面确认替换：",
                    "A different output file already exists. Choose another folder or confirm replacement in Studio: ") + conflict.Path);
                plan.Write();
                foreach (string model in plan.Models) Console.Out.WriteLine(model);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
    }

    internal static class Dialogs
    {
        internal static Form Window(string title,int width,int height)
        {
            return new Form{Text=title,Font=SystemFonts.MessageBoxFont,StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
                ClientSize=new Size(width,height),AutoScaleMode=AutoScaleMode.Dpi};
        }
        internal static void Report(IWin32Window owner,string text)
        {
            if(text.Length<600 && text.Count(c=>c=='\n')<8)
            {
                MessageBox.Show(owner,text,UiText.Get("同步结果 · 保存后写入"),MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            using(var f=Window(UiText.Get("同步结果 · 保存后写入"),650,400))
            {
                var output=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=false,
                    ScrollBars=ScrollBars.Both,Text=text};
                var close=new Button{Dock=DockStyle.Bottom,Text=UiText.Get("关闭"),Height=32,DialogResult=DialogResult.OK};
                f.Controls.Add(output);f.Controls.Add(close);f.AcceptButton=close;f.CancelButton=close;f.ShowDialog(owner);
            }
        }
        internal static bool Paths(IWin32Window owner,Settings cfg)
        {
            using(var f=Window(UiText.Get("数据目录与编码"),580,235))
            {
                var boxes=new TextBox[3];string[] labels={UiText.Get("客户端根目录"),UiText.Get("服务端根目录"),UiText.Get("服务端代码页")};
                var keys=new[]{"ClientRoot","ServerRoot","CodePage.Server"};
                for(int i=0;i<3;i++)
                {
                    int y=22+i*47;
                    f.Controls.Add(new Label{Text=labels[i],Location=new Point(15,y+4),AutoSize=true});
                    var box=boxes[i]=new TextBox{Left=130,Top=y,Width=i==2?105:354,Text=cfg.Get(keys[i],i==2?"936":"")};
                    f.Controls.Add(box);
                    if(i==2)continue;
                    var browse=new Button{Text=UiText.Get("浏览…"),Left=492,Top=y-1,Width=72};
                    browse.Click+=(s,e)=>{using(var d=new FolderBrowserDialog()){
                        d.SelectedPath=box.Text; if(d.ShowDialog(f)==DialogResult.OK)box.Text=d.SelectedPath;}};
                    f.Controls.Add(browse);
                }
                var save=new Button{Text=UiText.Get("应用"),Left=390,Top=185,Width=80};
                save.Click+=(s,e)=>{
                    try
                    {
                        string baseDir=Path.GetDirectoryName(cfg.FilePath);
                        string client=Path.GetFullPath(Path.Combine(baseDir,Environment.ExpandEnvironmentVariables(boxes[0].Text.Trim())));
                        if(!Directory.Exists(Path.Combine(client,"Data","Local")))throw new IOException(UiText.Get("客户端目录需要包含 Data\\Local。"));
                        if(!string.IsNullOrWhiteSpace(boxes[1].Text) && !Directory.Exists(Path.Combine(baseDir,Environment.ExpandEnvironmentVariables(boxes[1].Text.Trim()))))
                            throw new IOException(UiText.Get("服务端目录不存在。"));
                        System.Text.Encoding.GetEncoding(int.Parse(boxes[2].Text));
                        for(int i=0;i<3;i++) cfg.Set(keys[i],boxes[i].Text.Trim());
                        cfg.Save();f.DialogResult=DialogResult.OK;
                    }catch(Exception ex){MessageBox.Show(f,ex.Message,UiText.Get("配置"));}
                };
                var cancel=new Button{Text=UiText.Get("取消"),Left=482,Top=185,Width=80,DialogResult=DialogResult.Cancel};
                f.Controls.AddRange(new Control[]{save,cancel});f.AcceptButton=save;f.CancelButton=cancel;
                return f.ShowDialog(owner)==DialogResult.OK;
            }
        }
        internal static bool NewId(IWin32Window owner,string kind,string selected,out int id,out bool clone,out bool tooltip,ISet<int> occupiedSets=null,int? suggested=null)
        {
            id=0;clone=false;tooltip=false;
            using(var f=Window(UiText.T("新增"+Catalog.Names[kind],"Add record · "+UiText.Get(Catalog.Names[kind])),425,213))
            {
                string label=occupiedSets!=null?UiText.Get("套装方案编号（1–63）"):Catalog.ItemId(kind)?UiText.Get("新编号（支持 组/组内号）"):UiText.Get("新记录编号");
                f.Controls.Add(new Label{Text=label,Top=15,Left=18,AutoSize=true});
                var box=new TextBox{Left=18,Top=38,Width=384};f.Controls.Add(box);
                if(occupiedSets!=null)
                {
                    if(Enumerable.Range(1,63).All(occupiedSets.Contains)){MessageBox.Show(owner,UiText.Get("此版客户端的 63 个可用套装编号均已占用。"),UiText.Get("新增套装"));return false;}
                    if(suggested.HasValue){box.Text=suggested.Value.ToString();box.SelectAll();}
                    else f.Controls.Add(new Label{Text=UiText.Get("剩余编号已被其他语言或部件引用。可手动输入要补建的编号。"),Left=18,Top=108,Width=385,Height=43});
                }
                var copy=new CheckBox{Text=(occupiedSets!=null?UiText.Get("复制选中方案的属性   "):UiText.Get("从选中记录复制字段   "))+selected,Checked=selected!="",Enabled=selected!="",Left=18,Top=77,AutoSize=true};
                var tip=new CheckBox{Text=UiText.Get("同时建立物品提示模板"),Checked=kind=="Item",Visible=kind=="Item",Left=18,Top=106,AutoSize=true};
                int parsed=-1;
                var ok=new Button{Text=UiText.T("新增","Add"),Left=231,Top=163,Width=80};
                ok.Click+=(s,e)=>{
                    string[] parts=box.Text.Trim().Split('/');int g,n;
                    if(parts.Length==1 && int.TryParse(parts[0],out n) && n>=0) parsed=n;
                    else if(parts.Length==2 && Catalog.ItemId(kind) && int.TryParse(parts[0],out g) && int.TryParse(parts[1],out n) &&
                        g>=0 && g<16 && n>=0 && n<512) parsed=g*512+n;
                    else {MessageBox.Show(f,UiText.Get("请输入有效的非负编号。"));return;}
                    if(occupiedSets!=null && (parsed<1 || parsed>63 || occupiedSets.Contains(parsed)))
                    {MessageBox.Show(f,UiText.Get("请选择 1–63 范围内尚未使用的套装编号。"),UiText.Get("新增套装"));return;}
                    f.DialogResult=DialogResult.OK;
                };
                var cancel=new Button{Text=UiText.Get("取消"),Left=322,Top=163,Width=80,DialogResult=DialogResult.Cancel};
                f.Controls.AddRange(new Control[]{copy,tip,ok,cancel});f.AcceptButton=ok;f.CancelButton=cancel;
                if(f.ShowDialog(owner)!=DialogResult.OK) return false;
                id=parsed;clone=copy.Checked;tooltip=tip.Checked;return true;
            }
        }
    }
}
