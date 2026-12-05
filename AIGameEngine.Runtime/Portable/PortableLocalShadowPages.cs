using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Engine.Rendering.Pipeline;
namespace AIGameEngine.Runtime.Portable;
internal sealed class PortableLocalShadowPages{
    internal const int Faces=StageLightSubmissions.MaxPointShadowProjections+StageLightSubmissions.MaxSpotShadowProjections;
    internal const int Capacity=Faces*LocalShadowPages.Count;
    internal const int DataVectors=1+StageLightSubmissions.MaxLocalLights*4+Faces*4+Capacity;
    private const int SlotsPerRow=32;
    internal const int AtlasSize=SlotsPerRow*LocalShadowPages.PhysicalSize;
    private readonly List<float>Plan=[];
    private readonly List<(int Draw,Vector3 Minimum,Vector3 Maximum,Matrix4x4 Pose)>Casters=[];
    private readonly List<(int Draw,Vector3 Minimum,Vector3 Maximum,Matrix4x4 Clip)>FaceCasters=[];
    private readonly record struct PageState(Matrix4x4 Projection,int FirstDraw,int DrawCount);
    private PageState[]?ResidentPages;
    private PageState[]?NextPages;
    private List<int>ResidentDraws=[];
    private List<int>NextDraws=[];
    private int ResidentCount;
    private PortableFrame?Previous;
    internal int Revision{get;private set;}
    internal byte[]Packet{get;private set;}=[];
    internal void Update(PortableFrame?Frame){
        if(ReferenceEquals(Frame,this.Previous)){return;}
        var Same=Frame is not null&&this.Previous is{}Prior&&Matches(Prior,Frame);
        if(!Same&&(this.Packet.Length!=0||Frame is{LocalLights.Length:>0})){
            if(Frame is null||Frame.LocalLights.Length==0){
                this.Packet=[];
                this.ResidentCount=0;
                this.ResidentDraws.Clear();
            }else{
                this.Packet=this.Encode(Frame,this.Previous);
            }
            this.Revision++;
        }
        this.Previous=Frame;
    }
    internal void InvalidateAtlas(){
        this.Previous=null;
        this.Packet=[];
        this.ResidentCount=0;
        this.ResidentDraws.Clear();
        this.Revision++;
    }
    private static bool Matches(PortableFrame Before,PortableFrame After){
        if(Before.LocalLights.Length==0&&After.LocalLights.Length==0){return true;}
        if(Before.LocalExposure!=After.LocalExposure||!Before.LocalLights.AsSpan().SequenceEqual(After.LocalLights)
            ||!Before.LocalShadowAllocations.AsSpan().SequenceEqual(After.LocalShadowAllocations)
            ||!Before.PointFaces.AsSpan().SequenceEqual(After.PointFaces)){return false;}
        if(After.LocalShadowAllocations.Length==0){return true;}
        if(!ReferenceEquals(Before.Scene,After.Scene)||Before.Draws.Length!=After.Draws.Length){return false;}
        for(var I=0;I<After.Draws.Length;I++){
            var A=Before.Draws[I];var B=After.Draws[I];
            if(A.CastsShadow!=B.CastsShadow||(A.CastsShadow&&(A.Mesh!=B.Mesh||A.Pose!=B.Pose||A.MeshRevision!=B.MeshRevision))){return false;}
        }
        return true;
    }
    private byte[]Encode(PortableFrame Frame,PortableFrame?Prior){
        this.Plan.Clear();
        this.Casters.Clear();
        var LightEnd=5+Frame.LocalLights.Length*16;
        var FaceEnd=LightEnd+Faces*16;
        var DataEnd=LightEnd;
        if(Frame.LocalShadowAllocations.Length!=0){
            DataEnd=FaceEnd+Capacity*4;
        }
        for(var I=0;I<DataEnd;I++){this.Plan.Add(0);}
        var Data=CollectionsMarshal.AsSpan(this.Plan);
        Data[0]=DataEnd-1;
        Data[1]=Frame.LocalLights.Length;
        Data[2]=(LightEnd-1)/4;
        Data[3]=(FaceEnd-1)/4;
        Data[4]=LocalShadowPages.Side;
        for(var I=0;I<Frame.LocalLights.Length;I++){
            var Light=Frame.LocalLights[I];
            var Offset=5+I*16;
            var Color=Light.ColorTimesIntensity*Frame.LocalExposure;
            Write(Data,Offset,new(Light.Position,Light.Range));
            Write(Data,Offset+4,new(Light.Direction,Light.InnerConeCos));
            Write(Data,Offset+8,new(Color,Light.OuterConeCos));
            var 光の種類の番号=1;
            if(Light.Type==StageLocalLightType.Point){
                光の種類の番号=0;
            }
            Write(Data,Offset+12,new(光の種類の番号,-1,Light.ShadowBiasMeters,0));
        }
        if(Frame.LocalShadowAllocations.Length==0){
            this.ResidentCount=0;
            this.ResidentDraws.Clear();
            return MemoryMarshal.AsBytes(Data).ToArray();
        }
        this.ResidentPages??=new PageState[Capacity];
        this.NextPages??=new PageState[Capacity];
        this.NextDraws.Clear();
        for(var I=0;I<Frame.Draws.Length;I++){
            var Draw=Frame.Draws[I];
            if(!Draw.CastsShadow){continue;}
            var Box=Frame.Scene.MeshBounds(Draw);
            this.Casters.Add((I,Box.Center-Box.Extent,Box.Center+Box.Extent,Draw.Pose));
        }
        var Slot=0;
        foreach(var Light in Frame.LocalShadowAllocations){
            var Point=Light.Kind==StageLocalLightType.Point;
            var First=StageLightSubmissions.MaxPointShadowProjections+Light.ProjectionIndex;
            var FaceCount=1;
            if(Point){
                First=Light.ProjectionIndex;
                FaceCount=StageShadowPlanner.PointFaceCount;
            }
            this.Plan[5+Light.LocalIndex*16+13]=First;
            for(var I=0;I<FaceCount;I++){
                var Projection=Light.ViewProjection;
                if(Point){
                    Projection=Frame.PointFaces[Light.ProjectionIndex+I];
                }
                var Face=First+I;
                Matrix(CollectionsMarshal.AsSpan(this.Plan),LightEnd+Face*16,Projection);
                this.FaceCasters.Clear();
                foreach(var(Draw,Min,Max,Pose)in this.Casters){
                    var Clip=Pose*Projection;
                    if(LocalShadowPages.Intersects(Min,Max,Clip*LocalShadowPages.FaceGuardBand)){
                        this.FaceCasters.Add((Draw,Min,Max,Clip));
                    }
                }
                if(this.FaceCasters.Count==0){continue;}
                for(var Page=0;Page<LocalShadowPages.Count;Page++){
                    var Crop=LocalShadowPages.CropForPage(Page);
                    var Start=this.Plan.Count;
                    for(var J=0;J<19;J++){this.Plan.Add(0);}
                    foreach(var(Draw,Min,Max,Clip)in this.FaceCasters){
                        if(LocalShadowPages.Intersects(Min,Max,Clip*Crop)){this.Plan.Add(Draw);}
                    }
                    var Count=this.Plan.Count-Start-19;
                    if(Count==0){this.Plan.RemoveRange(Start,19);continue;}
                    var X=Slot%SlotsPerRow*LocalShadowPages.PhysicalSize;
                    var Y=Slot/SlotsPerRow*LocalShadowPages.PhysicalSize;
                    var Output=CollectionsMarshal.AsSpan(this.Plan);
                    var Scale=(float)LocalShadowPages.Interior/AtlasSize;
                    Write(Output,FaceEnd+(Face*LocalShadowPages.Count+Page)*4,new(Scale,Scale,
                        (float)(X+LocalShadowPages.Gutter)/AtlasSize,(float)(Y+LocalShadowPages.Gutter)/AtlasSize));
                    var PageProjection=Projection*Crop;
                    var DrawIndices=Output.Slice(Start+19,Count);
                    this.NextPages[Slot]=new(PageProjection,this.NextDraws.Count,Count);
                    foreach(var Draw in DrawIndices){this.NextDraws.Add((int)Draw);}
                    if(Prior is not null&&ReferenceEquals(Prior.Scene,Frame.Scene)&&Slot<this.ResidentCount
                        &&this.PageMatches(Slot,PageProjection,DrawIndices,Prior,Frame)){
                        this.Plan.RemoveRange(Start,19+Count);
                    }else{
                        Matrix(Output,Start,PageProjection);
                        Output[Start+16]=X;
                        Output[Start+17]=Y;
                        Output[Start+18]=Count;
                    }
                    Slot++;
                }
            }
        }
        var Packet=MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(this.Plan)).ToArray();
        this.ResidentCount=Slot;
        (this.ResidentPages,this.NextPages)=(this.NextPages,this.ResidentPages);
        (this.ResidentDraws,this.NextDraws)=(this.NextDraws,this.ResidentDraws);
        return Packet;
    }
    private bool PageMatches(int Slot,Matrix4x4 Projection,ReadOnlySpan<float>DrawIndices,PortableFrame Before,PortableFrame After){
        var Page=this.ResidentPages![Slot];
        if(Page.Projection!=Projection||Page.DrawCount!=DrawIndices.Length){return false;}
        for(var I=0;I<DrawIndices.Length;I++){
            var Previous=Before.Draws[this.ResidentDraws[Page.FirstDraw+I]];
            var Current=After.Draws[(int)DrawIndices[I]];
            if(Previous.Mesh!=Current.Mesh||Previous.Pose!=Current.Pose||Previous.MeshRevision!=Current.MeshRevision){return false;}
        }
        return true;
    }
    private static void Matrix(Span<float>Data,int Offset,Matrix4x4 Value)=>MemoryMarshal.Write(MemoryMarshal.AsBytes(Data.Slice(Offset,16)),in Value);
    private static void Write(Span<float>Data,int Offset,Vector4 Value)=>MemoryMarshal.Write(MemoryMarshal.AsBytes(Data.Slice(Offset,4)),in Value);
}
