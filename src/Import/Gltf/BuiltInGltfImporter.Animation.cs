using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Cooking;
using CSharpGameEngine.Interchange;
using SharpGLTF.Schema2;
namespace CSharpGameEngine.Import.Gltf;
public sealed partial class BuiltInGltfImporter {
    /// <summary>形の差分（モーフ）。名前は、多くの道具が書く <c>extras.targetNames</c> から取る。</summary>
    private static ImmutableArray<InterchangeMorphTarget>ReadMorphs(Mesh Mesh,MeshPrimitive Primitive,int Count){
        var Names=Mesh.Extras?["targetNames"] as System.Text.Json.Nodes.JsonArray;
        var Weights=Mesh.MorphWeights;
        var Result=ImmutableArray.CreateBuilder<InterchangeMorphTarget>(Primitive.MorphTargetsCount);
        for(var Index=0;Index<Primitive.MorphTargetsCount;Index++){
            var Accessors=Primitive.GetMorphTargetAccessors(Index);
            IReadOnlyList<Vector3>?Read(string Semantic){
                if(!Accessors.TryGetValue(Semantic,out var Accessor)){ return null; }
                if(Accessor.Count!=Count){ throw new InvalidDataException("IMP101: a glTF morph target differs from its primitive in vertex count."); }
                return Accessor.AsVector3Array();
            }
            var (Positions,Normals,Tangents)=(Read("POSITION"),Read("NORMAL"),Read("TANGENT"));
            // 顔の表情のように、差分の数が多くても、1 つずつが動かす頂点は少ない。動く頂点だけを残す。
            var Moved=ImmutableArray.CreateBuilder<int>();
            for(var Vertex=0;Vertex<Count;Vertex++){
                if((Positions is not null&&Positions[Vertex]!=default)||(Normals is not null&&Normals[Vertex]!=default)||(Tangents is not null&&Tangents[Vertex]!=default)){ Moved.Add(Vertex); }
            }
            // 並びが空なら「全部の頂点」の意味になる。何も動かさない差分は、動かない頂点を 1 つだけ持つ。
            if(Moved.Count==0){ Moved.Add(0); }
            var Vertices=Moved.ToImmutable();
            ImmutableArray<Vector3>Pick(IReadOnlyList<Vector3>?Values)=>Values is null?[]:[..Vertices.Select(Vertex=>Values[Vertex])];
            var Name=Index<(Names?.Count??0)?Names![Index]?.ToString():null;
            Result.Add(new(Name??$"morph[{Index}]",Vertices,Positions is null?[..new Vector3[Vertices.Length]]:Pick(Positions),Pick(Normals),Pick(Tangents),Index<Weights.Count?Weights[Index]:0f,[]));
        }
        return Result.ToImmutable();
    }
    private static InterchangeInfluences?ReadInfluences(MeshPrimitive Primitive,int Count,IImportContext Context,string Source){
        if(Primitive.GetVertexAccessor("JOINTS_0") is null){ return null; }
        var Joints=new ushort[checked(Count*8)];
        var Weights=new float[Joints.Length];
        for(var Set=0;Primitive.GetVertexAccessor($"JOINTS_{Set}") is{}JointAccessor;Set++){
            if(Set>=2){ Context.Report(new(ImportSeverity.Warning,"IMP131",Identity,ImportPhase.Read,"Only the first eight influences per vertex are retained and normalized.",new(Source)));break; }
            if(Primitive.GetVertexAccessor($"WEIGHTS_{Set}") is not{}WeightAccessor||JointAccessor.Count!=Count||WeightAccessor.Count!=Count){ throw new InvalidDataException("IMP104: glTF joint and weight streams differ in length."); }
            var JointValues=JointAccessor.AsVector4Array();
            var WeightValues=WeightAccessor.AsVector4Array();
            for(var Vertex=0;Vertex<Count;Vertex++){
                for(var Component=0;Component<4;Component++){
                    var Joint=JointValues[Vertex][Component];
                    var Weight=WeightValues[Vertex][Component];
                    if(!float.IsFinite(Joint)||Joint<0f||Joint>ushort.MaxValue||Joint!=MathF.Truncate(Joint)||!float.IsFinite(Weight)||Weight<0f){ throw new InvalidDataException("IMP104: glTF has invalid joint indices or weights."); }
                    var Index=Vertex*8+Set*4+Component;
                    Joints[Index]=(ushort)Joint;Weights[Index]=Weight;
                }
            }
        }
        return new(8,[..Joints],[..Weights]);
    }
    private static (ImmutableArray<InterchangeSkeleton>Skeletons,ImmutableArray<InterchangeSkin>Skins)ReadSkins(ModelRoot Model,IReadOnlyDictionary<Node,int>NodeMap){
        var Skeletons=ImmutableArray.CreateBuilder<InterchangeSkeleton>();
        var Skins=ImmutableArray.CreateBuilder<InterchangeSkin>();
        foreach(var Skin in Model.LogicalSkins){
            if(Skin.Joints.Count==0){ throw new InvalidDataException("IMP104: glTF skin has no joints."); }
            static IEnumerable<Node>Ancestors(Node Node){ for(Node?Current=Node;Current is not null;Current=Current.VisualParent){ yield return Current; } }
            var Deform=Skin.Joints.ToHashSet();
            var Common=Ancestors(Skin.Joints[0]).FirstOrDefault(Candidate=>Skin.Joints.All(Joint=>Ancestors(Joint).Contains(Candidate)));
            var Parent=Common is not null&&Deform.Contains(Common)?Common.VisualParent:Common;
            var Closure=new HashSet<Node>();
            foreach(var Joint in Skin.Joints){ for(Node?Current=Joint;Current is not null&&Current!=Parent;Current=Current.VisualParent){ Closure.Add(Current); } }
            var Ordered=Closure.OrderBy(Joint=>NodeMap[Joint]).ToArray();
            var JointMap=Ordered.Select((Joint,Index)=>(Joint,Index)).ToDictionary(static Pair=>Pair.Joint,static Pair=>Pair.Index);
            var Flags=Ordered.Select(Joint=>(Deform.Contains(Joint)?InterchangeJointFlags.Deform:InterchangeJointFlags.Helper)
                |(Joint.VisualChildren.Any(Closure.Contains)?InterchangeJointFlags.None:InterchangeJointFlags.Leaf)).ToImmutableArray();
            var Name=Skin.Name??$"skin{Skins.Count}";
            Skeletons.Add(new(Name,[..Ordered.Select(Joint=>NodeMap[Joint])],Flags,Parent is null?-1:NodeMap[Parent]));
            Skins.Add(new(Name,Skeletons.Count-1,[..Skin.Joints.Select(Joint=>JointMap[Joint])],[..Skin.InverseBindMatrices],Matrix4x4.Identity,InterchangeSkinningMethod.LinearBlend));
        }
        return (Skeletons.ToImmutable(),Skins.ToImmutable());
    }
    /// <summary>動きの途中の合図。<c>extras.events</c> に <c>{"time":秒,"name":"名前","payload":"付け足し"}</c> を並べて書く。</summary>
    private static ImmutableArray<InterchangeAnimationEvent>ReadEvents(SharpGLTF.Schema2.Animation Animation,IImportContext Context,string Source){
        if(Animation.Extras?["events"] is not System.Text.Json.Nodes.JsonArray Items){ return []; }
        var Result=new List<InterchangeAnimationEvent>();
        var Skipped=0;
        foreach(var Item in Items){
            if(Item is System.Text.Json.Nodes.JsonObject Entry
                &&Entry["time"] is System.Text.Json.Nodes.JsonValue Time&&Time.GetValueKind()==System.Text.Json.JsonValueKind.Number
                &&Entry["name"] is System.Text.Json.Nodes.JsonValue Name&&Name.GetValueKind()==System.Text.Json.JsonValueKind.String){
                var Seconds=float.Parse(Time.ToJsonString(),System.Globalization.CultureInfo.InvariantCulture);
                if(float.IsFinite(Seconds)&&Seconds>=0f&&Name.ToString().Length>0){
                    Result.Add(new(Seconds,Name.ToString(),Entry["payload"]?.ToString()??string.Empty));
                    continue;
                }
            }
            Skipped++;
        }
        if(Skipped>0){ Context.Report(new(ImportSeverity.Warning,"IMP145",Identity,ImportPhase.Read,$"Animation '{Animation.Name}' has {Skipped} events without a name or a time of zero or more; they are skipped.",new(Source))); }
        return [..Result.OrderBy(static Event=>Event.TimeSeconds)];
    }
    private static ImmutableArray<InterchangeAnimationClip>ReadClips(ModelRoot Model,IReadOnlyDictionary<Node,int>NodeMap,IImportContext Context,string Source){
        var Clips=ImmutableArray.CreateBuilder<InterchangeAnimationClip>();
        foreach(var Animation in Model.LogicalAnimations){
            var Tracks=ImmutableArray.CreateBuilder<InterchangeTransformTrack>();
            var Duration=0f;
            foreach(var Node in Model.LogicalNodes){
                var Translation=Keys(Animation.FindTranslationChannel(Node)?.GetTranslationSampler());
                var Rotation=Keys(Animation.FindRotationChannel(Node)?.GetRotationSampler());
                var Scale=Keys(Animation.FindScaleChannel(Node)?.GetScaleSampler());
                if(Translation is null&&Rotation is null&&Scale is null){ continue; }
                Tracks.Add(new(NodeMap[Node],Translation,Rotation,Scale));
                Duration=MathF.Max(Duration,MathF.Max(Translation?.Times.LastOrDefault()??0f,MathF.Max(Rotation?.Times.LastOrDefault()??0f,Scale?.Times.LastOrDefault()??0f)));
            }
            InterchangeKeys<T>?Keys<T>(IAnimationSampler<T>?Sampler)where T:struct{
                if(Sampler is null){ return null; }
                List<(float Time,T Value)>Values;
                if(Sampler.InterpolationMode==AnimationInterpolationMode.CUBICSPLINE){
                    Context.Report(new(ImportSeverity.Warning,"IMP130",Identity,ImportPhase.Read,$"Animation '{Animation.Name}' cubic keys retain the existing linear-value playback contract.",new(Source)));
                    Values=[..Sampler.GetCubicKeys().Select(static Key=>(Key.Key,Key.Value.Value))];
                }else{ Values=[..Sampler.GetLinearKeys()]; }
                return new([..Values.Select(static Value=>Value.Time)],[..Values.Select(static Value=>Value.Value)],Sampler.InterpolationMode==AnimationInterpolationMode.STEP?InterchangeInterpolation.Step:InterchangeInterpolation.Linear,[],[]);
            }
            Clips.Add(new(Animation.Name??string.Empty,0f,Duration,0f,InterchangeClipFlags.None,Tracks.ToImmutable(),[],[],[],ReadEvents(Animation,Context,Source),null));
        }
        return Clips.ToImmutable();
    }
}
