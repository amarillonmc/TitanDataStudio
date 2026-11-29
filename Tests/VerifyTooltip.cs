using System;
using System.IO;
using System.Linq;

namespace TitanDataStudio
{
    internal static class VerifyTooltip
    {
        static void Require(bool value, string message)
        { if (!value) throw new InvalidDataException("Tooltip: " + message); }

        internal static void Run(Settings settings)
        {
            var work = new Work(settings);
            foreach (string lang in new[]{"Eng","Chn"})
            {
                bool chn = lang == "Chn";
                var state = new TipState();
                var sword = TooltipSimulation.Build(work,lang,0,state);
                Require(sword.Lines.First().Text == (chn?"波刃剑":"Kris"),"ordinary template title");
                Require(sword.Lines.Any(l=>l.Text.Contains("6") && l.Text.Contains("11")),"Kris base damage");
                Require(sword.Lines.Any(l=>l.Text.Contains("27") && l.ColorIndex==2),"strength 27 at base level");
                Require(sword.Lines.Any(l=>l.Text.Contains("7") && (l.Text.Contains("Lacking") || l.Text.Contains("不足"))),"missing 7 strength");
                state.Character[1]=state.Character[2]=30;
                sword=TooltipSimulation.Build(work,lang,0,state);
                Require(!sword.Lines.Any(l=>l.Text.Contains("Lacking")||l.Text.Contains("不足")),"met requirements");
                state.Level=10; state.Luck=true;
                sword=TooltipSimulation.Build(work,lang,0,state);
                Require(sword.Lines.First().Text.EndsWith("+10"),"upgraded title");
                Require(sword.Lines.Any(l=>l.Text.Contains("37")&&l.Text.Contains("42")),"+10 attack");
                Require(sword.Lines.Any(l=>l.Text.Contains("25%")),"luck global text");
                state = new TipState{Quantity=19};
                var potion=TooltipSimulation.Build(work,lang,14*512+1,state);
                Require(potion.Lines.Any(l=>l.Text.Contains("19")),"stack quantity");
                state.Level=1;
                var box=TooltipSimulation.Build(work,lang,14*512+11,state);
                Require(box.Templates.EndsWith("#5") && box.Lines.First().Text==(chn?"圣诞之星":"Star of the Sacred Birth"),"level variant");
                var jewel=TooltipSimulation.Build(work,lang,14*512+200,new TipState());
                Require(jewel.Lines.Count>=5 && jewel.Lines[1].ColorIndex==7,"custom jewel text/colour");
                var bundle=TooltipSimulation.Build(work,lang,6174,new TipState{Level=1});
                Require(bundle.Lines.Any(l=>l.Text.Contains("20") && l.Text.Contains(work.Get("Item",lang).Rows[0x1c0d]["Name"])),"bundled jewel name");
                var seed=TooltipSimulation.Build(work,lang,6244,new TipState{Character=new[]{400,20,20,20,20,0}});
                Require(seed.Notes.Count==0 && seed.Lines.Any(l=>l.Text.Contains("+20")),"seed sphere stat divided by table coefficient");
                var socket=work.Get("SocketItem",lang).Rows[0];
                string saved=socket["Name"];socket["Name"]="draft seed";
                seed=TooltipSimulation.Build(work,lang,6244,new TipState());
                Require(seed.Lines.Any(l=>l.Text.Contains("draft seed")),"socket translation from unsaved work");
                socket["Name"]=saved;
                var key=work.Get("ItemTooltipText",lang).Rows[400];
                var original=key["Text"]; key["Text"]="draft #400";
                jewel=TooltipSimulation.Build(work,lang,14*512+200,new TipState());
                Require(jewel.Lines.Any(l=>l.Text=="400"),"unsaved dictionary edit and line break");
                key["Text"]=original;
            }
            Console.WriteLine("English / Chinese tooltip rendering, requirements, level, stack, luck and unsaved edits passed.");
        }
    }
}
