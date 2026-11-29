using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TitanDataStudio
{
    internal sealed class TipLine
    {
        internal readonly string Text;
        internal readonly int ColorIndex;
        internal readonly bool Bold;
        internal TipLine(string text, int color, bool bold)
        { Text = text; ColorIndex = color; Bold = bold; }
    }

    internal sealed class TipState
    {
        internal int Level, Durability = -1, Quantity = 1, Fenrir, MaxLife=100, MaxMana=100;
        // Level, strength, agility, stamina, energy, command including equipment bonuses.
        internal int[] Character = { 1, 20, 20, 20, 20, 0 };
        internal bool Luck;
    }

    internal sealed class TipResult
    {
        internal readonly List<TipLine> Lines = new List<TipLine>();
        internal readonly List<string> Notes = new List<string>();
        internal string Templates;
    }

    internal sealed class TooltipSimulation
    {
        readonly Work work;
        readonly string lang;
        readonly int id;
        readonly TipState state;
        readonly Dictionary<string,string> item;
        readonly TipResult result = new TipResult();

        TooltipSimulation(Work work, string lang, int id, TipState state)
        {
            this.work = work; this.lang = lang; this.id = id; this.state = state;
            work.Get("Item", lang).Rows.TryGetValue(id, out item);
        }

        internal static TipResult Build(Work work, string lang, int id, TipState state)
        { return new TooltipSimulation(work, lang, id, state).Build(); }

        internal static int N(Dictionary<string,string> row, string key)
        {
            string v;
            if (row == null || !row.TryGetValue(key, out v)) return 0;
            int n;
            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                throw new FormatException(key + UiText.Get(" 需要整数。"));
            return n;
        }

        TipResult Build()
        {
            Dictionary<string,string> template;
            if (!work.Get("ItemTooltip", lang).Rows.TryGetValue(id, out template))
            { result.Notes.Add(UiText.Get("缺少普通提示模板，背包悬浮入口在此返回。")); return result; }
            if (item == null) { result.Notes.Add(UiText.Get("缺少基础物品属性。")); return result; }
            int levelBase = N(template,"LevelBase");
            bool variant = levelBase >= 0;
            result.Templates = UiText.Get("物品 #") + id;
            if (variant)
            {
                int variantId = levelBase + (id == 13*512+37 ? state.Fenrir : state.Level);
                result.Templates += UiText.Get("  ·  等级模板 #") + variantId;
                if (!work.Get("ItemLevelTooltip", lang).Rows.TryGetValue(variantId, out template))
                { result.Notes.Add(UiText.Get("缺少等级模板 #") + variantId + UiText.Get("，MAIN 在绘制前返回。")); return result; }
            }
            string title = template["Name"];
            int color = N(template,"Color");
            if (!variant && state.Level > 0 && id < 12*512)
            { title += " +" + state.Level; if (state.Level >= 7) color = 3; }
            result.Lines.Add(new TipLine(title, color, N(template,"Style") != 0));
            var dict = work.Get("ItemTooltipText", lang);
            for (int i = 0; i < (variant ? 8 : 12); i++)
            {
                int textId = N(template,"Line"+i);
                if (textId < 0) break;
                Dictionary<string,string> entry;
                if (!dict.Rows.TryGetValue(textId, out entry))
                { result.Notes.Add(UiText.Get("缺少文案 #") + textId); break; }
                int fn = N(entry,"Function");
                int lineColor = N(template,"Color"+i);
                bool skip;
                string rendered = Resolve(fn, entry["Text"], ref lineColor, out skip);
                if (skip) continue;
                if (rendered == null)
                {
                    string reason=fn==224?UiText.Get("需要游戏内保存的位置与坐标"):
                        id==0x1a04 || id==0x1a05?UiText.Get("需要宠物实例等级"):UiText.Get("此组合缺少可解析的实例值或格式参数");
                    result.Notes.Add(UiText.Get("文案 #") + textId + UiText.Get(" · 功能 ") + fn + " · " + reason+" · "+entry["Text"]); continue;
                }
                foreach (var part in rendered.Replace("\r", "").Replace('#','\n').Split('\n'))
                    if (part.Length > 0) result.Lines.Add(new TipLine(part, lineColor, N(template,"Style"+i)!=0));
            }
            if (state.Luck && id < 12*512)
            {
                foreach (int textId in new[]{87,94})
                {
                    string text = Global(textId);
                    if (text != null) result.Lines.Add(new TipLine(text.Replace("%%","%"), 1, false));
                }
            }
            return result;
        }

        string Global(int textId)
        {
            Dictionary<string,string> row;
            return work.Get("Text",lang).Rows.TryGetValue(textId,out row) ? row["Text"] : null;
        }

        // Format only the conversion specifiers used by these resources. User-authored
        // templates can contain percent signs without becoming executable format strings.
        internal static string Format(string text, params object[] values)
        {
            var s = new StringBuilder(); int arg = 0;
            for (int i=0; i<text.Length; i++)
            {
                char c=text[i];
                if (c!='%' || i+1==text.Length) { s.Append(c); continue; }
                char format=text[++i];
                if (format=='%') {s.Append('%');continue;}
                if ((format=='d'||format=='i'||format=='u') && arg<values.Length && values[arg] is int)
                {s.Append(((int)values[arg++]).ToString(CultureInfo.InvariantCulture));continue;}
                if(format=='s' && arg<values.Length && values[arg] is string)
                {s.Append((string)values[arg++]);continue;}
                return null;
            }
            return s.ToString();
        }

        int MaxDurability()
        {
            if (id==0x1a04 || id==0x1a05) return 255;
            int n=N(item,id/512==5?"MagicDurability":"Durability");
            if (id<0x1a33) for (int i=0;i<state.Level;i++)
                n+=i<4?1:i<9?2:i-6;
            return Math.Min(255,n);
        }

        int Requirement(int stat)
        {
            string[] keys={"ReqLevel","ReqStrength","ReqDexterity","ReqVitality","ReqEnergy","ReqCommand"};
            int raw=N(item,keys[stat]), l=state.Level;
            if(raw==0) return 0;
            if(stat==0)
            {
                if(id<0x1800 || id==0x1a25 || (id>=0x1807 && id<=0x1828) ||
                    (id>=0x182b && id<0x1a00 && id!=0x1831)) return raw;
                return raw+l*((id>=0x1803 && id<=0x1806)||id==0x182a ?5:4);
            }
            int itemLevel=N(item,"Level"), scaledLevel=itemLevel+3*l, factor=3;
            if(stat==4)
            {
                if((id>=0xa15 && id<=0xa1d)||id==0xa28) scaledLevel=itemLevel+l;
                else {factor=4; if(id/512==15 && N(item,"ReqLevel")>0) scaledLevel=N(item,"ReqLevel");}
            }
            return (int)(20L + (long)raw * scaledLevel * factor/100);
        }

        int Upgrade {get {int high=Math.Max(0,state.Level-9);return 3*state.Level + high*(high+1)/2;}}
        int Increased(string key) {int v=N(item,key); return v==0?0:v+Upgrade;}

        string EffectDuration(int seconds)
        {
            // MAIN 004C4670 keeps lower-order, zero-valued units when a larger unit is present.
            uint time=unchecked((uint)seconds);
            uint[] counts={time/86400, time%86400/3600, time%3600/60, time%60};
            int first=counts[0]>0?0:counts[1]>0?1:counts[2]>0?2:3;
            if(first==3)return Global(2308);
            var parts=new List<string>();
            for(int i=first;i<4;i++) {string unit=Global(2298+i);if(unit==null)return null; parts.Add(counts[i]+" "+unit);}
            return string.Join(" ",parts);
        }

        string Resolve(int fn,string text,ref int color,out bool skip)
        {
            skip=false;
            int l=state.Level;
            if(fn>=5 && fn<=10 || fn>=201 && fn<=206)
            {
                int stat=fn>=201?fn-201:fn-5;
                if((id==0x1a04 && stat==0)||(id==0x1a05 && stat==5)) return null; // pet level comes from a live pet instance
                int req=Requirement(stat),missing=req-state.Character[stat];
                if(fn>=201 && missing<=0) {skip=true;return null;}
                if(missing>0)color=2;
                return Format(text,fn>=201?missing:req);
            }
            switch(fn)
            {
                case -1: return Format(text);
                case 0: return Format(text,Math.Min(Increased("DamageMin"),Increased("DamageMax")),Increased("DamageMax"));
                case 1: return Format(text,state.Quantity);
                case 2:
                    if(id/512>11 && l>0)return null;
                    return Format(text,id/512==6?N(item,"Defense")+l:Increased("Defense"));
                case 3: return Format(text,Increased("MagicDefense"));
                case 4: return Format(text,state.Durability<0?MaxDurability():state.Durability,MaxDurability());
                case 11:
                    int magic=N(item,"MagicPower");
                    bool scepter=id>=0x408 && id<=0x40f || id==0x411 || id==0x412 || id==0x415;
                    return Format(text,magic==0?0:(byte)(((byte)(magic+Upgrade))/2+(scepter?0:l*2)));
                case 12:
                    if((id>>4)==15) return Format(text,Increased("DamageMin"),Increased("DamageMax"));
                    int skillId=id-0x1dff;
                    if(skillId>=17 && skillId<=19)skillId+=21;
                    Dictionary<string,string> skill;
                    if(!work.Get("Skill",lang).Rows.TryGetValue((byte)skillId,out skill))return null;
                    int damage=N(skill,"Damage");return Format(text,damage,damage+damage/2);
                case 13:
                    skip=id!=0x1a25 && l<5;
                    return skip?null:Format(text);
                case 14: return Format(text,l+1);
                case 15: return Format(text,Increased("DefenseRate") & 255);
                case 101: return Format(text,N(item,"AttackSpeed"));
                case 102: return Format(text,N(item,"WalkSpeed"));
                case 207: return Format(text,l+32);
                case 208: return Format(text,2*l+39);
                case 209: return Format(text,2*l+20);
                case 210: return Format(text,2*l+12);
                case 211: return Format(text,2*l+25);
                case 212: return Format(text,2*l+24);
                case 213: return Format(text,2*l+10);
                case 214: return Format(text,l+10);
                case 215:
                    // Jewel bundle -> unpacked item from MAIN's localized item-name lookup.
                    int[] loose={0x1c0d,0x1c0e,0x1c10,0x1c16,0x1c1f,0x1c29,0x1c2a,0x180f,0x1c2b,0x1c2c};
                    int bundle=id==6174?0:id==6175?1:id>=6280&&id<=6287?id-6278:-1;
                    Dictionary<string,string> jewel;
                    if(bundle<0 || !work.Get("Item",lang).Rows.TryGetValue(loose[bundle],out jewel))return null;
                    return Format(text,(int)(sbyte)(10*(l+1)),jewel["Name"]);
                case 216: case 217:
                    int element=id>=0x183c&&id<=0x1841?id-0x183c:(id-0x1864)%6;
                    if(element<0 || element>5)return null;
                    int[] seedOffsets={0,10,16,21,29,34};
                    int slot=seedOffsets[element]+l;
                    var sockets=(ResourceNames)work.Get("SocketItem",lang);
                    Dictionary<string,string> seed;
                    if(!sockets.Rows.TryGetValue(slot,out seed))return null;
                    string option=fn==216?seed["Name"]:sockets.SocketValue(slot,(id-0x1864)/6,state.Character,state.MaxLife,state.MaxMana);
                    return option==null?null:Format(text,option);
                case 218: return Format(text,state.Character[0]);
                case 219: case 220: case 221:
                    Dictionary<string,string> effect;
                    if(!work.Get("ItemAddOption",lang).Rows.TryGetValue(id,out effect))return null;
                    return fn==221?Format(text,EffectDuration(N(effect,"Time"))):Format(text,N(effect,fn==219?"Value1":"Value2"));
                case 222: skip=state.Quantity!=254; return skip?null:Format(text);
                case 223: return Format(text,5-state.Quantity);
                case 225: return Format(text,state.Character[0]/2,state.Character[0]/2);
                case 226: return Format(text,state.Character[0]/12,state.Character[0]/25);
                default: return null;
            }
        }
    }

    internal static class TooltipPreview
    {
        internal static void Open(IWin32Window owner, Work work, string lang, int itemId)
        { using(var form=new ItemTipWindow(work,lang,itemId)) form.ShowDialog(owner); }
    }

    internal sealed class ItemTipWindow : Form
    {
        readonly Work work;
        readonly string lang;
        readonly int id;
        readonly RichTextBox display = new RichTextBox();
        readonly TextBox detail = new TextBox();
        readonly TableLayoutPanel inputs = new TableLayoutPanel();
        readonly Dictionary<string,NumericUpDown> values = new Dictionary<string,NumericUpDown>();
        readonly CheckBox luck = new CheckBox {Text=UiText.Get("幸运属性"), AutoSize=true};
        readonly Font normalFont, boldFont;
        static readonly Color[] Palette = {
            Color.White, Color.FromArgb(128,178,255), Color.FromArgb(255,51,26), Color.FromArgb(255,204,26),
            Color.FromArgb(26,255,128), Color.White, Color.FromArgb(255,26,255),Color.White,Color.White,Color.White,
            Color.FromArgb(102,102,102),Color.FromArgb(204,128,204),Color.FromArgb(178,102,255),Color.FromArgb(229,107,10)
        };

        internal ItemTipWindow(Work work,string lang,int id)
        {
            this.work=work; this.lang=lang; this.id=id;
            Text=UiText.Get("物品 Tooltip · ")+Catalog.IdText("Item",id)+" · "+lang;
            Size=new Size(850,620); MinimumSize=new Size(680,500); StartPosition=FormStartPosition.CenterParent;
            AutoScaleMode=AutoScaleMode.Dpi;
            var global=work.Get("Text",lang);
            Dictionary<string,string> fontRow;
            string family=global.Rows.TryGetValue(0,out fontRow)?fontRow["Text"]:"Microsoft YaHei UI";
            normalFont=new Font(family,11); boldFont=new Font(normalFont,FontStyle.Bold);
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill, ColumnCount=2, RowCount=2, Padding=new Padding(10)};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,202)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,66)); grid.RowStyles.Add(new RowStyle(SizeType.Percent,34));
            Controls.Add(grid);
            inputs.Dock=DockStyle.Top;inputs.ColumnCount=2;inputs.AutoSize=true;
            inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,56));inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,44));
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};scroll.Controls.Add(inputs);
            grid.Controls.Add(scroll,0,0);grid.SetRowSpan(scroll,2);
            Number(UiText.Get("物品等级"),0,0,15); Number(UiText.Get("数量 / 使用次数"),1,0,255);
            Number(UiText.Get("耐久（-1 满值）"),-1,-1,255);
            string[] labels={UiText.Get("角色等级"),UiText.Get("力量"),UiText.Get("敏捷"),UiText.Get("体力"),UiText.Get("智力"),UiText.Get("统率")};
            var defaults=new TipState(); for(int i=0;i<labels.Length;i++) Number(labels[i],defaults.Character[i],0,65535);
            if(id>=0x1864 && id<0x1882){Number(UiText.Get("生命上限"),100,0,65535);Number(UiText.Get("魔法上限"),100,0,65535);}
            if(id==0x1a25) Number(UiText.Get("芬里尔变体"),0,0,3);
            if(id<12*512) {inputs.Controls.Add(luck,0,inputs.RowCount++);inputs.SetColumnSpan(luck,2);}
            display.Dock=DockStyle.Fill; display.ReadOnly=true;display.BorderStyle=BorderStyle.None;
            display.DetectUrls=false;display.BackColor=Color.FromArgb(16,18,23); display.ForeColor=Color.White;
            display.Font=normalFont;grid.Controls.Add(display,1,0);
            detail.Dock=DockStyle.Fill;detail.Multiline=true;detail.ReadOnly=true;detail.ScrollBars=ScrollBars.Vertical;
            grid.Controls.Add(detail,1,1);
            foreach(var control in values.Values) control.ValueChanged+=(s,e)=>Draw();
            luck.CheckedChanged+=(s,e)=>Draw();
            Draw();
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);if(disposing){normalFont.Dispose();boldFont.Dispose();}
        }
        void Number(string label,int value,int min,int max)
        {
            int r=inputs.RowCount++;
            inputs.Controls.Add(new Label{Text=label,AutoSize=true,Anchor=AnchorStyles.Left},0,r);
            var n=new NumericUpDown{Minimum=min,Maximum=max,Value=value,Dock=DockStyle.Fill};
            inputs.Controls.Add(n,1,r);values.Add(label,n);
        }
        int V(string key) { return (int)values[key].Value; }
        void Draw()
        {
            display.Clear(); detail.Clear();
            try
            {
                var state=new TipState{Level=V(UiText.Get("物品等级")),Quantity=V(UiText.Get("数量 / 使用次数")),Durability=V(UiText.Get("耐久（-1 满值）")),
                    Character=new[]{V(UiText.Get("角色等级")),V(UiText.Get("力量")),V(UiText.Get("敏捷")),V(UiText.Get("体力")),V(UiText.Get("智力")),V(UiText.Get("统率"))},Luck=luck.Checked,
                    Fenrir=id==0x1a25?V(UiText.Get("芬里尔变体")):0,
                    MaxLife=values.ContainsKey(UiText.Get("生命上限"))?V(UiText.Get("生命上限")):100,
                    MaxMana=values.ContainsKey(UiText.Get("魔法上限"))?V(UiText.Get("魔法上限")):100};
                var result=TooltipSimulation.Build(work,lang,id,state);
                display.AppendText("\n");
                foreach(var line in result.Lines)
                {
                    display.SelectionAlignment=HorizontalAlignment.Center;display.SelectionFont=line.Bold?boldFont:normalFont;
                    int c=line.ColorIndex;
                    display.SelectionColor=c>=0&&c<Palette.Length?Palette[c]:Color.White;
                    display.SelectionBackColor=c==5?Color.FromArgb(160,0,0):c==7?Color.FromArgb(0,0,160):
                        c==8?Color.FromArgb(160,102,0):c==9?Color.FromArgb(60,60,200):display.BackColor;
                    display.AppendText(line.Text+"\n");
                }
                display.SelectionStart=0;display.ScrollToCaret();
                var notes=new List<string>{result.Templates??""};
                if(result.Notes.Count!=0){notes.Add(UiText.Get("未渲染的条目"));notes.AddRange(result.Notes);}
                AppendSets(notes);
                detail.Lines=notes.ToArray();
            }
            catch(Exception ex){detail.Text=ex.Message;}
        }

        void AppendSets(List<string> notes)
        {
            Dictionary<string,string> assignment;
            if(!work.Get("ItemSetType",lang).Rows.TryGetValue(id,out assignment))return;
            var global=work.Get("Text",lang);var sets=work.Get("ItemSetOption",lang);
            foreach(var key in new[]{"SetA","SetB"})
            {
                int number=TooltipSimulation.N(assignment,key);
                if(number<=0)continue;
                Dictionary<string,string> set;
                if(!sets.Rows.TryGetValue(number,out set)){notes.Add(UiText.Get("缺少套装方案 #")+number);continue;}
                notes.Add(UiText.Get("套装 ")+key.Substring(3)+" · "+set["Name"]+"  #"+number);
                for(int i=0;i<12;i++) SetLine(notes,global,set,"Option"+i,"Value"+i,(2+i/2)+UiText.Get(" 件"));
                for(int i=0;i<2;i++) SetLine(notes,global,set,"Extra"+i,"ExtraValue"+i,UiText.Get("扩展"));
                for(int i=0;i<5;i++) SetLine(notes,global,set,"Full"+i,"FullValue"+i,UiText.Get("全套"));
            }
        }
        static void SetLine(List<string> notes,TableDoc global,Dictionary<string,string> set,string option,string value,string prefix)
        {
            int op=TooltipSimulation.N(set,option),n=TooltipSimulation.N(set,value);
            if(op<0)return;
            // The first seven stat texts are consecutive in the 1.04D global text table.
            int textId=op<=6?950+op:op>=8&&op<=21?949+op:op==22?984:op==23?983:
                op>=29&&op<=35?976+op-29:-1;
            Dictionary<string,string> row;
            string content=textId>=0 && global.Rows.TryGetValue(textId,out row)?TooltipSimulation.Format(row["Text"],n):null;
            notes.Add(prefix+"  "+(content??(UiText.Get("属性 ")+op+"  ·  "+n)));
        }
    }
}
