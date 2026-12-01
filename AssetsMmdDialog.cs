using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal sealed class MmdExportDialog : Form
    {
        private readonly string source, clientRoot, suggestedName;
        private readonly ComboBox purpose = new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
        private readonly TextBox nameBox = new TextBox {Dock=DockStyle.Fill,MaxLength=22};
        private readonly TextBox output = new TextBox {Dock=DockStyle.Fill};
        private readonly Label sizeLabel = LabelFor("");
        private readonly Label hint = new Label {Dock=DockStyle.Fill,AutoSize=true};
        private readonly NumericUpDown size = new NumericUpDown {DecimalPlaces=2,Minimum=0.01M,Maximum=10000,Width=125};
        private static readonly MmdPurpose[] Purposes = {MmdPurpose.Npc,MmdPurpose.Equipment,MmdPurpose.Item};
        internal string[] Models { get; private set; }

        private static Label LabelFor(string text)
        {
            return new Label {Text=text,AutoSize=true,Anchor=AnchorStyles.Left};
        }

        internal MmdExportDialog(string path, string root, MmdPurpose initialPurpose)
        {
            source = path;
            clientRoot = root;
            string stem = Path.GetFileNameWithoutExtension(path);
            suggestedName = new string(stem.Where(c => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' ||
                c >= '0' && c <= '9' || c == '_' || c == '-').Take(22).ToArray());
            if (suggestedName.Length == 0) suggestedName = "Model";
            Text = UiText.T("转换 MMD 模型","Convert MMD model");
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(620,300);
            AutoScaleMode = AutoScaleMode.Dpi;
            var panel = new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=7,Padding=new Padding(12)};
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i=0; i<5; ++i) panel.RowStyles.Add(new RowStyle(SizeType.Absolute,35));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(panel);
            var file = new TextBox {Text=path,ReadOnly=true,Dock=DockStyle.Fill};
            panel.Controls.Add(LabelFor(UiText.T("源模型","Source model")),0,0);
            panel.Controls.Add(file,1,0); panel.SetColumnSpan(file,2);
            purpose.Items.AddRange(new[] {UiText.T("NPC / 怪物","NPC / monster"),
                UiText.T("角色装备（五件）","Player equipment (five parts)"),UiText.T("单件物品","Single item")});
            panel.Controls.Add(LabelFor(UiText.T("用途","Purpose")),0,1);
            panel.Controls.Add(purpose,1,1); panel.SetColumnSpan(purpose,2);
            panel.Controls.Add(LabelFor(UiText.T("模型基名","Model basename")),0,2);
            panel.Controls.Add(nameBox,1,2); panel.SetColumnSpan(nameBox,2);
            panel.Controls.Add(sizeLabel,0,3); panel.Controls.Add(size,1,3);
            output.Text = Path.Combine(Path.GetDirectoryName(path),stem + "_MU");
            panel.Controls.Add(LabelFor(UiText.T("输出目录","Output folder")),0,4);
            panel.Controls.Add(output,1,4);
            var browse = new Button {Text=UiText.T("浏览…","Browse…"),AutoSize=true};
            panel.Controls.Add(browse,2,4);
            browse.Click += (s,e) => {
                using (var folder = new FolderBrowserDialog {SelectedPath=Directory.Exists(output.Text) ? output.Text : Path.GetDirectoryName(path)})
                    if (folder.ShowDialog(this) == DialogResult.OK) output.Text = folder.SelectedPath;
            };
            panel.Controls.Add(hint,1,5); panel.SetColumnSpan(hint,2);
            var buttons = new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
            var cancel = new Button {Text=UiText.T("取消","Cancel"),AutoSize=true,DialogResult=DialogResult.Cancel};
            var convert = new Button {Text=UiText.T("转换并预览","Convert and preview"),AutoSize=true};
            buttons.Controls.Add(cancel); buttons.Controls.Add(convert);
            panel.Controls.Add(buttons,0,6); panel.SetColumnSpan(buttons,3);
            AcceptButton = convert; CancelButton = cancel;
            purpose.SelectedIndexChanged += (s,e) => UpdatePurpose();
            purpose.SelectedIndex = Array.IndexOf(Purposes,initialPurpose);
            convert.Click += (s,e) => Export();
        }

        private void UpdatePurpose()
        {
            MmdPurpose mode = Purposes[purpose.SelectedIndex];
            bool equipment = mode == MmdPurpose.Equipment;
            bool item = mode == MmdPurpose.Item;
            if (nameBox.Text.Length == 0 || nameBox.Text == suggestedName || nameBox.Text == "Male100")
                nameBox.Text = equipment ? "Male100" : suggestedName;
            sizeLabel.Text = item ? UiText.T("最长边（MU 单位）","Longest side (MU units)") : UiText.T("身高（MU 单位）","Height (MU units)");
            size.Value = (decimal)MmdExport.DefaultHeight(mode);
            if (equipment) hint.Text = UiText.T("按当前客户端的玩家骨架导出头盔、铠甲、护腿、手套、靴子。基名 Male100 对应 HelmMale100 等五个文件。",
                "Fit five parts to this client's player skeleton. The basename Male100 produces HelmMale100, ArmorMale100 and the other three parts.");
            else if (item) hint.Text = UiText.T("导出居中的静态 BMD 和贴图。可在物品模型窗口把资源导入对应槽位。",
                "Export a centered static BMD and textures. The item model window can import them into an item slot.");
            else hint.Text = UiText.T("导出落地站立的角色 BMD 和贴图。用于新 NPC 或怪物时，还需在客户端登记模型编号。",
                "Export a standing character BMD and textures. A new NPC or monster also needs a registered client model slot.");
        }

        private void Export()
        {
            try
            {
                UseWaitCursor = true;
                var plan = MmdExport.Prepare(source,output.Text,nameBox.Text.Trim(),Purposes[purpose.SelectedIndex],(float)size.Value,clientRoot);
                var existing = plan.Changes.Where(c => c.Before != null).Select(c => c.Path).ToArray();
                if (existing.Length != 0 && MessageBox.Show(this,
                    UiText.T("以下文件将被替换，原件保留为 .bak。\r\n\r\n","These files will be replaced. Originals will be saved as .bak.\r\n\r\n") +
                    String.Join("\r\n",existing),Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.OK)
                    return;
                plan.Write();
                Models = plan.Models;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            finally { UseWaitCursor = false; }
        }
    }
}
