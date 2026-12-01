using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal static class AssetTools
    {
        public static void Open(IWin32Window owner, string clientRoot, string modelPath = null)
        {
            using (var form = new AssetWindow(clientRoot,modelPath,null)) form.ShowDialog(owner);
        }

        public static void OpenItem(IWin32Window owner, string clientRoot, int itemId)
        {
            using (var form = new AssetWindow(clientRoot,ItemModelPath(clientRoot,itemId),itemId)) form.ShowDialog(owner);
        }

        public static string ItemModelPath(string clientRoot, int itemId)
        {
            bool verified;
            return ItemModelPath(clientRoot,itemId,out verified);
        }

        internal static string ItemModelPath(string clientRoot, int itemId, out bool verified)
        {
            verified=false;
            if (itemId < 0 || itemId >= 8192) return null;
            int group = itemId / 512, index = itemId % 512;
            if(group>=7 && group<=11 && index>=62 && index<=72 && !(group==7 && index==71))
            {
                // The post-registration loop at 0061AC31 starts at 62, runs 11
                // iterations and skips only helm 71. Each mesh uses its own directory.
                string part=new[]{"Helm","Armor","Pant","Glove","Boot"}[group-7];
                verified=true;
                return Path.Combine(clientRoot,"Data","Player","LuckyItem",index.ToString(),"new_"+part+(index-61).ToString("00")+".bmd");
            }
            if (group==8 && index==60)
            {
                verified=true;
                return Path.Combine(clientRoot,"Data","Player","ArmorMale61_inventory.bmd");
            }
            // jewels.dll registers extension slots after the matching base MAIN entries.
            bool extension = (group<=3 && index>=new[]{36,9,19,12}[group]) ||
                (group==4 && index>=25 && index<=510) || (group==5 && index>=37) || (group==6 && index>=22) ||
                (group>=7 && group<=11 && index>=54) || (group==12 && index>=200) || (group==14 && index>=200 && index<=208);
            string registration;
            bool hasExplicit=AssetRegistrations.Main.TryGetValue(itemId,out registration);
            if(hasExplicit && !extension)
            {
                verified=true;
                return Path.Combine(clientRoot,registration);
            }
            string directory = "Item", prefix = null;
            int number = index + 1;
            if (group <= 3) prefix = new[]{"Sword","Axe","Mace","Spear"}[group];
            else if (group == 4)
            {
                if (index <= 6 || (index >= 25 && index <= 209)) prefix = "Bow";
                else if (index >= 8 && index <= 14) { prefix = "CrossBow"; number = index-7; }
                else if (index >= 210 && index <= 510) prefix = "CrossBow";
            }
            else if (group == 5) prefix = "Staff";
            else if (group == 6) prefix = "Shield";
            else if (group >= 7 && group <= 11)
            {
                prefix = new[]{"HelmMale","ArmorMale","PantMale","GloveMale","BootMale"}[group-7];
                directory = "Player";
            }
            else if (group == 12 && index >= 200) prefix = "Wings";
            else if (group == 12 && index <= 2) prefix = "Wing";
            else if (group == 14 && index >= 200 && index <= 208) prefix = "Jewel";
            else if (group == 14 && index <= 6) prefix = "Potion";
            if(prefix==null) return null;
            string path=Path.Combine(clientRoot,"Data",directory,prefix + number.ToString("00") + ".bmd");
            if(extension && hasExplicit && !File.Exists(path)) return Path.Combine(clientRoot,registration);
            verified=extension || (group==0 && index<=16) || (group==1 && index<=8) ||
                (group>=7 && group<=11 && index<=9) || (group==14 && index<=1);
            return path;
        }

        internal static Color? GlowColor(string clientRoot, int itemId)
        {
            string path = Path.Combine(clientRoot,"Data","glow.gld");
            if (!File.Exists(path)) return null;
            var data=File.ReadAllBytes(path);
            int offset=FindGlow(data,itemId);
            return offset<0?(Color?)null:Color.FromArgb(Channel(BitConverter.ToSingle(data,offset+2)),
                Channel(BitConverter.ToSingle(data,offset+6)),Channel(BitConverter.ToSingle(data,offset+10)));
        }

        private static int FindGlow(byte[] data,int id)
        {
            if(data.Length<5 || BitConverter.ToUInt32(data,0)!=0x574f4c47 || data[4]!=1 || (data.Length-5)%14!=0)
                throw new InvalidDataException(UiText.T("glow.gld 文件头或记录长度与当前 1.04D 客户端不符。", "The glow.gld header or record length does not match this 1.04D client."));
            // Glow.dll reads pairs of uint16 and RGB float32 until EOF.
            // Later rows overwrite earlier rows for the same model number.
            for(int at=data.Length-14;at>=5;at-=14) if(BitConverter.ToUInt16(data,at)==id)return at;
            return -1;
        }

        internal static void SaveGlow(string clientRoot,int id,Color color)
        {
            if(id<0 || id>=8192)throw new ArgumentOutOfRangeException("id");
            string path=Path.Combine(clientRoot,"Data","glow.gld");
            byte[] original=File.Exists(path)?File.ReadAllBytes(path):null;
            byte[] data=original==null?new byte[]{71,76,79,87,1}:(byte[])original.Clone();
            int at=FindGlow(data,id);
            if(at<0){at=data.Length;Array.Resize(ref data,at+14);Buffer.BlockCopy(BitConverter.GetBytes((ushort)id),0,data,at,2);}
            Buffer.BlockCopy(BitConverter.GetBytes(color.R/255f),0,data,at+2,4);
            Buffer.BlockCopy(BitConverter.GetBytes(color.G/255f),0,data,at+6,4);
            Buffer.BlockCopy(BitConverter.GetBytes(color.B/255f),0,data,at+10,4);
            if(original!=null && original.SequenceEqual(data))return;
            AssetInstall.Write(new List<AssetInstall.Change>{new AssetInstall.Change{Path=path,Bytes=data,Before=original}});
        }

        private static int Channel(float value)
        {
            return float.IsNaN(value) ? 0 : (int)(Math.Max(0,Math.Min(1,value))*255+0.5f);
        }
    }

    internal sealed class AssetWindow : Form
    {
        private readonly string clientRoot, itemTarget;
        private readonly int? itemId;
        private readonly ComboBox category = new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};
        private readonly TextBox filter = new TextBox {Dock=DockStyle.Top};
        private readonly ListBox files = new ListBox {Dock=DockStyle.Fill,HorizontalScrollbar=true,IntegralHeight=false};
        private readonly PictureBox canvas = new PictureBox {Dock=DockStyle.Fill,BackColor=Color.FromArgb(27,31,38),SizeMode=PictureBoxSizeMode.Zoom};
        private readonly Label status = new Label {Dock=DockStyle.Bottom,Height=46,AutoEllipsis=true,Padding=new Padding(7,4,4,2)};
        private readonly NumericUpDown action = Number(), frame = Number(), level = Number();
        private readonly Timer playback = new Timer {Interval=70};
        private readonly Button play = new Button {Text=UiText.T("播放", "Play"),AutoSize=true};
        private readonly Button import = new Button {Text=UiText.T("导入到客户端…", "Import to client…"),AutoSize=true};
        private readonly CheckBox glow = new CheckBox {AutoSize=true,Checked=true,Text=UiText.T("发光近似预览", "Preview approximate glow")};
        private readonly Button chooseGlow = new Button {Text=UiText.T("选色…", "Choose color…"),AutoSize=true};
        private readonly Button saveGlow = new Button {Text=UiText.T("保存物品光色…", "Save item glow…"),AutoSize=true,Enabled=false};
        private Color? selectedGlow;
        private readonly Label slot = new Label {Dock=DockStyle.Top,Height=26,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        private readonly PictureBox image = new PictureBox {Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(27,31,38)};
        private readonly Label imageInfo = new Label {AutoSize=true,Margin=new Padding(10,8,4,4)};
        private readonly Button convert = new Button {Text=UiText.T("转换并另存…", "Convert and save as…"),AutoSize=true,Enabled=false};
        private string modelPath, imagePath;
        private string[] entries = new string[0];
        private AssetScene scene;
        private Point? drag;
        private bool loading;
        private static readonly string[] Categories = {"Item","Player","NPC","Monster"};
        private static string ImageFilter { get { return UiText.T("客户端及标准图片", "Client and standard images")+"|*.ozj;*.ozt;*.ozb;*.jpg;*.jpeg;*.tga;*.bmp;*.png"; } }

        private static NumericUpDown Number() { return new NumericUpDown {Width=54,Maximum=0,Margin=new Padding(2,5,6,2)}; }
        private static Label Caption(string text) { return new Label {Text=text,AutoSize=true,Margin=new Padding(6,8,1,3)}; }
        private static FlowLayoutPanel Tools() { return new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Padding=new Padding(4)}; }
        private static void SetPicture(PictureBox box, Image next)
        {
            var old = box.Image; box.Image = next;
            if (old != null) old.Dispose();
        }
        private void TryAction(Action work)
        {
            try { work(); }
            catch (Exception ex) { playback.Stop(); play.Text=UiText.T("播放", "Play"); MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        }

        internal AssetWindow(string root,string initial,int? id)
        {
            clientRoot = Path.GetFullPath(root);
            itemId = id;
            bool verified=false;
            if(id.HasValue) AssetTools.ItemModelPath(clientRoot,id.Value,out verified);
            itemTarget = verified ? initial : null;
            Text = UiText.T("客户端模型与图片", "Client Models and Images");
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1020,690);
            MinimumSize = new Size(780,510);
            Font = SystemFonts.MessageBoxFont;
            var tabs = new TabControl {Dock=DockStyle.Fill};
            var models = new TabPage(UiText.T("模型预览与导入", "Model preview and import"));
            var images = new TabPage(UiText.T("图片转换", "Image conversion"));
            tabs.TabPages.Add(models); tabs.TabPages.Add(images); Controls.Add(tabs);
            BuildModels(models,initial);
            BuildImages(images);
            FormClosed += (s,e) => { playback.Dispose(); SetPicture(canvas,null); SetPicture(image,null); };
            Shown += (s,e) => TryAction(() => {
                category.SelectedIndex = 0;
                if (initial != null && File.Exists(initial)) LoadModel(initial);
                else if (initial != null) status.Text = UiText.T("当前槽位还没有模型。打开外部 BMD 预览后可导入。", "This slot has no model. Open a BMD file to preview and import it.");
                else status.Text = UiText.T("从左侧选择模型，或打开外部 BMD。", "Select a model on the left or open a BMD file.");
            });
        }

        private void BuildModels(TabPage page,string initial)
        {
            var split = new SplitContainer {Dock=DockStyle.Fill,Size=new Size(1000,620),FixedPanel=FixedPanel.Panel1,
                Panel1MinSize=120,Panel2MinSize=300,SplitterDistance=205};
            var left = split.Panel1; var right = split.Panel2;
            category.Items.AddRange(new object[]{UiText.T("物品 · Item", "Items"),UiText.T("角色装备 · Player", "Player equipment"),"NPC",UiText.T("怪物 · Monster", "Monsters")});
            left.Controls.Add(files); left.Controls.Add(filter); left.Controls.Add(CaptionTop(UiText.T("按文件名筛选", "Filter by filename"))); left.Controls.Add(category);
            page.Controls.Add(split);
            category.SelectedIndexChanged += (s,e) => TryAction(() => {
                string directory = Path.Combine(clientRoot,"Data",Categories[category.SelectedIndex]);
                entries = Directory.Exists(directory) ? Directory.GetFiles(directory,"*.bmd",SearchOption.AllDirectories)
                    .Select(p => p.Substring(directory.Length+1)).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray() : new string[0];
                FilterFiles();
            });
            filter.TextChanged += (s,e) => FilterFiles();
            files.SelectedIndexChanged += (s,e) => {
                if (files.SelectedItem != null) TryAction(() => LoadModel(Path.Combine(clientRoot,"Data",Categories[category.SelectedIndex],files.SelectedItem.ToString())));
            };
            var mainTools = Tools();
            var browse = new Button {Text=UiText.T("打开外部 BMD…", "Open BMD…"),AutoSize=true};
            var fromMmd = new Button {Text=UiText.T("转换 MMD…", "Convert MMD…"),AutoSize=true};
            var reset = new Button {Text=UiText.T("重置视角", "Reset view"),AutoSize=true};
            mainTools.Controls.AddRange(new Control[]{browse,fromMmd,import,reset,Caption(UiText.T("强化", "Item level")),level,glow,chooseGlow,saveGlow});
            chooseGlow.Visible=saveGlow.Visible=itemId.HasValue;
            chooseGlow.Click+=(s,e)=>TryAction(()=>{
                using(var chooser=new ColorDialog {FullOpen=true,Color=selectedGlow??AssetTools.GlowColor(clientRoot,itemId.Value)??Color.FromArgb(115,155,240)})
                {
                    if(chooser.ShowDialog(this)!=DialogResult.OK)return;
                    selectedGlow=chooser.Color;
                    saveGlow.Enabled=true;
                    if(scene!=null)scene.Glow=chooser.Color;
                    glow.Checked=true;
                    if(level.Value==0)level.Value=9;
                    Draw();
                }
            });
            saveGlow.Click+=(s,e)=>TryAction(()=>{
                string target=Path.Combine(clientRoot,"Data","glow.gld");
                string message=String.Format(UiText.T("写入物品 {0}/{1} 的发光颜色 {2}？\r\n{3}\r\n已有文件将保留 .bak 备份。",
                    "Save glow color {2} for item {0}/{1}?\r\n{3}\r\nThe existing file will be backed up as .bak."), itemId.Value/512, itemId.Value%512, ColorTranslator.ToHtml(selectedGlow.Value), target);
                if(MessageBox.Show(this,message,UiText.T("保存物品光色", "Save item glow"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                AssetTools.SaveGlow(clientRoot,itemId.Value,selectedGlow.Value);
                saveGlow.Enabled=false;status.Text=String.Format(UiText.T("已保存 {0}。重启客户端后读取。", "Saved {0}. Restart the client to load the new color."), target);
            });
            var animation = Tools();
            animation.Controls.AddRange(new Control[]{Caption(UiText.T("动作", "Action")),action,Caption(UiText.T("帧", "Frame")),frame,play,Caption(UiText.T("拖动旋转 · 滚轮缩放", "Drag to rotate · Scroll to zoom"))});
            level.Maximum=15;
            import.Enabled=false;
            browse.Click += (s,e) => TryAction(() => {
                using (var pick = new OpenFileDialog {Filter=UiText.T("MU 模型|*.bmd", "MU models|*.bmd"),Title=UiText.T("选择要预览的模型", "Select a model to preview")})
                    if (pick.ShowDialog(this)==DialogResult.OK) LoadModel(pick.FileName);
            });
            import.Click += (s,e) => TryAction(ImportModel);
            fromMmd.Click += (s,e) => TryAction(() => {
                using (var pick = new OpenFileDialog {Filter="MikuMikuDance PMX|*.pmx",Title=UiText.T("打开 MMD 角色或物品","Open an MMD character or item")})
                {
                    if (pick.ShowDialog(this) != DialogResult.OK) return;
                    var mode = itemId.HasValue ? (itemId.Value/512 >= 7 && itemId.Value/512 <= 11 ? MmdPurpose.Equipment : MmdPurpose.Item) : MmdPurpose.Npc;
                    using (var dialog = new MmdExportDialog(pick.FileName,clientRoot,mode))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        string preview = dialog.Models[0];
                        if (mode == MmdPurpose.Equipment && dialog.Models.Length == 5)
                        {
                            string part = new[]{"Helm","Armor","Pant","Glove","Boot"}[itemId.Value/512-7];
                            preview = dialog.Models.First(p => Path.GetFileName(p).StartsWith(part,StringComparison.OrdinalIgnoreCase));
                        }
                        LoadModel(preview);
                        status.Text = String.Format(UiText.T("已导出 {0} 个模型至 {1}", "Exported {0} model(s) to {1}"),
                            dialog.Models.Length,Path.GetDirectoryName(dialog.Models[0])) + "\r\n" + status.Text;
                    }
                }
            });
            reset.Click += (s,e) => {if (scene!=null) {scene.Yaw=-0.45f;scene.Tilt=0.18f;scene.Zoom=1; Draw();}};
            action.ValueChanged += (s,e) => { if (!loading && scene!=null) {scene.Action=(int)action.Value; UpdateFrame(); Draw(); }};
            frame.ValueChanged += (s,e) => { if (!loading && scene!=null) {scene.Frame=(int)frame.Value;Draw();}};
            level.ValueChanged += (s,e) => { if(scene!=null){scene.Level=(int)level.Value;Draw();} };
            glow.CheckedChanged += (s,e) => { if(scene!=null){scene.UseGlow=glow.Checked;Draw();} };
            play.Click += (s,e) => { playback.Enabled=!playback.Enabled && frame.Maximum>0; play.Text=playback.Enabled?UiText.T("暂停", "Pause"):UiText.T("播放", "Play"); };
            playback.Tick += (s,e) => frame.Value=frame.Value>=frame.Maximum?0:frame.Value+1;
            canvas.MouseDown += (s,e) => {if(e.Button==MouseButtons.Left){drag=e.Location;canvas.Capture=true;canvas.Focus();}};
            canvas.MouseUp += (s,e) => {drag=null;canvas.Capture=false;};
            canvas.MouseMove += (s,e) => {
                if (!drag.HasValue || scene==null) return;
                scene.Yaw += (e.X-drag.Value.X)*0.014f;
                scene.Tilt += (e.Y-drag.Value.Y)*0.014f;
                drag=e.Location; Draw();
            };
            canvas.MouseWheel += (s,e) => {
                if(scene!=null){scene.Zoom=Math.Max(.2f,Math.Min(6,scene.Zoom*(e.Delta>0?1.14f:1/1.14f))); Draw();}
            };
            canvas.Resize += (s,e) => {if(Visible && !loading)Draw();};
            slot.Text = !itemId.HasValue ? "" : UiText.T("  物品 ", "  Item ")+itemId.Value/512+"/"+itemId.Value%512+"  ·  "+
                (itemTarget!=null?itemTarget:initial==null?UiText.T("导入时选择目标模型路径", "Choose the destination model when importing"):UiText.T("推测路径：", "Suggested path: ")+initial+UiText.T("  ·  导入时手选目标", "  ·  Choose the destination when importing"));
            slot.Visible=itemId.HasValue;
            right.Controls.Add(canvas);right.Controls.Add(status);right.Controls.Add(animation);right.Controls.Add(mainTools);right.Controls.Add(slot);
        }

        private static Label CaptionTop(string text)
        { return new Label {Text=text,Dock=DockStyle.Top,Height=25,TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(4,0,0,0)}; }

        private void FilterFiles()
        {
            files.BeginUpdate();
            try
            {
                files.Items.Clear();
                files.Items.AddRange(entries.Where(p=>p.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0).ToArray());
            }
            finally { files.EndUpdate(); }
        }

        private void LoadModel(string path)
        {
            playback.Stop();play.Text=UiText.T("播放", "Play");scene=null;modelPath=null;import.Enabled=false;
            SetPicture(canvas,null); status.Text=path;
            var next = new AssetScene(path,clientRoot);
            next.Level=(int)level.Value;next.UseGlow=glow.Checked;
            Color? color=selectedGlow??(itemId.HasValue?AssetTools.GlowColor(clientRoot,itemId.Value):null);
            if(color.HasValue)next.Glow=color.Value;
            scene=next; modelPath=path;
            loading=true;
            try
            {
                action.Value=0;action.Maximum=Math.Max(0,scene.Model.Frames.Length-1);
                UpdateFrame();
            }
            finally { loading=false; }
            int faces=scene.Model.Meshes.Sum(m=>m.Faces.Count);
            import.Enabled=faces>0;
            string stats=String.Format(UiText.T("{0} 个三角面   ·   {1} 根骨骼", "Triangles: {0}   ·   Bones: {1}"),faces,scene.Model.BoneCount);
            string glowSource=color.HasValue?UiText.T("glow.gld 色值", "glow.gld color"):UiText.T("预览默认光色", "default preview color");
            status.Text=Path.GetFileName(path)+"   ·   BMD 0x"+scene.Model.Version.ToString("X2")+"   ·   "+stats+"   ·   "+glowSource;
            if(scene.Missing.Count>0)
                status.Text+=UiText.T("\r\n缺少贴图：", "\r\nMissing textures: ")+String.Join(UiText.T("、", ", "),scene.Missing);
            Draw();
        }

        private void UpdateFrame()
        {
            bool prev=loading; loading=true;
            try
            {
                scene.Frame=0; frame.Value=0;
                frame.Maximum=scene.Model.Frames.Length==0?0:Math.Max(0,scene.Model.Frames[scene.Action]-1);
                play.Enabled=frame.Maximum>0;
                if(!play.Enabled){playback.Stop();play.Text=UiText.T("播放", "Play");}
            }
            finally {loading=prev;}
        }

        private void Draw()
        {
            if(scene==null || canvas.Width<2 || canvas.Height<2)return;
            float scale=Math.Min(1,Math.Min(900f/canvas.Width,800f/canvas.Height));
            SetPicture(canvas,scene.Render(Math.Max(2,(int)(canvas.Width*scale)),Math.Max(2,(int)(canvas.Height*scale))));
        }

        private void ImportModel()
        {
            string destination=itemTarget;
            if(destination==null)
            {
                using(var selector=new SaveFileDialog {Filter=UiText.T("MU 模型|*.bmd", "MU models|*.bmd"),FileName=Path.GetFileName(modelPath),
                    InitialDirectory=Path.Combine(clientRoot,"Data",Categories[category.SelectedIndex]),Title=UiText.T("选择客户端内的模型目标", "Select a model destination in the client"),OverwritePrompt=false})
                {if(selector.ShowDialog(this)!=DialogResult.OK)return;destination=selector.FileName;}
            }
            var changes=AssetInstall.Prepare(modelPath,destination,clientRoot);
            if(changes.Count==0){status.Text=UiText.T("模型及贴图已与目标一致。", "The destination already contains the same model and textures.");return;}
            string preview=String.Join("\r\n",changes.Select(c=>(c.Before==null?UiText.T("新增  ", "Add  "):UiText.T("替换  ", "Replace  "))+c.Path));
            if(MessageBox.Show(this,preview+"\r\n\r\n"+UiText.T("替换前的文件将保存为同目录 .bak。继续导入？", "Existing files will be backed up as .bak in the same folder. Import these assets?"), UiText.T("确认模型及贴图", "Import model and textures"),MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            AssetInstall.Write(changes);
            LoadModel(destination);
            status.Text=String.Format(UiText.T("已导入 {0} 个资源。 ", "Assets imported: {0}. "), changes.Count)+status.Text;
        }

        private void BuildImages(TabPage page)
        {
            var bar=Tools();var open=new Button {Text=UiText.T("打开图片…", "Open image…"),AutoSize=true};bar.Controls.AddRange(new Control[]{open,convert,imageInfo});
            page.Controls.Add(image);page.Controls.Add(bar);
            open.Click+=(s,e)=>TryAction(()=>{
                using(var pick=new OpenFileDialog {Filter=ImageFilter,InitialDirectory=Path.Combine(clientRoot,"Data")})
                {
                    if(pick.ShowDialog(this)!=DialogResult.OK)return;
                    var next=AssetImages.Read(pick.FileName);
                    SetPicture(image,next);imagePath=pick.FileName;convert.Enabled=true;
                    imageInfo.Text=Path.GetFileName(imagePath)+"   ·   "+next.Width+" × "+next.Height;
                }
            });
            convert.Click+=(s,e)=>TryAction(()=>{
                string ext=Path.GetExtension(imagePath).ToLowerInvariant();
                string[] formats={".ozj",".ozt",".ozb",".jpg",".tga",".bmp",".png"};
                string suggest=ext.StartsWith(".oz")?AssetImages.Plain(ext):AssetImages.Packed(ext);
                if(suggest==".png")suggest=".ozt";
                using(var save=new SaveFileDialog {Filter=String.Join("|",formats.Select(f=>f+"|*"+f)),FilterIndex=1+Array.IndexOf(formats,suggest),
                    FileName=Path.GetFileNameWithoutExtension(imagePath),AddExtension=true,InitialDirectory=Path.GetDirectoryName(imagePath)})
                {
                    if(save.ShowDialog(this)!=DialogResult.OK)return;
                    string dest=save.FileName;
                    if(Path.GetFullPath(dest).Equals(Path.GetFullPath(imagePath),StringComparison.OrdinalIgnoreCase))
                        throw new IOException(UiText.T("请选择不同的输出文件。", "Choose a different output file."));
                    byte[] bytes=AssetImages.Convert(imagePath,Path.GetExtension(dest));
                    var changes=new List<AssetInstall.Change>();AssetInstall.Add(changes,dest,bytes);AssetInstall.Write(changes);
                    imageInfo.Text=UiText.T("已保存 ", "Saved ")+dest;
                }
            });
        }
    }
}
