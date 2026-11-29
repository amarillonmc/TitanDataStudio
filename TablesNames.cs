using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TitanDataStudio
{
    // Translation fields of the three client-side equipment option resources.
    // Record order and the numeric equipment rules belong to the supplied data set.
    internal sealed class ResourceNames : TableDoc
    {
        readonly byte[] decoded;
        readonly int size, offset, width;
        readonly Dictionary<int,string> loaded = new Dictionary<int,string>();

        internal ResourceNames(string kind, string path, Encoding encoding)
        {
            Kind=kind; Path=path; Encoding=encoding;
            int slots;
            switch(kind)
            {
                case "SocketItem": size=104;slots=150;offset=8;width=64;break;
                case "JewelOfHarmonyOption": size=180;slots=30;offset=4;width=64;break;
                case "JewelOfHarmonySmelt": size=68;slots=8192;offset=4;width=60;break;
                default: throw new ArgumentException(kind);
            }
            Original=File.ReadAllBytes(path);
            if(Original.Length!=size*slots) throw new InvalidDataException(kind+UiText.Get(" 的记录尺寸不符。"));
            decoded=(byte[])Original.Clone();
            if(kind=="JewelOfHarmonySmelt") Bmd104.Xor(decoded,0,decoded.Length);
            else for(int p=0;p<decoded.Length;p+=size) Bmd104.Xor(decoded,p,size);
            Fields.Add(new Field("Name","显示名称",true));
            for(int i=0;i<slots;i++)
            {
                int p=i*size+offset;
                if(decoded[p]==0 || decoded[p]==255)continue;
                string name=LocalText.ReadString(encoding,decoded,p,width);
                Rows.Add(i,new Dictionary<string,string>{{"Name",name}});
                loaded.Add(i,name);
            }
        }

        public override Dictionary<string,string> NewRow(int id)
        { throw new InvalidOperationException(UiText.Get("此表可翻译已有方案的名称。")); }

        public override void ValidateRow(int id,Dictionary<string,string> row)
        {
            if(!loaded.ContainsKey(id) || string.IsNullOrEmpty(row["Name"])) throw new InvalidDataException(UiText.Get("现有方案必须保留名称。"));
            if(row["Name"]!=loaded[id]) LocalText.Bytes(Encoding,row["Name"],width-1,Kind+" #"+id);
        }

        public override byte[] Encode()
        {
            if(Rows.Count!=loaded.Count)throw new InvalidDataException(UiText.Get("无法改变翻译表的记录数。"));
            var bytes=(byte[])Original.Clone();
            foreach(var pair in Rows)
            {
                int id=pair.Key;
                ValidateRow(id,pair.Value);
                string name=pair.Value["Name"];if(name==loaded[id])continue;
                var encoded=Encoding.GetBytes(name);
                // Patch only changed text through the first terminator. Retain any padding.
                int start=id*size+offset;
                for(int i=0;i<=encoded.Length;i++)
                    bytes[start+i]=(byte)(Original[start+i]^decoded[start+i]^(i==encoded.Length?0:encoded[i]));
            }
            return bytes;
        }

        internal string SocketValue(int slot,int tier,int[] character,int maxLife,int maxMana)
        {
            if(Kind!="SocketItem" || slot<0 || slot>=50 || tier<0 || tier>=5 || !Rows.ContainsKey(slot))return null;
            int p=size*slot;
            int mode=decoded[p+72], value=BitConverter.ToInt32(decoded,p+76+4*tier);
            if(mode==1 || mode==2)return "+"+value+(mode==2?"%":"");
            if(value==0 || mode<3 || mode>5) return null;
            int stat=mode==3?character[0]:mode==4?maxLife:maxMana;
            return "+"+(stat/value);
        }
    }
}
