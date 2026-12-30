using System;

namespace TorchBuild {
static class SurvivalMath {
    struct Pools {
        public double Life, Shield, Barrier;
    }
    struct Impact {
        public Pools Pools;
        public double After, Absorbed;
        public bool Lethal;
    }
    struct Mix {
        public double Factor, Bypass;
    }

    static double Threshold(Pools pools,Mix mix,double barrierFraction){
        if(pools.Life<=0)return 0;
        if(mix.Factor==0)return double.PositiveInfinity;
        // After the barrier, either bypass alone or the combined loss can empty life.
        double limit=Math.Min(mix.Bypass>0?pools.Life/mix.Bypass:double.PositiveInfinity,pools.Life+pools.Shield);
        double proportional=barrierFraction<1?limit/(1-barrierFraction):double.PositiveInfinity;
        double value=Math.Min(proportional,limit+pools.Barrier)/mix.Factor;
        // A computed boundary can land one representable number away from a whole hit.
        // Correct the boundary itself so all callers use the same lethal comparison.
        double integer=Math.Round(value);
        if(mix.Factor!=1&&integer>=1&&integer<9007199254740992d){
            long bits=BitConverter.DoubleToInt64Bits(integer);
            if(Math.Abs(BitConverter.DoubleToInt64Bits(value)-bits)<=1)return integer;
        }
        return value;
    }

    static Impact Take(Pools pools,Mix mix,double barrierFraction,double raw){
        double after=raw*mix.Factor, absorbed=Math.Min(pools.Barrier,after*barrierFraction);
        double remaining=after-absorbed, bypass=remaining*mix.Bypass;
        double fromShield=Math.Min(pools.Shield,Math.Max(0,remaining-bypass));
        bool lethal=raw>=Threshold(pools,mix,barrierFraction);
        return new Impact{
            After=after,Absorbed=absorbed,Lethal=lethal,
            Pools=new Pools{Life=lethal?0:Math.Max(double.Epsilon,pools.Life-(remaining-fromShield)),
                Shield=pools.Shield-fromShield,Barrier=pools.Barrier-absorbed}
        };
    }

    static Pools Recover(Pools pools,SurvivalInput row,double dt,double quiet,bool recharge){
        double charging=recharge?Math.Max(0,quiet+dt-row.Delay)-Math.Max(0,quiet-row.Delay):0;
        pools.Life=Math.Min(row.MaxLife,pools.Life+row.LifeRegen*dt);
        pools.Shield=Math.Min(row.MaxShield,pools.Shield+row.ShieldRegen*dt+row.Charge*charging);
        return pools;
    }

    static double Optional(double x){return double.IsInfinity(x)||double.IsNaN(x)?-1:x;}

    internal static double[] Calculate(SurvivalInput row){
        double raw=0, mitigated=0, bypass=0;
        int single=-1,count=0;
        for(int i=0;i<5;i++){
            if(row.Damage[i]>0){single=i;count++;}
            raw+=row.Damage[i];
            double part=row.Damage[i]*row.Mitigation[i];
            mitigated+=part;
            bypass+=part*row.Bypass[i];
        }
        var mix=count==1?new Mix{Factor=row.Mitigation[single],Bypass=row.Bypass[single]}:
            new Mix{Factor=mitigated/raw,Bypass=mitigated>0?Math.Min(1,bypass/mitigated):0};
        var blocked=new Mix{Factor=mix.Factor*(1-row.BlockRatio),Bypass=mix.Bypass};
        var initial=new Pools{Life=row.Life,Shield=row.Shield,Barrier=row.Barrier};
        double fraction=row.Dot?0:row.BarrierFraction;
        double threshold=Threshold(initial,mix,fraction);
        var noBarrier=initial;
        noBarrier.Barrier=0;
        double ehp=Threshold(noBarrier,mix,0);
        double landed=(1-row.Evade)*(1-row.Avoid), averageFactor=landed*(1-row.BlockChance*row.BlockRatio);
        var hit=Take(initial,mix,fraction,raw);
        double lethalChance=row.Dot?-1:landed*((hit.Lethal?1-row.BlockChance:0)+
            (raw>=Threshold(initial,blocked,fraction)?row.BlockChance:0));

        var stress=initial;
        double death=stress.Life<=0?0:-1,quiet=0;
        int events=0;
        var branch=row.Blocked?blocked:mix;
        for(int i=0;i<(int)Math.Ceiling(row.Duration/row.Interval)&&death<0;i++){
            double start=i*row.Interval;
            if(start>=row.Duration)break;
            double dt=Math.Min(row.Interval,row.Duration-start);
            var step=Take(stress,branch,fraction,raw*(row.Dot?dt:1));
            stress=step.Pools;
            events++;
            if(step.Lethal){death=row.Dot?start+dt:start;break;}
            if(step.After>0)quiet=0;
            stress=Recover(stress,row,dt,quiet,!row.Dot||step.After==0);
            quiet+=dt;
        }

        var output=new double[SurvivalResult.Size];
        new[]{Optional(threshold),!row.Dot&&threshold>0&&threshold<=9007199254740992d?Math.Ceiling(threshold)-1:-1,
            Optional(ehp),averageFactor>0?Optional(ehp/averageFactor):-1,
            row.Dot?-1:Optional(Threshold(initial,blocked,fraction)),lethalChance,
            hit.After,hit.Absorbed,hit.Pools.Life,hit.Pools.Shield,hit.Pools.Barrier,hit.Lethal?1d:0,
            death,events,stress.Life,stress.Shield,stress.Barrier}.CopyTo(output,0);
        for(int i=0;i<5;i++)
            output[17+i]=Optional(Threshold(initial,new Mix{Factor=row.Mitigation[i],Bypass=row.Bypass[i]},fraction));
        return output;
    }
}
}
