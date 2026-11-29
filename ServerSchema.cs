using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    // Token order is the order consumed by OpenItemScript, CMagicDamage, CQuestInfo,
    // CSetItemOption and CMoveCommand in this project's Season 6 GameServer.
    internal static class ServerSchema
    {
        internal const string Classes = "DW DK ELF MG DL SUM RF";
        internal const string QuestHeader = "StartType Npc Name";
        internal const string Objective = "QuestType NeedType NeedSubType ItemLevel NeedNumber MobMinLevel MobMaxLevel DropRate RewardType RewardSubType RewardCount LinkConditionIndex ContextBeforeReg ContextAfterReg ContextCompleteQuest ContextQuestClear " + Classes;
        internal const string Condition = "Index NeedQuestIndex MinLevel MaxLevel ReqStr NeedZen StartContext";

        internal static string[] Columns(string kind, int group)
        {
            switch (kind)
            {
                case "Skill":
                    return ("Name ReqLevel Damage Mana BP Distance Delay ReqEnergy ReqCommand Resist AttackType UseType Brand Count Status0 Status1 Status2 " + Classes).Split(' ');
                case "MoveReq": return "Name Command Money ReqLevel Gate".Split(' ');
                case "ItemAddOption": return "Option1 Value1 Option2 Value2 Time".Split(' ');
                case "ItemSetType": return "SetA SetB MixA MixB".Split(' ');
                case "ItemSetOption":
                    var set = new List<string> { "Name" };
                    Pairs(set, "Option", "Value", 12);
                    Pairs(set, "Extra", "ExtraValue", 2);
                    Pairs(set, "Full", "FullValue", 5);
                    set.AddRange(Classes.Split(' '));
                    return set.ToArray();
                case "Item": return ItemColumns(group);
                case "Quest": return QuestHeader.Split(' ');
                default: throw new ArgumentException(UiText.Get("服务端没有对应的表：") + kind);
            }
        }

        private static void Pairs(List<string> keys, string option, string value, int count)
        {
            for (int i = 0; i < count; i++)
            {
                keys.Add(option + i);
                keys.Add(value + i);
            }
        }

        private static string[] ItemColumns(int group)
        {
            string keys = "Slot Skill Width Height Serial OptionFlag Drop Name ";
            if (group <= 5)
                keys += "Level DamageMin DamageMax AttackSpeed Durability MagicDurability MagicPower ReqLevel ReqStrength ReqDexterity ReqEnergy ReqVitality ReqCommand Type";
            else if (group <= 11)
            {
                string special = group == 6 ? "DefenseRate" : group == 10 ? "AttackSpeed" : group == 11 ? "WalkSpeed" : "MagicDefense";
                keys += "Level Defense " + special + " Durability ReqLevel ReqStrength ReqDexterity ReqEnergy ReqVitality ReqCommand Type";
            }
            else if (group == 12)
                keys += "Level Defense Durability ReqLevel ReqEnergy ReqStrength ReqDexterity ReqCommand Money";
            else if (group == 13)
                keys += "Level Durability Resist0 Resist1 Resist2 Resist3 Resist4 Resist5 Resist6 Type";
            else if (group == 14)
                keys += "Value Level";
            else
                keys += "Level ReqLevel ReqEnergy Money";
            return (keys + (group == 14 ? "" : " " + Classes)).Split(' ');
        }

        internal static void ValidateId(string kind, int id)
        {
            int max = kind == "Quest" ? 6 : kind == "ItemSetOption" ? 79 :
                kind == "Skill" ? 65535 : kind == "MoveReq" ? int.MaxValue : 8191;
            if (id < 0 || id > max)
                throw new InvalidDataException(kind + UiText.Get(" 的服务端 ID 应在 0–") + max + UiText.Get(" 之间，当前为 ") + id);
            if (kind == "Item" && id % 512 == 511 && ((id / 512 >= 7 && id / 512 <= 11) || id / 512 == 15))
                throw new InvalidDataException(UiText.Get("GameServer 为该物品组保留了编号 511。"));
        }

        internal static bool Text(string key) { return key == "Name" || key == "Command"; }

        internal static string Label(string key)
        {
            int dot = key.IndexOf('.');
            if (dot >= 0)
            {
                int child = int.Parse(key.Substring(1, dot - 1), System.Globalization.CultureInfo.InvariantCulture);
                return (key[0] == 'O' ? "目标 " : "条件 ") + (child + 1) + " · " + Label(key.Substring(dot + 1));
            }
            switch (key)
            {
                case "Serial": return "生成序列号";
                case "OptionFlag": return "物品选项标志";
                case "Drop": return "怪物掉落标志";
                case "AttackType": return "攻击类型";
                case "StartType": return "任务启动类型";
                case "MobMinLevel": return "目标最低等级";
                case "MobMaxLevel": return "目标最高等级";
                case "DropRate": return "掉落概率";
                case "RewardType": return "奖励类型";
                case "RewardSubType": return "奖励子类型";
                case "RewardCount": return "奖励数量";
                default: return key;
            }
        }

        private static readonly HashSet<string> ClassFields = new HashSet<string>(Classes.Split(' '));
        private static readonly HashSet<string> ItemWord = new HashSet<string>(
            "ReqLevel ReqStrength ReqDexterity ReqEnergy ReqVitality ReqCommand Value".Split(' '));
        private static readonly HashSet<string> ItemInt = new HashSet<string>("Money MagicPower Skill".Split(' '));

        internal static void ValidateNumber(string kind, string key, int value)
        {
            int low = int.MinValue, high = int.MaxValue;
            if (kind == "Item" && !ItemInt.Contains(key))
            {
                low = key == "Slot" || key == "Serial" || ClassFields.Contains(key) ? -1 : 0;
                high = ItemWord.Contains(key) ? ushort.MaxValue : byte.MaxValue;
            }
            else if (kind == "ItemSetType" && (key == "SetA" || key == "SetB"))
            {
                low = 0; high = 79;
            }
            else if (kind == "ItemSetOption" && ClassFields.Contains(key)) { low = -1; high = byte.MaxValue; }
            else if (kind == "Skill")
            {
                switch (key)
                {
                    case "Count": case "ServerCount": case "Mana": low = 0; high = ushort.MaxValue; break;
                    case "ReqLevel": case "ReqEnergy": case "ReqCommand": low = short.MinValue; high = short.MaxValue; break;
                    case "Resist": case "AttackType": case "UseType": low = -1; high = byte.MaxValue; break;
                    case "Distance": case "BP": low = 0; high = byte.MaxValue; break;
                    default:
                        if (key.StartsWith("Status", StringComparison.Ordinal) || ClassFields.Contains(key))
                        { low = 0; high = byte.MaxValue; }
                        break;
                }
            }
            else if (kind == "Quest" && key != "ConditionCount" && key != "ObjectiveCount")
            {
                string field = key.Substring(key.IndexOf('.') + 1);
                // The distributed scripts use whole Zen amounts, including 1,000,000 and 10,000,000.
                // Preserve the script's units even on builds with a smaller runtime storage type.
                if (field != "NeedZen")
                {
                    bool octet = ClassFields.Contains(field) || field == "ItemLevel";
                    low = octet ? 0 : short.MinValue;
                    high = octet ? byte.MaxValue : short.MaxValue;
                }
            }
            else if (kind == "ItemAddOption" && (key == "Option1" || key == "Option2"))
            { low = 0; high = ushort.MaxValue; }
            if (value < low || value > high)
                throw new InvalidDataException(key + UiText.Get(" 的服务端范围为 ") + low + "–" + high + UiText.Get("，当前为 ") + value);
        }

        internal static string[] ChildColumns(int section, int ordinal)
        {
            string prefix = (section == 0 ? "O" : "C") + ordinal + ".";
            return (section == 0 ? Objective : Condition).Split(' ').Select(k => prefix + k).ToArray();
        }

        internal static string Default(string kind, string key)
        {
            if (Text(key)) return "";
            if (kind == "ItemSetOption" && key != "Name" && !Classes.Split(' ').Contains(key)) return "-1";
            if (kind == "Item" && (key == "Width" || key == "Height" || key == "Serial")) return "1";
            if (kind == "Item" && key == "Slot") return "-1";
            if (kind == "Quest" && key == "StartType") return "2";
            if (kind == "Quest" && (key.EndsWith(".NeedQuestIndex") || key.EndsWith(".Index"))) return "-1";
            return "0";
        }
    }
}
