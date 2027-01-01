using System.Numerics;
using AIGameEngine.Import.Gltf;

namespace AIGameEngine.Studio;

/// <summary>
/// 1 つの物の境界ボックスと、子ノード番号の終端。
/// </summary>
internal readonly record struct NodeSpan(int LastNode,Vector3 Minimum,Vector3 Maximum);

/// <summary>
/// プレビュー用のユニークなメッシュ形状。Vertices は Position(3) + Normal(3) の 6 floats / 頂点。
/// </summary>
internal sealed record PreviewMesh(float[] Vertices,uint[] Indices,Vector3 Minimum,Vector3 Maximum);

/// <summary>
/// シーンに配置された 1 つのメッシュ描画要素。World はローカル→ワールド変換。
/// </summary>
internal readonly record struct PreviewInstance(int MeshIndex,int NodeIndex,Matrix4x4 World,Vector3 Color,ImportedWorldGrid? Grid);

/// <summary>
/// 同じメッシュを使う連続したインスタンスの範囲。DrawIndexed(indexCount, InstanceCount, 0, 0, FirstInstance) で描く。
/// </summary>
internal readonly record struct PreviewBatch(int MeshIndex,int FirstInstance,int InstanceCount);

internal sealed partial record ScenePreviewGeometry(
    PreviewMesh[] Meshes,PreviewInstance[] Instances,PreviewBatch[] Batches,float[] InstanceBuffer,
    string[] Nodes,Vector3 Center,float Radius,int MissingAssets,
    Vector3 TowardLight,Vector3 SunRadiance,Vector3 SkyRadiance,float? ShadowBiasMeters,Vector3? AtmosphereRadiance,
    bool UseUnrealFilmic,NodeSpan[] Spans,string? SunNode,Vector3 SkyDepth,string[] Lights,Vector3? Metering,
    bool IsPlaceholder=false,string? PlaceholderSummary=null){
    /// <summary>PreviewMesh.Vertices の 1 頂点あたりの float 数（Position 3 + Normal 3）。</summary>
    internal const int VertexStride=6;
    /// <summary>InstanceBuffer の 1 インスタンスあたりの float 数（mat4x4f + colorAndNode + grid + mainColor + subColor = 128 bytes）。</summary>
    internal const int InstanceStride=32;

    internal int TriangleCount{
        get{
            var Total=0;
            foreach(var Batch in this.Batches){Total+=(this.Meshes[Batch.MeshIndex].Indices.Length/3)*Batch.InstanceCount;}
            return Total;
        }
    }

    internal bool HasGeometry=>this.Instances.Length>0;

    /// <summary>指定ノード（子孫を含む）のワールド境界の中心と半径を返す。メッシュを持たなければ false。</summary>
    internal bool TryNodeBounds(string NodeId,out Vector3 Center,out float Radius){
        var Index=Array.IndexOf(this.Nodes,NodeId);
        if(Index>=0&&Index<this.Spans.Length){
            var Span=this.Spans[Index];
            if(float.IsFinite(Span.Minimum.X)&&float.IsFinite(Span.Minimum.Y)&&float.IsFinite(Span.Minimum.Z)
                &&float.IsFinite(Span.Maximum.X)&&float.IsFinite(Span.Maximum.Y)&&float.IsFinite(Span.Maximum.Z)
                &&Span.Minimum.X<=Span.Maximum.X&&Span.Minimum.Y<=Span.Maximum.Y&&Span.Minimum.Z<=Span.Maximum.Z){
                Center=(Span.Minimum+Span.Maximum)*.5f;
                Radius=MathF.Max(.5f,(Span.Maximum-Span.Minimum).Length()*.5f);
                return true;
            }
        }
        Center=default;
        Radius=0;
        return false;
    }

    // Metering は自動の露出の範囲で、最小と最大の EV100、露出補正。手動の露出では null。
    /// <summary>空と連動する太陽の ID。空がなければ、いちばん明るい平行光源があっても null。</summary>
    /// <summary>霧の濃さ（1 m あたり）、高さで薄くなる割合（1 m あたり）、基準の高さ。濃さ 0 は霧なし。</summary>
    internal Vector3 Fog{get;init;}
    /// <summary>光に掛けてある露出の倍率。</summary>
    internal float Exposure{get;init;}=1;
    internal string? SkySun=>this.AtmosphereRadiance==null?null:this.SunNode;

    /// <summary>
    /// 空の色に掛ける値。太陽が低いほど光が大気を長く通り、青から先に減る。真上で 1、地平線の少し下で暗くなる。
    /// 空気の厚みは、地面の丸みを含めた Kasten と Young の近似式で求める。
    /// </summary>
    internal Vector3 SkyShade(Vector3 TowardLight){
        var Degrees=MathF.Asin(Math.Clamp(TowardLight.Y,-1,1))*180/MathF.PI;
        var Low=MathF.Max(Degrees,0);
        var Thickness=1/(MathF.Sin(Low*MathF.PI/180)+.50572f*MathF.Pow(Low+6.07995f,-1.6364f));
        var Extra=-this.SkyDepth*MathF.Max(0,Thickness-1);
        var Day=Math.Clamp((Degrees+6)/6,0,1);
        return new Vector3(MathF.Exp(Extra.X),MathF.Exp(Extra.Y),MathF.Exp(Extra.Z))*(.02f+.98f*Day*Day*(3-2*Day));
    }

    internal Matrix4x4 ShadowProjection(Vector3 TowardLight){
        var Up=MathF.Abs(Vector3.Dot(TowardLight,Vector3.UnitY))>.95f?Vector3.UnitZ:Vector3.UnitY;
        var Extent=this.Radius*1.05f;
        var View=Matrix4x4.CreateLookAt(this.Center+TowardLight*Extent,this.Center,Up);
        return View*Matrix4x4.CreateOrthographic(2*Extent,2*Extent,0,2*Extent);
    }

    /// <param name="Hidden">画面で隠している物の番号。線が当たっても、後ろの物を選ぶ。</param>
    internal string? Pick(Vector3 Origin,Vector3 Direction,IReadOnlySet<int>? Hidden=null)=>this.PickHit(Origin,Direction,Hidden)?.Id;
    internal Vector3? PickPosition(Vector3 Origin,Vector3 Direction,IReadOnlySet<int>? Hidden=null)=>
        this.PickHit(Origin,Direction,Hidden) is {} Hit?Origin+Direction*Hit.Distance:null;

    private (string Id,float Distance)? PickHit(Vector3 Origin,Vector3 Direction,IReadOnlySet<int>? Hidden){
        var Nearest=float.PositiveInfinity;
        var Selected=-1;
        for(var InstIdx=0;InstIdx<this.Instances.Length;InstIdx++){
            ref readonly var Instance=ref this.Instances[InstIdx];
            if(Hidden?.Contains(Instance.NodeIndex)==true||!Matrix4x4.Invert(Instance.World,out var Inverse)){continue;}
            var Mesh=this.Meshes[Instance.MeshIndex];
            // レイ方向を正規化しないことで、ローカル空間の距離 t がそのままワールド空間の距離になる。
            var LocalOrigin=Vector3.Transform(Origin,Inverse);
            var LocalDirection=Vector3.TransformNormal(Direction,Inverse);
            if(!IntersectsBox(LocalOrigin,LocalDirection,Mesh.Minimum,Mesh.Maximum,Nearest)){continue;}
            var Vertices=Mesh.Vertices;
            var Indices=Mesh.Indices;
            for(var I=0;I<Indices.Length;I+=3){
                var Ia=(int)Indices[I]*VertexStride;
                var Ib=(int)Indices[I+1]*VertexStride;
                var Ic=(int)Indices[I+2]*VertexStride;
                var A=new Vector3(Vertices[Ia],Vertices[Ia+1],Vertices[Ia+2]);
                var B=new Vector3(Vertices[Ib],Vertices[Ib+1],Vertices[Ib+2])-A;
                var C=new Vector3(Vertices[Ic],Vertices[Ic+1],Vertices[Ic+2])-A;
                var Cross=Vector3.Cross(LocalDirection,C);
                var Determinant=Vector3.Dot(B,Cross);
                if(MathF.Abs(Determinant)<1e-7f){continue;}
                var From=LocalOrigin-A;
                var U=Vector3.Dot(From,Cross)/Determinant;
                if(U<0||U>1){continue;}
                var Q=Vector3.Cross(From,B);
                var V=Vector3.Dot(LocalDirection,Q)/Determinant;
                if(V<0||U+V>1){continue;}
                var Distance=Vector3.Dot(C,Q)/Determinant;
                if(Distance>.04f&&Distance<Nearest){Nearest=Distance;Selected=Instance.NodeIndex;}
            }
        }
        return Selected>=0?(this.Nodes[Selected],Nearest):null;
    }

    private static bool IntersectsBox(Vector3 Origin,Vector3 Direction,Vector3 Min,Vector3 Max,float MaxDistance){
        var TMin=.04f;
        var TMax=MaxDistance;
        for(var Axis=0;Axis<3;Axis++){
            var O=Axis==0?Origin.X:Axis==1?Origin.Y:Origin.Z;
            var D=Axis==0?Direction.X:Axis==1?Direction.Y:Direction.Z;
            var Low=Axis==0?Min.X:Axis==1?Min.Y:Min.Z;
            var High=Axis==0?Max.X:Axis==1?Max.Y:Max.Z;
            if(MathF.Abs(D)<1e-8f){
                if(O<Low||O>High){return false;}
                continue;
            }
            var InvD=1f/D;
            var T1=(Low-O)*InvD;
            var T2=(High-O)*InvD;
            if(T1>T2){(T1,T2)=(T2,T1);}
            if(T1>TMin){TMin=T1;}
            if(T2<TMax){TMax=T2;}
            if(TMin>TMax){return false;}
        }
        return true;
    }
}
