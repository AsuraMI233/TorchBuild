import unittest,copy,math
from tli_survival.engine import analyze,simulate,compare,SurvivalError,TYPES,armor_reduction
def scenario():
    return {"schema":1,"name":"fixture","patch":"synthetic",
      "defender":{"max_life":1000,"life":1000,"max_shield":500,"shield":500,
        "barrier_capacity":0,"barrier":0,"barrier_fraction":0,"shield_bypass":{t:0 for t in TYPES},
        "recovery":{"life_per_second":0,"shield_per_second":0,"charge_delay":2,"charge_per_second":0}},
      "threat":{"id":"enemy","form":"hit","damage":{"physical":100},"enemy_level":90,
        "evade_chance":0,"avoid_chance":0,"block_chance":0,"block_ratio":0},
      "model":{"mode":"manual","multipliers":{t:1 for t in TYPES}},"unsupported":[]}
def threshold(d):return analyze(d)["mixed"]["unblocked_lethal_threshold"]
class Tests(unittest.TestCase):
    def close(self,a,b):self.assertAlmostEqual(a,b,places=7)
    def test_base_pools(self):self.close(threshold(scenario()),1500)
    def test_mitigation(self):
        d=scenario();d["model"]["multipliers"]["physical"]=.5;self.close(threshold(d),3000)
    def test_negative_resistance_equivalent(self):
        d=scenario();d["model"]["multipliers"]["physical"]=1.5;self.close(threshold(d),1000)
    def test_mixed(self):
        d=scenario();d["threat"]["damage"]={"physical":100,"fire":100};d["model"]["multipliers"]["fire"]=.5
        self.close(threshold(d),2000)
    def test_partial_shield_bypass(self):
        d=scenario();d["defender"]["shield_bypass"]["physical"]=.8
        self.close(threshold(d),1250)
    def test_full_shield_bypass(self):
        d=scenario();d["defender"]["shield_bypass"]["physical"]=1;self.close(threshold(d),1000)
    def test_barrier_capacity(self):
        d=scenario();d["defender"].update(barrier_capacity=300,barrier=300,barrier_fraction=.5)
        self.close(threshold(d),1800)
    def test_barrier_fraction_limits_absorb(self):
        d=scenario();d["defender"].update(barrier_capacity=10000,barrier=10000,barrier_fraction=.5)
        self.close(threshold(d),3000)
    def test_lethal_equality(self):
        d=scenario();d["threat"]["damage"]={"physical":1500}
        self.assertTrue(analyze(d)["mixed"]["unblocked"]["lethal"])
    def test_block_threshold(self):
        d=scenario();d["threat"].update(block_chance=.4,block_ratio=.5)
        r=analyze(d)["mixed"];self.close(r["unblocked_lethal_threshold"],1500);self.close(r["blocked_lethal_threshold"],3000)
    def test_avoid_not_guaranteed(self):
        d=scenario();d["threat"]["evade_chance"]=.5;d["threat"]["damage"]={"physical":2000}
        r=analyze(d)["mixed"];self.close(r["unblocked_lethal_threshold"],1500);self.close(r["average_pool_equivalent_no_barrier"],3000)
        self.close(r["lethal_probability_one_attempt"],.5)
    def test_probability_both(self):
        d=scenario();d["threat"].update(damage={"physical":2000},evade_chance=.2,avoid_chance=.25,block_chance=.5,block_ratio=.5)
        self.close(analyze(d)["mixed"]["lethal_probability_one_attempt"],.3)
    def test_zero_multiplier(self):
        d=scenario();d["model"]["multipliers"]["physical"]=0;self.assertIsNone(threshold(d))
    def test_block_full(self):
        d=scenario();d["threat"].update(block_chance=1,block_ratio=1)
        self.assertIsNone(analyze(d)["mixed"]["blocked_lethal_threshold"])
    def test_armor(self):
        self.close(armor_reduction(30000,90),30000/57000)
        self.close(armor_reduction(1e12,90),.8)
        self.close(armor_reduction(30000,100),armor_reduction(30000,90))
    def wiki(self):
        d=scenario();d["model"]={"mode":"wiki-player","armor":30000,"resistance":{t:.8 for t in TYPES[1:]},
          "max_resistance":{t:.6 for t in TYPES[1:]},"penetration":{t:.1 for t in TYPES[1:]},"taken_multipliers":{t:1 for t in TYPES}}
        return d
    def test_res_cap_pen(self):
        r=analyze(self.wiki())["mitigation"]["fire"]
        self.close(r["effective_resistance"],.5);self.close(r["multiplier"],(1-.6*30000/57000)*.5)
    def test_dot_no_armor_barrier(self):
        d=self.wiki();d["threat"].update(form="dot",damage={"fire":100});d["defender"].update(barrier_capacity=100,barrier=100,barrier_fraction=1)
        r=analyze(d);self.close(r["mitigation"]["fire"]["armor_reduction"],0)
        self.close(r["mixed"]["unblocked"]["barrier_absorbed"],0);self.assertIsNone(r["mixed"]["blocked"])
    def test_dot_reject_block(self):
        d=scenario();d["threat"].update(form="dot",block_chance=.2)
        with self.assertRaises(SurvivalError):analyze(d)
    def test_comparison(self):
        a=scenario();b=copy.deepcopy(a);b["defender"].update(life=1500,max_life=1500)
        self.close(compare(a,b)["delta_unblocked_threshold"],500)
    def test_compare_defensive_odds(self):
        a=scenario();b=copy.deepcopy(a);b["threat"]["evade_chance"]=.5
        r=compare(a,b);self.close(r["delta_unblocked_threshold"],0);self.close(r["delta_average_pool_equivalent_no_barrier"],1500)
    def test_compare_different_threat(self):
        a=scenario();b=copy.deepcopy(a);b["threat"]["damage"]={"fire":100}
        with self.assertRaises(SurvivalError):compare(a,b)
    def test_partial(self):
        d=scenario();d["unsupported"]=["injury buffer"];self.assertEqual(analyze(d)["status"],"partial")
    def test_sim_death(self):
        d=scenario();d["threat"]["damage"]={"physical":500}
        r=simulate(d,duration=10,interval=1);self.assertFalse(r["alive"]);self.close(r["time_to_death_estimate"],2)
    def test_sim_regen(self):
        d=scenario();d["threat"]["damage"]={"physical":100};d["defender"]["recovery"]["life_per_second"]=100
        d["defender"].update(max_shield=0,shield=0)
        r=simulate(d,duration=10,interval=1);self.assertTrue(r["alive"]);self.close(r["remaining"]["life"],1000)
    def test_sim_charge_delay(self):
        d=scenario();d["threat"]["damage"]={"physical":300};d["defender"]["recovery"]["charge_per_second"]=100
        r=simulate(d,duration=3,interval=3);self.close(r["remaining"]["shield"],300)
    def test_sim_charge_resets(self):
        d=scenario();d["threat"]["damage"]={"physical":100};d["defender"]["recovery"]["charge_per_second"]=100
        r=simulate(d,duration=2,interval=1);self.close(r["remaining"]["shield"],300)
    def test_sim_dot_recharge_off(self):
        d=scenario();d["threat"].update(form="dot",damage={"physical":100});d["defender"]["recovery"]["charge_per_second"]=200
        r=simulate(d,duration=3,interval=.1);self.close(r["remaining"]["shield"],200)
    def test_sim_barrier_not_refreshed(self):
        d=scenario();d["threat"]["damage"]={"physical":100};d["defender"].update(barrier_capacity=50,barrier=50,barrier_fraction=1)
        r=simulate(d,duration=2,interval=1);self.close(r["remaining"]["barrier"],0);self.close(r["remaining"]["shield"],350)
    def test_zero_life(self):
        d=scenario();d["defender"]["life"]=0;self.assertEqual(simulate(d,duration=1,interval=1)["time_to_death_estimate"],0)
    def test_bad_values(self):
        for k,v in [("block_ratio",1.01),("evade_chance",math.nan)]:
            d=scenario();d["threat"][k]=v
            with self.assertRaises(SurvivalError):analyze(d)
    def test_missing_type(self):
        d=scenario();del d["model"]["multipliers"]["fire"]
        with self.assertRaises(SurvivalError):analyze(d)
    def test_no_mutation(self):
        d=scenario();before=copy.deepcopy(d);analyze(d);simulate(d,duration=1,interval=1);self.assertEqual(d,before)
    def test_conservation(self):
        d=scenario();d["threat"]["damage"]={"physical":1000,"fire":1000};d["defender"].update(barrier_capacity=300,barrier=300,barrier_fraction=.4)
        d["defender"]["shield_bypass"]["fire"]=.5
        r=analyze(d)["mixed"]["unblocked"]
        self.close(r["after_mitigation_block"],r["barrier_absorbed"]+r["shield_loss"]+r["life_loss_uncapped"])

if __name__=="__main__":unittest.main()
