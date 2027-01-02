using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using GpuBuffer=Silk.NET.WebGPU.Buffer;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 自動の露出。画面の明るさの分布から、ゲームと同じ式で掛ける値を求める。
/// ゲームは時間をかけて目を慣らすが、編集画面では同じ場面がいつも同じ明るさに見えるように、慣れた後の値をすぐに使う。
/// </summary>
internal sealed unsafe partial class CubeViewport{
    // 式と定数は src/Runtime.Browser/wwwroot/scene.wgsl の meterExposure と adaptExposure に合わせる。
    // exposure は、最小と最大の EV100、露出補正、自動かどうか。補正のうち ±8 段までは、光の値に先に掛けてある。
    private const string ExposureShader="""
        @group(0) @binding(6) var<storage,read_write> bins:array<atomic<u32>,64>;
        @group(0) @binding(7) var<storage,read_write> measured:vec4f;
        @group(0) @binding(8) var<storage,read> metered:vec4f;
        @compute @workgroup_size(1) fn clear_bins() {
            for(var i=0u;i<64u;i++){atomicStore(&bins[i],0u);}
        }
        @compute @workgroup_size(8,8) fn meter(@builtin(global_invocation_id) id:vec3u) {
            let dimensions=textureDimensions(encodedScene);
            let grid=min(dimensions,vec2u(256u));
            if(any(id.xy>=grid)){return;}
            let at=vec2i((vec2f(id.xy)+.5)*vec2f(dimensions)/vec2f(grid));
            let light=max(exp2(textureLoad(encodedScene,at,0).rgb)-1,vec3f(0));
            let luminance=dot(light,vec3f(.2126,.7152,.0722))/exp2(clamp(camera.exposure.z,-8,8));
            if(luminance>0){atomicAdd(&bins[u32(clamp((log2(max(luminance,1e-10))+16)*2,0,63))],1u);}
        }
        @compute @workgroup_size(1) fn adapt() {
            var total=0.0;
            for(var i=0u;i<64u;i++){total+=f32(atomicLoad(&bins[i]));}
            // 暗い 1 割と明るい 1 割を除いて平均する。
            var before=0.0;
            var sum=0.0;
            var weight=0.0;
            for(var i=0u;i<64u;i++){
                let after=before+f32(atomicLoad(&bins[i]));
                let inside=max(0,min(after,total*.9)-max(before,total*.1));
                sum+=inside*(-16+(f32(i)+.5)*.5);
                weight+=inside;
                before=after;
            }
            if(weight<=0){return;}
            let ev=clamp(sum/weight+3,camera.exposure.x,camera.exposure.y);
            let stops=clamp(camera.exposure.z-clamp(camera.exposure.z,-8,8)-ev,-80,80);
            measured=vec4f(exp2(stops)/1.2,ev,0,0);
        }
        fn exposed(encoded:vec3f) -> vec3f {
            return (exp2(encoded)-1)*select(1.0,metered.x,camera.exposure.w>.5);
        }
        """;

    private ComputePipeline* ClearBinsPipeline;
    private ComputePipeline* MeterPipeline;
    private ComputePipeline* AdaptPipeline;
    private GpuBuffer* Bins;
    private GpuBuffer* Measured;
    private BindGroup* ClearBinsGroup;
    private BindGroup* AdaptGroup;
    private BindGroup* MeterGroup;

    private void InitExposure(WebGpuCanvasContext Context,ShaderModule* Module){
        var Api=Context.Api;
        ComputePipeline* Create(ReadOnlySpan<byte> Name){
            fixed(byte* Entry=Name){
                var Spec=new ComputePipelineDescriptor{Compute=new(){Module=Module,EntryPoint=Entry}};
                return Api.DeviceCreateComputePipeline(Context.Device,&Spec);
            }
        }
        GpuBuffer* Storage(ulong Size){
            var Spec=new BufferDescriptor{Size=Size,Usage=BufferUsage.Storage|BufferUsage.CopyDst};
            return Api.DeviceCreateBuffer(Context.Device,&Spec);
        }
        this.ClearBinsPipeline=Create("clear_bins\0"u8);
        this.MeterPipeline=Create("meter\0"u8);
        this.AdaptPipeline=Create("adapt\0"u8);
        this.Bins=Storage(256);
        this.Measured=Storage(16);
        if(this.ClearBinsPipeline==null||this.MeterPipeline==null||this.AdaptPipeline==null||this.Bins==null||this.Measured==null){
            throw new InvalidOperationException(T("WebGPU の露出の計算を準備できません。","Could not prepare the WebGPU exposure calculation.","No se pudo preparar el cálculo de exposición de WebGPU.","无法准备 WebGPU 曝光计算。","WebGPU 노출 계산을 준비할 수 없습니다."));
        }
        // 画面が真っ黒で測れないときの値。
        var Neutral=stackalloc float[]{1,0,0,0};
        Api.QueueWriteBuffer(Context.Queue,this.Measured,0,Neutral,16);
        this.ClearBinsGroup=this.ExposureGroup(Context,this.ClearBinsPipeline,false,false,true,false);
        this.AdaptGroup=this.ExposureGroup(Context,this.AdaptPipeline,true,false,true,true);
    }
    private BindGroup* ExposureGroup(WebGpuCanvasContext Context,ComputePipeline* Pipeline,bool Camera,bool Scene,bool WithBins,bool Result){
        var Api=Context.Api;
        var Layout=Api.ComputePipelineGetBindGroupLayout(Pipeline,0);
        try{
            var Entries=stackalloc BindGroupEntry[4];
            var Count=0;
            if(Camera){Entries[Count++]=new(){Binding=0,Buffer=this.Uniforms,Size=UniformSize};}
            if(Scene){Entries[Count++]=new(){Binding=1,TextureView=this.EncodedSceneView};}
            if(WithBins){Entries[Count++]=new(){Binding=6,Buffer=this.Bins,Size=256};}
            if(Result){Entries[Count++]=new(){Binding=7,Buffer=this.Measured,Size=16};}
            var Spec=new BindGroupDescriptor{Layout=Layout,EntryCount=(nuint)Count,Entries=Entries};
            var Group=Api.DeviceCreateBindGroup(Context.Device,&Spec);
            if(Group==null){throw new InvalidOperationException(T("WebGPU の露出の計算に値を渡せません。","Could not pass values to the WebGPU exposure calculation.","No se pudieron pasar valores al cálculo de exposición de WebGPU.","无法向 WebGPU 曝光计算传值。","WebGPU 노출 계산에 값을 넘길 수 없습니다."));}
            return Group;
        }finally{Api.BindGroupLayoutRelease(Layout);}
    }
    private void MeterExposure(WebGPU Api,CommandEncoder* Encoder,uint Width,uint Height){
        void Run(ComputePipeline* Pipeline,BindGroup* Group,uint X,uint Y){
            var Pass=Api.CommandEncoderBeginComputePass(Encoder,null);
            try{
                Api.ComputePassEncoderSetPipeline(Pass,Pipeline);
                Api.ComputePassEncoderSetBindGroup(Pass,0,Group,0,(uint*)null);
                Api.ComputePassEncoderDispatchWorkgroups(Pass,X,Y,1);
                Api.ComputePassEncoderEnd(Pass);
            }finally{Api.ComputePassEncoderRelease(Pass);}
        }
        Run(this.ClearBinsPipeline,this.ClearBinsGroup,1,1);
        Run(this.MeterPipeline,this.MeterGroup,(Math.Min(Width,256)+7)/8,(Math.Min(Height,256)+7)/8);
        Run(this.AdaptPipeline,this.AdaptGroup,1,1);
    }
    private void ReleaseMeterGroup(WebGPU Api){
        if(this.MeterGroup!=null){Api.BindGroupRelease(this.MeterGroup);this.MeterGroup=null;}
    }
    private void ReleaseExposure(WebGPU Api){
        this.ReleaseMeterGroup(Api);
        if(this.ClearBinsGroup!=null){Api.BindGroupRelease(this.ClearBinsGroup);this.ClearBinsGroup=null;}
        if(this.AdaptGroup!=null){Api.BindGroupRelease(this.AdaptGroup);this.AdaptGroup=null;}
        if(this.ClearBinsPipeline!=null){Api.ComputePipelineRelease(this.ClearBinsPipeline);this.ClearBinsPipeline=null;}
        if(this.MeterPipeline!=null){Api.ComputePipelineRelease(this.MeterPipeline);this.MeterPipeline=null;}
        if(this.AdaptPipeline!=null){Api.ComputePipelineRelease(this.AdaptPipeline);this.AdaptPipeline=null;}
        if(this.Bins!=null){Api.BufferRelease(this.Bins);this.Bins=null;}
        if(this.Measured!=null){Api.BufferRelease(this.Measured);this.Measured=null;}
    }
}
