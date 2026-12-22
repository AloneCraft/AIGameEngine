using System.Numerics;

namespace AIGameEngine.Studio;

/// <summary>
/// 1 つの物の頂点の範囲と、子を含めた大きさ。子の頂点は、親の頂点のすぐ後ろに並ぶ。
/// </summary>
internal readonly record struct NodeSpan(int First,int Own,int WithChildren,int LastNode,Vector3 Minimum,Vector3 Maximum);

internal sealed partial record ScenePreviewGeometry(float[] Vertices,string[] Nodes,Vector3 Center,float Radius,int MissingAssets,
    Vector3 TowardLight,Vector3 SunRadiance,Vector3 SkyRadiance,float? ShadowBiasMeters,Vector3? AtmosphereRadiance,
    bool UseUnrealFilmic,NodeSpan[] Spans,string? SunNode,Vector3 SkyDepth,string[] Lights,Vector3? Metering) {
    internal const int VertexStride=19;

    // Metering は自動の露出の範囲で、最小と最大の EV100、露出補正。手動の露出では null。
    /// <summary>空と連動する太陽の ID。空がなければ、いちばん明るい平行光源があっても null。</summary>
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

    internal string? Pick(Vector3 Origin,Vector3 Direction)=>this.PickHit(Origin,Direction)?.Id;
    internal Vector3? PickPosition(Vector3 Origin,Vector3 Direction)=>
        this.PickHit(Origin,Direction) is { } Hit?Origin+Direction*Hit.Distance:null;

    private (string Id,float Distance)? PickHit(Vector3 Origin,Vector3 Direction){
        var Nearest=float.PositiveInfinity;
        var Selected=-1;
        Vector3 Vertex(int Index)=>new(this.Vertices[Index],this.Vertices[Index+1],this.Vertices[Index+2]);
        for(var I=0;I<this.Vertices.Length;I+=3*VertexStride){
            var A=Vertex(I);var B=Vertex(I+VertexStride)-A;var C=Vertex(I+2*VertexStride)-A;
            var Cross=Vector3.Cross(Direction,C);
            var Determinant=Vector3.Dot(B,Cross);
            if(MathF.Abs(Determinant)<1e-7f){continue;}
            var From=Origin-A;
            var U=Vector3.Dot(From,Cross)/Determinant;
            if(U<0||U>1){continue;}
            var Q=Vector3.Cross(From,B);
            var V=Vector3.Dot(Direction,Q)/Determinant;
            if(V<0||U+V>1){continue;}
            var Distance=Vector3.Dot(C,Q)/Determinant;
            if(Distance>.04f&&Distance<Nearest){Nearest=Distance;Selected=(int)this.Vertices[I+6];}
        }
        return Selected>=0?(this.Nodes[Selected],Nearest):null;
    }
}
