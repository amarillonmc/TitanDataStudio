using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal sealed class SetPartsForm : Form
    {
        readonly string[] Groups =
        {
            UiText.Get("剑"), UiText.Get("斧"), UiText.Get("锤 / 权杖"), UiText.Get("矛"), UiText.Get("弓 / 弩"), UiText.Get("杖"), UiText.Get("盾"), UiText.Get("头盔"),
            UiText.Get("铠甲"), UiText.Get("护腿"), UiText.Get("护手"), UiText.Get("靴"), UiText.Get("翅膀 / 宝石"), UiText.Get("饰品 / 宠物"), UiText.Get("消耗品"), UiText.Get("卷轴")
        };

        readonly Font headingFont = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
        readonly SetMembership draft;
        readonly string clientRoot;
        readonly TableDoc clientSchemes, serverSchemes;
        readonly int? clientTemplate, serverTemplate;
        readonly TextBox clientName = new TextBox { Name = "clientSetName" };
        readonly TextBox serverName = new TextBox { Name = "serverSetName" };
        readonly TextBox search = new TextBox { Name = "itemSearch" };
        readonly ComboBox group = new ComboBox { Name = "itemGroup", DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ThumbnailList candidates = ItemsList("candidateList");
        readonly ThumbnailList members = ItemsList("memberList");
        readonly SetPartThumbnails thumbnails;
        readonly Label candidateCaption = Heading(), memberCaption = Heading(), previewCaption = Heading();
        readonly Label slots = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        readonly Label selectionInfo = new Label { AutoSize = true, Margin = new Padding(0, 3, 0, 2) };
        readonly Label modelInfo = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, Margin = new Padding(0, 3, 0, 0) };
        readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        readonly PictureBox picture = new PictureBox { Name = "partPreview", SizeMode = PictureBoxSizeMode.Zoom,
            Dock = DockStyle.Fill, BackColor = Color.FromArgb(27, 32, 41), Margin = new Padding(0, 0, 12, 0) };
        readonly Button add = Command("addPart", UiText.Get("加入套装 →"));
        readonly Button remove = Command("removePart", UiText.Get("移除部件"));
        readonly Button undo = Command("resetPart", UiText.Get("撤销此件更改"));
        readonly Button apply = Command("applyParts", UiText.Get("应用"));
        readonly Button cancel = Command("cancelParts", UiText.Get("取消"));
        readonly Timer previewTimer = new Timer { Interval = 100 };
        SetPart focusPart;
        bool refreshing;
        int? drawnId;

        internal static bool Edit(IWin32Window owner, Work work, string lang, int setId, int? focusItem = null)
        {
            using (var dialog = new SetPartsForm(work, lang, setId, false, null, null, focusItem))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        internal static bool Create(IWin32Window owner, Work work, string lang, int setId,
            int? clientTemplate, int? serverTemplate)
        {
            using (var dialog = new SetPartsForm(work, lang, setId, true, clientTemplate, serverTemplate, null))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        SetPartsForm(Work work, string lang, int setId, bool creating, int? clientTemplate, int? serverTemplate, int? focusItem)
        {
            draft = new SetMembership(work, lang, setId, creating);
            this.clientTemplate = clientTemplate;
            this.serverTemplate = serverTemplate;
            clientRoot = work.Settings.Root("ClientRoot");
            clientSchemes = work.Get("ItemSetOption", lang);
            serverSchemes = work.Get("ItemSetOption", lang, true);
            Font = SystemFonts.MessageBoxFont;
            candidateCaption.Font = memberCaption.Font = previewCaption.Font = headingFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = (creating ? UiText.Get("新增套装") : UiText.Get("编辑套装")) + " #" + setId + UiText.Get(" · 选择部件");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(870, 545);
            ClientSize = new Size(1040, 655);
            MinimizeBox = false;

            clientName.Text = creating ? InitialName(clientSchemes, clientTemplate, setId) : draft.ClientName;
            serverName.Text = creating ? InitialName(serverSchemes, serverTemplate, setId) : draft.ServerName;
            group.Items.Add(UiText.Get("所有类别"));
            for (int i = 0; i < Groups.Length; i++) group.Items.Add(i + " · " + Groups[i]);
            group.SelectedIndex = 0;
            BuildLayout(lang);
            thumbnails = new SetPartThumbnails(clientRoot, members, candidates);

            search.TextChanged += (s, e) => ReloadLists(null);
            group.SelectedIndexChanged += (s, e) => ReloadLists(null);
            candidates.SelectedIndexChanged += (s, e) => FromList(candidates);
            members.SelectedIndexChanged += (s, e) => FromList(members);
            candidates.Enter += (s, e) => FromList(candidates);
            members.Enter += (s, e) => FromList(members);
            candidates.MouseDoubleClick += (s, e) => { if (candidates.GetItemAt(e.X, e.Y) != null) Change(true); };
            members.MouseDoubleClick += (s, e) => { if (members.GetItemAt(e.X, e.Y) != null) Change(false); };
            candidates.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter) { Change(true); e.SuppressKeyPress = true; }
            };
            members.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Delete) { Change(false); e.SuppressKeyPress = true; }
            };
            add.Click += (s, e) => Change(true);
            remove.Click += (s, e) => Change(false);
            undo.Click += (s, e) => {
                if (focusPart == null || !focusPart.Changed) return;
                int id = focusPart.Id;
                draft.Reset(id);
                ReloadLists(id);
            };
            apply.Click += (s, e) => {
                try
                {
                    draft.Apply(clientName.Text, serverName.Text, clientTemplate, serverTemplate);
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, UiText.Get("套装方案"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            previewTimer.Tick += (s, e) => { previewTimer.Stop(); DrawPart(); };
            Load += (s, e) => {
                var existing = draft.Parts.FirstOrDefault(p => p.Selected);
                ReloadLists(focusItem ?? (existing == null ? (int?)null : existing.Id), true);
            };
            if (focusItem.HasValue) Shown += (s, e) => {
                if (members.SelectedItems.Count > 0)
                {
                    members.SelectedItems[0].Focused = true;
                    members.Focus();
                }
            };
        }

        static string InitialName(TableDoc schemes, int? template, int id)
        {
            if (template.HasValue && schemes.Rows.ContainsKey(template.Value))
                return schemes.Rows[template.Value]["Name"];
            return "#" + id;
        }

        static ThumbnailList ItemsList(string name)
        {
            var list = new ThumbnailList { Name = name, Dock = DockStyle.Fill, View = View.Details,
                MultiSelect = false, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = Padding.Empty };
            list.Columns.Add(UiText.Get("编号"), 99);
            list.Columns.Add(UiText.Get("物品"), 135);
            list.Columns.Add(UiText.Get("客户端 A/B"), 90);
            list.Columns.Add(UiText.Get("服务端 A/B"), 90);
            list.SizeChanged += (s, e) => {
                list.Columns[1].Width = Math.Max(75, list.ClientSize.Width - list.Columns[0].Width -
                    list.Columns[2].Width - list.Columns[3].Width - SystemInformation.VerticalScrollBarWidth - 5);
            };
            return list;
        }

        static Button Command(string name, string text)
        {
            return new Button { Name = name, Text = text, AutoSize = true, MinimumSize = new Size(75, 26),
                Padding = new Padding(4, 0, 4, 0), Margin = new Padding(0, 2, 6, 1) };
        }

        static Label Heading()
        {
            return new Label { AutoSize = true,
                Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 4, 3) };
        }

        static Label LabelFor(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 0, 6, 0) };
        }

        static TableLayoutPanel Column()
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        }

        void BuildLayout(string lang)
        {
            var outer = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12),
                RowCount = 4, ColumnCount = 1 };
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 142));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            Controls.Add(outer);

            var names = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1,
                Margin = new Padding(0, 0, 0, 6) };
            names.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            names.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            names.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            names.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            names.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var set = Heading(); set.Font = headingFont; set.Text = UiText.Get("套装 #") + draft.SetId; set.Margin = new Padding(0, 0, 18, 0);
            names.Controls.Add(set, 0, 0); names.Controls.Add(LabelFor(UiText.Get("客户端名称 · ") + lang), 1, 0);
            clientName.Anchor = serverName.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            names.Controls.Add(clientName, 2, 0);
            names.Controls.Add(LabelFor(UiText.Get("服务端名称")), 3, 0); names.Controls.Add(serverName, 4, 0);
            outer.Controls.Add(names, 0, 0);

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
            outer.Controls.Add(columns, 0, 1);

            var left = Column(); left.Padding = new Padding(0, 0, 7, 0);
            var right = Column(); right.Padding = new Padding(7, 0, 0, 0);
            foreach (var pane in new[] { left, right })
            {
                pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 61));
                pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            }
            columns.Controls.Add(left, 0, 0); columns.Controls.Add(right, 1, 0);

            var filter = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 3, Margin = Padding.Empty };
            filter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            filter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
            filter.RowStyles.Add(new RowStyle(SizeType.Percent, 45)); filter.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            filter.Controls.Add(candidateCaption, 0, 0); filter.SetColumnSpan(candidateCaption, 3);
            filter.Controls.Add(LabelFor(UiText.Get("名称 / 编号")), 0, 1);
            search.Dock = group.Dock = DockStyle.Fill;
            search.Margin = new Padding(0, 2, 6, 4); group.Margin = new Padding(0, 2, 0, 4);
            filter.Controls.Add(search, 1, 1); filter.Controls.Add(group, 2, 1);
            left.Controls.Add(filter, 0, 0); left.Controls.Add(candidates, 0, 1);
            left.Controls.Add(add, 0, 2); add.Anchor = AnchorStyles.Right;
            right.Controls.Add(memberCaption, 0, 0); right.Controls.Add(members, 0, 1);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            actions.Controls.Add(remove); actions.Controls.Add(undo); right.Controls.Add(actions, 0, 2);

            var preview = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = SystemColors.Window, Padding = new Padding(8), Margin = new Padding(0, 2, 0, 6) };
            preview.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 162));
            preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            preview.Controls.Add(picture, 0, 0);
            var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
            for (int i = 0; i < 3; i++) detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            detail.Controls.Add(previewCaption, 0, 0); detail.Controls.Add(slots, 0, 1);
            detail.Controls.Add(selectionInfo, 0, 2); detail.Controls.Add(modelInfo, 0, 3);
            preview.Controls.Add(detail, 1, 0); outer.Controls.Add(preview, 0, 2);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(status, 0, 0); footer.Controls.Add(apply, 1, 0); footer.Controls.Add(cancel, 2, 0);
            outer.Controls.Add(footer, 0, 3);
        }

        static string ItemName(SetPart part)
        {
            return !string.IsNullOrWhiteSpace(part.ClientName) ? part.ClientName :
                !string.IsNullOrWhiteSpace(part.ServerName) ? part.ServerName : UiText.Get("未命名");
        }

        static string Number(int id) { return id / 512 + "/" + id % 512; }
        static string SlotNumber(int number) { return number == 0 ? "—" : "#" + number; }
        static string SlotPair(int a, int b) { return SlotNumber(a) + " / " + SlotNumber(b); }
        static string Scheme(TableDoc doc, int id)
        {
            Dictionary<string,string> row;
            return id == 0 || !doc.Rows.TryGetValue(id, out row) ? SlotNumber(id) : "#" + id + " " + row["Name"];
        }

        string DisplaySlots(SetPart part, int a, int b)
        {
            if (!part.Changed) return SlotPair(a, b);
            if (!part.Selected)
            {
                if (a == draft.SetId) a = 0;
                if (b == draft.SetId) b = 0;
            }
            else if (part.PlannedSlot == "A") a = draft.SetId;
            else if (part.PlannedSlot == "B") b = draft.SetId;
            return SlotPair(a, b);
        }

        ListViewItem ItemRow(SetPart p)
        {
            var row = new ListViewItem(new[] { Number(p.Id), ItemName(p),
                DisplaySlots(p, p.ClientA, p.ClientB), DisplaySlots(p, p.ServerA, p.ServerB) }) { Tag = p };
            if (p.Changed) row.ForeColor = Color.FromArgb(27, 99, 158);
            row.ToolTipText = p.ClientName == p.ServerName ? ItemName(p) : p.ClientName + " / " + p.ServerName;
            return row;
        }

        bool Matches(SetPart part, string term, int? exactId)
        {
            if (group.SelectedIndex > 0 && part.Id / 512 != group.SelectedIndex - 1) return false;
            if (exactId.HasValue) return part.Id == exactId.Value;
            return term.Length == 0 || Number(part.Id).StartsWith(term, StringComparison.OrdinalIgnoreCase) ||
                (part.ClientName ?? "").IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (part.ServerName ?? "").IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static int? SearchId(string term)
        {
            int id, g, n;
            if (int.TryParse(term, out id) && id >= 0) return id;
            string[] parts = term.Split('/');
            if (parts.Length == 2 && int.TryParse(parts[0], out g) && int.TryParse(parts[1], out n) &&
                g >= 0 && g < 16 && n >= 0 && n < 512) return g * 512 + n;
            return null;
        }

        void ReloadLists(int? prefer, bool preferMember = false)
        {
            refreshing = true;
            var oldId = prefer ?? (focusPart == null ? (int?)null : focusPart.Id);
            ListViewItem candidateMatch = null, memberMatch = null;
            string term = search.Text.Trim();
            int? exact = SearchId(term);
            candidates.BeginUpdate(); members.BeginUpdate();
            try
            {
                candidates.Items.Clear(); members.Items.Clear();
                var catalogRows = new List<ListViewItem>();
                var memberRows = new List<ListViewItem>();
                foreach (var p in draft.Parts)
                {
                    if (Matches(p, term, exact))
                    {
                        var row = ItemRow(p); catalogRows.Add(row);
                        if (p.Id == oldId) candidateMatch = row;
                    }
                    if (p.Selected)
                    {
                        var row = ItemRow(p); memberRows.Add(row);
                        if (p.Id == oldId) memberMatch = row;
                    }
                }
                candidates.Items.AddRange(catalogRows.ToArray()); members.Items.AddRange(memberRows.ToArray());
                candidateCaption.Text = UiText.Get("物品目录   ") + catalogRows.Count;
                memberCaption.Text = UiText.Get("套装部件   ") + memberRows.Count;
            }
            finally { candidates.EndUpdate(); members.EndUpdate(); refreshing = false; }

            var picked = (preferMember ? memberMatch : null) ?? candidateMatch ?? (term.Length == 0 && group.SelectedIndex == 0 ? memberMatch : null);
            if (picked == null && candidates.Items.Count > 0) picked = candidates.Items[0];
            if (picked == null && term.Length == 0 && members.Items.Count > 0) picked = members.Items[0];
            if (picked != null) { picked.Selected = true; picked.EnsureVisible(); }
            FocusPart(picked == null ? null : (SetPart)picked.Tag);
            thumbnails.Schedule();
        }

        void FromList(ListView view)
        {
            if (refreshing || view.SelectedItems.Count == 0) return;
            var other = view == candidates ? members : candidates;
            refreshing = true;
            try { foreach (ListViewItem row in other.SelectedItems.Cast<ListViewItem>().ToArray()) row.Selected = false; }
            finally { refreshing = false; }
            FocusPart((SetPart)view.SelectedItems[0].Tag);
        }

        bool CanAdd(SetPart p)
        {
            return string.IsNullOrEmpty(p.AddProblem) && (!p.Selected ||
                (!p.Changed && (!p.ClientMember || !p.ServerMember)));
        }

        void FocusPart(SetPart p)
        {
            focusPart = p;
            add.Enabled = p != null && CanAdd(p); remove.Enabled = p != null && p.Selected;
            undo.Enabled = p != null && p.Changed;
            add.Text = p != null && p.Selected && add.Enabled ? UiText.Get("补齐双端归属 →") : UiText.Get("加入套装 →");
            int changed = draft.Parts.Count(part => part.Changed);
            status.Text = changed == 0 ? "" : UiText.Get("已调整 ") + changed + UiText.Get(" 件");
            if (p == null)
            {
                previewCaption.Text = UiText.Get("选择物品以预览"); slots.Text = ""; selectionInfo.Text = "";
            }
            else
            {
                string alias = !string.IsNullOrEmpty(p.ServerName) && ItemName(p) != p.ServerName ? "  /  " + p.ServerName : "";
                previewCaption.Text = ItemName(p) + alias + "    " + Number(p.Id);
                slots.Text = UiText.Get("当前客户端  A ") + Scheme(clientSchemes,p.ClientA) + "    B " + Scheme(clientSchemes,p.ClientB) +
                     UiText.Get("       当前服务端  A ") + Scheme(serverSchemes,p.ServerA) + "    B " + Scheme(serverSchemes,p.ServerB);
                if (p.Changed)
                    selectionInfo.Text = !p.Selected ? UiText.Get("应用后移除此套装归属") :
                        p.OriginalSelected ? UiText.Get("应用后补齐槽 ") + p.PlannedSlot : UiText.Get("应用后加入槽 ") + p.PlannedSlot;
                else if (!string.IsNullOrEmpty(p.AddProblem)) selectionInfo.Text = p.AddProblem;
                else if (p.Selected && CanAdd(p)) selectionInfo.Text = UiText.Get("仅一端属于此套装，可补齐槽 ") + p.PlannedSlot;
                else if (p.ClientMember && p.ServerMember &&
                    ((p.ClientA == draft.SetId) != (p.ServerA == draft.SetId) ||
                     (p.ClientB == draft.SetId) != (p.ServerB == draft.SetId)))
                    selectionInfo.Text = UiText.Get("双端套装槽不一致");
                else if (p.Selected) selectionInfo.Text = UiText.Get("已属于此套装");
                else selectionInfo.Text = UiText.Get("可加入槽 ") + p.PlannedSlot;
            }
            if (p != null && drawnId == p.Id) return;
            previewTimer.Stop(); drawnId = null; ClearPicture(); modelInfo.Text = "";
            if (p != null) { modelInfo.Text = UiText.Get("加载模型…"); previewTimer.Start(); }
        }

        void Change(bool selected)
        {
            if (focusPart == null || (selected ? !CanAdd(focusPart) : !focusPart.Selected)) return;
            int id = focusPart.Id;
            try { draft.SetSelected(id, selected); ReloadLists(id, selected); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, UiText.Get("套装部件"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        void DrawPart()
        {
            if (focusPart == null) return;
            drawnId = focusPart.Id;
            try
            {
                bool verified;
                string path = AssetTools.ItemModelPath(clientRoot, focusPart.Id, out verified);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    modelInfo.Text = string.IsNullOrEmpty(path) ? UiText.Get("此物品尚未定位到模型文件。") : UiText.Get("缺少模型 ") + Path.GetFileName(path);
                    return;
                }
                var scene = new AssetScene(path, clientRoot);
                picture.Image = scene.Render(240, 180);
                modelInfo.Text = (verified ? UiText.Get("模型  ") : UiText.Get("推测模型  ")) + Path.GetFileName(path);
                if (scene.Missing.Count > 0) modelInfo.Text += UiText.Get("    缺少贴图  ") + string.Join(UiText.T("、", ", "), scene.Missing);
            }
            catch (Exception ex) { modelInfo.Text = UiText.Get("模型预览失败  ") + ex.Message; }
        }

        void ClearPicture()
        {
            var old = picture.Image; picture.Image = null;
            if (old != null) old.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                thumbnails?.Dispose();
                previewTimer.Dispose(); ClearPicture();
                headingFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
