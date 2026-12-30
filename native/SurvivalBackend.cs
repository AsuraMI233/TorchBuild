using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace TorchBuild {
sealed class SurvivalInput {
    internal const int Size=33;
    public double MaxLife, Life, MaxShield, Shield, Barrier, BarrierFraction, LifeRegen, ShieldRegen, Delay, Charge;
    public double Evade, Avoid, BlockChance, BlockRatio, Duration, Interval;
    public bool Dot, Blocked;
    public double[] Damage, Mitigation, Bypass;

    public bool Valid(){
        const double max=1e15;
        return SurvivalProfile.In(MaxLife,0,max)&&SurvivalProfile.In(Life,0,MaxLife)&&
            SurvivalProfile.In(MaxShield,0,max)&&SurvivalProfile.In(Shield,0,MaxShield)&&
            SurvivalProfile.In(Barrier,0,max)&&SurvivalProfile.In(Delay,0,600)&&
            new[]{LifeRegen,ShieldRegen,Charge}.All(x=>SurvivalProfile.In(x,0,max))&&
            new[]{BarrierFraction,Evade,Avoid,BlockChance,BlockRatio}.All(x=>SurvivalProfile.In(x,0,1))&&
            SurvivalProfile.In(Duration,.01,600)&&SurvivalProfile.In(Interval,.01,Dot?1:600)&&
            (!Dot||!Blocked&&Evade==0&&Avoid==0&&BlockChance==0&&BlockRatio==0)&&
            SurvivalProfile.Vector(Damage,5,0,max)&&Damage.Sum()>0&&
            SurvivalProfile.Vector(Mitigation,5,0,1100)&&SurvivalProfile.Vector(Bypass,5,0,1);
    }

    public void Write(double[] target,int offset){
        new[]{MaxLife,Life,MaxShield,Shield,Barrier,BarrierFraction,LifeRegen,ShieldRegen,Delay,Charge,
            Evade,Avoid,BlockChance,BlockRatio,Dot?1d:0,Duration,Interval,Blocked?1d:0}.CopyTo(target,offset);
        Damage.CopyTo(target,offset+18);
        Mitigation.CopyTo(target,offset+23);
        Bypass.CopyTo(target,offset+28);
    }
}

sealed class SurvivalResult {
    internal const int Size=22;
    public readonly double? Threshold, SafeHit, Ehp, AverageEhp, BlockedThreshold, LethalProbability, Death;
    public readonly double HitAfter, Absorbed, HitLife, HitShield, HitBarrier, EndLife, EndShield, EndBarrier;
    public readonly bool HitLethal;
    public readonly int Events;
    public readonly double?[] ByType=new double?[5];
    static double? Optional(double x){return x<0?(double?)null:x;}

    public SurvivalResult(double[] data,int i){
        Threshold=Optional(data[i]);SafeHit=Optional(data[i+1]);Ehp=Optional(data[i+2]);AverageEhp=Optional(data[i+3]);
        BlockedThreshold=Optional(data[i+4]);LethalProbability=Optional(data[i+5]);
        HitAfter=data[i+6];Absorbed=data[i+7];HitLife=data[i+8];HitShield=data[i+9];HitBarrier=data[i+10];
        HitLethal=data[i+11]!=0;Death=Optional(data[i+12]);Events=(int)data[i+13];
        EndLife=data[i+14];EndShield=data[i+15];EndBarrier=data[i+16];
        for(int k=0;k<5;k++)ByType[k]=Optional(data[i+17+k]);
    }
}

static class SurvivalBackend {
    static readonly Lazy<NativeDefense> loaded=new Lazy<NativeDefense>(NativeDefense.TryLoad);
    static int disabled;
#if TEST
    internal static bool NativeAvailable {get{return loaded.Value!=null&&Volatile.Read(ref disabled)==0;}}
    internal static int LastNativeBatchSize {get;private set;}
#endif

    internal static SurvivalResult[] Evaluate(params SurvivalInput[] rows){
        if(rows==null)throw new ArgumentNullException("rows");
        if(rows.Length>64||rows.Any(x=>x==null||!x.Valid()))throw new ArgumentException("Числа защитного расчёта вне допустимого диапазона.","rows");
#if TEST
        LastNativeBatchSize=0;
#endif
        if(rows.Length==0)return new SurvivalResult[0];
        var native=Volatile.Read(ref disabled)==0?loaded.Value:null;
        if(native!=null){
            var input=new double[rows.Length*SurvivalInput.Size];
            var output=new double[rows.Length*SurvivalResult.Size];
            for(int i=0;i<rows.Length;i++)rows[i].Write(input,i*SurvivalInput.Size);
            int rc=native.Evaluate(input,output,rows.Length);
            if(rc==0){
#if TEST
                LastNativeBatchSize=rows.Length;
#endif
                return rows.Select((x,i)=>new SurvivalResult(output,i*SurvivalResult.Size)).ToArray();
            }
            if(rc==3)throw new ArgumentException("Числа защитного расчёта отклонены ABI.","rows");
            if(rc!=4)throw new InvalidOperationException("Ошибка ABI защиты, код "+rc+".");
            Interlocked.Exchange(ref disabled,1);
        }
        return rows.Select(x=>new SurvivalResult(SurvivalMath.Calculate(x),0)).ToArray();
    }

    sealed class NativeDefense {
        readonly NativeTalentBudget.Module module;
        readonly Batch batch;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate uint Metadata();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Batch(IntPtr input,UIntPtr inputCount,IntPtr output,UIntPtr outputCount);

        NativeDefense(NativeTalentBudget.Module module,Batch batch){this.module=module;this.batch=batch;}
        public static NativeDefense TryLoad(){
            var module=NativeTalentBudget.OpenCompanion();
            if(module==null)return null;
            bool accepted=false;
            try{
                var version=NativeTalentBudget.Export<Metadata>(module,"tli_survival_abi_version_v1");
                var input=NativeTalentBudget.Export<Metadata>(module,"tli_survival_input_size_v1");
                var output=NativeTalentBudget.Export<Metadata>(module,"tli_survival_output_size_v1");
                var run=NativeTalentBudget.Export<Batch>(module,"tli_survival_batch_v1");
                if(version==null||input==null||output==null||run==null||version()!=1||
                    input()!=SurvivalInput.Size*sizeof(double)||output()!=SurvivalResult.Size*sizeof(double))return null;
                var backend=new NativeDefense(module,run);
                accepted=true;
                return backend;
            }finally{if(!accepted)module.Dispose();}
        }

        public int Evaluate(double[] input,double[] output,int count){
            var source=GCHandle.Alloc(input,GCHandleType.Pinned);
            try{
                var target=GCHandle.Alloc(output,GCHandleType.Pinned);
                try{return batch(source.AddrOfPinnedObject(),new UIntPtr((uint)count),
                    target.AddrOfPinnedObject(),new UIntPtr((uint)count));}
                finally{target.Free();GC.KeepAlive(module);}
            }finally{source.Free();}
        }
    }
}
}
