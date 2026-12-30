using System;
using System.Linq;

namespace TorchBuild {
class SurvivalThreat {
    public bool dot, blocked;
    public double enemyLevel=90, duration=8, interval=1;
    public double[] damage={500,0,0,0,0};
    public double[] penetration=new double[4];
    public double[] targetResistance=new double[5];

    public bool Valid(){
        return SurvivalProfile.In(enemyLevel,1,1000)&&SurvivalProfile.In(duration,.01,600)&&
            SurvivalProfile.In(interval,.01,dot?1:600)&&(!dot||!blocked)&&
            SurvivalProfile.Vector(damage,5,0,1e15)&&damage.Sum()>0&&
            SurvivalProfile.Vector(penetration,4,0,500)&&SurvivalProfile.Vector(targetResistance,5,-400,100);
    }
}

class SurvivalProfile {
    public SurvivalThreat threat=new SurvivalThreat();
    public double life=100, shield=100, barrierFill=100, cap=60;
    public bool barrier;
    public double lifeRegen, shieldRegen, chargeDelay=2, chargeSpeed=20;
    public double? evadeChance;
    public double avoidChance, blockChance, blockRatio;
    public double[] bypass=new double[5];
    public double[] taken={100,100,100,100,100};

    internal static bool In(double x,double min,double max){return x>=min&&x<=max;}
    internal static bool Vector(double[] values,int size,double min,double max){
        return values!=null&&values.Length==size&&values.All(x=>In(x,min,max));
    }
    public bool Valid(){
        return threat!=null&&threat.Valid()&&new[]{life,shield,barrierFill,avoidChance,blockChance,blockRatio}.All(x=>In(x,0,100))&&
            (!evadeChance.HasValue||In(evadeChance.Value,0,100))&&In(cap,-500,90)&&
            In(lifeRegen,0,1e15)&&In(shieldRegen,0,1e15)&&In(chargeDelay,0,600)&&In(chargeSpeed,0,10000)&&
            Vector(bypass,5,0,100)&&Vector(taken,5,0,10000);
    }
}
}
