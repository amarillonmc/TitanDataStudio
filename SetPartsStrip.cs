using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TitanDataStudio
{
    // The scheme editor shows a compact overview. The picker always contains the full list.
    internal sealed class SetPartsStrip : UserControl
    {
        readonly Action<int?> edit;
        readonly Label title=new Label { Dock=DockStyle.Fill, AutoEllipsis=true, TextAlign=ContentAlignment.MiddleLeft };
        readonly Button choose=new Button { Text="选择部件…", Dock=DockStyle.Right, AutoSize=true };
        readonly FlowLayoutPanel pieces=new FlowLayoutPanel {
            Dock=DockStyle.Fill, AutoScroll=true, WrapContents=false, Padding=new Padding(0,2,0,0)
        };
        readonly ToolTip hints=new ToolTip();
        readonly SemaphoreSlim renderer=new SemaphoreSlim(1);
        int revision;

        internal SetPartsStrip(Action<int?> edit)
        {
            this.edit=edit;
            var header=new Panel { Dock=DockStyle.Top, Height=28 };
            header.Controls.Add(title);header.Controls.Add(choose);
            Controls.Add(pieces);Controls.Add(header);
            choose.Click+=(s,e)=>edit(null);
        }

        internal int StripHeight {get {return Math.Max(100,Font.Height*3+54);}}
        internal bool CanEdit {get {return choose.Enabled;}}

        internal void Clear()
        {
            revision++;
            hints.RemoveAll();
            while(pieces.Controls.Count>0)
            {
                var tile=(Button)pieces.Controls[0];
                var image=tile.Image;
                tile.Image=null;tile.Dispose();
                if(image!=null)image.Dispose();
            }
            title.Text="";choose.Enabled=false;
        }

        internal void ShowMessage(string message)
        {
            Clear();title.Text=message;hints.SetToolTip(title,message);
        }

        internal void ShowSet(Work work,string lang,int id)
        {
            Clear();
            var clientLinks=work.Get("ItemSetType",lang);
            var serverLinks=work.Get("ItemSetType",lang,true);
            var ids=SetMembership.MemberIds(clientLinks,serverLinks,id).OrderBy(i=>i).ToArray();
            var clientItems=work.Get("Item",lang);var serverItems=work.Get("Item",lang,true);
            title.Text=UiText.Get("套装部件  ·  ")+ids.Length+UiText.Get(" 件");choose.Enabled=true;
            var tiles=new List<Button>();
            pieces.SuspendLayout();
            try
            {
                // Leave the attribute grid usable even on small windows or very large custom sets.
                foreach(int itemId in ids.Take(8))
                {
                    Dictionary<string,string> row;
                    string name=clientItems.Rows.TryGetValue(itemId,out row)?Catalog.Title(row):"";
                    if(name=="" && serverItems.Rows.TryGetValue(itemId,out row))name=Catalog.Title(row);
                    string number=itemId/512+"/"+itemId%512;
                    var tile=new Button {
                        Tag=itemId, Text=(name==""?UiText.Get("物品"):name)+Environment.NewLine+number,
                        UseMnemonic=false, AutoEllipsis=true, TextAlign=ContentAlignment.MiddleLeft,
                        TextImageRelation=TextImageRelation.ImageBeforeText, ImageAlign=ContentAlignment.MiddleLeft,
                        Width=142, Height=46, Margin=new Padding(0,0,4,0), FlatStyle=FlatStyle.Flat
                    };
                    tile.FlatAppearance.BorderColor=SystemColors.ControlLight;
                    tile.Click+=(s,e)=>edit((int)tile.Tag);
                    hints.SetToolTip(tile,name+"  "+number);
                    pieces.Controls.Add(tile);tiles.Add(tile);
                }
                if(ids.Length>tiles.Count)
                {
                    var more=new Button {Text=UiText.Get("另 ")+(ids.Length-tiles.Count)+UiText.Get(" 件…"),AutoSize=true};
                    more.Click+=(s,e)=>edit(null);pieces.Controls.Add(more);
                }
            }
            finally {pieces.ResumeLayout();}
            LoadImages(work.Settings.Root("ClientRoot"),tiles,revision);
        }

        async void LoadImages(string root,IList<Button> tiles,int request)
        {
            // Serialize decoding across rapid record changes. Discard old thumbnails on return.
            foreach(var tile in tiles)
            {
                await renderer.WaitAsync();
                Bitmap image=null;
                try
                {
                    if(request!=revision || IsDisposed)return;
                    int id=(int)tile.Tag;
                    image=await Task.Run(()=>ItemThumbnail.Render(root,id,38));
                    if(request==revision && !tile.IsDisposed){tile.Image=image;image=null;}
                }
                catch(Exception ex)
                {
                    // A broken user-supplied model must leave the text tile usable.
                    if(request==revision && !tile.IsDisposed)hints.SetToolTip(tile,tile.Text+" · "+ex.Message);
                }
                finally {if(image!=null)image.Dispose();renderer.Release();}
            }
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && !IsDisposed){Clear();hints.Dispose();}
            base.Dispose(disposing);
        }
    }
}
