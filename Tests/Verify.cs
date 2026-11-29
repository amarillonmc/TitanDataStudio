using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TitanDataStudio
{
    internal static class Verify
    {
        private static readonly string[] Locales = { "Chn", "Eng", "Por", "Spn" };
        private static readonly Dictionary<string, string> WriteField = new Dictionary<string, string>
        {
            {"Item", "Width"}, {"ItemSetType", "SetA"}, {"ItemSetOption", "Value0"}, {"ItemAddOption", "Value1"},
            {"MoveReq", "Money"}, {"Skill", "Mana"}, {"Quest", "Npc"}, {"ItemTooltip", "Color"},
            {"ItemLevelTooltip", "Color"}, {"ItemTooltipText", "Text"}, {"Text", "Text"}, {"QuestWords", "Text"},
            {"Dialog", "Text"}, {"NpcName", "Name"}, {"MasterSkillTooltip", "Description"},
            {"PentagramJewelOptionValue", "Text"}, {"HelpData", "Text"}, {"BuffEffect", "Icon"}, {"Slide", "Message0"}, {"SocketItem", "Name"},
            {"JewelOfHarmonyOption", "Name"}, {"JewelOfHarmonySmelt", "Name"}
        };

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        public static int Main(string[] args)
        {
            try
            {
                string liveClient = args[0], liveServer = args[1], scratch = args[2];
                var settings = new Settings(args[3]);
                VerifyInterfacePreference(scratch);
                string client = Path.Combine(scratch, "Client"), server = Path.Combine(scratch, "Server");
                settings.Set("ClientRoot", client);
                settings.Set("ServerRoot", server);
                int files = CopyAndVerifyClient(settings, liveClient, client, scratch);
                int serverFiles = CopyAndVerifyServer(settings, liveServer, server, scratch);
                Console.WriteLine(files + " distinct client BMDs / four languages, " + serverFiles + " server tables: byte-exact and edit/reload passed.");
                VerifyTooltip.Run(settings);
                VerifyAdjacentFields(settings, scratch);
                FileBatch.History = Path.Combine(scratch, "History");
                VerifySetIdSuggestion(settings, scratch);
                VerifySetParts(settings);
                VerifyBulkPairing(settings);
                VerifySkippedRow(settings);
                VerifyMoveNumbers(settings);
                VerifyEdits(settings);
                VerifyItemClone(settings);
                VerifySync(settings);
                var checkMoves=new Work(settings);
                var menu=checkMoves.Get("MoveReq","Chn");var gates=checkMoves.Get("MoveReq","Chn",true);
                if(checkMoves.SameNumberConflict(menu,gates,40))
                {
                    string title=menu.Rows[40]["Name"];
                    Require(checkMoves.ConfirmMovePair(gates,menu,40,false).Skipped==0,"Manual Gate choice failed.");
                    Require(menu.Rows[40]["Gate"]==gates.Rows[40]["Gate"] && menu.Rows[40]["Name"]==title,"Manual Gate choice lost the translation.");
                }
                VerifyBatch(scratch);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return 1;
            }
        }

        private static void Copy(string source, string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(source, dest);
        }

        private static void VerifyInterfacePreference(string scratch)
        {
            var path=Path.Combine(scratch,"interface.ini");
            const string original="# 本地路径\nClientRoot=..\\测试\nLanguage=Chn\nCodePage.Chn=936\nFutureKey=keep\n";
            var utf8=new UTF8Encoding(true);
            File.WriteAllText(path,original,utf8);
            var settings=new Settings(path);
            Require(!settings.EnglishInterface,"Existing INIs should open in Chinese.");
            foreach(bool english in new[]{true,false,true}) {
                settings.SaveInterfaceLanguage(english);
                string expected=original+"UILanguage="+(english?"en-US":"zh-CN")+"\n";
                Require(File.ReadAllBytes(path).SequenceEqual(utf8.GetPreamble().Concat(utf8.GetBytes(expected))),
                    "Changing the interface altered other settings or the encoding.");
                Require(new Settings(path).EnglishInterface==english,"The interface setting did not survive reopening.");
            }
        }

        private static string Changed(TableDoc table, int id, string key)
        {
            if (table.Fields.Single(f => f.Key == key).IsText) return "MU verify";
            return table.Rows[id][key] == "2" ? "3" : "2";
        }

        private static int CopyAndVerifyClient(Settings settings, string source, string dest, string scratch)
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string lang in Locales)
            {
                foreach (string kind in Catalog.Names.Keys)
                {
                    string copy = Catalog.ClientPath(dest, lang, kind);
                    if (!files.Add(copy)) continue; // The two shared tables live in Data/Local.
                    try
                    {
                        Copy(Catalog.ClientPath(source, lang, kind), copy);
                        Func<string, TableDoc> load = p => Catalog.Load(kind, p, settings.CodePage(lang));
                        AssertFile(load, copy, WriteField[kind], scratch);
                    }
                    catch (Exception e) { throw new InvalidDataException(lang + "/" + kind, e); }
                }
            }
            return files.Count;
        }

        private static int CopyAndVerifyServer(Settings settings, string source, string dest, string scratch)
        {
            foreach (string kind in Catalog.Paired)
            {
                // Resolve the operator's original DataXX route only for reading. Test copies always stay under dest.
                string copy = ServerTables.Resolve(kind, dest);
                Copy(ServerTables.Resolve(kind, source), copy);
                Func<string, TableDoc> load = p => ServerTables.Load(kind, p, settings.CodePage("Server"));
                AssertFile(load, copy, WriteField[kind], scratch);
                if (kind == "ItemSetOption") Require(load(copy).Rows[1]["Name"] == "战士的", "Server CP936 or sample set name changed.");
            }
            return Catalog.Paired.Count;
        }

        private static void AssertFile(Func<string, TableDoc> load, string copy, string key, string scratch)
        {
            var d = load(copy);
            var chinese=d.Fields.Select(f=>f.Label).ToArray();
            UiText.English=true;
            try {
                foreach(var field in d.Fields)
                    Require(!Regex.IsMatch(field.Label,@"[\u3400-\u9fff]"),"English field caption missing in "+d.Kind+": "+field.Label);
            } finally { UiText.English=false; }
            Require(d.Fields.Select(f=>f.Label).SequenceEqual(chinese),"Switching back changed field captions in "+d.Kind);
            Require(d.Rows.Count > 0, "Empty table: " + copy);
            Require(d.Encode().SequenceEqual(d.Original), "Round-trip changed bytes: " + copy);
            int id = d.Rows.First(p => p.Value.ContainsKey(key)).Key;
            string value = Changed(d, id, key);
            d.Rows[id][key] = value;
            string edited = Path.Combine(scratch, "single" + Path.GetExtension(copy));
            byte[] next = d.Encode();
            Require(!next.SequenceEqual(d.Original), "Edit did not affect " + copy);
            File.WriteAllBytes(edited, next);
            var reopened = load(edited);
            Require(reopened.Rows.Count == d.Rows.Count && reopened.Rows[id][key] == value, "Edit/reload failed: " + copy);
            Require(reopened.Encode().SequenceEqual(next), "Edited representation unstable: " + copy);
        }

        private static void VerifyEdits(Settings settings)
        {
            var work = new Work(settings);
            var client = work.Get("Item", "Chn");
            var server = work.Get("Item", "Chn", true);
            string name = server.Rows[0]["Name"];
            Require(client.Rows[0]["Name"] == "波刃剑", "Unexpected Chn fixture or encoding.");
            work.Edit(client, 0, "Width", "2", server, false);
            work.Edit(client, 0, "Name", "测试剑", server, false);
            work.Save();
            client = work.Get("Item", "Chn");
            server = work.Get("Item", "Chn", true);
            Require(client.Rows[0]["Width"] == "2" && server.Rows[0]["Width"] == "2", "Client-to-server edit.");
            Require(server.Rows[0]["Name"] == name && client.Rows[0]["Name"] == "测试剑", "Text mirroring disabled.");
            work.Edit(server, 0, "Height", "4", client, false);
            work.Edit(server, 0, "Name", "双向测试", client, true);
            work.Save();
            client = work.Get("Item", "Chn"); server = work.Get("Item", "Chn", true);
            Require(client.Rows[0]["Height"] == "4" && server.Rows[0]["Height"] == "4", "Server-to-client edit.");
            Require(client.Rows[0]["Name"] == "双向测试" && server.Rows[0]["Name"] == "双向测试", "Text mirroring enabled.");
            Console.WriteLine("Paired edits, opt-in text mirroring, persisted in both directions.");
        }

        private static void VerifyAdjacentFields(Settings settings, string scratch)
        {
            foreach (string kind in new[] { "MasterSkillTooltip", "Dialog" })
            {
                var encoding = settings.CodePage("Eng");
                var source = Catalog.Load(kind, Catalog.ClientPath(settings.Root("ClientRoot"), "Eng", kind), encoding);
                bool master = kind == "MasterSkillTooltip";
                string field = master ? "Detail" : "Option0";
                int size = master ? 616 : 1024, fieldStart = master ? 326 : 384, width = master ? 32 : 64;
                var pick = source.Rows.First(p => master
                    ? p.Value.Any(v => v.Key.StartsWith("Prerequisite", StringComparison.Ordinal) && v.Value.Length > 0)
                    : p.Value["Option0"].Length > 0 && int.Parse(p.Value["AnswerCount"]) > 0);
                var unchanged = pick.Value.Where(p => p.Key != field).ToDictionary(p => p.Key, p => p.Value);
                string edited = Path.Combine(scratch, kind + "-field.bmd");
                pick.Value[field] = master ? "Verify required points." : "Verify first answer.";
                byte[] next = source.Encode();
                int payload = source.Original.Length - (master ? 4 : 0);
                int changedSlot = -1;
                for (int i = 0; i < payload; i++)
                {
                    if (source.Original[i] == next[i]) continue;
                    if (changedSlot < 0) changedSlot = i / size;
                    int offset = i % size;
                    Require(i / size == changedSlot && offset >= fieldStart && offset < fieldStart + width,
                        kind + ": write escaped " + field + " at byte " + i);
                }
                Require(changedSlot >= 0, kind + ": translation did not change.");
                File.WriteAllBytes(edited, next);
                var row = Catalog.Load(kind, edited, encoding).Rows[pick.Key];
                Require(row[field] == pick.Value[field] && unchanged.All(p => row[p.Key] == p.Value),
                    kind + ": neighboring decoded fields changed.");
                Console.WriteLine(kind + " #" + pick.Key + ": " + field + " edit stayed within its " + width + "-byte field.");
            }
        }

        private static void VerifySetIdSuggestion(Settings settings, string scratch)
        {
            string clientRoot = Path.Combine(scratch, "SetIdClient");
            var isolated = new Settings(settings.FilePath);
            isolated.Set("ClientRoot", clientRoot);
            isolated.Set("ServerRoot", settings.Root("ServerRoot"));
            foreach (string kind in new[] { "Item", "ItemSetType", "ItemSetOption" })
                Copy(Catalog.ClientPath(settings.Root("ClientRoot"), "Chn", kind), Catalog.ClientPath(clientRoot, "Chn", kind));
            // Both shapes of a partial translation occur in private clients.
            foreach (var file in new[] { new { Lang = "Eng", Kind = "ItemSetOption" }, new { Lang = "Por", Kind = "Item" } })
                Copy(Catalog.ClientPath(settings.Root("ClientRoot"), file.Lang, file.Kind), Catalog.ClientPath(clientRoot, file.Lang, file.Kind));

            var work = new Work(isolated);
            var client = work.Get("ItemSetType", "Chn");
            var server = work.Get("ItemSetType", "Chn", true);
            var clientOptions = work.Get("ItemSetOption", "Chn");
            var serverOptions = work.Get("ItemSetOption", "Chn", true);
            var english = work.Get("ItemSetOption", "Eng");
            int[] vacant = Enumerable.Range(1, 63)
                .Except(clientOptions.Rows.Keys).Except(serverOptions.Rows.Keys).Except(english.Rows.Keys)
                .Where(id => !new[] { client, server }.Any(t => t.Rows.Values.Any(row =>
                    row["SetA"] == id.ToString() || row["SetB"] == id.ToString()))).Take(4).ToArray();
            Require(vacant.Length == 4 && SetMembership.SuggestId(work, "Chn") == vacant[0], "Initial free set ID is incorrect.");
            int item = work.Get("Item", "Chn").Rows.Keys.Intersect(work.Get("Item", "Chn", true).Rows.Keys)
                .First(id => !client.Rows.ContainsKey(id) && !server.Rows.ContainsKey(id));
            client.Rows[item] = client.NewRow(item);
            client.Rows[item]["SetA"] = vacant[0].ToString();
            Require(SetMembership.SuggestId(work, "Chn") == vacant[1], "Suggested a set ID still referenced in client slot A.");
            server.Rows[item] = server.NewRow(item);
            server.Rows[item]["SetB"] = vacant[1].ToString();
            Require(SetMembership.SuggestId(work, "Chn") == vacant[2], "Suggested a set ID still referenced in server slot B.");
            english.Rows[vacant[2]] = english.NewRow(vacant[2]);
            english.Rows[vacant[2]]["Name"] = "English only";
            Require(SetMembership.SuggestId(work, "Chn") == vacant[3], "Suggested a set ID defined by a partial translation.");

            var restore = new SetMembership(work, "Chn", vacant[0], true);
            Require(restore.Parts.Single(p => p.Id == item).OriginalSelected, "Missing orphan member during manual set restoration.");
            restore.SetSelected(item, true);
            restore.Apply("恢复套装", "Restored set");
            Require(clientOptions.Rows[vacant[0]]["Name"] == "恢复套装" && serverOptions.Rows[vacant[0]]["Name"] == "Restored set"
                && client.Rows[item]["SetA"] == vacant[0].ToString() && server.Rows[item]["SetA"] == vacant[0].ToString()
                && server.Rows[item]["SetB"] == vacant[1].ToString(), "Restoring a scheme by ID damaged the original memberships.");
            foreach (int id in Enumerable.Range(1, 63).Except(english.Rows.Keys).ToArray())
                english.Rows[id] = english.NewRow(id);
            Require(!SetMembership.SuggestId(work, "Chn").HasValue, "An exhausted set ID range produced a suggestion.");
            Console.WriteLine("Set ID suggestion, orphan restoration, partial translations and exhausted ID range passed.");
        }

        private static void VerifySetParts(Settings settings)
        {
            var work=new Work(settings);
            var client=work.Get("ItemSetType","Chn");
            var server=work.Get("ItemSetType","Chn",true);
            var options=work.Get("ItemSetOption","Chn");
            var serverOptions=work.Get("ItemSetOption","Chn",true);
            int set=Enumerable.Range(1,63).First(i=>!options.Rows.ContainsKey(i) && !serverOptions.Rows.ContainsKey(i)
                && !new[]{client,server}.Any(t=>t.Rows.Values.Any(r=>r["SetA"]==i.ToString() || r["SetB"]==i.ToString())));
            var items=work.Get("Item","Chn").Rows.Keys.Intersect(work.Get("Item","Chn",true).Rows.Keys)
                .Where(i=>!client.Rows.ContainsKey(i) && !server.Rows.ContainsKey(i)).Take(4).ToArray();
            Require(items.Length==4,"Need four unassigned item definitions for set membership.");
            int bare=items[0], shared=items[1], opposite=items[2], full=items[3];
            // Write deliberate asymmetries to the private test copies before loading the draft.
            foreach(var t in new[]{client,server})
            {
                bool c=t==client;
                foreach(int id in new[]{shared,opposite,full})t.Rows[id]=t.NewRow(id);
                t.Rows[shared]["SetA"]=c?"1":"2"; t.Rows[shared]["MixA"]=c?"4":"7";
                t.Rows[opposite][c?"SetA":"SetB"]="3";
                t.Rows[full]["SetA"]="1";t.Rows[full]["SetB"]="2";t.Rows[full]["MixB"]="6";
                File.WriteAllBytes(t.Path,t.Encode());
            }
            work.Clear();
            var draft=new SetMembership(work,"Chn",set,true);
            foreach(int id in new[]{opposite,full})
            {
                Require(!string.IsNullOrEmpty(draft.Parts.Single(p=>p.Id==id).AddProblem),"Missing slot-conflict explanation.");
                bool rejected=false;
                try{draft.SetSelected(id,true);}
                catch(Exception ex) when(ex is InvalidOperationException || ex is InvalidDataException || ex is ArgumentException){rejected=true;}
                Require(rejected && !draft.Parts.Single(p=>p.Id==id).Selected,"Occupied slot accepted.");
            }
            draft.SetSelected(bare,true);draft.SetSelected(shared,true);
            Require(!work.Dirty && !work.Get("ItemSetOption","Chn").Rows.ContainsKey(set),"Draft altered the working set.");
            bool badName=false;
            try{draft.Apply(new string('x',120),"GS set");}
            catch(Exception ex) when(ex is ArgumentException || ex is InvalidDataException || ex is InvalidOperationException){badName=true;}
            Require(badName && !work.Dirty && !work.Get("ItemSetOption","Chn").Rows.ContainsKey(set)
                && !work.Get("ItemSetType","Chn").Rows.ContainsKey(bare),"Failed creation left a partial scheme or membership.");
            draft.Apply("测试套装","GS set",1,1);
            Require(work.FileCount==4,"Expected two definitions and two assignment files staged.");
            foreach(var t in new[]{work.Get("ItemSetType","Chn"),work.Get("ItemSetType","Chn",true),
                work.Get("ItemSetOption","Chn"),work.Get("ItemSetOption","Chn",true)})
                Require(t.Original.SequenceEqual(File.ReadAllBytes(t.Path)),"Draft wrote before Save: "+t.Path);
            work.Save();
            string wanted=set.ToString();
            foreach(bool gs in new[]{false,true})
            {
                var map=work.Get("ItemSetType","Chn",gs);var defs=work.Get("ItemSetOption","Chn",gs);
                Require(defs.Rows[set]["Name"]==(gs?"GS set":"测试套装") && defs.Rows[set]["Value0"]==defs.Rows[1]["Value0"],"Scheme clone or name lost.");
                Require(map.Rows[bare]["SetA"]==wanted && map.Rows[shared]["SetB"]==wanted,"New set used incorrect A/B slots.");
                Require(map.Rows[shared]["SetA"]==(gs?"2":"1") && map.Rows[shared]["MixA"]==(gs?"7":"4"),"Unrelated set or mix level overwritten.");
                Require(map.Rows[opposite][gs?"SetB":"SetA"]=="3" && map.Rows[full]["MixB"]=="6","Rejected selection modified another row.");
            }
            // Keep a unilateral B membership and different unrelated A links on the two sides.
            client=work.Get("ItemSetType","Chn");server=work.Get("ItemSetType","Chn",true);
            client.Rows[shared]["MixB"]="5";server.Rows[shared]["SetB"]="0";
            foreach(var t in new[]{client,server})File.WriteAllBytes(t.Path,t.Encode());
            work.Clear();
            draft=new SetMembership(work,"Chn",set);
            Require(draft.Parts.Single(p=>p.Id==shared).Selected,"Client-only member missing from existing set.");
            draft.Apply("测试套装","GS set");
            Require(!work.Dirty && work.Get("ItemSetType","Chn",true).Rows[shared]["SetB"]=="0","Opening/accepting a set repaired an unselected difference.");
            draft.SetSelected(shared,true);draft.Apply("测试套装","GS set");
            work.Save();
            server=work.Get("ItemSetType","Chn",true);
            Require(server.Rows[shared]["SetB"]==wanted && server.Rows[shared]["MixB"]=="5"
                && server.Rows[shared]["SetA"]=="2" && server.Rows[shared]["MixA"]=="7","Repairing a client-only link lost slot or mix information.");
            draft=new SetMembership(work,"Chn",set);
            draft.SetSelected(bare,false);draft.Reset(bare);
            Require(draft.Parts.Single(p=>p.Id==bare).Selected && !work.Dirty,"Reset altered the working set.");
            draft.SetSelected(bare,false); draft.SetSelected(shared,false);
            draft.Apply("测试套装","GS set");work.Save();
            foreach(bool gs in new[]{false,true})
            {
                var rows=work.Get("ItemSetType","Chn",gs).Rows;
                Require(!rows.ContainsKey(bare),"Removing the final link left a live assignment row.");
                Require(rows[shared]["SetB"]=="0" && rows[shared]["MixB"]=="0" && rows[shared]["SetA"]==(gs?"2":"1")
                    && rows[shared]["MixA"]==(gs?"7":"4"),"Removing a shared item damaged the other membership.");
            }
            Console.WriteLine("Set #"+set+": draft cancellation/reset, blocked slots, atomic creation, clone, dual save and final-member removal passed.");
        }

        private static void VerifyBulkPairing(Settings settings)
        {
            foreach (string kind in Catalog.Paired)
            {
                foreach (bool fromServer in new[] { true, false })
                {
                    var work = new Work(settings);
                    var source = work.Get(kind, "Chn", fromServer);
                    var target = work.Get(kind, "Chn", !fromServer);
                    int id = 210;
                    string count = kind == "Skill" ? target.Rows[id][fromServer ? "Count" : "ServerCount"] : null;
                    var report = work.Sync(source, new[] { target }, source.Rows.Keys.ToArray(), false, source);
                    if (report.Skipped > 0) Require(report.Details.Count > 0, "Skipped rows need a reason: " + kind);
                    if (kind == "Skill") Require(target.Rows[id][fromServer ? "Count" : "ServerCount"] == count, "Overwrote an asymmetric count.");
                    Require(File.ReadAllBytes(target.Path).SequenceEqual(target.Original), "Bulk sync wrote before Save: " + kind);
                    Require(File.ReadAllBytes(source.Path).SequenceEqual(source.Original), "Source changed during preview: " + kind);
                }
            }
            Console.WriteLine("All seven full-table pairings staged in both directions. Oversized server skill counters retained.");
        }

        private static void VerifyMoveNumbers(Settings settings)
        {
            var work = new Work(settings);
            var source = work.Get("MoveReq", "Eng");
            var target = work.Get("MoveReq", "Por");
            var authority = work.Get("MoveReq", "Eng", true);
            var ids = new[] { 1, 15 };
            var gates = new[] { "17", "50" };
            var oldTitles = gates.Select(g => target.Rows.Values.Single(r => r["Gate"] == g)["Name"]).ToArray();
            var oldCommands = gates.Select(g => target.Rows.Values.Single(r => r["Gate"] == g)["Command"]).ToArray();
            var report = work.Sync(source, new[] { target }, source.Rows.Keys.ToArray(), false, authority, authority);
            Require(report.Renumbered > 0, "No move numbers adjusted.");
            Require(report.Skipped == 0 || report.Details.Count > 0, "Missing conflicting gate explanation.");
            Require(File.ReadAllBytes(target.Path).SequenceEqual(target.Original), "Menu numbers saved prematurely.");
            work.Save();
            target = work.Get("MoveReq", "Por");
            for (int i = 0; i < ids.Length; i++)
            {
                var row = target.Rows[ids[i]];
                Require(row["Gate"] == gates[i] && row["Name"] == oldTitles[i] && row["Command"] == oldCommands[i],
                    "Move ID remap lost a destination or its translation: " + ids[i]);
            }
            Console.WriteLine("Eng to Por full menu: " + report.Renumbered + " server move numbers aligned, " + report.Skipped + " conflicts. Gate 17/#1 and 50/#15 kept their localized names and commands.");
        }

        private static void VerifySkippedRow(Settings settings)
        {
            // Produce a valid GS script whose first skill's int damage exceeds the MAIN's unsigned WORD.
            var work = new Work(settings);
            var source = work.Get("Skill", "Chn", true);
            source.Rows[1]["Damage"] = "90000";
            source.Rows[2]["Damage"] = "242";
            File.WriteAllBytes(source.Path, source.Encode());
            work.Clear();
            source = work.Get("Skill", "Chn", true);
            var target = work.Get("Skill", "Chn");
            var before = target.Original;
            var report = work.Sync(source, new[] { target }, source.Rows.Keys.ToArray(), false, source);
            Require(report.Skipped > 0 && report.Details.Any(d => d.StartsWith("#1 ")), "Missing unrepresentable damage report.");
            Require(File.ReadAllBytes(target.Path).SequenceEqual(before), "Validation or sync preview wrote to disk.");
            work.Save();
            target = work.Get("Skill", "Chn");
            Require(before.Skip(88).Take(88).SequenceEqual(target.Original.Skip(88).Take(88)), "Skipped skill's physical record was modified.");
            Require(target.Rows[2]["Damage"] == "242", "A rejected row blocked other valid edits.");
            Console.WriteLine("Full-table sync skipped one out-of-range damage value and saved the next valid skill; rejected record bytes preserved.");
        }

        private static void VerifyItemClone(Settings settings)
        {
            var work = new Work(settings);
            var client = work.Get("Item", "Eng");
            var server = work.Get("Item", "Eng", true);
            var tips = work.Get("ItemTooltip", "Eng");
            int id = Enumerable.Range(256, 254).First(i => !client.Rows.ContainsKey(i) && !server.Rows.ContainsKey(i) && !tips.Rows.ContainsKey(i));
            work.Add("Item", "Eng", id, 0, 0, true);
            Require(work.FileCount == 3, "Item + server + Tooltip not staged together.");
            work.Save();
            client = work.Get("Item", "Eng"); server = work.Get("Item", "Eng", true); tips = work.Get("ItemTooltip", "Eng");
            Require(client.Rows[id]["Name"] == client.Rows[0]["Name"] && server.Rows[id]["Name"] == server.Rows[0]["Name"], "Cloned names.");
            Require(client.Rows[id]["DamageMin"] == client.Rows[0]["DamageMin"] && server.Rows[id]["Drop"] == server.Rows[0]["Drop"], "Cloned attributes.");
            Require(tips.Rows[id].All(p => tips.Rows[0][p.Key] == p.Value), "Cloned Tooltip.");
            Console.WriteLine("New item ID " + id + " persisted with both tables and its Tooltip.");
        }

        private static void VerifySync(Settings settings)
        {
            var work = new Work(settings);
            var source = work.Get("Item", "Chn");
            var targets = Locales.Skip(1).Select(l => work.Get("Item", l)).ToArray();
            string[] titles = targets.Select(t => t.Rows[0]["Name"]).ToArray();
            var report = work.Sync(source, targets, new[] { 0 }, false);
            Require(report.Rows > 0, "Expected numeric differences after earlier edits.");
            work.Save();
            for (int i = 0; i < targets.Length; i++)
            {
                var row = work.Get("Item", Locales[i + 1]).Rows[0];
                Require(row["Height"] == "4" && row["Name"] == titles[i], "Locale sync touched translation or lost number.");
            }
            // Permute two IDs in the private copy. Installations can have identical initial numbering.
            string serverPath = ServerTables.Resolve("MoveReq", settings.Root("ServerRoot"));
            var bytesView = Encoding.GetEncoding(28591);
            string original = bytesView.GetString(File.ReadAllBytes(serverPath));
            string swapped = Regex.Replace(original, @"(?m)^([ \t]*)([12])(?=[ \t]+\S)", m =>
                m.Groups[1].Value + (m.Groups[2].Value == "1" ? "2" : "1"));
            Require(swapped != original, "Missing two move-command fixtures.");
            File.WriteAllBytes(serverPath, bytesView.GetBytes(swapped));
            var c = work.Get("MoveReq", "Chn");
            var s = work.Get("MoveReq", "Chn", true);
            int sourceId = c.Rows.Keys.First(id => { int? other = work.Match(c, id, s); return other.HasValue && other.Value != id; });
            int paired = work.Match(c, sourceId, s).Value;
            string gate = c.Rows[sourceId]["Gate"];
            string otherMoney = s.Rows.ContainsKey(sourceId) ? s.Rows[sourceId]["Money"] : null;
            work.Edit(c, sourceId, "Money", "87321", null, false);
            work.Sync(c, new[] { s }, new[] { sourceId }, false);
            work.Save();
            s = work.Get("MoveReq", "Chn", true);
            Require(s.Rows[paired]["Money"] == "87321" && s.Rows[paired]["Gate"] == gate, "Mismatched Gate pairing.");
            if (otherMoney != null) Require(s.Rows[sourceId]["Money"] == otherMoney, "Overwrote same ID at different gate.");
            Console.WriteLine("Locale numeric sync preserved translated names. Gate " + gate + " matched client #" + sourceId + " to server #" + paired + ".");
        }

        private sealed class BytesDoc : TableDoc
        {
            private readonly byte[] next;
            internal BytesDoc(string path, string before, string after)
            {
                Path = path; Original = System.Text.Encoding.ASCII.GetBytes(before);
                File.WriteAllBytes(path, Original); next = System.Text.Encoding.ASCII.GetBytes(after);
            }
            public override byte[] Encode() { return next; }
            public override Dictionary<string, string> NewRow(int id) { throw new NotSupportedException(); }
        }

        private static void MustFail(Action action)
        {
            try { action(); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            throw new Exception("Expected a filesystem error.");
        }

        private static void VerifyBatch(string scratch)
        {
            var a = new BytesDoc(Path.Combine(scratch, "a.txt"), "old A", "new A");
            var b = new BytesDoc(Path.Combine(scratch, "b.txt"), "old B", "new B");
            var batch = new TableDoc[] { a, b };
            File.WriteAllText(b.Path, "external", new UTF8Encoding(false));
            MustFail(() => FileBatch.Save(batch));
            Require(File.ReadAllBytes(a.Path).SequenceEqual(a.Original) && File.ReadAllText(b.Path) == "external", "Concurrent edit was overwritten.");
            File.WriteAllBytes(b.Path, b.Original);
            // Read sharing permits the optimistic check, but denies replacement of the second target after the first succeeds.
            using (File.Open(b.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                MustFail(() => FileBatch.Save(batch));
            Require(File.ReadAllBytes(a.Path).SequenceEqual(a.Original) && File.ReadAllBytes(b.Path).SequenceEqual(b.Original), "Partial failure did not roll back both targets.");
            Require(Directory.GetFiles(FileBatch.History, "rolled-back.xml", SearchOption.AllDirectories).Length > 0, "Failure did not reach replacement stage.");
            FileBatch.Recover(); FileBatch.Save(batch);
            Require(File.ReadAllText(a.Path) == "new A" && File.ReadAllText(b.Path) == "new B", "Retry failed.");
            Console.WriteLine("Concurrent edit rejected, partial replace rolled back, retry succeeded.");
        }
    }
}
