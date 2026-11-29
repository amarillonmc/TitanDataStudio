using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TitanDataStudio
{
    internal static class LocalText
    {
        internal static TableDoc Load(string kind,string path,Encoding encoding)
        {
            if(kind=="Slide") return new SlideTable(path,encoding);
            if(kind=="Text" || kind=="QuestWords") return new StringTable(kind,path,encoding);
            return new LocalRecordTable(kind,path,encoding);
        }
        internal static byte[] Bytes(Encoding enc,string s,int limit,string label)
        {
            if(s.IndexOf('\0')>=0) throw new InvalidDataException(label+UiText.Get(" 含有 NUL 字符。"));
            var bytes=enc.GetBytes(s);
            if(bytes.Length>limit) throw new InvalidDataException(label+UiText.Get(" 需要 ")+bytes.Length+UiText.Get(" 字节，上限为 ")+limit+UiText.T("。","."));
            return bytes;
        }
        internal static string ReadString(Encoding enc,byte[] bytes,int start,int length)
        {
            int end=Array.IndexOf(bytes,(byte)0,start,length);
            return enc.GetString(bytes,start,end<0?length:end-start);
        }
    }

    internal sealed class StringTable : TableDoc
    {
        readonly List<int> order=new List<int>();
        readonly Dictionary<int,ArraySegment<byte>> raw=new Dictionary<int,ArraySegment<byte>>();
        readonly Dictionary<int,string> texts=new Dictionary<int,string>();
        bool Global {get{return Kind=="Text";}}
        internal StringTable(string kind,string path,Encoding encoding)
        {
            Kind=kind; Path=path; Encoding=encoding; Original=File.ReadAllBytes(path);
            Fields.Add(new Field("Text","文本",true));
            using(var r=new BinaryReader(new MemoryStream(Original)))
            {
                int count=int.MaxValue;
                if(Global)
                {
                    if(r.ReadUInt16()!=0x5447) throw new InvalidDataException(UiText.Get("缺少 GT 文件头。"));
                    count=r.ReadInt32();
                    if(count<0 || count>(Original.Length-6)/8) throw new InvalidDataException(UiText.Get("无效的 GT 记录数。"));
                }
                while(r.BaseStream.Position<Original.Length && order.Count<count)
                {
                    int start=(int)r.BaseStream.Position, header=Global?8:6;
                    var h=r.ReadBytes(header); if(h.Length<header) throw new EndOfStreamException();
                    if(!Global) Bmd104.Xor(h,0,h.Length);
                    int id=BitConverter.ToInt32(h,0), len=Global?BitConverter.ToInt32(h,4):BitConverter.ToUInt16(h,4);
                    if(id<0 || len<0 || len>Original.Length-r.BaseStream.Position) throw new InvalidDataException(UiText.Get("变长文本边界无效。"));
                    var body=r.ReadBytes(len); Bmd104.Xor(body,0,len);
                    var value=LocalText.ReadString(Encoding,body,0,len);
                    order.Add(id); raw.Add(id,new ArraySegment<byte>(Original,start,header+len)); texts.Add(id,value);
                    Rows.Add(id,new Dictionary<string,string>{{"Text",value}});
                }
                if((Global && order.Count!=count) || r.BaseStream.Position!=Original.Length) throw new InvalidDataException(UiText.Get("文本数量与文件长度不一致。"));
            }
        }
        public override Dictionary<string,string> NewRow(int id)
        {
            if(id<0) throw new ArgumentOutOfRangeException("id",UiText.Get("文本编号越界。"));
            return new Dictionary<string,string>{{"Text",""}};
        }
        public override void ValidateRow(int id,Dictionary<string,string> row)
        {
            string old;
            if(!texts.TryGetValue(id,out old) || old!=row["Text"])
                LocalText.Bytes(Encoding,row["Text"],Global?int.MaxValue:65534,UiText.Get("文本 #")+id);
        }
        public override byte[] Encode()
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                if(Global) {w.Write((ushort)0x5447);w.Write(Rows.Count);}
                foreach(var id in order.Concat(Rows.Keys.Where(k=>!raw.ContainsKey(k))))
                {
                    Dictionary<string,string> row;
                    if(!Rows.TryGetValue(id,out row)) continue;
                    string str=row["Text"];
                    if(raw.ContainsKey(id) && texts[id]==str)
                    {
                        var old=raw[id]; w.Write(old.Array,old.Offset,old.Count); continue;
                    }
                    var data=LocalText.Bytes(Encoding,str,Global?int.MaxValue:65534,UiText.Get("文本 ")+id);
                    if(!Global) Array.Resize(ref data,data.Length+1);
                    var header=new byte[Global?8:6];
                    Buffer.BlockCopy(BitConverter.GetBytes(id),0,header,0,4);
                    Buffer.BlockCopy(BitConverter.GetBytes(data.Length),0,header,4,header.Length-4);
                    if(!Global) Bmd104.Xor(header,0,header.Length);
                    Bmd104.Xor(data,0,data.Length); w.Write(header); w.Write(data);
                }
                return stream.ToArray();
            }
        }
    }

    internal sealed class LocalRecordTable : TableDoc
    {
        sealed class Column
        {
            internal Field Field;
            internal int Offset, Size;
            internal bool Signed;
        }
        readonly List<Column> columns=new List<Column>();
        readonly Dictionary<int,int> slots=new Dictionary<int,int>();
        readonly Dictionary<int,Dictionary<string,string>> loaded=new Dictionary<int,Dictionary<string,string>>();
        int size,capacity,titleOffset,header;
        uint seed;
        bool Sparse {get{return Kind=="Dialog";}}
        bool Unbounded {get{return Kind=="NpcName" || Kind=="BuffEffect";}}

        internal LocalRecordTable(string kind,string path,Encoding enc)
        {
            Kind=kind; Path=path; Encoding=enc; Original=File.ReadAllBytes(path);
            switch(kind)
            {
                case "ItemTooltip":
                case "ItemLevelTooltip":
                    bool item=kind=="ItemTooltip";
                    size=item?124:102; capacity=item?8192:128; seed=0xE2F1; titleOffset=item?4:2;
                    Add("Name","标题",titleOffset,64,true);
                    int start=titleOffset+64;
                    Add("Color","标题颜色",start,1); Add("Style","标题样式",start+1,1);
                    Add("Flag","模板标志",start+2,2);
                    if(item) {Add("Flag2","附加标志",72,2);Add("LevelBase","等级模板起始 ID",74,2,false,true);}
                    for(int i=0;i<(item?12:8);i++)
                    {
                        int p=(item?76:70)+4*i;
                        Add("Line"+i,"第 "+(i+1)+" 行 · 文案 ID",p,2,false,true);
                        Add("Color"+i,"第 "+(i+1)+" 行 · 颜色",p+2,1);
                        Add("Style"+i,"第 "+(i+1)+" 行 · 样式",p+3,1);
                    }
                    break;
                case "ItemTooltipText":
                    size=260; capacity=512;seed=0xE2F1;titleOffset=2;
                    Add("Text","提示文案",2,256,true);Add("Function","取值功能码",258,2,false,true);break;
                case "MasterSkillTooltip":
                    size=616; capacity=512;seed=0x2BC1;titleOffset=6;
                    Add("Class","职业标志",4,2);Add("Name","标题",6,64,true);
                    Add("Description","说明",70,256,true);Add("Detail","所需点数说明",326,32,true);
                    for(int i=0;i<4;i++) Add("Prerequisite"+i,"前提说明 "+(i+1),358+i*64,64,true);
                    break;
                case "Dialog":
                    size=1024; capacity=200;titleOffset=0;
                    Add("Text","对白",0,300,true);
                    Add("AnswerCount","选项数",300,4,false,true);
                    for(int i=0;i<10;i++)
                    {
                        Add("Link"+i,"选项 "+(i+1)+" · 跳转",304+i*4,4,false,true);
                        Add("Result"+i,"选项 "+(i+1)+" · 返回值",344+i*4,4,false,true);
                        Add("Option"+i,"选项 "+(i+1)+" · 文本",384+i*64,64,true);
                    }
                    break;
                case "HelpData":
                    size=136;capacity=512;seed=0xC4F7;titleOffset=6;
                    Add("Group","帮助分类",4,1);Add("Type","显示类型",5,1);Add("Name","按键 / 标题",6,64,true);
                    Add("Text","说明",70,64,true);break;
                case "PentagramJewelOptionValue":
                    size=372;header=4;seed=0xE2F1;titleOffset=112;
                    if(Original.Length<8)throw new EndOfStreamException();
                    capacity=BitConverter.ToInt32(Original,0);
                    if(capacity<0 || capacity!=(Original.Length-8)/size)throw new InvalidDataException(UiText.Get("元素宝石记录数无效。"));
                    Add("Text","元素属性说明",112,256,true);break;
                case "BuffEffect":
                    size=158;header=4;seed=0xE2F1;titleOffset=5;
                    if(Original.Length<8)throw new EndOfStreamException();
                    capacity=BitConverter.ToInt32(Original,0);
                    if(capacity<0 || capacity!=(Original.Length-8)/size)throw new InvalidDataException(UiText.Get("状态效果记录数无效。"));
                    Add("Icon","图标编号",2,1);Add("FlagA","标志 A",3,1);Add("FlagB","标志 B",4,1);
                    Add("Name","名称",5,51,true);Add("FlagC","标志 C",56,1);Add("FlagD","标志 D",57,1);
                    Add("Description","说明",58,100,true);break;
                case "NpcName":
                    size=264;capacity=Original.Length/size;titleOffset=8;
                    Add("Type","类别",4,4,false,true);Add("Name","NPC 名称",8,256,true);break;
                default: throw new InvalidDataException(UiText.Get("未知语言表 ")+kind);
            }
            if(Original.Length!=header+size*capacity+(seed==0?0:4)) throw new InvalidDataException(UiText.Get("文件长度与 Mu76573 的 ")+kind+UiText.Get(" 格式不符。"));
            if(seed!=0 && Bmd104.Checksum(Original,header,size*capacity,seed)!=BitConverter.ToUInt32(Original,header+size*capacity))
                throw new InvalidDataException(kind+UiText.Get(" 校验和不符。"));
            bool ended=false;
            for(int i=0;i<capacity;i++)
            {
                var data=Record(i);
                if(!Unbounded && data[titleOffset]==0 && !(Kind=="HelpData" && BitConverter.ToInt32(data,0)!=0))
                {
                    if(!Sparse) ended=true;
                    continue;
                }
                if(ended) throw new InvalidDataException(kind+UiText.Get(" 在空记录之后仍有数据。"));
                int id=Sparse?i:ReadId(data);
                var row=columns.ToDictionary(c=>c.Field.Key,c=>Read(c,data));
                slots.Add(id,i); Rows.Add(id,row); loaded.Add(id,new Dictionary<string,string>(row));
            }
        }
        void Add(string key,string label,int offset,int width,bool text=false,bool signed=false)
        {
            var field=new Field(key,label,text);
            Fields.Add(field); columns.Add(new Column{Field=field,Offset=offset,Size=width,Signed=signed});
        }
        byte[] Record(int slot)
        {
            var data=new byte[size];Array.Copy(Original,header+slot*size,data,0,size);Bmd104.Xor(data,0,size);return data;
        }
        int ReadId(byte[] data)
        {
            if(Kind=="ItemTooltip") return BitConverter.ToUInt16(data,0)*512+BitConverter.ToUInt16(data,2);
            if(Kind=="NpcName" || Kind=="MasterSkillTooltip" || Kind=="HelpData" || Kind=="PentagramJewelOptionValue") return BitConverter.ToInt32(data,0);
            return BitConverter.ToUInt16(data,0);
        }
        string Read(Column c,byte[] data)
        {
            if(c.Field.IsText) return LocalText.ReadString(Encoding,data,c.Offset,c.Size);
            if(c.Size==1) return data[c.Offset].ToString();
            if(c.Size==4) return BitConverter.ToInt32(data,c.Offset).ToString();
            return c.Signed?BitConverter.ToInt16(data,c.Offset).ToString():BitConverter.ToUInt16(data,c.Offset).ToString();
        }
        public override Dictionary<string,string> NewRow(int id)
        {
            if(Kind=="PentagramJewelOptionValue")throw new InvalidOperationException(UiText.Get("此表可翻译已有元素属性。"));
            int max=Kind=="ItemTooltip"?8191:Sparse?capacity-1:(Kind=="NpcName"||Kind=="MasterSkillTooltip"||Kind=="HelpData")?int.MaxValue:32767;
            if(id<0 || id>max) throw new ArgumentOutOfRangeException("id",UiText.Get("模板或记录编号越界。"));
            if(!Sparse && !Unbounded && Rows.Count>=capacity && !Rows.ContainsKey(id)) throw new InvalidDataException(UiText.Get("表中已没有空位。"));
            return Fields.ToDictionary(f=>f.Key,f=>f.IsText?"":f.Key.StartsWith("Line")||f.Key=="LevelBase"||f.Key=="Function"?"-1":"0");
        }
        void Write(Column c,byte[] data,string value)
        {
            if(c.Field.IsText)
            {
                var bytes=LocalText.Bytes(Encoding,value,c.Size-1,c.Field.Label);
                Array.Clear(data,c.Offset,c.Size);Buffer.BlockCopy(bytes,0,data,c.Offset,bytes.Length);return;
            }
            int n;
            if(!int.TryParse(value,out n)) throw new InvalidDataException(c.Field.Label+UiText.Get(" 需要整数。"));
            checked
            {
                if(c.Field.Key=="AnswerCount" && (n<0 || n>10))throw new InvalidDataException(UiText.Get("对话选项数应为 0–10。"));
                if(c.Size==1) data[c.Offset]=(byte)n;
                else if(c.Size==2) Buffer.BlockCopy(c.Signed?BitConverter.GetBytes((short)n):BitConverter.GetBytes((ushort)n),0,data,c.Offset,2);
                else Buffer.BlockCopy(BitConverter.GetBytes(n),0,data,c.Offset,4);
            }
        }
        public override void ValidateRow(int id,Dictionary<string,string> row)
        {
            Dictionary<string,string> prior;
            loaded.TryGetValue(id,out prior);
            var data=new byte[size];
            foreach(var c in columns)
            {
                var value=row[c.Field.Key];
                if(prior!=null && prior[c.Field.Key]==value)continue;
                try {Write(c,data,value);}
                catch(OverflowException ex){throw new InvalidDataException(Kind+" #"+id+" · "+c.Field.Label+UiText.Get(" 的数值超出文件字段范围。"),ex);}
            }
            if(!Unbounded && Kind!="HelpData" && string.IsNullOrEmpty(row[columns.First(c=>c.Offset==titleOffset).Field.Key]))
                throw new InvalidDataException(Kind+" #"+id+UiText.Get(" 必须有标题或正文。"));
        }
        public override byte[] Encode()
        {
            if(slots.Keys.Any(id=>!Rows.ContainsKey(id))) throw new InvalidOperationException(UiText.Get("此表不支持删除已用记录。"));
            int next=Unbounded?capacity:slots.Count;
            var bytes=(byte[])Original.Clone();
            if(Unbounded) Array.Resize(ref bytes,header+Rows.Count*size+(seed==0?0:4));
            if(header>0) Buffer.BlockCopy(BitConverter.GetBytes(Rows.Count),0,bytes,0,4);
            foreach(var p in Rows)
            {
                int slot;
                bool exists=slots.TryGetValue(p.Key,out slot);
                if(!exists) slot=Sparse?p.Key:next++;
                if(slot<0 || (!Unbounded && slot>=capacity)) throw new InvalidDataException(Kind+UiText.Get(" 没有可用槽位。"));
                if(exists && columns.All(c=>loaded[p.Key][c.Field.Key]==p.Value[c.Field.Key])) continue;
                var data=exists?Record(slot):new byte[size];
                if(!exists && !Sparse)
                {
                    if(Kind=="ItemTooltip")
                    {
                        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(p.Key/512)),0,data,0,2);
                        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(p.Key%512)),0,data,2,2);
                    }
                    else Buffer.BlockCopy(BitConverter.GetBytes(p.Key),0,data,0,Kind=="NpcName"||Kind=="MasterSkillTooltip"||Kind=="HelpData"?4:2);
                }
                foreach(var c in columns)
                    if(!exists || loaded[p.Key][c.Field.Key]!=p.Value[c.Field.Key]) Write(c,data,p.Value[c.Field.Key]);
                if(!Unbounded && data[titleOffset]==0 && !(Kind=="HelpData" && BitConverter.ToInt32(data,0)!=0)) throw new InvalidDataException(Kind+" #"+p.Key+UiText.Get(" 必须有标题或正文。"));
                Bmd104.Xor(data,0,size); Buffer.BlockCopy(data,0,bytes,header+slot*size,size);
            }
            if(seed!=0) Buffer.BlockCopy(BitConverter.GetBytes(Bmd104.Checksum(bytes,header,bytes.Length-header-4,seed)),0,bytes,bytes.Length-4,4);
            return bytes;
        }
    }
}


namespace TitanDataStudio
{
    internal sealed class SlideTable : TableDoc
    {
        const int GroupWidth=8200, TextWidth=256;
        readonly byte[] decoded;
        internal SlideTable(string path,Encoding enc)
        {
            Kind="Slide";Path=path;Encoding=enc;Original=File.ReadAllBytes(path);
            if(Original.Length!=41008)throw new InvalidDataException(UiText.Get("滚动提示表长度不符。"));
            decoded=(byte[])Original.Clone();Bmd104.Xor(decoded,0,decoded.Length);
            Fields.Add(new Field("Level","等级界限"));
            for(int i=0;i<32;i++) Fields.Add(new Field("Message"+i,"提示 "+(i+1),true));
            for(int g=0;g<5;g++)
            {
                int at=8+g*GroupWidth,count=BitConverter.ToInt32(decoded,at+4);
                if(count<0 || count>32)throw new InvalidDataException(UiText.Get("滚动提示条数无效。"));
                var row=new Dictionary<string,string>{{"Level",BitConverter.ToInt32(decoded,at).ToString()}};
                for(int i=0;i<32;i++)row.Add("Message"+i,i<count?LocalText.ReadString(enc,decoded,at+8+i*TextWidth,TextWidth):"");
                Rows.Add(g,row);
            }
        }
        public override Dictionary<string,string> NewRow(int id)
        {
            throw new InvalidDataException(UiText.Get("此 MAIN 固定使用 5 个分组。可在现有分组追加提示。"));
        }
        public override byte[] Encode()
        {
            var data=(byte[])decoded.Clone();
            foreach(var p in Rows)
            {
                int at=8+p.Key*GroupWidth,oldCount=BitConverter.ToInt32(decoded,at+4),newCount=oldCount;
                Buffer.BlockCopy(BitConverter.GetBytes(int.Parse(p.Value["Level"])),0,data,at,4);
                for(int i=0;i<32;i++)
                {
                    int pos=at+8+i*TextWidth;var text=p.Value["Message"+i];
                    if(text!=(i<oldCount?LocalText.ReadString(Encoding,decoded,pos,TextWidth):""))
                    {
                        var value=LocalText.Bytes(Encoding,text,TextWidth-1,UiText.Get("提示 ")+(i+1));
                        Array.Clear(data,pos,TextWidth);Buffer.BlockCopy(value,0,data,pos,value.Length);
                        if(i>=newCount && value.Length>0)newCount=i+1;
                    }
                }
                // Ignore unused legacy slots containing uninitialized bytes.
                if(Enumerable.Range(0,32).Any(i=>p.Value["Message"+i]!=(i<oldCount?LocalText.ReadString(Encoding,decoded,at+8+i*TextWidth,TextWidth):"")))
                {
                    while(newCount>0 && p.Value["Message"+(newCount-1)]=="")newCount--;
                    for(int i=oldCount;i<newCount;i++)if(p.Value["Message"+i]=="")Array.Clear(data,at+8+i*TextWidth,TextWidth);
                    Buffer.BlockCopy(BitConverter.GetBytes(newCount),0,data,at+4,4);
                }
            }
            Bmd104.Xor(data,0,data.Length);return data;
        }
    }
}
