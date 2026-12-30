using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TorchBuild {
[StructLayout(LayoutKind.Sequential)]
struct DamageHit {
    public double Min, Max, Factor, Increased, More, Mitigation, Crit, CritMultiplier,
        DoubleChance, Actions, Hits, HitChance, Uptime, Overlap;

    public bool Valid(){
        return In(Min,0,1e15)&&In(Max,Min,1e15)&&In(Factor,0,1000)&&In(Increased,-1,1e6)&&
            In(More,0,1e12)&&In(Mitigation,0,10)&&In(Crit,0,1)&&In(CritMultiplier,1,100)&&
            In(DoubleChance,0,1)&&In(Actions,0,1000)&&In(Hits,0,1000)&&In(HitChance,0,1)&&In(Uptime,0,1)&&In(Overlap,0,1000);
    }
    static bool In(double x,double min,double max){return x>=min&&x<=max;}
}
[StructLayout(LayoutKind.Sequential)]
struct DamageHitResult {
    public double Average, Expected, Rate, Dps;
}
static class DamageBackend {
    static readonly Lazy<NativeHit> loaded=new Lazy<NativeHit>(NativeHit.TryLoad);
    static int disabled;
#if TEST
    internal static int LastNativeBatchSize {get;private set;}
    internal static bool NativeAvailable {get{return loaded.Value!=null&&Volatile.Read(ref disabled)==0;}}
#endif

    internal static DamageHitResult Managed(DamageHit hit){
        if(!hit.Valid())throw BadInput();
        double factor=hit.Factor*(1+hit.Increased)*hit.More*hit.Mitigation;
        double average=(hit.Min*factor+hit.Max*factor)/2;
        double expected=average*(1+hit.Crit*(hit.CritMultiplier-1))*(1+hit.DoubleChance);
        double rate=hit.Actions*hit.Hits*hit.HitChance*hit.Uptime*hit.Overlap;
        return new DamageHitResult{Average=average,Expected=expected,Rate=rate,Dps=expected*rate};
    }

    static ArgumentOutOfRangeException BadInput(){
        return new ArgumentOutOfRangeException("hits","Числа попадания вне допустимого диапазона.");
    }

    public static DamageHitResult[] Evaluate(DamageHit[] hits){
        if(hits==null)throw new ArgumentNullException("hits");
        if(hits.Length>1000000)throw BadInput();
        var output=new DamageHitResult[hits.Length];
#if TEST
        LastNativeBatchSize=0;
#endif
        if(hits.Length==0)return output;
        var native=Volatile.Read(ref disabled)==0?loaded.Value:null;
        if(native!=null){
            int rc=native.Evaluate(hits,output);
            if(rc==0){
#if TEST
                LastNativeBatchSize=hits.Length;
#endif
                return output;
            }
            if(rc==3)throw BadInput();
            if(rc!=4)throw new InvalidOperationException("Ошибка ABI попадания, код "+rc+".");
            Interlocked.Exchange(ref disabled,1);
        }
        for(int i=0;i<output.Length;i++)output[i]=Managed(hits[i]);
        return output;
    }

    sealed class NativeHit {
        readonly NativeTalentBudget.Module module;
        readonly Batch batch;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate uint Metadata();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Batch(IntPtr inputs,UIntPtr inputCount,IntPtr outputs,UIntPtr outputCount);

        NativeHit(NativeTalentBudget.Module module,Batch batch){this.module=module;this.batch=batch;}
        public static NativeHit TryLoad(){
            var module=NativeTalentBudget.OpenCompanion();
            if(module==null)return null;
            bool accepted=false;
            try{
                var version=NativeTalentBudget.Export<Metadata>(module,"tli_damage_abi_version_v1");
                var input=NativeTalentBudget.Export<Metadata>(module,"tli_damage_input_size_v1");
                var output=NativeTalentBudget.Export<Metadata>(module,"tli_damage_output_size_v1");
                var batch=NativeTalentBudget.Export<Batch>(module,"tli_damage_hit_batch_v1");
                if(version==null||input==null||output==null||batch==null||version()!=1||
                    input()!=Marshal.SizeOf(typeof(DamageHit))||output()!=Marshal.SizeOf(typeof(DamageHitResult)))return null;
                var backend=new NativeHit(module,batch);
                accepted=true;
                return backend;
            }finally{if(!accepted)module.Dispose();}
        }

        public int Evaluate(DamageHit[] hits,DamageHitResult[] output){
            var inputHandle=GCHandle.Alloc(hits,GCHandleType.Pinned);
            try{
                var outputHandle=GCHandle.Alloc(output,GCHandleType.Pinned);
                try{return batch(inputHandle.AddrOfPinnedObject(),new UIntPtr((uint)hits.Length),
                    outputHandle.AddrOfPinnedObject(),new UIntPtr((uint)output.Length));}
                finally{outputHandle.Free();GC.KeepAlive(module);}
            }finally{inputHandle.Free();}
        }
    }
}
}
