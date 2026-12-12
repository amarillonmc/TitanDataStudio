using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static TitanDataStudio.UiText;

namespace TitanDataStudio
{
    // Edits are applied to a detached copy. Closing a dialog is always a cancel.
    internal sealed class MapDialog : Form
    {
        readonly List<Action> apply=new List<Action>();
        int row=16;
        internal MapDialog(string title)
        {
            Text=title;Font=new Font("Microsoft YaHei UI",9);AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
        }
        void Add(string label,Control c)
        {
            Controls.Add(new Label{Text=label,Left=15,Top=row,Width=149,Height=27,TextAlign=ContentAlignment.MiddleLeft});
            c.SetBounds(166,row+1,258,26);Controls.Add(c);row+=34;
        }
        internal void Hint(string text)
        {
            Controls.Add(new Label{Text=text,Left=16,Top=row,Width=404,Height=43,ForeColor=Color.FromArgb(65,91,117)});
            row+=46;
        }
        internal void Number(string label,int value,int low,int high,Action<int> set)
        {
            var n=new NumericUpDown{Minimum=low,Maximum=high,Value=Math.Max(low,Math.Min(high,value))};
            Add(label,n);apply.Add(()=>set((int)n.Value));
        }
        void Real(string label,float value,Action<float> set)
        {
            var n=new NumericUpDown{Minimum=-100000000,Maximum=100000000,Increment=.1m,DecimalPlaces=4,
                Value=(decimal)Math.Min(100000000,Math.Max(-100000000,value))};
            Add(label,n);apply.Add(()=>{if(n.Value!=(decimal)Math.Min(100000000,Math.Max(-100000000,value)))set((float)n.Value);});
        }
        internal TextBox Field(string label,string value,Action<string> set)
        {
            var t=new TextBox{Text=value};Add(label,t);apply.Add(()=>set(t.Text.Trim()));return t;
        }
        internal void Choice(string label,string[] items,Action<int> set)
        {
            var combo=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            combo.Items.AddRange(items);combo.SelectedIndex=0;
            Add(label,combo);apply.Add(()=>set(combo.SelectedIndex));
        }
        internal bool Confirm(IWin32Window owner)
        {
            var ok=new Button{Text=T("确定","OK"),Left=240,Top=row+5,Width=87,Height=30,DialogResult=DialogResult.OK};
            var cancel=new Button{Text=T("取消","Cancel"),Left=336,Top=row+5,Width=87,Height=30,DialogResult=DialogResult.Cancel};
            Controls.AddRange(new Control[]{ok,cancel});AcceptButton=ok;CancelButton=cancel;
            ClientSize=new Size(440,row+52);
            if(ShowDialog(owner)!=DialogResult.OK)return false;
            foreach(var action in apply)action();
            return true;
        }

        void Destination(Settings cfg,MapDocument map,MapGate gate)
        {
            var targets=MapDeployment.Destinations(cfg,map);
            var combo=new ComboBox { Name="gateDestination",DropDownStyle=ComboBoxStyle.DropDown,
                DropDownWidth=385,MaxDropDownItems=14,IntegralHeight=false,DropDownHeight=295 };
            foreach(var pair in targets)combo.Items.Add(pair.Value);
            string current;
            combo.Text=targets.TryGetValue(gate.Target,out current)?current:gate.Target.ToString();
            Add(T("目标门","Target gate"),combo);
            int chosen=0;
            FormClosing+=(sender,e)=>{
                if(DialogResult!=DialogResult.OK)return;
                string text=combo.Text.Trim();
                if(!int.TryParse(text.TrimStart('#'),out chosen))
                    chosen=targets.FirstOrDefault(p=>p.Value==text).Key;
                if(chosen>=1 && chosen<=511 && (cfg==null || targets.ContainsKey(chosen)))return;
                e.Cancel=true;
                MessageBox.Show(this,T("请选择有效落点，或输入列表中的门号。","Select a destination or enter one of the listed gate numbers."),
                    Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
                combo.Focus();combo.SelectAll();
            };
            apply.Add(()=>gate.Target=chosen);
        }

        internal static bool Properties(IWin32Window owner,MapDocument map,object item,Settings cfg=null)
        {
            var obj=item as MapObject;var spawn=item as MapSpawn;var gate=item as MapGate;
            using(var f=new MapDialog(obj!=null?T("场景物件","Scene object"):spawn!=null?
                (spawn.Kind==0?"NPC":T("刷怪区域","Monster area")):gate!=null?
                T("门 #","Gate #")+gate.Id:T("地图设置","World settings")+"  ·  "+map.Id))
            {
                if(obj!=null)
                {
                    f.Hint(T("位置采用 MU 场景单位，每格 100。旋转按角度输入。","Position uses MU units (100 per cell). Rotation is in degrees."));
                    f.Number(T("模型槽位","Model slot"),obj.Type,0,159,v=>obj.Type=v);
                    f.Real("X",obj.X,v=>obj.X=v); f.Real("Y",obj.Y,v=>obj.Y=v); f.Real("Z",obj.Z,v=>obj.Z=v);
                    f.Real("RX",obj.RX,v=>obj.RX=v); f.Real("RY",obj.RY,v=>obj.RY=v); f.Real("RZ",obj.RZ,v=>obj.RZ=v);
                    f.Real(T("缩放","Scale"),obj.Scale,v=>obj.Scale=v);
                }
                else if(spawn!=null)
                {
                    bool npc=spawn.Kind==0;
                    f.Number(T("角色编号","NPC / monster ID"),spawn.Type,0,1023,v=>spawn.Type=v);
                    f.Number(T("活动范围","Radius"),spawn.Radius,0,255,v=>spawn.Radius=v);
                    f.Number("X",spawn.X,0,npc?255:254,v=>spawn.X=v);f.Number("Y",spawn.Y,0,npc?255:254,v=>spawn.Y=v);
                    if(!npc)
                    {
                        f.Number("X₂",spawn.X2,0,254,v=>spawn.X2=v);f.Number("Y₂",spawn.Y2,0,254,v=>spawn.Y2=v);
                        f.Number(T("数量","Count"),spawn.Count,1,13500,v=>spawn.Count=v);
                        f.Hint(T("矩形包含终点格，导出时自动转换为服务端上界。","Both ends are inclusive. Export converts to server bounds."));
                    }
                    f.Number(T("方向","Direction"),spawn.Direction,-1,7,v=>spawn.Direction=v);
                }
                else if(gate!=null)
                {
                    f.Hint(gate.Id==map.EntryGate?T("重生门与 M 菜单共用落点。","Respawn and the move menu share this destination."):
                        gate.Kind==1?T("选择本图或跨图落点，也可直接输入门号。坐标为可通行的示例落点。","Pick a local or remote destination or type its gate ID. Coordinates show one valid arrival cell."):
                        T("落点门可被多个传送入口引用。","Multiple portals can use this arrival gate."));
                    f.Number("X",gate.X,0,255,v=>gate.X=v);f.Number("Y",gate.Y,0,255,v=>gate.Y=v);
                    f.Number("X₂",gate.X2,0,255,v=>gate.X2=v);f.Number("Y₂",gate.Y2,0,255,v=>gate.Y2=v);
                    if(gate.Kind==1)f.Destination(cfg,map,gate);
                    f.Number(T("方向","Direction"),gate.Direction,0,7,v=>gate.Direction=v);
                    f.Number(T("等级","Level"),gate.Level,0,400,v=>gate.Level=v);
                }
                else
                {
                    f.Hint(T("重生门 #","Respawn gate #")+map.EntryGate+"     M #"+map.MoveId+
                        T("     地图文件 World","     World folder World")+(map.Id+1));
                    f.Field(T("中文名","Chinese name"),map.NameChn,v=>map.NameChn=v);
                    f.Field(T("英文名","English name"),map.NameEng,v=>map.NameEng=v);
                    f.Number(T("最低等级","Minimum level"),map.Level,1,400,v=>map.Level=v);
                    f.Number(T("移动费用","Move cost"),map.Cost,0,int.MaxValue,v=>map.Cost=v);
                    var box=f.Field(T("背景音乐","Music"),map.Music,v=>{
                        map.Music=v;
                        if(!string.Equals(Path.GetFileName(map.MusicFile),v,StringComparison.OrdinalIgnoreCase))map.MusicFile=null;
                    });
                    box.Width-=43;
                    var browse=new Button{Text="…",Width=38,Height=26,Left=386,Top=box.Top-1};
                    browse.Click+=(s,e)=>{
                        using(var d=new OpenFileDialog{Filter="Music|*.mp3;*.ogg"})
                            if(d.ShowDialog(f)==DialogResult.OK){map.MusicFile=d.FileName;box.Text=Path.GetFileName(d.FileName);}
                    };
                    f.Controls.Add(browse);
                    f.Hint(T("可填现有音乐文件名或选择本地音频随工程保存。留空静音。","Name an installed track or browse to include a local track. Leave empty for silence."));
                }
                if(!f.Confirm(owner))return false;
                if((gate!=null && (gate.X>gate.X2 || gate.Y>gate.Y2)) ||
                   (spawn!=null && spawn.Kind==1 && (spawn.X>spawn.X2 || spawn.Y>spawn.Y2)))
                    throw new InvalidDataException(T("终点不能小于起点。","The end must not precede the start."));
                if(obj!=null && (!File.Exists(map.ObjectFile("Object"+(obj.Type+1).ToString("00")+".bmd")) || obj.Scale==0))
                    throw new InvalidDataException(T("模型不存在或缩放为 0。","Missing model or zero scale."));
                return true;
            }
        }
    }
}
