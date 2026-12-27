using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
namespace CSharpGameEngine.ContentCompiler.Tests;
/// <summary>
/// <see cref="VrmSample"/> の人物の頭に、後ろへ伸びる髪の骨 3 本（ノード 8〜10）と、背中の当たりを足す。
/// 1.0 と 0.x で同じ人物を表すので、当たりは取り込んだ後の同じ場所に来る。
/// </summary>
internal static class SpringSample {
    /// <summary>背骨の当たりの中心と、腰のカプセルの先端。取り込んだ後の座標で、骨から見た値。</summary>
    internal static readonly Vector3 Sphere=new(-0.1f,0.05f,0.02f);
    internal static readonly Vector3 Capsule=new(0f,0.2f,-0.1f);
    /// <summary>重力の向き。取り込んだ後の座標。</summary>
    internal static readonly Vector3 Down=new(-0.3f,-1f,0.2f);
    private static JsonArray Numbers(float X,float Y,float Z)=>new((JsonNode)X,(JsonNode)Y,(JsonNode)Z);
    internal static byte[]Build(bool Legacy){
        var Glb=new VrmSample(Legacy).Build();
        var Length=(int)BitConverter.ToUInt32(Glb,12);
        var Root=JsonNode.Parse(Encoding.UTF8.GetString(Glb,20,Length))!.AsObject();
        var Nodes=Root["nodes"]!.AsArray();
        // 1.0 は +Z、0.x は -Z が前なので、後ろへ伸びる髪の向きも逆になる。
        var Back=Legacy?1f:-1f;
        Nodes.Add(new JsonObject { ["name"]="hair1",["translation"]=Numbers(0f,0.1f,0.1f*Back),["children"]=new JsonArray((JsonNode)9) });
        Nodes.Add(new JsonObject { ["name"]="hair2",["translation"]=Numbers(0f,0f,0.2f*Back),["children"]=new JsonArray((JsonNode)10) });
        Nodes.Add(new JsonObject { ["name"]="hairEnd",["translation"]=Numbers(0f,0f,0.2f*Back) });
        Nodes[3]!["children"]!.AsArray().Add((JsonNode)8);
        var Extensions=Root["extensions"]!.AsObject();
        if(Legacy){
            static JsonObject Xyz(Vector3 Value)=>new() { ["x"]=Value.X,["y"]=Value.Y,["z"]=Value.Z };
            // 0.x の当たりは Unity の座標で、取り込んだ後の座標と同じ値を書く。
            Extensions["VRM"]!["secondaryAnimation"]=new JsonObject {
                ["colliderGroups"]=new JsonArray(
                    new JsonObject { ["node"]=2,["colliders"]=new JsonArray(new JsonObject { ["offset"]=Xyz(Sphere),["radius"]=0.1f }) }),
                ["boneGroups"]=new JsonArray(new JsonObject { ["stiffiness"]=1.5f,["gravityPower"]=0.5f,["gravityDir"]=Xyz(Down),["dragForce"]=0.3f,["hitRadius"]=0.02f,
                    ["bones"]=new JsonArray((JsonNode)8),["colliderGroups"]=new JsonArray((JsonNode)0) })
            };
        } else {
            // 1.0 の人物は glTF の +Z を向くので、ノードから見た位置も世界の向きも、左右が取り込んだ後と逆になる。
            static JsonArray Local(Vector3 Value)=>Numbers(-Value.X,Value.Y,Value.Z);
            JsonObject Joint(int Node)=>new() { ["node"]=Node,["stiffness"]=1.5f,["gravityPower"]=0.5f,["gravityDir"]=Numbers(-Down.X,Down.Y,Down.Z),["dragForce"]=0.3f,["hitRadius"]=0.02f };
            Root["extensionsUsed"]!.AsArray().Add((JsonNode)"VRMC_springBone");
            Extensions["VRMC_springBone"]=new JsonObject {
                ["specVersion"]="1.0",
                ["colliders"]=new JsonArray(
                    new JsonObject { ["node"]=2,["shape"]=new JsonObject { ["sphere"]=new JsonObject { ["offset"]=Local(Sphere),["radius"]=0.1f } } },
                    new JsonObject { ["node"]=1,["shape"]=new JsonObject { ["capsule"]=new JsonObject { ["offset"]=Numbers(0f,0f,0f),["radius"]=0.05f,["tail"]=Local(Capsule) } } }),
                ["colliderGroups"]=new JsonArray(new JsonObject { ["colliders"]=new JsonArray((JsonNode)0,(JsonNode)1) }),
                ["springs"]=new JsonArray(new JsonObject { ["joints"]=new JsonArray(Joint(8),Joint(9),Joint(10)),["colliderGroups"]=new JsonArray((JsonNode)0) })
            };
        }
        var Text=Encoding.UTF8.GetBytes(Root.ToJsonString());
        var Padded=new byte[(Text.Length+3)/4*4];
        Array.Fill(Padded,(byte)' ');
        Text.CopyTo(Padded,0);
        var Rest=Glb.AsSpan(20+Length).ToArray();
        using var Result=new MemoryStream();
        using var Writer=new BinaryWriter(Result);
        Writer.Write(0x46546C67u);Writer.Write(2u);Writer.Write((uint)(20+Padded.Length+Rest.Length));
        Writer.Write((uint)Padded.Length);Writer.Write(0x4E4F534Au);Writer.Write(Padded);
        Writer.Write(Rest);
        Writer.Flush();
        return Result.ToArray();
    }
}
