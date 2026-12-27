using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Deformable;
using CSharpGameEngine.Runtime.Windows;
namespace SkinnedClothProbe;
/// <summary>
/// 服の付いた小さなモデル（腰、2 本の脚、ベルト、スカート）を実際に取り込み、描画側と同じ形の並びから布を組み立てて、脚を振る。
/// 合えば終了コード 0。引数にファイル名があれば、測った値を JSON で書く。
/// </summary>
internal static class Probe {
    private const string Model="Assets/Skirt.glb";
    private const float LegRadius=0.07f;
    private static int Main(string[] Arguments){
        var Bundle=SkeletalAssetCache.Asset(Model);
        var Skeleton=SkeletalAssetCache.Skeleton(Model);
        List<StageMeshCreateInfo>Meshes=[];
        List<StageMaterialCreateInfo>Materials=[];
        var (Placements,Skinned)=StageModelAssets.AppendSkeletal(Bundle,Meshes,Materials);
        // 部品の名前の一覧が、描画側の形の並びと合っているか。
        var Named=SkinnedParts.List(Bundle.Model,Index=>Bundle.Meshes[Index].Submeshes.Length);
        var Matching=0;
        foreach(var Placement in Placements){
            var Order=Array.IndexOf(Skinned,Placement.MeshIndex);
            if(Order>=0&&Order<Named.Count&&Named[Order].Names.Any(Name=>Name.EndsWith(Placement.Node,StringComparison.Ordinal))){ Matching++; }
        }
        List<string>Reports=[];
        void Report(string Key,string Message)=>Reports.Add(Message);
        var Missing=new SkinnedClothState();
        Missing.Wanted.Add(new SkinnedCloth { Parts="Cape" });
        Missing.Build(Model,Skeleton,Skinned,Index=>Meshes[Index],Report);
        var Reported=Reports.Count==1&&Reports[0].Contains("Cape")&&Reports[0].Contains("Outfit");
        Reports.Clear();
        var State=new SkinnedClothState();
        State.Wanted.Add(new SkinnedCloth { Parts="Outfit/primitive0" });
        State.Build(Model,Skeleton,Skinned,Index=>Meshes[Index],Report);
        if(State.Parts.Count!=1){
            Console.Error.WriteLine($"布の部品が {State.Parts.Count} 個。{string.Join(' ',Reports)}");
            // 組み立てられない場合も、判定できるように個数を書く。
            Write(Arguments,new(){["placements"]=Placements.Length,["matchingPlacements"]=Matching,["missingReported"]=Reported,["clothParts"]=State.Parts.Count});
            return 1;
        }
        // 点の上限の指定が、布の計算まで届くか。このスカートは 800 点なので、2 倍以上になる上限では粗くする。
        var Coarse=new SkinnedClothState();
        Coarse.Wanted.Add(new SkinnedCloth { Parts="Outfit/primitive0",SimulationPoints=250 });
        Coarse.Build(Model,Skeleton,Skinned,Index=>Meshes[Index],Report);
        var Source=State.Parts[0].Source;
        var Skin=Source.Skin!;
        var Surface=new SurfaceMesh(Source.Positions,[.. Source.Indices.Select(static Value=>(int)Value)]);
        var Pose=Skeleton.Rest.ToArray();
        var Joints=new Matrix4x4[Skeleton.JointCount];
        var Palette=new Matrix4x4[Skeleton.JointCount];
        var Legs=new[]{Skeleton.IndexOf("LeftLeg"),Skeleton.IndexOf("RightLeg")};
        Skeleton.ComputePalette(Pose,Joints,Palette);
        var Bind=Legs.Select(Leg=>Joints[Leg]).ToArray();
        var Top=Source.Positions.Max(static Value=>Value.Y);
        var Deepest=0f;var Rigid=0f;var PinnedError=0f;var Crossings=0;
        var Rigidly=new Vector3[Source.Positions.Count];
        var Clock=new Stopwatch();
        const int Frames=240;
        for(var Frame=0;Frame<Frames;Frame++){
            var Swing=MathF.Sin(Frame/60f*MathF.Tau)*1.1f;
            for(var Side=0;Side<2;Side++){
                Pose[Legs[Side]].Rotation=Quaternion.Normalize(Skeleton.Rest[Legs[Side]].Rotation*Quaternion.CreateFromAxisAngle(Vector3.UnitX,Side==0?Swing:-Swing));
            }
            Skeleton.ComputePalette(Pose,Joints,Palette);
            Clock.Start();
            State.Advance(Palette,Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f);
            Clock.Stop();
            var Places=State.Parts[0].Positions;
            for(var Vertex=0;Vertex<Places.Length;Vertex++){
                var Sum=Vector3.Zero;
                for(var Slot=0;Slot<8;Slot++){
                    var Weight=Skin.Weights[Vertex*8+Slot];
                    if(Weight>0f){ Sum+=Vector3.Transform(Source.Positions[Vertex],Palette[Skin.JointIndices[Vertex*8+Slot]])*Weight; }
                }
                Rigidly[Vertex]=Sum;
                if(Source.Positions[Vertex].Y>Top-1e-4f){ PinnedError=MathF.Max(PinnedError,Vector3.Distance(Places[Vertex],Sum)); }
            }
            for(var Side=0;Side<2;Side++){
                var Start=Joints[Legs[Side]].Translation;
                // 脚は、結び付けた姿勢で真下へ伸びている。
                var Down=Vector3.TransformNormal(Vector3.TransformNormal(new Vector3(0f,-0.55f,0f),Matrix4x4.Transpose(Bind[Side])),Joints[Legs[Side]]);
                Deepest=MathF.Max(Deepest,Depth(Places,Source.Indices,Start,Start+Down));
                Rigid=MathF.Max(Rigid,Depth(Rigidly,Source.Indices,Start,Start+Down));
            }
            if(Frame%12==0){
                var Points=Surface.VertexOfPoint.Select(Vertex=>Places[Vertex]).ToArray();
                Crossings=Math.Max(Crossings,Crossing(Points,Surface.Triangles,Surface.Edges));
            }
        }
        var Milliseconds=Clock.ElapsedMilliseconds/(float)Frames;
        var Values=new Dictionary<string,object>{
            ["skinnedMeshes"]=Skinned.Length,["clothParts"]=State.Parts.Count,["limitedPoints"]=Coarse.Cloth?.SimulationPointCount??0,["matchingPlacements"]=Matching,["placements"]=Placements.Length,["missingReported"]=Reported,
            ["points"]=Surface.Rest.Length,["deepest"]=Deepest,["rigidDeepest"]=Rigid,["pinnedError"]=PinnedError,["crossings"]=Crossings,["millisecondsPerFrame"]=Milliseconds,
        };
        Write(Arguments,Values);
        return Coarse.Cloth is { SimulationPointCount:>0 and <=250 }&&Matching==Placements.Length&&Reported&&Deepest<0.015f&&Rigid>0.03f&&PinnedError<1e-3f&&Crossings==0?0:1;
    }
    /// <summary>測った値を表示し、引数にファイル名があれば書く。開発ハーネスは、測定値を measures の中から読む。</summary>
    private static void Write(string[]Arguments,Dictionary<string,object>Values){
        var Json=JsonSerializer.Serialize(Values);
        Console.WriteLine(Json);
        if(Arguments.Length>0){ File.WriteAllText(Arguments[^1],$"{{\"measures\":{Json}}}"); }
    }
    private static float Depth(Vector3[]Places,IReadOnlyList<uint>Indices,Vector3 Start,Vector3 End){
        var Deepest=0f;
        var Along=End-Start;
        void Measure(Vector3 Point){
            var Near=Start+Along*Math.Clamp(Vector3.Dot(Point-Start,Along)/Along.LengthSquared(),0f,1f);
            Deepest=MathF.Max(Deepest,LegRadius-Vector3.Distance(Point,Near));
        }
        for(var Index=0;Index<Indices.Count;Index+=3){
            var A=Places[Indices[Index]];var B=Places[Indices[Index+1]];var C=Places[Indices[Index+2]];
            Measure(A);Measure(B);Measure(C);Measure((A+B+C)/3f);
        }
        return Deepest;
    }
    private static int Crossing(Vector3[]Places,int[]Triangles,int[]Edges){
        var Total=0;
        for(var Edge=0;Edge<Edges.Length;Edge+=2){
            var From=Places[Edges[Edge]];var Direction=Places[Edges[Edge+1]]-From;
            for(var Triangle=0;Triangle<Triangles.Length;Triangle+=3){
                var (A,B,C)=(Triangles[Triangle],Triangles[Triangle+1],Triangles[Triangle+2]);
                if(A==Edges[Edge]||A==Edges[Edge+1]||B==Edges[Edge]||B==Edges[Edge+1]||C==Edges[Edge]||C==Edges[Edge+1]){ continue; }
                var E1=Places[B]-Places[A];var E2=Places[C]-Places[A];
                var H=Vector3.Cross(Direction,E2);
                var Determinant=Vector3.Dot(E1,H);
                if(MathF.Abs(Determinant)<1e-12f){ continue; }
                var S=From-Places[A];
                var U=Vector3.Dot(S,H)/Determinant;
                var Q=Vector3.Cross(S,E1);
                var V=Vector3.Dot(Direction,Q)/Determinant;
                var T=Vector3.Dot(E2,Q)/Determinant;
                if(U>1e-4f&&V>1e-4f&&U+V<1f-1e-4f&&T>1e-4f&&T<1f-1e-4f){ Total++; }
            }
        }
        return Total;
    }
}
