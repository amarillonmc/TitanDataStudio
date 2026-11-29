using System;
using System.Collections.Generic;

namespace TitanDataStudio
{
    internal enum BmdNumber { Unsigned, MinusOne, Text }

    internal sealed class BmdColumn
    {
        internal readonly string Key, Label;
        internal readonly int Offset, Length;
        internal readonly BmdNumber Type;
        internal BmdColumn(string key, string label, int offset, int length, BmdNumber type)
        {
            Key = key; Label = label; Offset = offset; Length = length; Type = type;
        }
    }

    // Mu76573 / MAIN 1.04D. Offsets are relative to the decoded record.
    // The original record supplies all padding and uninterpreted bytes.
    internal sealed class MainLayout
    {
        internal readonly int Size, Capacity;
        internal readonly uint Seed;
        internal readonly List<BmdColumn> Columns = new List<BmdColumn>();
        internal static readonly string[] Classes = { "DW", "DK", "ELF", "MG", "DL", "SUM", "RF" };

        MainLayout(int size, int capacity, uint seed)
        { Size = size; Capacity = capacity; Seed = seed; }

        void Add(string key, string label, int offset, int bytes = 1, BmdNumber type = BmdNumber.Unsigned)
        { Columns.Add(new BmdColumn(key, label, offset, bytes, type)); }

        void Name(int offset, int length)
        { Add("Name", "名称", offset, length, BmdNumber.Text); }

        void ClassColumns(int offset, string prefix = "", string label = "", BmdNumber type = BmdNumber.Unsigned)
        {
            for (int i = 0; i < Classes.Length; i++)
                Add(prefix + Classes[i], label + "职业 " + Classes[i], offset + i, 1, type);
        }

        internal static MainLayout For(string kind)
        {
            switch (kind)
            {
                case "Item": return Item();
                case "ItemSetType": return SetTypes();
                case "ItemSetOption": return SetOptions();
                case "MoveReq": return Moves();
                case "Skill": return Skills();
                case "Quest": return Quests();
                default: throw new ArgumentException(UiText.Get("未知主表 ") + kind);
            }
        }

        static MainLayout Item()
        {
            var s = new MainLayout(84, 8192, 0xE2F1);
            s.Name(0, 30);
            s.Add("TwoHand", "双手武器", 30);
            s.Add("Level", "物品等级", 32, 2);
            s.Add("Slot", "装备位置", 34, 1, BmdNumber.MinusOne);
            s.Add("Skill", "附带技能", 36, 2);
            s.Add("Width", "背包宽", 38); s.Add("Height", "背包高", 39);
            s.Add("DamageMin", "最小攻击", 40); s.Add("DamageMax", "最大攻击", 41);
            s.Add("DefenseRate", "防御成功率", 42); s.Add("Defense", "防御", 43);
            s.Add("MagicDefense", "魔法防御", 44); s.Add("AttackSpeed", "攻击速度", 45);
            s.Add("WalkSpeed", "移动速度", 46); s.Add("Durability", "耐久", 47);
            s.Add("MagicDurability", "魔法耐久", 48); s.Add("MagicPower", "魔力", 49);
            s.Add("ReqStrength", "需求力量", 50, 2); s.Add("ReqDexterity", "需求敏捷", 52, 2);
            s.Add("ReqEnergy", "需求智力", 54, 2); s.Add("ReqVitality", "需求体力", 56, 2);
            s.Add("ReqCommand", "需求统率", 58, 2); s.Add("ReqLevel", "需求等级", 60, 2);
            s.Add("Value", "定价系数", 62); s.Add("Money", "金币价格", 64, 4);
            s.Add("Type", "物品类型", 68); s.ClassColumns(69);
            string[] elements = { "冰", "毒", "雷", "火", "地", "风", "水" };
            for (int i = 0; i < elements.Length; i++)
                s.Add("Resist" + i, elements[i] + "抗性", 76 + i);
            return s;
        }

        static MainLayout SetTypes()
        {
            var s = new MainLayout(4, 8192, 0xE5F1);
            s.Add("SetA", "套装 A", 0); s.Add("SetB", "套装 B", 1);
            s.Add("MixA", "合成等级 A", 2); s.Add("MixB", "合成等级 B", 3);
            return s;
        }

        static MainLayout SetOptions()
        {
            var s = new MainLayout(110, 64, 0xA2F1);
            s.Name(0, 64);
            for (int i = 0; i < 12; i++)
            {
                string label = (2 + i / 2) + " 件属性 " + (1 + i % 2);
                s.Add("Option" + i, label, 64 + i, 1, BmdNumber.MinusOne);
                s.Add("Value" + i, label + " 数值", 76 + i, 1, BmdNumber.MinusOne);
            }
            for (int i = 0; i < 2; i++)
            {
                s.Add("Extra" + i, "扩展属性 " + (i + 1), 88 + i, 1, BmdNumber.MinusOne);
                s.Add("ExtraValue" + i, "扩展数值 " + (i + 1), 90 + i, 1, BmdNumber.MinusOne);
            }
            s.Add("SetCount", "套装件数", 92);
            for (int i = 0; i < 5; i++)
            {
                s.Add("Full" + i, "全套属性 " + (i + 1), 93 + i, 1, BmdNumber.MinusOne);
                s.Add("FullValue" + i, "全套数值 " + (i + 1), 98 + i, 1, BmdNumber.MinusOne);
            }
            s.ClassColumns(103, "", "", BmdNumber.MinusOne);
            return s;
        }

        static MainLayout Moves()
        {
            var s = new MainLayout(84, 512, 0);
            s.Name(4, 32);
            s.Add("Command", "传送匹配名", 36, 32, BmdNumber.Text);
            s.Add("ReqLevel", "最低等级", 68, 4); s.Add("MaxLevel", "最高等级", 72, 4);
            s.Add("Money", "传送费用", 76, 4); s.Add("Gate", "入口编号", 80, 4);
            return s;
        }

        static MainLayout Skills()
        {
            var s = new MainLayout(88, 650, 0x5A18);
            s.Name(0, 32); s.Add("ReqLevel", "需求等级", 32, 2);
            s.Add("Damage", "技能伤害", 34, 2); s.Add("Mana", "消耗魔法", 36, 2);
            s.Add("BP", "消耗 AG", 38, 2); s.Add("Distance", "距离", 40, 4);
            s.Add("Delay", "间隔", 44, 4); s.Add("ReqEnergy", "需求智力", 48, 4);
            s.Add("ReqCommand", "需求统率", 52, 2); s.Add("Resist", "元素属性", 54, 1, BmdNumber.MinusOne);
            s.Add("UseType", "使用类型", 55, 1, BmdNumber.MinusOne); s.Add("Brand", "关联技能", 56, 4);
            s.Add("Count", "计数", 60);
            for (int i = 0; i < 3; i++) s.Add("Status" + i, "需求状态 " + (i + 1), 61 + i);
            s.ClassColumns(64);
            for (int i = 71; i < 88; i++) s.Add("Byte" + i, "客户端字段 +" + i, i);
            return s;
        }

        static MainLayout Quests()
        {
            var s = new MainLayout(744, 200, 0);
            s.Name(6, 32); s.Add("Npc", "发起 NPC", 4, 2);
            s.Add("ObjectiveCount", "目标数", 0, 2); s.Add("ConditionCount", "条件数", 2, 2);
            for (int i = 0; i < 16; i++)
            {
                string p = "O" + i + ".", l = "目标 " + (i + 1) + " · ";
                int o = 38 + i * 24;
                s.Add(p + "Active", l + "启用", o); s.Add(p + "QuestType", l + "类型", o + 1);
                s.Add(p + "NeedType", l + "物品组 / 怪物编号", o + 2, 2);
                s.Add(p + "NeedSubType", l + "物品组内号", o + 4); s.Add(p + "ItemLevel", l + "物品等级", o + 5);
                s.Add(p + "NeedNumber", l + "数量", o + 6);
                s.Add(p + "LinkConditionIndex", l + "关联条件", o + 7, 1, BmdNumber.MinusOne);
                s.ClassColumns(o + 8, p, l);
                s.Add(p + "ContextBeforeReg", l + "接取前对话", o + 16, 2);
                s.Add(p + "ContextAfterReg", l + "接取后对话", o + 18, 2);
                s.Add(p + "ContextCompleteQuest", l + "完成对话", o + 20, 2);
                s.Add(p + "ContextQuestClear", l + "结算对话", o + 22, 2);
            }
            for (int i = 0; i < 16; i++)
            {
                string p = "C" + i + ".", l = "条件 " + (i + 1) + " · ";
                int o = 424 + i * 20;
                s.Add(p + "Active", l + "启用", o);
                s.Add(p + "Index", l + "编号", o + 1, 1, BmdNumber.MinusOne);
                s.Add(p + "NeedQuestIndex", l + "前置任务", o + 2, 2, BmdNumber.MinusOne);
                s.Add(p + "MinLevel", l + "最低等级", o + 4, 2);
                s.Add(p + "MaxLevel", l + "最高等级", o + 6, 2);
                s.Add(p + "ReqStr", l + "需求力量", o + 8, 4);
                s.Add(p + "NeedZen", l + "需求金币", o + 12, 4);
                s.Add(p + "StartContext", l + "起始对话", o + 16, 4);
            }
            return s;
        }
    }
}
