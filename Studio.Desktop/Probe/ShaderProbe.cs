using System.Reflection;
using System.Runtime.InteropServices;
using AIGameEngine.Studio;
using Silk.NET.Core.Native;
using Silk.NET.WebGPU;

/// <summary>
/// 3D 画面のシェーダーを、窓を出さずに GPU の部品へ渡し、誤りが無いことを確かめる。
/// 裏で描く検査は 3D 画面を動かさないので、シェーダーの誤りはここでしか見つからない。
/// </summary>
internal static unsafe class ShaderProbe{
    private static Adapter* FoundAdapter;
    private static Device* FoundDevice;
    private static readonly List<string> Errors=[];

    internal static int Run(){
        var Api=OpenApi();
        var Instance=Api.CreateInstance(null);
        var Options=new RequestAdapterOptions();
        Api.InstanceRequestAdapter(Instance,&Options,new PfnRequestAdapterCallback(static(Status,Found,Message,Data)=>FoundAdapter=Found),null);
        for(var Count=0;Count<1000&&FoundAdapter==null;Count++){Api.InstanceProcessEvents(Instance);}
        if(FoundAdapter==null){
            Console.WriteLine("GPU を使えないので、シェーダーを確かめられません。");
            return 1;
        }
        var DeviceSpec=new DeviceDescriptor();
        Api.AdapterRequestDevice(FoundAdapter,&DeviceSpec,new PfnRequestDeviceCallback(static(Status,Found,Message,Data)=>FoundDevice=Found),null);
        for(var Count=0;Count<1000&&FoundDevice==null;Count++){Api.InstanceProcessEvents(Instance);}
        if(FoundDevice==null){
            Console.WriteLine("GPU を開けないので、シェーダーを確かめられません。");
            return 1;
        }
        Api.DeviceSetUncapturedErrorCallback(FoundDevice,new PfnErrorCallback(static(Kind,Message,Data)=>Errors.Add(Marshal.PtrToStringUTF8((nint)Message)??"")),null);
        // わざと壊した文を先に渡し、誤りを見つけられることも確かめる。
        if(Compile(Api,CubeViewport.Shader+"\nfn broken() -> f32 { return missing; }")==0){
            Console.WriteLine("壊したシェーダーの誤りを、見つけられません。");
            return 1;
        }
        if(Compile(Api,CubeViewport.Shader)!=0){
            Console.WriteLine("3D 画面のシェーダーに誤りがあります。\n"+string.Join('\n',Errors));
            return 1;
        }
        Console.WriteLine("3D 画面のシェーダーに誤りはありません。");
        return 0;
    }

    /// <summary>Studio が使う描画部品は Silk.NET より新しく、値の並びが違う。Uno の中にある変換役を通す。</summary>
    private static WebGPU OpenApi(){
        var Bridge=Assembly.Load("Uno.UI.Composition.WebGpu.Init").GetTypes().Single(static Item=>Item.Name=="SilkCompatContext");
        const BindingFlags Any=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        return (WebGPU)(Bridge.GetProperty("Api",Any)?.GetValue(null)??Bridge.GetField("Api",Any)?.GetValue(null)
            ??throw new InvalidOperationException("描画部品の入口が見つかりません。"));
    }
    private static int Compile(WebGPU Api,string Text){
        Errors.Clear();
        var Source=SilkMarshal.StringToPtr(Text,NativeStringEncoding.UTF8);
        try{
            var Wgsl=new ShaderModuleWGSLDescriptor{Chain=new(){SType=SType.ShaderModuleWgslDescriptor},Code=(byte*)Source};
            var Spec=new ShaderModuleDescriptor{NextInChain=&Wgsl.Chain};
            Api.DeviceCreateShaderModule(FoundDevice,&Spec);
        }finally{SilkMarshal.Free(Source);}
        return Errors.Count;
    }
}
