using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Portable;
internal readonly record struct PortableShadowView(VirtualShadowAnchor Anchor,ReferenceFrameId ReferenceFrame,Matrix4x4 ViewToWorld,Vector3 TowardLight){
    internal static PortableShadowView?Create(EngineHost Host,Matrix4x4 ViewToWorld,Vector3 TowardLight){
        var Pose=Host.CameraFrameLocalOrigin;
        const float Cell=VirtualShadowAnchor.CellSizeMeters;
        if(!Host.HasCameraPose
            ||!WorldVoxelGrid.TryLocate(Pose.M41,Cell,out var X,out var R)
            ||!WorldVoxelGrid.TryLocate(Pose.M42,Cell,out var Y,out var U)
            ||!WorldVoxelGrid.TryLocate(Pose.M43,Cell,out var Z,out var F)){return null;}
        return new(new(X,Y,Z,new Vector3(R,U,F)),Host.CameraFrame,ViewToWorld,TowardLight);
    }
}
internal sealed class PortableVirtualShadowPages{
    internal readonly record struct PageDraw(int X,int Y,Matrix4x4 Projection,int FirstCaster,int CasterCount);
    private readonly VirtualShadowPageWindow Window=new();
    private readonly PortableShadowReceivers Receivers=new();
    private readonly VirtualShadowDepthProbe ProbeDepth;
    private readonly List<PageDraw>PageDraws=[];
    private readonly List<int>CasterIndices=[];
    private VirtualShadowBounds[]Casters=[];
    private uint[]CasterMeshRevisions=[];
    private DirectionalShadowProjection.MeshBounds[]MeshBounds=[];
    private int PreviousCount;
    private ReferenceFrameId?ReferenceFrame;
    internal readonly int[]Slots=new int[VirtualShadowPageWindow.SlotCount];
    internal readonly int[]DetailSlots=new int[VirtualShadowPageWindow.DetailSlotCount];
    internal Matrix4x4 WindowProjection;
    internal Matrix4x4 DetailProjection;
    internal float Bias;
    internal float DetailBias=-1;
    internal bool Ready;
    internal bool HasPendingPages=>this.Ready&&this.Window.HasPendingPages;
    internal ReadOnlySpan<PageDraw>DirtyPages=>CollectionsMarshal.AsSpan(this.PageDraws);
    internal ReadOnlySpan<int>DrawIndices(in PageDraw Page)=>CollectionsMarshal.AsSpan(this.CasterIndices).Slice(Page.FirstCaster,Page.CasterCount);
    internal PortableVirtualShadowPages(){this.ProbeDepth=this.Receivers.TryDepth;}
    internal void Reset(){
        this.Window.Reset();
        this.PageDraws.Clear();
        this.CasterIndices.Clear();
        this.ReferenceFrame=null;
        this.PreviousCount=0;
        this.DetailProjection=default;
        this.DetailBias=-1;
        Array.Clear(this.DetailSlots);
        this.Ready=false;
    }
    internal void Prepare(PortableFrame Frame,float Aspect,float BiasMeters,float CoarseTexelMeters)=>
        this.Prepare(Frame,0,0,Aspect,BiasMeters,CoarseTexelMeters);
    internal void Prepare(PortableFrame Frame,int RenderWidth,int RenderHeight,float Aspect,float BiasMeters,float CoarseTexelMeters){
        this.Ready=false;
        const float FinestTexel=8f/VirtualShadowMapPlanner.VirtualTexels;
        if(Frame.ShadowView is not{}View||Frame.Draws.Length==0
            ||!float.IsFinite(CoarseTexelMeters)||CoarseTexelMeters<=FinestTexel){this.Reset();return;}
        if(this.ReferenceFrame is not{}Reference||!Reference.Equals(View.ReferenceFrame)){
            this.Reset();
            this.ReferenceFrame=View.ReferenceFrame;
        }
        var Depth=float.PositiveInfinity;
        if(this.Casters.Length<Frame.Draws.Length){
            Array.Resize(ref this.Casters,Frame.Draws.Length);
            Array.Resize(ref this.MeshBounds,Frame.Draws.Length);
            Array.Resize(ref this.CasterMeshRevisions,Frame.Draws.Length);
        }
        for(var I=0;I<Frame.Draws.Length;I++){
            var Draw=Frame.Draws[I];
            var Box=this.MeshBounds[I]=Frame.Scene.MeshBounds(Draw);
            Depth=MathF.Min(Depth,FocusDepth(Draw.Pose,Box,Frame.Camera.NearZ,MathF.Min(Depth,Frame.Camera.FarZ)));
            var World=Draw.Pose*View.ViewToWorld;
            var Center=Vector3.Transform(Box.Center,World);
            var Extent=ExtentIn(Box.Extent,World);
            var Before=this.Casters[I];
            bool ShapeChanged=I<this.PreviousCount&&(Before.GeometryId!=Draw.Mesh||BasisChanged(Before.Transform,World)
                ||this.CasterMeshRevisions[I]!=Draw.MeshRevision);
            this.Casters[I]=new(I,Center-Extent,Center+Extent,true,Draw.CastsShadow,ShapeChanged,Draw.Mesh,World);
            this.CasterMeshRevisions[I]=Draw.MeshRevision;
        }
        this.PreviousCount=Frame.Draws.Length;
        int?RequestedLevel=null;
        var DetailFocus=Vector3.Zero;
        if(RenderWidth>0&&RenderHeight>0){
            this.Receivers.Prepare(Frame.Scene,Frame.Draws);
            if(VirtualShadowReceiverPixels.TrySelect(RenderWidth,RenderHeight,Aspect,Frame.Camera.FovYRadians,Frame.Camera.NearZ,
                Frame.Camera.FarZ,Frame.TowardLight,this.ProbeDepth,out var Receiver,out _,out var DetailLevel)){
                DetailFocus=Vector3.TransformNormal(Receiver,View.ViewToWorld);
                RequestedLevel=DetailLevel;
                if(!float.IsFinite(Depth)){Depth=Receiver.Z;}
            }
        }
        if(!float.IsFinite(Depth)){this.Reset();return;}
        var HalfSpan=Depth*MathF.Tan(Frame.Camera.FovYRadians*.5f)*MathF.Sqrt(1+Aspect*Aspect);
        var Focus=Vector3.TransformNormal(new Vector3(0,0,Depth),View.ViewToWorld);
        // 注目点の周りを全体マップより細かくし、窓の外側は全体マップで覆う。
        var MaximumLevel=VirtualShadowMapPlanner.LevelForFootprint(CoarseTexelMeters);
        this.Window.Plan(View.Anchor,Focus,View.TowardLight,HalfSpan,BiasMeters,this.Casters.AsSpan(0,this.PreviousCount),MaximumLevel,
            DetailFocus,RequestedLevel);
        this.WindowProjection=View.ViewToWorld*this.Window.Projection;
        this.Bias=this.Window.Bias;
        this.Window.PageSlots.CopyTo(this.Slots);
        this.DetailProjection=View.ViewToWorld*this.Window.DetailProjection;
        this.DetailBias=this.Window.DetailBias;
        this.Window.DetailPageSlots.CopyTo(this.DetailSlots);
        this.PreparePageDraws(Frame.Draws,View.ViewToWorld);
        this.Ready=true;
    }
    private void PreparePageDraws(ReadOnlySpan<PortableDraw>Draws,in Matrix4x4 ViewToWorld){
        this.PageDraws.Clear();
        this.CasterIndices.Clear();
        foreach(var Page in this.Window.PagesToRender){
            var Projection=ViewToWorld*VirtualShadowPageWindow.WithGutter(Page.Projection);
            var(X,Y)=VirtualShadowPageWindow.TileOrigin(Page.PhysicalIndex);
            var First=this.CasterIndices.Count;
            for(var I=0;I<Draws.Length;I++){
                var Draw=Draws[I];
                if(Draw.CastsShadow&&Intersects(Draw.Pose*Projection,this.MeshBounds[I])){
                    this.CasterIndices.Add(I);
                }
            }
            // 遮蔽物がなくなった枠も消去する。
            this.PageDraws.Add(new(X,Y,Projection,First,this.CasterIndices.Count-First));
        }
    }
    private static bool Intersects(in Matrix4x4 ModelPage,DirectionalShadowProjection.MeshBounds Bounds){
        var Center=Vector3.Transform(Bounds.Center,ModelPage);
        var Extent=ExtentIn(Bounds.Extent,ModelPage);
        return MathF.Abs(Center.X)<=1+Extent.X&&MathF.Abs(Center.Y)<=1+Extent.Y
            &&Center.Z>=-Extent.Z&&Center.Z<=1+Extent.Z;
    }
    private static Vector3 ExtentIn(Vector3 Extent,in Matrix4x4 Transform)=>
        Vector3.Abs(new Vector3(Transform.M11,Transform.M12,Transform.M13))*Extent.X+
        Vector3.Abs(new Vector3(Transform.M21,Transform.M22,Transform.M23))*Extent.Y+
        Vector3.Abs(new Vector3(Transform.M31,Transform.M32,Transform.M33))*Extent.Z;
    private static bool BasisChanged(in Matrix4x4 Old,in Matrix4x4 Next){
        const float ToleranceSquared=1e-10f;
        return Vector3.DistanceSquared(new(Old.M11,Old.M12,Old.M13),new(Next.M11,Next.M12,Next.M13))>ToleranceSquared
            ||Vector3.DistanceSquared(new(Old.M21,Old.M22,Old.M23),new(Next.M21,Next.M22,Next.M23))>ToleranceSquared
            ||Vector3.DistanceSquared(new(Old.M31,Old.M32,Old.M33),new(Next.M31,Next.M32,Next.M33))>ToleranceSquared;
    }
    private static float FocusDepth(in Matrix4x4 Pose,DirectionalShadowProjection.MeshBounds Box,float Start,float End){
        if(!Matrix4x4.Invert(Pose,out var Inverse)){return float.PositiveInfinity;}
        var Origin=Inverse.Translation-Box.Center;
        var Forward=new Vector3(Inverse.M31,Inverse.M32,Inverse.M33);
        if(ClipAxis(Origin.X,Forward.X,Box.Extent.X,ref Start,ref End)
            &&ClipAxis(Origin.Y,Forward.Y,Box.Extent.Y,ref Start,ref End)
            &&ClipAxis(Origin.Z,Forward.Z,Box.Extent.Z,ref Start,ref End)){
            return Start;
        }else{
            return float.PositiveInfinity;
        }
    }
    private static bool ClipAxis(float Origin,float Direction,float Extent,ref float Start,ref float End){
        if(MathF.Abs(Direction)<1e-9f){return MathF.Abs(Origin)<=Extent;}
        var A=(-Extent-Origin)/Direction;
        var B=(Extent-Origin)/Direction;
        Start=MathF.Max(Start,MathF.Min(A,B));
        End=MathF.Min(End,MathF.Max(A,B));
        return Start<=End;
    }
}
