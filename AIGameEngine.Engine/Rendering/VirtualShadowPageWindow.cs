using System.Numerics;
namespace AIGameEngine.Engine.Rendering;
/// <summary>画面の注目範囲を覆う仮想ページと、境界に余白のある深度アトラスの対応。</summary>
public sealed class VirtualShadowPageWindow{
    public const int Side=6;
    public const int SlotsPerAxis=8;
    public const int PageTexels=VirtualShadowMapPlanner.PageTexels;
    public const int Gutter=1;
    public const int TileSize=PageTexels+2*Gutter;
    public const int AtlasSize=SlotsPerAxis*TileSize;
    public const int Capacity=SlotsPerAxis*SlotsPerAxis;
    public const int SlotCount=Side*Side;
    public const int DetailSide=4;
    public const int DetailSlotCount=DetailSide*DetailSide;
    private readonly VirtualShadowMapPlanner Planner=new();
    private readonly VirtualShadowPageKey[]Requests=new VirtualShadowPageKey[SlotCount+DetailSlotCount];
    private VirtualShadowBounds[]PaddedObjects=[];
    private readonly int[]Table=new int[SlotCount];
    private readonly int[]DetailTable=new int[DetailSlotCount];
    /// <summary>光空間の左下からの行順。0 は未割当、正の値は物理枠に 1 を足した値。</summary>
    public ReadOnlySpan<int>PageSlots=>this.Table;
    public Matrix4x4 Projection{get;private set;}
    public float Bias{get;private set;}
    public ReadOnlySpan<int>DetailPageSlots=>this.DetailTable;
    public Matrix4x4 DetailProjection{get;private set;}
    public float DetailBias{get;private set;}=-1;
    public IReadOnlyList<VirtualShadowMapPage>PagesToRender=>this.Planner.PagesToRender;
    /// <summary>今回の描画指示を実行した後も、要求された深度の更新が残る。</summary>
    public bool HasPendingPages{get;private set;}
    public void Reset(){
        this.Planner.Reset();
        Array.Clear(this.Table);
        this.DisableDetail();
        this.HasPendingPages=false;
        this.Projection=default;
        this.Bias=0;
    }
    public void Plan(VirtualShadowAnchor Anchor,Vector3 Focus,Vector3 TowardLight,float HalfSpan,float BiasMeters,
        ReadOnlySpan<VirtualShadowBounds>Objects,int MaximumLevel=VirtualShadowMapPlanner.LevelCount-1)=>
        this.Plan(Anchor,Focus,TowardLight,HalfSpan,BiasMeters,Objects,MaximumLevel,Focus,null);
    /// <summary>可視受影点の画素密度が外側の窓より高いとき、同じ物理アトラスに細かい窓を追加する。</summary>
    public void Plan(VirtualShadowAnchor Anchor,Vector3 Focus,Vector3 TowardLight,float HalfSpan,float BiasMeters,
        ReadOnlySpan<VirtualShadowBounds>Objects,int MaximumLevel,Vector3 DetailFocus,int?RequestedDetailLevel){
        // 半画面の投影を 2 ページに納め、中央ページが切り替わっても外周に余白を残す。
        var DesiredWidth=MathF.Max(HalfSpan*.5f,VirtualShadowMapPlanner.PageWidthMeters(2));
        var DesiredLevel=(int)MathF.Ceiling(MathF.Log2(DesiredWidth/VirtualShadowMapPlanner.PageWidthMeters(0)));
        var Level=Math.Clamp(DesiredLevel,0,Math.Clamp(MaximumLevel,0,VirtualShadowMapPlanner.LevelCount-1));
        var PaddingLevel=Math.Min(Level+VirtualShadowMapPlanner.CoarseRequestLevels,VirtualShadowMapPlanner.LevelCount-1);
        var Padding=new Vector3(2*Gutter*VirtualShadowMapPlanner.PageWidthMeters(PaddingLevel)/PageTexels);
        if(this.PaddedObjects.Length<Objects.Length){Array.Resize(ref this.PaddedObjects,Objects.Length);}
        for(var I=0;I<Objects.Length;I++){
            var Object=Objects[I];
            this.PaddedObjects[I]=Object with{Minimum=Object.Minimum-Padding,Maximum=Object.Maximum+Padding};
        }
        var Center=VirtualShadowMapPlanner.PageOf(Level,Focus,Anchor,TowardLight);
        var Outer=this.Requests.AsSpan(0,SlotCount);
        FillWindow(Outer,Center,Side);
        var RequestCount=SlotCount;
        var DetailLevel=Level;
        if(RequestedDetailLevel is int Requested&&(uint)Requested<VirtualShadowMapPlanner.LevelCount
            &&float.IsFinite(DetailFocus.X)&&float.IsFinite(DetailFocus.Y)&&float.IsFinite(DetailFocus.Z)){
            DetailLevel=Requested;
            if(DetailLevel<Level){
                var DetailCenter=VirtualShadowMapPlanner.PageOf(DetailLevel,DetailFocus,Anchor,TowardLight);
                FillWindow(this.Requests.AsSpan(SlotCount,DetailSlotCount),DetailCenter,DetailSide);
                RequestCount+=DetailSlotCount;
            }
        }
        // 二つの窓の外では通常のシャドウマップを参照する。
        this.Planner.Plan(Anchor,Focus,TowardLight,this.PaddedObjects.AsSpan(0,Objects.Length),
            this.Requests.AsSpan(0,RequestCount),Capacity,RenderBudget:12,IncludeCoarseFallback:false);
        this.HasPendingPages=this.Planner.Statistics.Unavailable!=0;
        this.Projection=this.PublishWindow(Anchor,Outer,Side,this.Table);
        this.Bias=BiasMeters/VirtualShadowMapPlanner.DepthRangeMeters(Level);
        if(RequestCount>SlotCount){
            this.DetailProjection=this.PublishWindow(Anchor,this.Requests.AsSpan(SlotCount,DetailSlotCount),DetailSide,this.DetailTable);
            this.DetailBias=BiasMeters/VirtualShadowMapPlanner.DepthRangeMeters(DetailLevel);
        }else{this.DisableDetail();}
    }
    private static void FillWindow(Span<VirtualShadowPageKey>Keys,VirtualShadowPageKey Center,int Size){
        for(var Y=0;Y<Size;Y++){
            for(var X=0;X<Size;X++){
                Keys[Y*Size+X]=new(Center.Level,Center.X-Size/2+X,Center.Y-Size/2+Y);
            }
        }
    }
    private Matrix4x4 PublishWindow(VirtualShadowAnchor Anchor,ReadOnlySpan<VirtualShadowPageKey>Keys,int Size,Span<int>Slots){
        var FullTable=this.Planner.PageTable;
        for(var I=0;I<Keys.Length;I++){
            var Index=this.Planner.TableIndex(Keys[I]);
            if(Index<0){
                Slots[I]=0;
            }else{
                Slots[I]=(int)FullTable[Index];
            }
        }
        var Start=Keys[0];
        return this.Planner.RangeProjection(Anchor,Start.Level,Start.X,Start.Y,Size);
    }
    private void DisableDetail(){
        Array.Clear(this.DetailTable);
        this.DetailProjection=default;
        this.DetailBias=-1;
    }
    /// <summary>API のテクスチャ原点からのタイル番地。WebGPU ではタイル内の Y が光空間の Y と逆向きになる。</summary>
    public static(int X,int Y)TileOrigin(int Slot)=>(Slot%SlotsPerAxis*TileSize,Slot/SlotsPerAxis*TileSize);
    public static Matrix4x4 WithGutter(Matrix4x4 Projection)=>Projection*Matrix4x4.CreateScale((float)PageTexels/TileSize,(float)PageTexels/TileSize,1);
}
