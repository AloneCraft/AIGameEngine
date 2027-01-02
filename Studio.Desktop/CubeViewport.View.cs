using System.Diagnostics;
using System.Numerics;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using GpuBuffer=Silk.NET.WebGPU.Buffer;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>見え方の種類。番号はシェーダーの <c>camera.lens.x</c> と同じ。</summary>
internal enum ViewShading{Lit,Unlit,Wire,LightOnly,Normal,Depth}

/// <summary>カメラの種類、見え方、表示する物、細かさ。この画面だけの設定で、シーンには保存しない。</summary>
internal sealed unsafe partial class CubeViewport{
    /// <summary>平行投影で、写す範囲より手前に置く余裕の上限。奥行きの対数の範囲（10 km）に収める。</summary>
    private const float MostBack=4000;
    private float UserFov=ViewLens.Usual.Scale;
    private float FlatHeight=20;
    private ViewLens? PictureLens;
    private (Vector3 Position,float Yaw,float Pitch)? PerspectivePose;
    private HashSet<int> HiddenNodes=[];
    private bool InstancesChanged;

    private RenderPipeline* WirePipeline;
    private BindGroup* WireGroup;
    private (nint Buffer,uint Count)[] WireBuffers=[];

    /// <summary>同じシーンを別の向きから見せる画面。形、選択、ドラッグ中の見た目を渡す。</summary>
    internal List<CubeViewport> Followers{get;}=[];
    internal ViewKind Kind{get;private set;}
    internal ViewShading Shading{get;set{field=value;this.Invalidate();}}
    internal bool ShowsSky{get;set{field=value;this.Invalidate();}}=true;
    internal bool ShowsShadows{
        get;
        set{
            field=value;
            this.ShadowDirty=true;
            this.Invalidate();
        }
    }=true;
    internal bool ShowsOutline{get;set{field=value;this.Invalidate();}}=true;
    /// <summary>描く画素数の、縦横それぞれの割合。</summary>
    internal float Detail{get;set{field=Math.Clamp(value,.25f,2);this.Invalidate();}}=1;
    /// <summary>キーで動き回る速さの倍率。</summary>
    internal float Speed{get;set;}=1;
    /// <summary>右ドラッグの間にホイールを回した向き。</summary>
    internal event Action<int>? SpeedTurned;

    internal ViewLens Lens{
        get{
            if(this.PictureLens is {} Shown){return Shown;}
            if(this.Kind!=ViewKind.Perspective){return new(ViewLens.Usual.Scale,this.FlatHeight);}
            return new(this.TimelineFovScale>0?this.TimelineFovScale:this.UserFov,0);
        }
    }
    internal void SetFov(float Degrees){
        this.UserFov=ViewLens.OfDegrees(Degrees).Scale;
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    /// <summary>カメラの種類を替える。見ている場所は保ち、透視に戻すと前の視点に戻る。</summary>
    internal void SetKind(ViewKind Next){
        if(Next==this.Kind){return;}
        this.ClearInput();
        var Middle=new Windows.Foundation.Point(this.ActualWidth*.5,this.ActualHeight*.5);
        var Depth=this.DepthAt(Middle);
        var Center=this.Position+this.ViewAxes().Forward*Depth;
        var Height=this.Lens.SpanAt(Depth);
        if(this.Kind==ViewKind.Perspective){this.PerspectivePose=(this.Position,this.Yaw,this.Pitch);}
        this.Kind=Next;
        if(Next!=ViewKind.Perspective){
            (this.Yaw,this.Pitch)=ViewLens.AnglesOf(Next);
            this.LookFlat(Center,Height);
        }else if(this.PerspectivePose is {} Back){(this.Position,this.Yaw,this.Pitch)=Back;}
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    /// <summary>決まった場所と向きから見る。向きの傾き（ロール）は無い物として扱う。平行投影のときは何もしない。</summary>
    /// <returns>替わる前の視点。</returns>
    internal (Vector3 Position,float Yaw,float Pitch) LookFrom(Vector3 Position,float Yaw,float Pitch){
        var Before=(this.Position,this.Yaw,this.Pitch);
        if(this.Kind!=ViewKind.Perspective){return Before;}
        (this.Position,this.Yaw,this.Pitch)=(Position,Yaw,Pitch);
        this.Invalidate();
        this.ViewChanged?.Invoke();
        return Before;
    }
    /// <summary>平行投影で、中心と写す高さを決める。シーン全体が前に来るように、十分に下がる。</summary>
    private void LookFlat(Vector3 Center,float Height){
        this.FlatHeight=Math.Clamp(Height,.05f,20000);
        var Back=MathF.Min(MostBack,50+(this.SceneLighting?.Radius??10)*2.5f);
        this.Position=Center-this.ViewAxes().Forward*Back;
    }
    /// <summary>深度の表示で黒と白にする奥行き。場面の手前から奥までに合わせ、広い場面でも狭い場面でも差が見えるようにする。</summary>
    private Vector2 ShownDepths(){
        if(this.SceneLighting is not {} Scene){return new(0,MathF.Log2(10001));}
        var Middle=Vector3.Dot(Scene.Center-this.Position,this.ViewAxes().Forward);
        var Near=MathF.Max(0,Middle-Scene.Radius);
        var Far=MathF.Max(Near+1,Middle+Scene.Radius);
        return new(MathF.Log2(1+Near),MathF.Log2(1+Far));
    }
    /// <summary>シーン全体が入る、初めの位置に戻す。</summary>
    internal void FrameScene(){
        if(this.SceneLighting is not {HasGeometry:true} Scene){return;}
        this.PerspectivePose=null;
        if(this.Kind!=ViewKind.Perspective){
            this.LookFlat(Scene.Center,Scene.Radius*2.2f);
        }else{
            this.Yaw=0;
            this.Pitch=.53f;
            this.Position=Scene.Center+new Vector3(0,Scene.Radius*1.25f,-Scene.Radius*2.12f);
        }
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    /// <summary>隠す物の番号。描かず、クリックでも選ばない。</summary>
    internal void HideNodes(HashSet<int> Nodes){
        foreach(var Other in this.Followers){Other.HideNodes(Nodes);}
        if(this.HiddenNodes.SetEquals(Nodes)){return;}
        this.HiddenNodes=Nodes;
        this.InstancesChanged=true;
        this.ShadowDirty=true;
        this.Invalidate();
    }
    internal string? PickNode(Windows.Foundation.Point At){
        var (Origin,Direction)=this.PointerRay(At);
        return this.SceneLighting?.Pick(Origin,Direction,this.HiddenNodes);
    }

    // ---- 速さ ----

    private int Frames;
    private double PrepareSeconds;
    private (uint Width,uint Height) Drawn;
    private void Count(long Started,uint Width,uint Height){
        this.Frames++;
        this.PrepareSeconds+=Stopwatch.GetElapsedTime(Started).TotalSeconds;
        this.Drawn=(Width,Height);
    }
    /// <summary>前に呼んでから描いた枚数と、1 枚の描画命令を作るのにかかった時間の平均。</summary>
    internal (int Frames,double Milliseconds,uint Width,uint Height) TakeStats(){
        var Found=(this.Frames,this.Frames==0?0:this.PrepareSeconds*1000/this.Frames,this.Drawn.Width,this.Drawn.Height);
        (this.Frames,this.PrepareSeconds)=(0,0);
        return Found;
    }

    // ---- 物の行列 ----

    /// <summary>物の行列を送る。隠した物は、大きさ 0 の行列にして描かせない。</summary>
    private void UploadInstances(WebGpuCanvasContext Context){
        if(!this.InstancesChanged||this.InstanceBuffer==null||this.UploadedScene is not {HasGeometry:true} Scene){return;}
        this.InstancesChanged=false;
        var Values=Scene.InstanceBuffer;
        if(this.HiddenNodes.Count>0){
            Values=[..Values];
            for(var Index=0;Index<Scene.Instances.Length;Index++){
                if(this.HiddenNodes.Contains(Scene.Instances[Index].NodeIndex)){Array.Clear(Values,Index*ScenePreviewGeometry.InstanceStride,16);}
            }
        }
        fixed(float* Data=Values){Context.Api.QueueWriteBuffer(Context.Queue,this.InstanceBuffer,0,Data,(nuint)((ulong)Values.Length*sizeof(float)));}
    }

    // ---- 線だけの表示 ----

    private void InitWire(WebGpuCanvasContext Context,ShaderModule* Module,VertexBufferLayout* VertexLayout){
        fixed(byte* Vertex="scene\0"u8,Line="wire_fs\0"u8){
            var Color=new ColorTargetState{Format=TextureFormat.Rgba16float,WriteMask=ColorWriteMask.All};
            var Fragment=new FragmentState{Module=Module,EntryPoint=Line,TargetCount=1,Targets=&Color};
            var DepthSpec=new DepthStencilState{Format=TextureFormat.Depth24Plus,DepthWriteEnabled=true,DepthCompare=CompareFunction.Less};
            var Spec=new RenderPipelineDescriptor{
                Vertex=new(){Module=Module,EntryPoint=Vertex,BufferCount=1,Buffers=VertexLayout},Fragment=&Fragment,DepthStencil=&DepthSpec,
                Primitive=new(){Topology=PrimitiveTopology.LineList},Multisample=new(){Count=1,Mask=uint.MaxValue},
            };
            this.WirePipeline=Context.Api.DeviceCreateRenderPipeline(Context.Device,&Spec);
        }
        if(this.WirePipeline==null){throw new InvalidOperationException(T("WebGPU の線の描画を準備できません。","Can't prepare WebGPU line drawing.","No se puede preparar el dibujo de líneas WebGPU.","无法准备 WebGPU 线条绘制。","WebGPU 선 그리기를 준비할 수 없습니다."));}
    }
    /// <summary>三角形の辺を線で描く。辺の並びは、初めて使うときに作る。</summary>
    private void DrawWire(WebGpuCanvasContext Context,RenderPassEncoder* Pass){
        if(this.WireGroup==null||this.SceneLighting is not {HasGeometry:true} Scene){return;}
        var Api=Context.Api;
        if(this.WireBuffers.Length!=Scene.Meshes.Length){this.WireBuffers=new (nint,uint)[Scene.Meshes.Length];}
        Api.RenderPassEncoderSetPipeline(Pass,this.WirePipeline);
        Api.RenderPassEncoderSetBindGroup(Pass,0,this.WireGroup,0,(uint*)null);
        foreach(var Batch in Scene.Batches){
            var Mesh=this.MeshBuffers[Batch.MeshIndex];
            if(Mesh.Vertices==null){continue;}
            ref var Edges=ref this.WireBuffers[Batch.MeshIndex];
            if(Edges.Buffer==0){Edges=MakeEdges(Context,Scene.Meshes[Batch.MeshIndex].Indices);}
            Api.RenderPassEncoderSetVertexBuffer(Pass,0,Mesh.Vertices,0,Mesh.VertexBytes);
            Api.RenderPassEncoderSetIndexBuffer(Pass,(GpuBuffer*)Edges.Buffer,IndexFormat.Uint32,0,(ulong)Edges.Count*sizeof(uint));
            Api.RenderPassEncoderDrawIndexed(Pass,Edges.Count,(uint)Batch.InstanceCount,0,0,(uint)Batch.FirstInstance);
        }
    }
    private static (nint Buffer,uint Count) MakeEdges(WebGpuCanvasContext Context,uint[] Triangles){
        var Edges=new uint[Triangles.Length*2];
        for(var Index=0;Index+2<Triangles.Length;Index+=3){
            var (A,B,C,To)=(Triangles[Index],Triangles[Index+1],Triangles[Index+2],Index*2);
            (Edges[To],Edges[To+1],Edges[To+2],Edges[To+3],Edges[To+4],Edges[To+5])=(A,B,B,C,C,A);
        }
        var Bytes=(ulong)Edges.Length*sizeof(uint);
        var Spec=new BufferDescriptor{Size=Bytes,Usage=BufferUsage.Index|BufferUsage.CopyDst};
        var Made=Context.Api.DeviceCreateBuffer(Context.Device,&Spec);
        if(Made==null){throw new InvalidOperationException(T("線の並びのバッファーを作成できません。","Can't create the line vertex buffer.","No se puede crear el búfer de líneas.","无法创建线条缓冲区。","선 버퍼를 만들 수 없습니다."));}
        fixed(uint* Data=Edges){Context.Api.QueueWriteBuffer(Context.Queue,Made,0,Data,(nuint)Bytes);}
        return ((nint)Made,(uint)Edges.Length);
    }
    private void ReleaseWireBuffers(WebGPU Api){
        foreach(var (Buffer,_) in this.WireBuffers){
            if(Buffer!=0){Api.BufferRelease((GpuBuffer*)Buffer);}
        }
        this.WireBuffers=[];
    }
}
