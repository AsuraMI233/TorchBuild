using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace TorchBuild {
[StructLayout(LayoutKind.Sequential)]
struct TalentBudgetInput {
    public readonly int Budget, Panel1, Panel2, Panel3, Panel4;

    public TalentBudgetInput(int budget,int panel1,int panel2,int panel3,int panel4){
        Budget=budget; Panel1=panel1; Panel2=panel2; Panel3=panel3; Panel4=panel4;
    }
}

[StructLayout(LayoutKind.Sequential)]
struct TalentBudgetResult {
    public readonly int Spent, Remaining;
    readonly int canAdd;
    public bool CanAdd {get{return canAdd!=0;}}

    public TalentBudgetResult(int spent,int remaining){
        Spent=spent; Remaining=remaining; canAdd=remaining>0?1:0;
    }
}

static class TalentBudget {
    const int MaxBatch=1000000;
    static readonly Lazy<NativeTalentBudget> initial=new Lazy<NativeTalentBudget>(NativeTalentBudget.TryLoad);
    static int disabled;
#if TEST
    internal static int LastBatchSize {get;private set;}
    internal static int LastNativeBatchSize {get;private set;}
    internal static bool NativeAvailable {get{return initial.Value!=null&&Volatile.Read(ref disabled)==0;}}
#endif

    public static TalentBudgetResult[] Evaluate(TalentBudgetInput[] inputs){
        if(inputs==null)throw new ArgumentNullException("inputs");
        if(inputs.Length>MaxBatch)throw new ArgumentOutOfRangeException("inputs","Слишком много планов в пакете.");
#if TEST
        LastBatchSize=inputs.Length;
        LastNativeBatchSize=0;
#endif
        var results=new TalentBudgetResult[inputs.Length];
        if(inputs.Length==0)return results;
        var native=Volatile.Read(ref disabled)==0?initial.Value:null;
        if(native!=null){
            int status=native.Evaluate(inputs,results);
            if(status==0){
#if TEST
                LastNativeBatchSize=inputs.Length;
#endif
                return results;
            }
            if(status==3)throw InvalidInput();
            // The DLL caught an internal error. Discard its results and
            // use the independent C# implementation for this process.
            if(status!=4)throw new InvalidOperationException("Ошибка вызова проверки бюджета, код "+status+".");
            Interlocked.Exchange(ref disabled,1);
        }
        for(int i=0;i<inputs.Length;i++)results[i]=EvaluateManaged(inputs[i]);
        return results;
    }

    static ArgumentOutOfRangeException InvalidInput(){
        return new ArgumentOutOfRangeException("inputs","Лимит и суммы панелей должны быть неотрицательными. Расход должен помещаться в Int32.");
    }

    internal static TalentBudgetResult EvaluateManaged(TalentBudgetInput input){
        if(input.Budget<0||input.Panel1<0||input.Panel2<0||input.Panel3<0||input.Panel4<0)throw InvalidInput();
        long spent=(long)input.Panel1+input.Panel2+input.Panel3+input.Panel4;
        if(spent>int.MaxValue)throw InvalidInput();
        return new TalentBudgetResult((int)spent,input.Budget-(int)spent);
    }
}

// Absolute-path loading and synchronous pinned buffers adapted from Starter.
// The runtime DLL is a companion file in the trusted application directory.
sealed class NativeTalentBudget {
    internal const string LibraryName="tli_talent_budget_v1.dll";
    const uint DllLoadDirectory=0x100, SystemDirectory=0x800;
    readonly Module module;
    readonly Batch calculate;

    internal sealed class Module : SafeHandleZeroOrMinusOneIsInvalid {
        public Module(IntPtr handle):base(true){SetHandle(handle);}
        protected override bool ReleaseHandle(){return FreeLibrary(handle);}
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr LoadLibraryExW(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
    static extern IntPtr GetProcAddress(Module handle,string name);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool FreeLibrary(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate uint Metadata();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Batch(IntPtr inputs,UIntPtr inputCount,IntPtr outputs,UIntPtr outputCount);

    internal static T Export<T>(Module module,string name) where T:class {
        var address=GetProcAddress(module,name);
        return address==IntPtr.Zero?null:(T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
    }

    NativeTalentBudget(Module module,Batch calculate){
        this.module=module;
        this.calculate=calculate;
    }

    internal static Module OpenCompanion(){
        if(IntPtr.Size!=8)return null;
        string path=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,LibraryName));
        var loaded=new Module(LoadLibraryExW(path,IntPtr.Zero,DllLoadDirectory|SystemDirectory));
        if(loaded.IsInvalid){loaded.Dispose();return null;}
        return loaded;
    }

    internal static NativeTalentBudget TryLoad(){
        var loaded=OpenCompanion();
        if(loaded==null)return null;
        bool accepted=false;
        try{
            var version=Export<Metadata>(loaded,"tli_talent_budget_abi_version_v1");
            var inputSize=Export<Metadata>(loaded,"tli_talent_budget_input_size_v1");
            var outputSize=Export<Metadata>(loaded,"tli_talent_budget_output_size_v1");
            var batch=Export<Batch>(loaded,"tli_talent_budget_batch_v1");
            if(version==null||inputSize==null||outputSize==null||batch==null||version()!=1||
                inputSize()!=Marshal.SizeOf(typeof(TalentBudgetInput))||outputSize()!=Marshal.SizeOf(typeof(TalentBudgetResult)))
                return null;
            var backend=new NativeTalentBudget(loaded,batch);
            accepted=true;
            return backend;
        }finally{
            if(!accepted)loaded.Dispose();
        }
    }

    public int Evaluate(TalentBudgetInput[] inputs,TalentBudgetResult[] outputs){
        var input=GCHandle.Alloc(inputs,GCHandleType.Pinned);
        try{
            var output=GCHandle.Alloc(outputs,GCHandleType.Pinned);
            try{
                return calculate(input.AddrOfPinnedObject(),new UIntPtr((uint)inputs.Length),
                    output.AddrOfPinnedObject(),new UIntPtr((uint)outputs.Length));
            }finally{output.Free();GC.KeepAlive(module);}
        }finally{input.Free();}
    }
}
}
