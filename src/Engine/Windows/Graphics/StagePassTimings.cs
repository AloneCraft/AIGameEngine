using System.Diagnostics;
using System.Globalization;
using System.Text;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.Windows.Windows;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Graphics.D3D12;
/// <summary>
/// 1 フレームの段ごとの時間を、GPU と CPU で測る（診断用）。環境変数 <see cref="FileVariable"/> にファイルを書いたときだけ作る。
/// GPU の時間は、同じフレームの枠がまた回ってきたときに待たずに読む。<see cref="FramesVariable"/> のフレームごとに、平均をファイルへ足す。
/// </summary>
internal sealed unsafe class StagePassTimings:IDisposable{
    internal const string FileVariable="CGE_PASS_TIMINGS";
    /// <summary>平均するフレームの数。省くと 60。1 なら、1 フレームごとの値になる。</summary>
    internal const string FramesVariable="CGE_PASS_TIMINGS_FRAMES";
    private const int MaximumMarks=64;
    private readonly string Path;
    private readonly float GpuMilliseconds;
    private readonly StageFeedbackReadback Readback;
    private readonly List<string>[]Names;
    private readonly Dictionary<string,(float Gpu,float Cpu)>Totals=[];
    private readonly List<string>Order=[];
    private readonly int FramesPerReport;
    private ID3D12QueryHeap*Heap;
    private IDXGIAdapter3*Adapter;
    private long LastCpu;
    private int Frames;
    private uint Frame;
    private string Label=string.Empty;

    internal static StagePassTimings?FromEnvironment(GraphicsDevice Device,uint FrameCount)=>
        Environment.GetEnvironmentVariable(FileVariable) is {Length:>0}File?new StagePassTimings(Device,FrameCount,File):null;

    private StagePassTimings(GraphicsDevice Device,uint FrameCount,string Path){
        this.Path=Path;
        this.FramesPerReport=ParseFrames(Environment.GetEnvironmentVariable(FramesVariable));
        this.Names=[.. Enumerable.Range(0,(int)FrameCount).Select(static _=>new List<string>())];
        D3D12_QUERY_HEAP_DESC Desc=new(){Type=D3D12_QUERY_HEAP_TYPE.D3D12_QUERY_HEAP_TYPE_TIMESTAMP,Count=FrameCount*MaximumMarks};
        ID3D12QueryHeap*Query;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateQueryHeap(&Desc,__uuidof<ID3D12QueryHeap>(),(void**)&Query),"ID3D12Device::CreateQueryHeap","creating the pass timing queries");
        this.Heap=Query;
        this.Readback=new StageFeedbackReadback(Device,FrameCount,MaximumMarks*sizeof(ulong),"pass timing");
        ulong Frequency;
        D3D12Diagnostics.EnsureSuccess(Device.CommandQueue->GetTimestampFrequency(&Frequency),"ID3D12CommandQueue::GetTimestampFrequency","reading the pass timing frequency");
        this.GpuMilliseconds=1000f/Frequency;
        IDXGIAdapter3*Adapter;
        D3D12Diagnostics.EnsureSuccess(Device.Factory->EnumAdapterByLuid(Device.Device->GetAdapterLuid(),__uuidof<IDXGIAdapter3>(),(void**)&Adapter),"IDXGIFactory4::EnumAdapterByLuid","reading the GPU memory in use");
        this.Adapter=Adapter;
        this.LastCpu=Stopwatch.GetTimestamp();
    }

    internal static int ParseFrames(string?Value){
        if(string.IsNullOrEmpty(Value)){return 60;}
        if(int.TryParse(Value,NumberStyles.None,CultureInfo.InvariantCulture,out var Frames)&&Frames>0){return Frames;}
        throw new InvalidOperationException($"{FramesVariable} is invalid: '{Value}' is not a positive number.");
    }

    /// <summary>フレームの記録を始める。この枠を前に使ったときの GPU の時間を、先に足し込む。</summary>
    internal void Begin(ID3D12GraphicsCommandList*CommandList,uint Frame,int Width,int Height){
        this.Frame=Frame;
        var Names=this.Names[Frame];
        var Text=$"{Width}x{Height}";
        if(this.Label!=Text){
            this.Label=Text;
            this.Totals.Clear();
            this.Order.Clear();
            this.Frames=0;
            foreach(var Old in this.Names){Old.Clear();}
        }
        Span<ulong>Stamps=stackalloc ulong[MaximumMarks];
        if(Names.Count>1&&this.Readback.TryRead(Frame,Stamps)){
            for(var Index=1;Index<Names.Count;Index++){this.Add(Names[Index],(Stamps[Index]-Stamps[Index-1])*this.GpuMilliseconds,0);}
            this.Add("(GPU 全体)",(Stamps[Names.Count-1]-Stamps[0])*this.GpuMilliseconds,0);
            this.Frames++;
            if(this.Frames==this.FramesPerReport){this.Report();}
        }
        Names.Clear();
        this.Mark(CommandList,"(フレームの外)");
    }

    /// <summary>前の印からここまでを、<paramref name="Name"/> の時間とする。</summary>
    internal void Mark(ID3D12GraphicsCommandList*CommandList,string Name){
        var Names=this.Names[this.Frame];
        if(Names.Count==MaximumMarks){return;}
        CommandList->EndQuery(this.Heap,D3D12_QUERY_TYPE.D3D12_QUERY_TYPE_TIMESTAMP,this.Frame*MaximumMarks+(uint)Names.Count);
        Names.Add(Name);
        this.MarkCpu(Name);
    }
    /// <summary>GPU の命令を記録しない区間の CPU の時間。</summary>
    internal void MarkCpu(string Name){
        var Now=Stopwatch.GetTimestamp();
        this.Add(Name,0,(Now-this.LastCpu)*1000f/Stopwatch.Frequency);
        this.LastCpu=Now;
    }

    internal void End(ID3D12GraphicsCommandList*CommandList){
        CommandList->ResolveQueryData(this.Heap,D3D12_QUERY_TYPE.D3D12_QUERY_TYPE_TIMESTAMP,this.Frame*MaximumMarks,(uint)this.Names[this.Frame].Count,this.Readback.Resource,this.Readback.SlotOffset(this.Frame));
        this.Readback.MarkWritten(this.Frame);
    }

    private void Add(string Name,float Gpu,float Cpu){
        if(!this.Totals.TryGetValue(Name,out var Total)){this.Order.Add(Name);}
        this.Totals[Name]=(Total.Gpu+Gpu,Total.Cpu+Cpu);
    }
    private void Report(){
        var Text=new StringBuilder().Append("== ").AppendLine(this.Label);
        foreach(var Name in this.Order){
            var (Gpu,Cpu)=this.Totals[Name];
            Text.AppendLine(string.Create(CultureInfo.InvariantCulture,$"{Shown(Name)}\t{Gpu/this.Frames:0.000}\t{Cpu/this.Frames:0.000}"));
        }
        // このプロセスが使っている、GPU 専用のメモリの合計。段ごとには分けられない。
        DXGI_QUERY_VIDEO_MEMORY_INFO Memory;
        D3D12Diagnostics.EnsureSuccess(this.Adapter->QueryVideoMemoryInfo(0,DXGI_MEMORY_SEGMENT_GROUP.DXGI_MEMORY_SEGMENT_GROUP_LOCAL,&Memory),"IDXGIAdapter3::QueryVideoMemoryInfo","reading the GPU memory in use");
        Text.AppendLine(string.Create(CultureInfo.InvariantCulture,$"{T("(GPU メモリ バイト)","(GPU memory bytes)","(bytes de memoria GPU)","(GPU 内存字节)","(GPU 메모리 바이트)")}\t{Memory.CurrentUsage}"));
        File.AppendAllText(this.Path,Text.ToString());
        this.Totals.Clear();
        this.Order.Clear();
        this.Frames=0;
    }

    /// <summary>区間の名前は日本語のまま数え、書き出すときだけ訳す。</summary>
    private static string Shown(string Name){
        switch(Name){
            case "(GPU 全体)":return T("(GPU 全体)","(GPU total)","(GPU total)","(GPU 合计)","(GPU 전체)");
            case "(フレームの外)":return T("(フレームの外)","(outside frame)","(fuera del fotograma)","(帧外)","(프레임 밖)");
            case "(送信と表示)":return T("(送信と表示)","(submit and present)","(envío y presentación)","(提交与显示)","(전송과 표시)");
            case "(GPU を待つ)":return T("(GPU を待つ)","(wait for GPU)","(esperar a la GPU)","(等待 GPU)","(GPU 대기)");
            case "(画素の写し)":return T("(画素の写し)","(pixel copy)","(copia de píxeles)","(像素复制)","(픽셀 복사)");
            case "Lumen 表面":return T("Lumen 表面","Lumen surfaces","Superficies Lumen","Lumen 表面","Lumen 표면");
            case "Lumen カードの撮影":return T("Lumen カードの撮影","Lumen card capture","Captura de tarjetas Lumen","Lumen 卡片拍摄","Lumen 카드 촬영");
            case "Lumen カードの照明":return T("Lumen カードの照明","Lumen card lighting","Iluminación de tarjetas Lumen","Lumen 卡片照明","Lumen 카드 조명");
            case "Lumen 放射輝度キャッシュ":return T("Lumen 放射輝度キャッシュ","Lumen radiance cache","Caché de radiancia Lumen","Lumen 辐亮度缓存","Lumen 라디언스 캐시");
            case "Lumen プローブの追跡":return T("Lumen プローブの追跡","Lumen probe tracing","Trazado de sondas Lumen","Lumen 探针追踪","Lumen 프로브 추적");
            case "Lumen プローブのならし":return T("Lumen プローブのならし","Lumen probe filtering","Filtrado de sondas Lumen","Lumen 探针滤波","Lumen 프로브 필터");
            case "Lumen まとめ":return T("Lumen まとめ","Lumen gather","Recolección Lumen","Lumen 汇总","Lumen 수집");
            case "Lumen 反射の追跡":return T("Lumen 反射の追跡","Lumen reflection tracing","Trazado de reflejos Lumen","Lumen 反射追踪","Lumen 반사 추적");
            case "Lumen 反射のならし":return T("Lumen 反射のならし","Lumen reflection filtering","Filtrado de reflejos Lumen","Lumen 反射滤波","Lumen 반사 필터");
            case "Lumen 可視化":return T("Lumen 可視化","Lumen visualization","Visualización Lumen","Lumen 可视化","Lumen 시각화");
            case "Lumen カードの照り返し":return T("Lumen カードの照り返し","Lumen card bounce","Rebote en tarjetas Lumen","Lumen 卡片反弹光","Lumen 카드 반사광");
            case "Lumen 反射の仕上げ":return T("Lumen 反射の仕上げ","Lumen reflection resolve","Acabado de reflejos Lumen","Lumen 反射收尾","Lumen 반사 마무리");
            case "Lumen 近くの遮り":return T("Lumen 近くの遮り","Lumen short-range occlusion","Oclusión cercana Lumen","Lumen 近距离遮蔽","Lumen 근거리 차폐");
            case "Lumen 近くの遮りのならし":return T("Lumen 近くの遮りのならし","Lumen short-range occlusion filtering","Filtrado de oclusión cercana Lumen","Lumen 近距离遮蔽滤波","Lumen 근거리 차폐 필터");
            default:return Name;
        }
    }

    public void Dispose(){
        this.Readback.Dispose();
        if(this.Adapter!=null){
            _=this.Adapter->Release();
            this.Adapter=null;
        }
        if(this.Heap!=null){
            _=this.Heap->Release();
            this.Heap=null;
        }
    }
}
