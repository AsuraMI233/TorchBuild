using System;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    void ShowVariants(){
        var original=b;
        string rootId=original.variantRootId??original.id;
        var related=lib.builds.Where(build=>build.id==rootId||build.variantRootId==rootId)
            .OrderByDescending(build=>build.id==rootId).ToArray();
        var family=Combo(related.Select(build=>(build.id==rootId?"Исходник · ":"Вариант · ")+build.name),
            Array.IndexOf(related,original));
        family.Tag="variant-related";
        var open=B("Открыть",()=>{
            if(family.SelectedIndex<0||related[family.SelectedIndex]==original)return;
            SelectBuild(related[family.SelectedIndex]);
            ShowVariants();
        });
        open.Tag="variant-open";open.IsEnabled=false;
        family.SelectionChanged+=(sender,args)=>open.IsEnabled=family.SelectedIndex>=0&&related[family.SelectedIndex]!=original;
        var name=Input(original.name.Substring(0,Math.Min(95,original.name.Length))+" · вариант",120);
        name.Tag="variant-name";
        var inventory=lib.builds.SelectMany(build=>build.gear.Select((item,slot)=>new{build,item,slot}))
            .Where(row=>row.item!=null&&row.item.refId!=null&&row.build!=original&&
                (row.build.gearCoverage==null||row.build.gearCoverage[row.slot]==null)).ToArray();
        var gear=Combo(new[]{"Оставить снаряжение"}.Concat(inventory.Select(row=>Rules.Slots[row.slot]+" · "+row.item.name+" · "+row.build.name)));
        gear.Tag="variant-gear";
        var supports=original.skills[0]==null?new MechanicDef[0]:db.mechanics.definitions.Where(def=>def.category=="support"&&
            !original.skills[0].links.Any(link=>link!=null&&link.id==def.id)&&
            Enumerable.Range(0,5).Any(slot=>original.skills[0].links[slot]==null&&db.mechanics.CanSupport(original.skills[0],def.id,slot,original,0)))
            .OrderBy(def=>def.name).ToArray();
        var support=Combo(new[]{"Оставить поддержки"}.Concat(supports.Select(def=>def.name)));
        support.Tag="variant-support";
        var level=Combo(Enumerable.Range(1,20).Select(value=>value.ToString()));
        var result=Stack();
        var status=T("",13,Gold);
        Build draft=null;
        var save=B("Сохранить именованный вариант",()=>{
            if(draft==null||!Rules.Text(name.Text.Trim(),120))return;
            draft.name=name.Text.Trim();
            status.Text=SaveNewBuild(draft)??"";
        },true);save.Tag="variant-save";save.IsEnabled=false;
        Action invalidate=()=>{draft=null;save.IsEnabled=false;result.Children.Clear();status.Text="";};
        foreach(var choice in new[]{gear,support,level})choice.SelectionChanged+=(sender,args)=>invalidate();
        var preview=B("Примерить",()=>{
            invalidate();
            var copy=Storage.Clone(original);
            if(gear.SelectedIndex>0){
                var row=inventory[gear.SelectedIndex-1];
                if(copy.level<row.item.Source(db).req){status.Text="Предмет требует более высокого уровня героя.";return;}
                copy.SetGear(row.slot,Storage.Clone(row.item));
                if(row.slot==4&&row.item.IsTwoHanded(db)&&copy.gear[9]!=null){
                    copy.SetGear(9,null);
                    status.Text="При примерке снят предмет из второй руки.";
                }
            }
            if(support.SelectedIndex>0){
                var def=supports[support.SelectedIndex-1];
                int slot=Enumerable.Range(0,5).First(index=>copy.skills[0].links[index]==null&&
                    db.mechanics.CanSupport(copy.skills[0],def.id,index,copy,0));
                copy.skills[0].links[slot]=new SupportLink{id=def.id,level=level.SelectedIndex+1};
            }
            copy.variantRootId=rootId;
            copy.id=Guid.NewGuid().ToString("N");
            if(!copy.Check(db)){status.Text="Примерка несовместима с остальным составом.";return;}
            draft=copy;
            save.IsEnabled=true;
            var damage=DamageCalculator.Evaluate(db,original,copy);
            var problem=DamageComparison.Issue(original,copy,damage[0],damage[1],null);
            result.Children.Add(Gap(T("DPS · "+string.Join(" → ",damage.Select(row=>row.Error==null?Format(row.Stats.V("dps")):"—")),14,Ink),5));
            if(problem!=null)result.Children.Add(T(problem,12,Soft));
            foreach(var build in new[]{original,copy}){
                var reserve=db.mechanics.CalculateReservation(build,db,Rules.Collect(build,db));
                result.Children.Add(Gap(T((build==original?"Исходный":"Примерка")+" · номинальный резерв жизни "+Format(reserve.hp*100)+
                    "%, маны "+Format(reserve.mana*100)+"%. "+(reserve.CostIssue??ManaReserveMeasurement.Status(build,reserve)),12,Soft),5));
            }
            AddSurvivalComparison(result,SurvivalCalculator.Evaluate(db,
                original.survival==null?SurvivalCalculator.DefaultThreat:original.survival.threat,original,copy));
        });preview.Tag="variant-preview";
        var back=Flat("К билду",ShowMain);back.Tag="variant-back";
        Page(Box(Stack(Split(T("Примерка и варианты",24,Ink,true),back),
            Gap(Col(new double[]{1,0},Gap(Field("Связанные билды",family),0,8),Gap(open,18)),8),
            related.Any(build=>build.id==rootId)?null:Gap(T("Исходник отсутствует в библиотеке.",12,Soft),5),
            Gap(Field("Имя варианта",name),8),
            Gap(Field("Снаряжение из библиотеки",gear),8),Gap(Col(new double[]{1,0},Gap(Field("Поддержка основного навыка",support),0,8),
                Field("Уровень",level)),8),Gap(Row(Gap(preview,0,8),save),9),Gap(status,6),result),14));
    }
}
}
