import copy
import math
import unittest
from tli_damage import calculate, compare, ModelError

def hit():
    return {"id":"a","form":"hit","tags":["attack"],"base":{"physical":[100,100]},
            "skill_multiplier":1,"actions_per_second":1,"hits_per_action":1,
            "hit_chance":1,"crit_chance":0,"crit_multiplier":1.5,"double_chance":0,"uptime":1,"overlap":1}

def scenario():
    return {"schema":1,"name":"test","patch":"synthetic","target":{"id":"dummy","mitigation_by_type":{"physical":0,"fire":0,"lightning":0,"cold":0,"erosion":0}},
            "components":[hit()],"modifiers":[],"conversions":[],"conditions":{},"unsupported":[]}

def mod(id,value,kind="increased",**kwargs):
    return {"id":id,"kind":kind,"value":value,"source":"test","evidence":"assumed",**kwargs}

def conv(id,a,b,f):
    return {"id":id,"from":a,"to":b,"fraction":f,"source":"test","evidence":"assumed"}

class EngineTest(unittest.TestCase):
    def assertDPS(self,d,n):
        self.assertAlmostEqual(calculate(d)["modeled_dps"],n,places=8)
    def test_base(self): self.assertDPS(scenario(),100)
    def test_range(self):
        d=scenario(); d["components"][0]["base"]={"physical":[50,150]}; self.assertDPS(d,100)
    def test_additive(self):
        d=scenario(); d["modifiers"]=[mod("a",.2),mod("b",.3)]; self.assertDPS(d,150)
    def test_independent_more(self):
        d=scenario(); d["modifiers"]=[mod("a",.2,"more",group="a"),mod("b",.3,"more",group="b")]; self.assertDPS(d,156)
    def test_grouped_more(self):
        d=scenario(); d["modifiers"]=[mod("a",.2,"more",group="same"),mod("b",.3,"more",group="same")]; self.assertDPS(d,150)
    def test_crit(self):
        d=scenario(); d["components"][0].update(crit_chance=.25,crit_multiplier=2); self.assertDPS(d,125)
    def test_rate(self):
        d=scenario(); d["components"][0].update(actions_per_second=3,hits_per_action=2,hit_chance=.5,overlap=.5,uptime=.5,double_chance=.2)
        self.assertDPS(d,90)
    def test_target(self):
        d=scenario(); d["target"]["mitigation_by_type"]["physical"]=.2; self.assertDPS(d,80)
    def test_res_pen(self):
        d=scenario(); d["components"][0]["base"]={"fire":[100,100]}
        d["target"]={"id":"dummy","resistance":{"fire":.4},"penetration":{"fire":.1},"armor_model":"none"}; self.assertDPS(d,70)
    def test_monster_armor(self):
        d=scenario(); d["target"]={"id":"dummy","resistance":{},"armor":30000,"armor_model":"wiki-monster-hit"}
        self.assertDPS(d,100*(1-30000/57000))
    def test_conversion(self):
        d=scenario(); d["conversions"]=[conv("a","physical","fire",.5)]; d["target"]["mitigation_by_type"]["fire"]=.5; self.assertDPS(d,75)
    def test_conversion_overcap(self):
        d=scenario(); d["conversions"]=[conv("a","physical","fire",.6),conv("b","physical","cold",.6)]
        r=calculate(d); self.assertAlmostEqual(r["modeled_dps"],100); self.assertEqual(len(r["components"][0]["packets"]),2)
    def test_ancestry_no_double_count(self):
        d=scenario(); d["conversions"]=[conv("a","physical","fire",1)]
        d["modifiers"]=[mod("a",.2,damage_types=["physical","fire"]),mod("b",.3,damage_types=["fire"])]
        self.assertDPS(d,150)
    def test_chain(self):
        d=scenario(); d["conversions"]=[conv("a","physical","cold",1),conv("b","cold","fire",1)]
        d["modifiers"]=[mod("a",.5,damage_types=["cold"])]; self.assertDPS(d,150)
        self.assertEqual(calculate(d)["components"][0]["packets"][0]["conversion_path"],["physical","cold","fire"])
    def test_reverse_conversion(self):
        d=scenario(); d["conversions"]=[conv("a","fire","physical",1)]
        with self.assertRaises(ModelError): calculate(d)
    def test_target_type_only(self):
        d=scenario(); d["conversions"]=[conv("a","physical","fire",1)]
        d["modifiers"]=[mod("a",.5,"taken_increased",damage_types=["physical"])]
        self.assertDPS(d,100)
    def test_unknown_condition(self):
        d=scenario(); d["modifiers"]=[mod("a",.5,condition="buff")]
        r=calculate(d); self.assertEqual(r["status"],"partial"); self.assertEqual(r["unknown_ids"],["a"]); self.assertDPS(d,100)
        d["conditions"]["buff"]=True; self.assertDPS(d,150)
        d["conditions"]["buff"]=False; self.assertDPS(d,100)
    def test_unknown_target(self):
        d=scenario(); d["target"]["mitigation_by_type"]={}; self.assertEqual(calculate(d)["status"],"partial")
    def test_unsupported(self):
        d=scenario(); d["unsupported"]=["wilt"]; self.assertEqual(calculate(d)["status"],"partial")
    def test_dot(self):
        d=scenario(); d["components"]=[{"id":"dot","form":"dot","base":{"fire":[100,100]},"skill_multiplier":1,"uptime":.5}]
        d["conversions"]=[conv("a","fire","erosion",1)]
        self.assertDPS(d,50)
    def test_dot_reject_crit(self):
        d=scenario(); d["components"][0]["form"]="dot"
        with self.assertRaises(ModelError): calculate(d)
    def test_compare(self):
        a=scenario(); b=copy.deepcopy(a); b["modifiers"]=[mod("a",.2)]
        self.assertAlmostEqual(compare(a,b)["delta_percent"],20)
    def test_compare_patch(self):
        a=scenario(); b=copy.deepcopy(a); b["patch"]="different"
        with self.assertRaises(ModelError): compare(a,b)
    def test_compare_target(self):
        a=scenario(); b=copy.deepcopy(a); b["target"]["mitigation_by_type"]["physical"]=.3
        with self.assertRaises(ModelError): compare(a,b)
    def test_compare_zero(self):
        a=scenario(); a["components"][0]["uptime"]=0
        self.assertIsNone(compare(a,scenario())["delta_percent"])
    def test_duplicate_modifier(self):
        d=scenario(); d["modifiers"]=[mod("a",.2),mod("a",.3)]
        with self.assertRaises(ModelError): calculate(d)
    def test_invalid_probability(self):
        d=scenario(); d["components"][0]["crit_chance"]=2
        with self.assertRaises(ModelError): calculate(d)
    def test_nan(self):
        d=scenario(); d["components"][0]["skill_multiplier"]=math.nan
        with self.assertRaises(ModelError): calculate(d)
    def test_unknown_fields(self):
        d=scenario(); d["components"][0]["typo"]=123
        with self.assertRaises(ModelError): calculate(d)
    def test_trace_conservation(self):
        d=scenario(); d["conversions"]=[conv("a","physical","fire",.25)]
        r=calculate(d); packets=r["components"][0]["packets"]
        self.assertAlmostEqual(sum(p["base_min"] for p in packets),100)
        self.assertAlmostEqual(sum(p["dps"] for p in packets),r["modeled_dps"])
    def test_no_mutation(self):
        d=scenario(); snapshot=copy.deepcopy(d); calculate(d); self.assertEqual(d,snapshot)

if __name__=="__main__": unittest.main()
