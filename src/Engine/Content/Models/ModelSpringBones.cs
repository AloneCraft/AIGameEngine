using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
namespace CSharpGameEngine.Content.Models;
/// <summary>揺れる先端が当たる球。<paramref name="Tail"/> が <paramref name="Offset"/> と違えば、その間を結ぶカプセル。</summary>
/// <param name="Node">付いているノードの番号。</param>
/// <param name="Offset">ノードから見た中心の位置。</param>
/// <param name="Radius">半径（m）。</param>
public sealed record ModelSpringCollider(int Node,Vector3 Offset,Vector3 Tail,float Radius);
/// <summary>揺れる骨 1 本。<paramref name="Node"/> を回して、<paramref name="Tail"/> の位置が遅れて付いてくるようにする。</summary>
/// <param name="Tail">先端のノード。-1 なら、親から伸びる向きに 7cm 先。</param>
/// <param name="Stiffness">静止した向きへ戻ろうとする速さ（m/s）。</param>
/// <param name="Sag">下（<paramref name="Direction"/>）へ垂れる速さ（m/s）。モデルの作者が決める見た目の値で、重力加速度ではない。</param>
/// <param name="Drag">1 回の更新（1/60 秒）で失う速さの割合（0～1）。</param>
/// <param name="Radius">先端の当たりの半径（m）。</param>
/// <param name="Center">このノードと一緒に動く分は揺れにしない。-1 なら世界が基準。</param>
/// <param name="Colliders">当たる相手の番号。</param>
public sealed record ModelSpringJoint(int Node,int Tail,float Stiffness,float Sag,Vector3 Direction,float Drag,float Radius,int Center,ImmutableArray<int>Colliders);
/// <summary>モデルに付いている揺れもの（髪、服の端など）の設定。値はエンジンの座標で持つ。</summary>
public sealed record ModelSpringBones(ImmutableArray<ModelSpringJoint>Joints,ImmutableArray<ModelSpringCollider>Colliders) {
    public const string Schema="cge.spring-bones/1";
    /// <summary>骨と当たりの数の上限。</summary>
    public const int Maximum=4096;
    public ModelRuntimeBlock Write(){
        using var Bytes=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Bytes)){
            void Point(string Name,Vector3 Value){
                Writer.WriteStartArray(Name);Writer.WriteNumberValue(Value.X);Writer.WriteNumberValue(Value.Y);Writer.WriteNumberValue(Value.Z);Writer.WriteEndArray();
            }
            Writer.WriteStartObject();
            Writer.WriteStartArray("joints");
            foreach(var Joint in this.Joints){
                Writer.WriteStartObject();
                Writer.WriteNumber("node",Joint.Node);Writer.WriteNumber("tail",Joint.Tail);
                Writer.WriteNumber("stiffness",Joint.Stiffness);Writer.WriteNumber("sag",Joint.Sag);Point("direction",Joint.Direction);
                Writer.WriteNumber("drag",Joint.Drag);Writer.WriteNumber("radius",Joint.Radius);Writer.WriteNumber("center",Joint.Center);
                Writer.WriteStartArray("colliders");
                foreach(var Collider in Joint.Colliders){ Writer.WriteNumberValue(Collider); }
                Writer.WriteEndArray();
                Writer.WriteEndObject();
            }
            Writer.WriteEndArray();
            Writer.WriteStartArray("colliders");
            foreach(var Collider in this.Colliders){
                Writer.WriteStartObject();
                Writer.WriteNumber("node",Collider.Node);Point("offset",Collider.Offset);Point("tail",Collider.Tail);Writer.WriteNumber("radius",Collider.Radius);
                Writer.WriteEndObject();
            }
            Writer.WriteEndArray();
            Writer.WriteEndObject();
        }
        return new(Schema,[..Bytes.ToArray()]);
    }
    /// <summary>モデルの設定を読む。無ければ null。</summary>
    public static ModelSpringBones?Read(ModelData Model){
        var Block=Model.RuntimeBlocks.FirstOrDefault(static Block=>Block.Schema==Schema);
        if(Block is null){ return null; }
        if(Block.Payload.Length>16*1024*1024){ throw new InvalidDataException("Spring bone data exceeds its payload bound."); }
        try {
            using var Json=JsonDocument.Parse(Block.Payload.ToArray());
            static Vector3 Point(JsonElement Value)=>new(Value[0].GetSingle(),Value[1].GetSingle(),Value[2].GetSingle());
            var Joints=Json.RootElement.GetProperty("joints");
            var Colliders=Json.RootElement.GetProperty("colliders");
            if(Joints.GetArrayLength()>Maximum||Colliders.GetArrayLength()>Maximum){ throw new InvalidDataException("Spring bone data exceeds its count bound."); }
            return new(
                [..Joints.EnumerateArray().Select(static Value=>new ModelSpringJoint(Value.GetProperty("node").GetInt32(),Value.GetProperty("tail").GetInt32(),
                    Value.GetProperty("stiffness").GetSingle(),Value.GetProperty("sag").GetSingle(),Point(Value.GetProperty("direction")),
                    Value.GetProperty("drag").GetSingle(),Value.GetProperty("radius").GetSingle(),Value.GetProperty("center").GetInt32(),
                    [..Value.GetProperty("colliders").EnumerateArray().Select(static Index=>Index.GetInt32())]))],
                [..Colliders.EnumerateArray().Select(static Value=>new ModelSpringCollider(Value.GetProperty("node").GetInt32(),
                    Point(Value.GetProperty("offset")),Point(Value.GetProperty("tail")),Value.GetProperty("radius").GetSingle()))]);
        }catch(Exception Error)when(Error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException){
            throw new InvalidDataException("Invalid spring bone data.",Error);
        }
    }
}
