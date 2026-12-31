using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
static class BuildExchange {
    const string Prefix="TB1:";
    public const int Limit=4+((Storage.SeparateBuildBytes+2)/3)*4;
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static readonly string[] LocalFields={"id","notes","steamBaseline","rulesSourceBuildId","variantRootId","manaMeasurement"};

    static void ClearLocal(Dictionary<string,object> fields){
        foreach(string key in LocalFields)fields.Remove(key);
        fields["name"]="Обмен TorchBuild";
        object raw;
        if(fields.TryGetValue("scenario",out raw)){
            var scenario=raw as Dictionary<string,object>;
            if(scenario!=null){
                scenario.Remove("measurement");scenario["target"]="";scenario["conditions"]="";scenario["conditionsConfirmed"]=false;
            }
        }
    }

    internal static string Encode(Build build){
        var copy=Storage.Clone(build);
        for(int i=0;i<copy.gear.Length;i++)
            if(copy.gear[i]!=null)copy.gear[i].name=copy.gear[i].IsSteamReference()?Gear.SteamReferencePrefix+"Предмет":"Предмет";
        var fields=(Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(copy));
        ClearLocal(fields);
        var bytes=Utf8.GetBytes(Storage.Json.Serialize(fields));
        if(bytes.Length>Storage.SeparateBuildBytes)throw new InvalidDataException("Предел кода билда — 2 000 000 байт данных.");
        return Prefix+Convert.ToBase64String(bytes);
    }

    internal static Build Decode(string code,Catalog catalog){
        if(code==null||code.Length>Limit||!code.StartsWith(Prefix,StringComparison.Ordinal))
            throw new InvalidDataException("Ожидался код билда TB1 в допустимом размере.");
        var bytes=Convert.FromBase64String(code.Substring(Prefix.Length));
        if(bytes.Length>Storage.SeparateBuildBytes)throw new InvalidDataException("Предел кода билда — 2 000 000 байт данных.");
        var fields=Storage.Json.DeserializeObject(Utf8.GetString(bytes)) as Dictionary<string,object>;
        object version;
        if(fields==null||!fields.TryGetValue("version",out version)||!(version is int)||(int)version!=6)
            throw new InvalidDataException("Ожидался билд схемы 6.");
        ClearLocal(fields);
        var build=Storage.Json.ConvertToType<Build>(fields);
        if(build==null||build.gear==null||build.gear.Length!=10||!GearCoverage.Valid(build.gearCoverage))
            throw new InvalidDataException("Состав экипировки из кода недействителен.");
        for(int slot=0;slot<build.gear.Length;slot++){
            var gear=build.gear[slot];
            if(gear==null)continue;
            Item item;
            if(gear.refId==null){
                gear.name=gear.IsSteamReference()?Gear.SteamReferencePrefix+"Предмет":"Предмет";
            }else if(catalog.items.TryGetValue(gear.refId,out item)){
                gear.name=item.name;
            }else{
                build.gear[slot]=new Gear{name="Справочно · неизвестный предмет TB1"};
                if(build.gearCoverage==null)build.gearCoverage=new GearCoverageIssue[10][];
                build.gearCoverage[slot]=new[]{new GearCoverageIssue{part="Предмет",
                    reason="База из кода TB1 отсутствует в каталоге.",weaponInput=GearCoverage.IsHand(slot)}};
            }
        }
        if(!build.Check(catalog))throw new InvalidDataException("Неверная структура билда.");
        return build;
    }

    internal static Item FindItem(Catalog catalog,string text){
        if(string.IsNullOrWhiteSpace(text)||text.Length>4000)return null;
        var lines=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(line=>line.Trim());
        var exact=catalog.items.Values.Where(item=>lines.Any(line=>string.Equals(line,item.name,StringComparison.OrdinalIgnoreCase)||
            string.Equals(line,item.id,StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
        return exact.Length==1?exact[0]:null;
    }

    internal static Item[] Alternatives(Catalog catalog,Item item){
        var basis=item.gold?catalog.items[item.@base]:item;
        return catalog.items.Values.Where(value=>value!=item&&value.Fits(item.slot)&&
            (value.gold?catalog.items[value.@base]:value).pool==basis.pool)
            .OrderBy(value=>Math.Abs(value.req-item.req)).ThenBy(value=>value.name,StringComparer.Ordinal).Take(6).ToArray();
    }
}

partial class Planner {
    void ShowExchange(){ShowCodeImport(ShowMain,true);}

    void ShowCodeImport(Action back,bool exchange=false){
        var code=Input("",BuildExchange.Limit);code.Tag="exchange-code";code.AcceptsReturn=true;code.Height=90;
        code.TextWrapping=TextWrapping.Wrap;code.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        var info=T("",13,Gold);
        Build draft=null;
        var save=B("Сохранить из предпросмотра",()=>{
            if(draft!=null)info.Text=SaveNewBuild(draft)??"";
        },true);save.Tag="exchange-save";save.IsEnabled=false;
        code.TextChanged+=(sender,args)=>{draft=null;save.IsEnabled=false;info.Text="";};
        var decode=B("Предпросмотр кода",()=>{
            try{
                draft=BuildExchange.Decode(code.Text.Trim(),db);save.IsEnabled=true;
                var main=draft.skills[0];
                var hero=draft.Hero(db);
                info.Text=hero[0]+" · "+hero[draft.trait+2]+" · уровень "+draft.level+" · "+
                    (main==null?"без главного навыка":main.name)+" · предметов "+draft.gear.Count(item=>item!=null);
            }catch(Exception error){
                if(!(error is InvalidDataException||error is FormatException||error is ArgumentException||
                    error is InvalidOperationException||error is OverflowException))throw;
                draft=null;save.IsEnabled=false;info.Text="Код не удалось прочитать. Проверьте начало TB1 и полноту вставки.";
            }
        });decode.Tag="exchange-preview";
        var encode=!exchange||b==null?null:Flat("Получить код текущего билда",()=>{
            try{code.Text=BuildExchange.Encode(b);}catch(InvalidDataException error){info.Text=error.Message;}
        });
        if(encode!=null)encode.Tag="exchange-encode";
        var cancel=Flat(exchange?"Назад":"Назад к способам импорта",back);cancel.Tag="exchange-back";
        info.Tag="exchange-status";
        Page(Box(Stack(Split(T(exchange?"Обмен билдами и поиск вещей":"Импорт кода TB1",24,Ink,true),cancel),
            Gap(T("Вставьте код TB1. Он передаёт состав билда без локальных заметок, ссылок между билдами и замеров.",12,Soft),6),
            Gap(code,8),Gap(Row(encode==null?null:Gap(encode,0,8),Gap(decode,0,8),save),8),Gap(info,6),exchange?Gap(ItemExchange(),12):null),14));
    }

    FrameworkElement ItemExchange(){
        var input=Input("",4000);input.Tag="exchange-item";input.AcceptsReturn=true;input.Height=65;
        var matches=T("",13,Soft);matches.Tag="exchange-item-status";
        var price=T("",13,Soft);price.Tag="exchange-market";
        Item current=null;
        int? marketId=null;
        var market=B("Узнать справочную цену",null);market.Tag="exchange-price";market.IsEnabled=false;
        var find=B("Найти предмет и замены",()=>{
            current=BuildExchange.FindItem(db,input.Text);marketId=current==null?null:SteamLogImport.MarketItemId(current);
            market.IsEnabled=marketId.HasValue;
            matches.Text=current==null?"Точное однозначное совпадение не найдено.":
                current.name+" · "+Rules.Slots[current.slot]+" · альтернативы той же группы: "+
                string.Join(", ",BuildExchange.Alternatives(db,current).Select(item=>item.name));
            price.Text=marketId.HasValue?"Цена ещё не запрошена.":"Цена неизвестна.";
        });find.Tag="exchange-search";
        input.TextChanged+=(sender,args)=>{current=null;marketId=null;market.IsEnabled=false;matches.Text="";price.Text="";};
        market.Click+=async(sender,args)=>{
            var id=marketId;
            if(!id.HasValue)return;
            market.IsEnabled=false;price.Text="Чтение открытых цен…";
            var value=await MarketPrices.Get(id.Value);
            if(id==marketId){price.Text=value;market.IsEnabled=true;}
        };
        var link=Flat("Источник цен · TLI Companion",()=>OpenCompanion(UniqueCatalog.Docs,price));
        return Stack(Sub("Поиск по тексту предмета"),Gap(input,5),Gap(Row(Gap(find,0,8),Gap(market,0,8),link),6),
            Gap(matches,5),Gap(price,5),Gap(T("Для поиска достаточно точного названия. Роллы, регион и наличие лота не подтверждаются.",12,Soft),6));
    }
}
}
