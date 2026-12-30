"""Traceable normalized defensive scenarios, not a fully validated game simulator."""
import math
from copy import deepcopy
TYPES=("physical","lightning","cold","fire","erosion")
ELEMENTAL=TYPES[1:]
MAX=1e15

class SurvivalError(ValueError):pass

def check(ok,msg):
    if not ok:raise SurvivalError(msg)
def obj(v,label):
    check(isinstance(v,dict),label+": ожидается объект");return v
def fields(v,allowed,label):
    check(set(v)<=set(allowed.split()),label+": неизвестные поля "+str(sorted(set(v)-set(allowed.split()))))
def num(v,label,lo=0,hi=MAX):
    check(type(v) in (int,float) and lo<=v<=hi and math.isfinite(v),f"{label}: число {lo}..{hi}")
    return float(v)
def name(v,label):
    check(isinstance(v,str) and bool(v.strip()) and len(v)<=500,label+": ожидается строка")
    return v
def typemap(v,label,types,lo,hi,complete=True,default=0):
    v=obj(v,label)
    check(set(v)<=set(types),label+": неизвестный тип")
    if complete:check(set(v)==set(types),label+": нужны все типы")
    return {t:num(v.get(t,default),label+"."+t,lo,hi) for t in types}

def validate(doc):
    doc=obj(doc,"scenario")
    fields(doc,"schema name patch defender threat model unsupported","scenario")
    check(type(doc.get("schema")) is int and doc["schema"]==1,"Нужна schema=1")
    name(doc.get("name"),"name");name(doc.get("patch"),"patch")
    d=obj(doc.get("defender"),"defender")
    fields(d,"max_life life max_shield shield barrier_capacity barrier barrier_fraction shield_bypass recovery","defender")
    ml=num(d.get("max_life"),"max_life",1)
    num(d.get("life"),"life",0,ml)
    ms=num(d.get("max_shield"),"max_shield")
    num(d.get("shield"),"shield",0,ms)
    mb=num(d.get("barrier_capacity"),"barrier_capacity")
    num(d.get("barrier"),"barrier",0,mb)
    num(d.get("barrier_fraction"),"barrier_fraction",0,1)
    typemap(d.get("shield_bypass"),"shield_bypass",TYPES,0,1)
    r=obj(d.get("recovery"),"recovery")
    fields(r,"life_per_second shield_per_second charge_delay charge_per_second","recovery")
    for k in ("life_per_second","shield_per_second","charge_per_second"):num(r.get(k),k)
    num(r.get("charge_delay"),"charge_delay",0,600)
    t=obj(doc.get("threat"),"threat")
    fields(t,"id form damage enemy_level evade_chance avoid_chance block_chance block_ratio","threat")
    name(t.get("id"),"threat.id")
    check(t.get("form") in ("hit","dot"),"form: hit или dot")
    damage=typemap(t.get("damage"),"damage",TYPES,0,MAX,complete=False)
    check(sum(damage.values())>0,"Нужен положительный исходный урон")
    num(t.get("enemy_level"),"enemy_level",1,1000)
    for k in ("evade_chance","avoid_chance","block_chance","block_ratio"):num(t.get(k),k,0,1)
    if t["form"]=="dot":
        check(all(t[k]==0 for k in ("evade_chance","avoid_chance","block_chance","block_ratio")),"DoT: вероятности попадания и блока должны быть 0")
    m=obj(doc.get("model"),"model")
    mode=m.get("mode")
    check(mode in ("manual","wiki-player"),"model.mode: manual/wiki-player")
    if mode=="manual":
        fields(m,"mode multipliers","manual")
        typemap(m.get("multipliers"),"multipliers",TYPES,0,100)
    else:
        fields(m,"mode armor resistance max_resistance penetration taken_multipliers","wiki-player")
        num(m.get("armor"),"armor")
        typemap(m.get("resistance"),"resistance",ELEMENTAL,-5,10)
        typemap(m.get("max_resistance"),"max_resistance",ELEMENTAL,-5,.9)
        typemap(m.get("penetration"),"penetration",ELEMENTAL,0,5)
        typemap(m.get("taken_multipliers"),"taken_multipliers",TYPES,0,100)
    unsupported=doc.get("unsupported",[])
    check(isinstance(unsupported,list) and len(unsupported)<=100,"unsupported: ожидается массив")
    for x in unsupported:name(x,"unsupported")
    return doc

def armor_reduction(armor,level):
    return min(.8,armor/(.9*armor+3000+300*min(level,90)))

def _mitigation(doc):
    m=doc["model"];t=doc["threat"];out={}
    for k in TYPES:
        if m["mode"]=="manual":
            out[k]={"multiplier":m["multipliers"][k],"mode":"manual"}
        else:
            armor=armor_reduction(m["armor"],t["enemy_level"]) if t["form"]=="hit" else 0
            if k!="physical":armor*=.6
            resistance=min(m["resistance"][k],m["max_resistance"][k]) if k!="physical" else 0
            pen=m["penetration"][k] if k!="physical" else 0
            out[k]={"mode":"wiki-player","armor_reduction":armor,"resistance_capped":resistance,
                    "penetration":pen,"effective_resistance":resistance-pen,"taken_multiplier":m["taken_multipliers"][k],
                    "multiplier":(1-armor)*(1-resistance+pen)*m["taken_multipliers"][k]}
    return out

def _start(d):
    return {"life":float(d["life"]),"shield":float(d["shield"]),"barrier":float(d["barrier"])}

def _impact(doc,mit,raw,state,blocked=False):
    """Only a landed, non-avoided event. No random assumptions in this path."""
    t=doc["threat"];d=doc["defender"]
    after={k:raw.get(k,0)*mit[k]["multiplier"]*(1-t["block_ratio"] if blocked else 1) for k in TYPES}
    total=sum(after.values())
    # Assumption: barrier intercepts after modeled mitigation/block. Absorption
    # allocated proportionally across damage types before shield-bypass routing.
    absorbed=min(state["barrier"],total*d["barrier_fraction"]) if t["form"]=="hit" else 0
    remain_scale=1-absorbed/total if total else 1
    bypass=sum(after[k]*remain_scale*d["shield_bypass"][k] for k in TYPES)
    shield_eligible=max(0,total-absorbed-bypass)
    shield_used=min(state["shield"],shield_eligible)
    life_loss=bypass+max(0,shield_eligible-shield_used)
    life_after=max(0,state["life"]-life_loss)
    result={"raw":sum(raw.values()),"after_mitigation_block":total,"by_type":after,
            "barrier_absorbed":absorbed,"shield_bypass_damage":bypass,"shield_eligible_damage":shield_eligible,
            "shield_loss":shield_used,"life_loss_uncapped":life_loss,"life_loss":min(state["life"],life_loss),
            "remaining":{"life":life_after,"shield":max(0,state["shield"]-shield_used),"barrier":max(0,state["barrier"]-absorbed)},
            "lethal":life_loss>=state["life"]}
    return result

def _threshold(doc,mit,mix,state,blocked=False):
    if state["life"]<=0:return 0.0
    factor=sum(mix[k]*mit[k]["multiplier"] for k in TYPES)*(1-doc["threat"]["block_ratio"] if blocked else 1)
    if factor==0:return None
    # Full-pool upper bound; add margin so life depletion occurs even at
    # floating-point equality. Threshold means lethal at equality, not safe.
    hi=(state["life"]+state["shield"]+state["barrier"]+1)/factor
    if not math.isfinite(hi):return None
    lo=0.0
    for _ in range(90):
        mid=lo+(hi-lo)/2
        hit=_impact(doc,mit,{k:mix[k]*mid for k in TYPES},state,blocked)
        if hit["lethal"]:hi=mid
        else:lo=mid
    return hi

def analyze(doc):
    doc=validate(doc)
    d,t=doc["defender"],doc["threat"]
    mit=_mitigation(doc);state=_start(d)
    raw={k:float(t["damage"].get(k,0)) for k in TYPES}
    total=sum(raw.values());mix={k:v/total for k,v in raw.items()}
    unblocked=_impact(doc,mit,raw,state)
    blocked=_impact(doc,mit,raw,state,True) if t["form"]=="hit" else None
    landed=(1-t["evade_chance"])*(1-t["avoid_chance"])
    chance_block=t["block_chance"]
    lethal_probability=landed*((1-chance_block)*int(unblocked["lethal"])+chance_block*int(blocked["lethal"])) if blocked else None
    # These are unconditional expected raw event losses, not a deterministic
    # survival time. Barrier is excluded from long-run equivalence.
    expectation_factor=landed*(1-chance_block*t["block_ratio"])
    no_barrier={**state,"barrier":0}
    baseline=_threshold(doc,mit,mix,no_barrier)
    expected_pool=baseline/expectation_factor if baseline is not None and expectation_factor>0 else None
    if expected_pool is not None and not math.isfinite(expected_pool):expected_pool=None
    worst=_threshold(doc,mit,mix,state)
    block_threshold=_threshold(doc,mit,mix,state,True) if t["form"]=="hit" else None
    by_type={}
    for k in TYPES:
        one={x:float(x==k) for x in TYPES}
        by_type[k]={"unblocked_lethal_threshold":_threshold(doc,mit,one,state),
                    "blocked_lethal_threshold":_threshold(doc,mit,one,state,True) if t["form"]=="hit" else None,
                    "mitigation":mit[k]}
    warnings=list(doc.get("unsupported",[]))
    if doc["model"]["mode"]=="wiki-player":
        warnings.append("Модель брони/сопротивлений и порядок их перемножения не проверены измерениями текущего патча.")
    if state["barrier"]>0:warnings.append("Барьер расходуется после защиты/блока пропорционально типам; порядок взаимодействия с обходом щита не подтверждён.")
    if any(d["shield_bypass"].values()):warnings.append("Обход щита задан пользователем как доля каждого типа, не встроенное правило игры.")
    warnings.append("Уклонение и избегание трактуются как условно независимые; шанс блока применяется к оставшимся событиям.")
    warnings.append("Порог летальности — не гарантированный безопасный удар; EHP на основе ожидания не защищает от ваншота.")
    return {"schema":1,"scenario":doc["name"],"patch":doc["patch"],"threat_id":t["id"],"form":t["form"],
            "status":"partial" if doc.get("unsupported") else "estimate","usable_pools":state,"mitigation":mit,
            "mixed":{"unblocked_lethal_threshold":worst,"blocked_lethal_threshold":block_threshold,
                     "no_barrier_unblocked_ehp":baseline,"average_pool_equivalent_no_barrier":expected_pool,
                     "landed_damage_event_probability":landed if blocked else None,
                     "lethal_probability_one_attempt":lethal_probability,
                     "expected_post_mitigation_damage_before_barrier":unblocked["after_mitigation_block"]*expectation_factor,
                     "unblocked":unblocked,"blocked":blocked},
            "by_type":by_type,"warnings":warnings,
            "null_threshold_note":"null означает отсутствие конечного порога в данной модели (ноль множителя или численный предел); не подтверждает иммунитет."}

def _heal(doc,state,duration,quiet):
    d=doc["defender"];r=d["recovery"]
    if duration<=0:return
    charge_time=max(0,quiet+duration-r["charge_delay"])-max(0,quiet-r["charge_delay"])
    state["life"]=min(d["max_life"],state["life"]+r["life_per_second"]*duration)
    state["shield"]=min(d["max_shield"],state["shield"]+r["shield_per_second"]*duration+r["charge_per_second"]*charge_time)

def simulate(doc,*,duration,interval,branch="unblocked"):
    """Deterministic stress test: periodic landed hits OR direct continuous DoT.
    DOT is split into steps (damage then recovery); no random/proc model.
    """
    doc=validate(doc);duration=num(duration,"duration",.01,600);interval=num(interval,"interval",.01,600)
    t=doc["threat"]
    check(branch in ("unblocked","blocked"),"branch: unblocked/blocked")
    check(t["form"]!="dot" or (branch=="unblocked" and interval<=1),"DoT: interval <=1 and unblocked")
    events=math.ceil(duration/interval)
    check(events<=60000,"Слишком много шагов")
    mit=_mitigation(doc);state=_start(doc["defender"])
    trace=[];death=None;quiet=0.0;processed=0
    stride=max(1,math.ceil(events/200))
    last=0.0
    if state["life"]<=0:death=0.0
    for i in range(events):
        if death is not None:break
        start=i*interval
        if start>=duration:break
        dt=min(interval,duration-start)
        # Hit: instantaneous at start of interval; DoT: damage over dt is
        # applied at step end before recovery. No mid-step healing rescues death.
        incoming={k:t["damage"].get(k,0)*(dt if t["form"]=="dot" else 1) for k in TYPES}
        hit=_impact(doc,mit,incoming,state,branch=="blocked")
        state=hit["remaining"];processed+=1
        event_at=start+(dt if t["form"]=="dot" else 0)
        if hit["lethal"]:death=event_at;last=event_at
        else:
            if hit["after_mitigation_block"]>0:quiet=0
            if t["form"]=="dot" and hit["after_mitigation_block"]>0:
                # Continuous damage disables normal recharge, but explicit
                # unconditional regeneration still applies after each step.
                r=doc["defender"]["recovery"];d=doc["defender"]
                state["life"]=min(d["max_life"],state["life"]+r["life_per_second"]*dt)
                state["shield"]=min(d["max_shield"],state["shield"]+r["shield_per_second"]*dt)
            else:
                _heal(doc,state,dt,quiet);quiet+=dt
            last=start+dt
        if i%stride==0 or death is not None or i==events-1:
            trace.append({"time":last,**state,"event":processed})
    return {"schema":1,"scenario":doc["name"],"patch":doc["patch"],"threat_id":t["id"],
            "form":t["form"],"status":"partial" if doc.get("unsupported") else "estimate",
            "branch":branch,"duration":duration,"interval":interval,"alive":death is None,
            "time_to_death_estimate":death,"last_time":last,"events_processed":processed,"remaining":state,"trace":trace,
            "warnings":list(doc.get("unsupported",[]))+["Все удары считаются попавшими; блок принудительный при branch=blocked, не вероятностная симуляция.",
                         "Нет автоматического восстановления барьера, срабатываний на удар, leech/Regain.",
                         "DoT дискретизирован: урон до регенерации в каждом шаге, время гибели приблизительное." if t["form"]=="dot" else "Зарядка щита начинается после заданного тихого интервала; порядок событий — удар, затем восстановление."]}

def compare(before,after):
    a=analyze(before);b=analyze(after)
    check(before["patch"]==after["patch"],"Нужен одинаковый patch")
    check(all(before["threat"][k]==after["threat"][k] for k in ("id","form","damage","enemy_level")),"Нужна одинаковая исходная угроза")
    check(before["model"]["mode"]==after["model"]["mode"],"Нужна одинаковая модель защиты")
    x=a["mixed"]["unblocked_lethal_threshold"];y=b["mixed"]["unblocked_lethal_threshold"]
    return {"before":a,"after":b,"delta_unblocked_threshold":y-x if x is not None and y is not None else None,
            "delta_percent":100*(y-x)/x if x is not None and y is not None and x>0 and math.isfinite(100*(y-x)/x) else None,
            "delta_average_pool_equivalent_no_barrier":(b["mixed"]["average_pool_equivalent_no_barrier"]-a["mixed"]["average_pool_equivalent_no_barrier"]) if a["mixed"]["average_pool_equivalent_no_barrier"] is not None and b["mixed"]["average_pool_equivalent_no_barrier"] is not None else None,
            "status":"partial" if "partial" in (a["status"],b["status"]) else "estimate",
            "warning":"Сравнение порога в принятой модели, не игровой гарантийный EHP."}
