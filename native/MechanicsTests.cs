#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
namespace TorchBuild {
partial class Planner {
    static void Near(double a,double expected,string label){Assert(Math.Abs(a-expected)<.000001,label+" "+a+" != "+expected);}
    static Skill Aura(Catalog d,string id){return new Skill{name=d.mechanics.Find(id).name};}
    static void Link(Skill skill,string id,int level,int pos=0){skill.links[pos]=new SupportLink{id=id,level=level};}
    static void CheckMechanics(Catalog d,Planner plan){
        var m=d.mechanics;
        Assert(m.definitions.Length==426&&m.Find(DamageCalculator.TrogMageId)!=null&&m.definitions.Count(x=>x.category=="support"&&x.known)==156,"mechanics coverage");
        Assert(m.definitions.Where(x=>x.category=="passive").All(x=>x.reserve.HasValue),"passive reserves");
        var b=new Build{hero=0,level=1,name="Проверка резерва"};b.profile.str=10;b.profile.dex=5;b.profile.intelligence=20;
        var totals=Rules.Totals(b,d);
        Near(totals["hp"],52,"base HP");Near(totals["mana"],50,"base MP");
        b.level=10;totals=Rules.Totals(b,d);Near(totals["hp"],169,"level HP");Near(Rules.Totals(b,d)["hp"],169,"no accumulation");
        b.ChangeHero(d,1,0,10);Assert(b.profile.str==null&&b.profile.dex==null&&b.profile.intelligence==null,"no foreign profile");
        Near(Rules.Totals(b,d)["hp"],167,"profile resets with hero");
        b.baseMode="legacyManual";Near(Rules.Totals(b,d)["hp"],0,"legacy no automatic additions");
        b.@base["hp"]=1000;b.@base["mana"]=1000;
        var aura=b.skills[5]=Aura(d,"Spell_Amplification");
        Func<Reservation> calc=()=>m.CalculateReservation(b,d,Rules.Totals(b,d));
        Near(calc().mana,.5,"base reserve");
        Link(aura,"Restrain",20);Near(calc().mana,.5/1.1,"restrain");
        Link(aura,"Precise_Restrain",1);Near(calc().mana,.5/1.155,"precise restrain");
        Link(aura,"Seal_Conversion",20);Near(calc().hp,.5/.3475,"conversion");Near(calc().mana,0,"conversion no mana");
        Link(aura,"Restrain",20,1);Near(calc().hp,.5/.3475/1.1,"combined");
        Link(aura,"Precise_Seal_Conversion",20);Near(calc().hp,.5/.495/1.1,"precise conversion");
        aura.links=new SupportLink[5];aura.mods["sealComp"]=100;
        b.skills[6]=Aura(d,"Nimbleness");
        Near(calc().mana,.75,"local does not leak");
        b.@base["sealComp"]=100;Near(calc().mana,.5/3+.5/2,"global and local once");
        b.@base.Remove("sealComp");aura.mods.Clear();
        var amulet=Gear.From(d.items["Tortoiseshell_Amulet"]);
        b.gear[5]=amulet;
        amulet.picks.Add(Choice.Make("140200680",d.pools["Necklace"].First(x=>x.id=="140200680").desc));
        amulet.picks.Add(Choice.Make("130200180",d.pools["Necklace"].First(x=>x.id=="130200180").desc));
        Assert(b.Check(d),"reservation affixes valid");
        Near(calc().mana,.5/1.31+.5/1.77,"global and named item compensation");
        b.gear[5]=null;
        Near(calc().mana,1,"equal limit");Assert(Reservation.State(calc().mana)==1,"equal status");
        b.skills[7]=Aura(d,"Rejuvenation");Near(calc().mana,1.1,"excess");
        Assert(b.Check(d)&&Reservation.State(calc().mana)==2,"overreserved plan may save");
        b.skills[8]=Aura(d,"Magical_Source");Near(calc().mana,1.2,"four slots");
        aura.links[0]=new SupportLink{id="Restrain",level=null};Assert(calc().warnings.Any(x=>x.Contains("уровень")),"unknown level");
        aura.links=new SupportLink[5];b.@base["sealComp"]=-100;Assert(calc().warnings.Any(x=>x.Contains("знаменатель")),"invalid denominator");
        b.@base.Remove("sealComp");
        var whirl=new Skill{name="Водоворот"};
        Assert(!m.CanSupport(whirl,"Multistrike",0,b),"whirl multistrike");
        Assert(m.CanSupport(aura,"Restrain",0,b)&&!m.CanSupport(whirl,"Restrain",0,b),"passive rule");
        var attack=m.definitions.First(x=>x.category=="active"&&x.tags.Contains("Attack")&&!x.tags.Contains("Channeled")&&!x.tags.Contains("Mobility"));
        Assert(m.CanSupport(new Skill{name=attack.name},"Multistrike",0,b),"attack rule");
        var heal=m.definitions.First(x=>x.category=="active"&&x.tags.Contains("Restoration"));
        Assert(m.CanSupport(new Skill{name=heal.name},"Precise_Harmony",4,b)&&!m.CanSupport(new Skill{name=heal.name},"Precise_Harmony",0,b),"position rule");
        Assert(!m.CanSupport(new Skill{name=heal.name},"Added_Fire_Damage",0,b),"non-damage spell");
        string folder=Storage.Folder;Storage.Folder=Path.Combine(folder,"v3");
        Directory.CreateDirectory(Storage.Folder);
        string old=Path.Combine(Storage.Folder,"builds-2.3.json");
        var legacy="{\"current\":1,\"builds\":[{\"hero\":0,\"version\":2,\"id\":\"a\",\"notes\":\"старый\"},{\"hero\":4,\"trait\":2,\"version\":2,\"id\":\"b\",\"skills\":[{\"name\":\"Водоворот\",\"links\":[\""+m.Find("Multistrike").name+"\"]},null,null,null,null,null,null,null]}]}";
        File.WriteAllText(old,legacy);
        var library=Storage.Open(d);
        Assert(library.current==1&&library.builds[0].id=="a"&&library.builds[1].id=="b"&&library.builds[0].notes=="старый","library identity");
        Assert(library.builds.All(x=>x.baseMode=="legacyManual"&&x.skills.Length==9&&x.version==6),"schema upgrade");
        var migrated=library.builds[1].skills[0].links[0];
        Assert(migrated.id=="Multistrike"&&migrated.level==null,"preserve unknown level and invalid link");
        Assert(File.ReadAllText(old)==legacy,"old unchanged");
        Assert(Storage.Open(d).builds[1].id=="b","no remigration");
        File.WriteAllText(Storage.FileName,"broken");
        var damaged=Storage.Open(d);
        Assert(damaged.builds.Count==0&&damaged.Recovery.rootIssue.Contains("Корневой JSON")&&
            File.ReadAllText(Storage.FileName)=="broken"&&File.ReadAllText(old)==legacy,"corrupt primary is isolated without falling back to an older schema");
        Storage.Folder=folder;
        Console.WriteLine("OK legacy migration/current/identity, legacy arithmetic, four passive slots, reservation boundaries, local/global, conversion, compatibility");
        plan.SelectBuild(b);plan.UpdateLayout();plan.tab=2;plan.ShowMain();Shot(plan,"24-skills");
        plan.Width=930;plan.Height=625;plan.UpdateLayout();Shot(plan,"24-small");
        plan.Width=1300;plan.Height=820;
        DialogAction(w=>{
            w.UpdateLayout();
            Shot(w,"24-support");
            var boxes=Find<ComboBox>(w).ToArray();
            Assert(boxes.Length==11,"five supports with separate levels");
            var first=boxes[1];first.SelectedItem=m.Find("Restrain").name;
            w.UpdateLayout();Find<ComboBox>(w).ElementAt(2).SelectedIndex=20;
            Press(w,"Сохранить");
        });
        plan.EditSkill(8);
        Assert(b.skills[8].links[0].level==20,"independent support level UI");
        b.gear[4]=Gear.From(d.bases.First(x=>x.slot==4&&x.two));
        b.gear[8]=Gear.From(d.bases.First(x=>x.slot==8));
        Assert(b.Check(d)&&!b.gear[4].Source(d).Fits(9),"two-handed stays main hand only");
        plan.tab=0;plan.ShowMain();plan.UpdateLayout();
        var gearSlots=Find<Button>(plan).Where(x=>x.Tag is string&&((string)x.Tag).StartsWith("gear-slot-")).ToArray();
        Assert((string)gearSlots[4].Tag=="gear-slot-8"&&(string)gearSlots[8].Tag=="gear-slot-4"&&
            ((string)gearSlots[4].ToolTip).Contains(b.gear[8].name)&&((string)gearSlots[8].ToolTip).Contains(b.gear[4].name),"equipped display and positions");
        b.level=44;plan.ShowMain();plan.UpdateLayout();
        Assert(!Find<Button>(plan).Single(x=>x.Content as string=="Установить память источника").IsEnabled,"memory 44 shortcut");
        b.level=45;plan.ShowMain();plan.UpdateLayout();Press(plan,"Установить память источника");
        Assert(Application.Current.Windows.Count==1,"memory shortcut inline");
        Press(plan,"Отмена");
        plan.tab=0;plan.ShowMain();Shot(plan,"24-overview");
        plan.EditBaseMode();plan.UpdateLayout();Shot(plan,"24-base");
        var inputs=Find<TextBox>(plan).ToArray();inputs[0].Text="25";inputs[1].Text="15";inputs[2].Text="10";
        Press(plan,"Сохранить стартовые атрибуты");
        Assert(Storage.Open(d).builds[0].profile.str==25,"base overrides persist");
        b.ChangeHero(d,0,0,85);
        plan.tab=0;plan.ShowMain();Shot(plan,"25-overview");
        plan.Width=900;plan.Height=620;Shot(plan,"25-overview-small");
        plan.Width=1300;plan.Height=820;
        Console.WriteLine("OK WPF four passives, support levels, memory 44/45, editable starting attributes");
    }
}
}
#endif
