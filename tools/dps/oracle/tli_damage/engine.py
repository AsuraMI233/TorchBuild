"""Pure calculation engine for normalized hit/direct-DoT scenarios.

Percentages are decimal fractions; multipliers are factors. No hidden game
defaults. Conversion paths retain their ancestry for type-specific modifiers.
"""
import math
from collections import defaultdict

TYPES = ("physical", "lightning", "cold", "fire", "erosion")
FORMS = ("hit", "dot")
MAX_COMPONENTS = 100
MAX_MODIFIERS = 1000
MAX_CONVERSIONS = 100
MAX_VALUE = 1e15

class ModelError(ValueError):
    pass

def require(test, message):
    if not test:
        raise ModelError(message)

def number(v, name, lo=0.0, hi=MAX_VALUE):
    require(type(v) in (int,float) and lo <= v <= hi and math.isfinite(v),
            f"{name}: ожидается конечное число от {lo} до {hi}")
    return float(v)

def mapping(v, name):
    require(isinstance(v,dict), f"{name}: ожидается объект")
    return v

def array(v, name, limit):
    require(isinstance(v,list) and len(v)<=limit, f"{name}: ожидается массив (макс. {limit})")
    return v

def label(v, name):
    require(isinstance(v,str) and bool(v.strip()) and len(v)<=500,
            f"{name}: ожидается непустая строка")
    return v

def fields(obj, allowed, name):
    require(not (set(obj)-set(allowed.split())), f"{name}: неизвестные поля {sorted(set(obj)-set(allowed.split()))}")

def checked(v, name):
    require(math.isfinite(v) and abs(v)<=1e100, f"{name}: переполнение")
    return v

def mean_crit(chance, multiplier):
    return 1 + chance * (multiplier-1)

def _range(v, name):
    v = array(v,name,2)
    require(len(v)==2, f"{name}: нужны min и max")
    low, high = (number(x,name) for x in v)
    require(low<=high,f"{name}: min > max")
    return low,high

def _type_map(v,name,lo,hi):
    obj=mapping(v,name)
    require(set(obj)<=set(TYPES), f"{name}: неизвестный тип урона")
    return {t:number(x,name,lo,hi) for t,x in obj.items()}

def _validate(doc):
    doc=mapping(doc,"scenario")
    fields(doc,"schema name patch conditions target components modifiers conversions unsupported","scenario")
    require(type(doc.get("schema")) is int and doc["schema"]==1,"Нужна schema=1")
    label(doc.get("name"),"name")
    label(doc.get("patch"),"patch")
    conditions=mapping(doc.get("conditions",{}),"conditions")
    for k,v in conditions.items():
        label(k,"condition"); require(v is None or type(v) is bool, "Условие: true/false/null")
    target=mapping(doc.get("target"),"target")
    fields(target,"id mitigation_by_type resistance penetration armor_model armor","target")
    label(target.get("id"),"target.id")
    # Mitigation modes are mutually exclusive. Effective damage reduction can
    # include all target mechanics in manual mode without double counting.
    manual="mitigation_by_type" in target
    require(not (manual and set(target)&{"resistance","penetration","armor_model","armor"}),
            "Не смешивайте ручное снижение урона с моделью сопротивлений")
    if manual:
        _type_map(target["mitigation_by_type"],"mitigation_by_type",-5,1)
    else:
        _type_map(target.get("resistance",{}),"resistance",-5,1)
        _type_map(target.get("penetration",{}),"penetration",0,5)
        require(target.get("armor_model") in ("none","wiki-monster-hit"),"Укажите armor_model")
        if target["armor_model"]=="wiki-monster-hit":
            number(target.get("armor"),"armor")
        else:
            require("armor" not in target,"armor допустим только с wiki-monster-hit")
    comps=array(doc.get("components"),"components",MAX_COMPONENTS)
    require(bool(comps),"Нужен хотя бы один компонент")
    ids=set()
    for c in comps:
        c=mapping(c,"component")
        fields(c,"id form tags base skill_multiplier actions_per_second hits_per_action hit_chance crit_chance crit_multiplier double_chance uptime overlap","component")
        cid=label(c.get("id"),"component.id"); require(cid not in ids,"Повторный component.id"); ids.add(cid)
        form=c.get("form"); require(form in FORMS,"Поддерживаются hit и direct dot")
        tags=array(c.get("tags",[]),"tags",50)
        for t in tags: label(t,"tag")
        base=mapping(c.get("base"),"base")
        require(bool(base) and set(base)<=set(TYPES),"base: неизвестный или пустой тип")
        for t,v in base.items(): _range(v,f"base.{t}")
        number(c.get("skill_multiplier"),"skill_multiplier",0,1000)
        number(c.get("uptime"),"uptime",0,1)
        hit_fields={"actions_per_second","hits_per_action","hit_chance","crit_chance","crit_multiplier","double_chance","overlap"}
        if form=="hit":
            for k,hi in (("actions_per_second",1000),("hits_per_action",1000),("hit_chance",1),("crit_chance",1),("crit_multiplier",100),("double_chance",1),("overlap",1)):
                number(c.get(k),k,0,hi)
            require(c["crit_multiplier"]>=1,"crit_multiplier >= 1")
        else:
            require(not (set(c)&hit_fields),"Dot: не задавайте крит/частоту/попадания; base уже DPS")
    mods=array(doc.get("modifiers",[]),"modifiers",MAX_MODIFIERS)
    seen=set()
    for m in mods:
        m=mapping(m,"modifier")
        fields(m,"id source evidence kind value group damage_types forms tags components condition","modifier")
        mid=label(m.get("id"),"modifier.id")
        require(mid not in seen,"Повторный modifier.id"); seen.add(mid)
        label(m.get("source"),"modifier.source")
        require(m.get("evidence") in ("documented","measured","assumed"),"Нужен evidence")
        kind=m.get("kind"); require(kind in ("increased","more","taken_increased","taken_more"),"Неизвестный kind")
        number(m.get("value"),"modifier.value",-1,1000)
        if kind in ("more","taken_more"):
            label(m.get("group"),"modifier.group")
        else:
            require("group" not in m,"group только для more/taken_more")
        for key,allowed in (("damage_types",set(TYPES)),("forms",set(FORMS)),("components",ids)):
            if key in m:
                vals=array(m[key],key,MAX_COMPONENTS)
                for x in vals: require(isinstance(x,str) and x in allowed,f"{key}: неизвестный селектор")
        for t in array(m.get("tags",[]),"modifier.tags",50): label(t,"modifier.tag")
        if "condition" in m: label(m["condition"],"modifier.condition")
    conv=array(doc.get("conversions",[]),"conversions",MAX_CONVERSIONS)
    seen=set()
    for rule in conv:
        rule=mapping(rule,"conversion")
        fields(rule,"id source evidence from to fraction components","conversion")
        rid=label(rule.get("id"),"conversion.id"); require(rid not in seen,"Повторный conversion.id"); seen.add(rid)
        label(rule.get("source"),"conversion.source")
        require(rule.get("evidence") in ("documented","measured","assumed"),"Нужен evidence")
        a,b=rule.get("from"),rule.get("to")
        require(a in TYPES and b in TYPES and TYPES.index(a)<TYPES.index(b),"Конверсия только в порядке physical→lightning→cold→fire→erosion")
        number(rule.get("fraction"),"fraction",0,1)
        for cid in array(rule.get("components",[]),"conversion.components",MAX_COMPONENTS):
            require(isinstance(cid,str) and cid in ids,"Неизвестный component.id в conversion")
        if "components" in rule:
            require(all(c["form"]=="hit" for c in comps if c["id"] in rule["components"]),
                    "Конверсия прямого DoT не поддерживается")
    for x in array(doc.get("unsupported",[]),"unsupported",200): label(x,"unsupported")
    return doc

def _packets(component, conversions):
    # Each tuple is (ancestry, min, max). Process damage in ascending order.
    waiting=defaultdict(list)
    for t,v in component["base"].items():
        waiting[t].append(((t,),float(v[0]),float(v[1])))
    result=[]; trace=[]
    for t in TYPES:
        rules=[r for r in conversions if component["form"]=="hit" and r["from"]==t
               and ("components" not in r or component["id"] in r["components"])]
        total=sum(r["fraction"] for r in rules); divisor=max(1,total)
        for path,lo,hi in waiting[t]:
            rem=max(0.0,1-total/divisor)
            if rem>0: result.append((path,lo*rem,hi*rem))
            for r in rules:
                f=r["fraction"]/divisor
                if f>0:
                    waiting[r["to"]].append((path+(r["to"],),lo*f,hi*f))
                    trace.append({"id":r["id"],"path":list(path+(r["to"],)),"effective_fraction":f,"raw_fraction":r["fraction"],"base_min":lo*f,"base_max":hi*f,"source":r["source"],"evidence":r["evidence"]})
            require(sum(len(x) for x in waiting.values())+len(result)<20000,"Слишком сложная конверсия")
    return result,trace

def _match(mod,c,path):
    if "components" in mod and c["id"] not in mod["components"]: return False
    if "forms" in mod and c["form"] not in mod["forms"]: return False
    if "tags" in mod and not set(mod["tags"])<=set(c.get("tags",[])): return False
    if "damage_types" in mod:
        # Defensive modifiers use final type only, offensive modifiers use ancestry.
        allowed=(path[-1],) if mod["kind"].startswith("taken_") else path
        if not set(mod["damage_types"]).intersection(allowed): return False
    return True

def _mitigation(target,t,form):
    if "mitigation_by_type" in target:
        d=target["mitigation_by_type"].get(t)
        if d is None: return 1,{"mode":"manual","type":t,"unknown":True}
        return 1-d,{"mode":"manual","type":t,"reduction":d}
    armor=0.0
    if target["armor_model"]=="wiki-monster-hit" and form=="hit":
        a=target["armor"]
        armor=min(.8,a/(.9*a+30000))*(1 if t=="physical" else .6)
    # Physical resistance is not modeled as ordinary elemental resistance.
    res=(0.0 if form=="hit" and target["armor_model"]=="wiki-monster-hit" else target.get("resistance",{}).get(t)) if t=="physical" else target.get("resistance",{}).get(t)
    if res is None:
        return 1-armor,{"mode":"resistance","type":t,"armor_reduction":armor,"unknown":True}
    pen=0.0 if t=="physical" and form=="hit" and target["armor_model"]=="wiki-monster-hit" else target.get("penetration",{}).get(t,0.0)
    return (1-(res-pen))*(1-armor),{"mode":"resistance","type":t,
            "resistance":res,"penetration":pen,"effective_resistance":res-pen,"armor_reduction":armor}

def calculate(doc):
    doc=_validate(doc)
    warnings=list(doc.get("unsupported",[]))
    unknown=set()
    applied=set()
    assumed=set()
    components=[]
    total=0.0
    for c in doc["components"]:
        packets,conversion_trace=_packets(c,doc.get("conversions",[]))
        for tr in conversion_trace:
            if tr["evidence"]=="assumed": assumed.add(tr["id"])
        ctotal=0.0; rows=[]
        for path,lo,hi in packets:
            inc=0.0; taken=0.0; groups=defaultdict(float); taken_groups=defaultdict(float); terms=[]
            for m in doc.get("modifiers",[]):
                if not _match(m,c,path): continue
                cond=doc.get("conditions",{}).get(m["condition"]) if "condition" in m else True
                status="applied" if cond is True else "inactive" if cond is False else "unknown-condition"
                terms.append({"id":m["id"],"kind":m["kind"],"value":m["value"],"group":m.get("group"),"source":m["source"],"evidence":m["evidence"],"status":status})
                if cond is None: unknown.add(m["id"])
                if cond is not True: continue
                applied.add(m["id"])
                if m["evidence"]=="assumed": assumed.add(m["id"])
                kind=m["kind"]
                if kind=="increased": inc+=m["value"]
                elif kind=="taken_increased": taken+=m["value"]
                elif kind=="more": groups[m["group"]]+=m["value"]
                else: taken_groups[m["group"]]+=m["value"]
            # Pool floors are explicit approximation; warn if reached.
            raw_factors={"increased":1+inc,"taken_increased":1+taken}
            for k,v in groups.items(): raw_factors["more:"+k]=1+v
            for k,v in taken_groups.items(): raw_factors["taken_more:"+k]=1+v
            if any(v<0 for v in raw_factors.values()): warnings.append("Отрицательный пул ограничен нулём: "+c["id"])
            factors={k:max(0,v) for k,v in raw_factors.items()}
            mitigation,defense=_mitigation(doc["target"],path[-1],c["form"])
            if defense.get("unknown"): unknown.add("target:"+path[-1])
            scalar=checked(c["skill_multiplier"]*math.prod(factors.values())*mitigation,"damage multiplier")
            minimum=checked(lo*scalar,"minimum"); maximum=checked(hi*scalar,"maximum")
            average=(minimum+maximum)/2
            if c["form"]=="hit":
                crit=mean_crit(c["crit_chance"],c["crit_multiplier"])
                double=1+c["double_chance"]
                frequency=c["actions_per_second"]*c["hits_per_action"]*c["hit_chance"]*c["overlap"]*c["uptime"]
            else:
                crit=double=1.0; frequency=c["uptime"]
            dps=checked(average*crit*double*frequency,"DPS")
            ctotal=checked(ctotal+dps,"component DPS")
            rows.append({"type":path[-1],"conversion_path":list(path),"base_min":lo,"base_max":hi,
                "skill_multiplier":c["skill_multiplier"],"factors":factors,"defense":defense,
                "mitigation_multiplier":mitigation,"noncrit_min":minimum,"noncrit_max":maximum,
                "average_before_crit":average,"crit_expected_multiplier":crit,"double_expected_multiplier":double,
                "effective_rate":frequency,"dps":dps,"modifiers":terms})
        total=checked(total+ctotal,"total DPS")
        components.append({"id":c["id"],"form":c["form"],"dps":ctotal,"packets":rows,"conversion_trace":conversion_trace})
    if unknown: warnings.append("Неизвестные условия/защита исключены либо приняты нейтральными: "+", ".join(sorted(unknown)))
    if assumed: warnings.append("Допущения: "+", ".join(sorted(assumed)))
    if doc["target"].get("armor_model")=="wiki-monster-hit": warnings.append("Модель брони монстра по wiki не подтверждена измерениями текущего патча.")
    unmatched=sorted(set(m["id"] for m in doc.get("modifiers",[]))-applied)
    return {"schema":1,"scenario":doc["name"],"patch":doc["patch"],"target":doc["target"]["id"],
            "status":"partial" if unknown or doc.get("unsupported") else "estimate",
            "modeled_dps":total,"components":components,"warnings":list(dict.fromkeys(warnings)),
            "unapplied_modifier_ids":unmatched,"unknown_ids":sorted(unknown),"assumed_ids":sorted(assumed),
            "model_notes":["Не игровой DPS: нормализованная модель, проверенная только на синтетических примерах.",
                           "Крит и двойной урон считаются независимыми; частота и overlap заданы пользователем.",
                           "DoT base означает DPS до множителей, а не урон за одно применение."]}

def compare(before,after):
    a=calculate(before); b=calculate(after)
    require(before["patch"]==after["patch"],"Сравнивайте одинаковый патч")
    require({k:v for k,v in before["target"].items() if k!="penetration"}=={k:v for k,v in after["target"].items() if k!="penetration"},"Сравнивайте одинаковые условия цели")
    require(before.get("conditions",{})==after.get("conditions",{}),"Сравнивайте одинаковые условия")
    d=b["modeled_dps"]-a["modeled_dps"]
    return {"before":a,"after":b,"delta_dps":d,"delta_percent":100*d/a["modeled_dps"] if a["modeled_dps"] else None,
            "status":"partial" if "partial" in (a["status"],b["status"]) else "estimate",
            "warning":"Разница только по смоделированным компонентам; не гарантия прироста в игре."}
