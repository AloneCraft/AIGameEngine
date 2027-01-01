using System.Numerics;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>モデルを選んでいないときに使う、身長 1.7 m の見本の体。骨は無く、表情の差分を 6 つ持つ。正面は GLB のふつうの向き（+Z）。</summary>
public static class DccSampleBody{
    /// <summary>表情の名前。<see cref="DccExpressionWeights"/> と同じ順。</summary>
    public static readonly string[] Expressions=["Joy","Anger","Sad","Surprise","Blink","MouthOpen"];
    private static readonly Vector3 HeadCenter=new(0f,1.57f,0.01f);
    private static readonly Vector3 HeadSize=new(0.095f,0.13f,0.11f);

    public static byte[] Build(){
        var File=new DccGlbFile();
        var Body=new JsonArray();
        var Skin=AddMaterial(File,"Skin",new(0.78f,0.5f,0.36f));
        var Shirt=AddMaterial(File,"Clothes",new(0.16f,0.24f,0.62f));
        var Pants=AddMaterial(File,"Pants",new(0.09f,0.1f,0.16f));
        var Shoes=AddMaterial(File,"Shoes",new(0.12f,0.06f,0.03f));
        var Dark=AddMaterial(File,"Eyes",new(0.015f,0.012f,0.02f));
        var Lips=AddMaterial(File,"Mouth",new(0.35f,0.04f,0.05f));
        var Head=new DccShapeBuilder();
        Head.Tube([HeadCenter-new Vector3(0f,HeadSize.Y,0f),HeadCenter+new Vector3(0f,HeadSize.Y,0f)],static Along=>{
            var Round=MathF.Sqrt(Math.Max(0f,1f-(Along*2f-1f)*(Along*2f-1f)));
            return new(HeadSize.X*Round,HeadSize.Z*Round);
        },14,20);
        Head.Tube([new(0f,1.37f,0f),new(0f,1.48f,0f)],static _=>new(0.05f,0.05f),3,14);
        var Top=new DccShapeBuilder();
        Top.Tube([new(0f,0.93f,0f),new(0f,1.43f,0f)],static Along=>{
            var Wide=Along<0.35f?float.Lerp(0.145f,0.13f,Along/0.35f):Along<0.85f?float.Lerp(0.13f,0.175f,(Along-0.35f)/0.5f):float.Lerp(0.175f,0.06f,(Along-0.85f)/0.15f);
            return new(Wide,Wide*0.62f);
        },20,20);
        var (Legs,Feet)=(new DccShapeBuilder(),new DccShapeBuilder());
        Legs.Tube([new(0f,0.79f,0f),new(0f,0.95f,0f)],static Along=>new Vector2(float.Lerp(0.11f,0.148f,MathF.Sqrt(Along)),float.Lerp(0.07f,0.095f,MathF.Sqrt(Along))),8,20);
        foreach(var Side in new[]{-1f,1f}){
            Top.Tube([new(Side*0.15f,1.375f,0f),new(Side*0.35f,1.25f,0f),new(Side*0.52f,1.14f,0.01f)],static Along=>{
                var Thick=float.Lerp(0.06f,0.036f,Along)*MathF.Sqrt(Math.Clamp(Along/0.12f+0.1f,0f,1f));
                return new(Thick,Thick);
            },20,12);
            Head.Tube([new(Side*0.52f,1.14f,0.01f),new(Side*0.64f,1.06f,0.015f)],static Along=>{
                var Round=MathF.Sqrt(Math.Max(0f,1f-Along*Along*0.96f));
                return new(0.042f*Round,0.026f*Round);
            },6,10);
            Legs.Tube([new(Side*0.085f,0.9f,0f),new(Side*0.095f,0.46f,0.005f),new(Side*0.1f,0.08f,-0.01f)],static Along=>new(float.Lerp(0.083f,0.045f,Along),float.Lerp(0.085f,0.045f,Along)),20,14);
            Feet.Box(new(Side*0.1f-0.045f,0f,-0.06f),new(Side*0.1f+0.045f,0.09f,0.17f));
        }
        AddNode(File,Body,"body",[(Head,Skin),(Top,Shirt),(Legs,Pants),(Feet,Shoes)],[]);

        var Eyes=new DccShapeBuilder();
        Eyes.Patch(static (X,Y,Way)=>OnFace(-0.038f,0.02f,Eye(-1f,X,Y,Way)),Expressions.Length);
        Eyes.Patch(static (X,Y,Way)=>OnFace(0.038f,0.02f,Eye(1f,X,Y,Way)),Expressions.Length);
        Eyes.Patch(static (X,Y,Way)=>OnFace(-0.038f,0.055f,Brow(-1f,X,Y,Way)),Expressions.Length);
        Eyes.Patch(static (X,Y,Way)=>OnFace(0.038f,0.055f,Brow(1f,X,Y,Way)),Expressions.Length);
        var Mouth=new DccShapeBuilder();
        Mouth.Patch(static (X,Y,Way)=>OnFace(0f,-0.055f,Smile(X,Y,Way)),Expressions.Length);
        AddNode(File,Body,"face",[(Eyes,Dark),(Mouth,Lips)],Expressions);
        File.Array("scenes").Add((JsonNode)new JsonObject{["nodes"]=Body});
        File.Root["scene"]=0;
        return File.ToBytes();
    }

    /// <summary>顔の前の面に、少し浮かせて置く。</summary>
    private static Vector3 OnFace(float X,float Y,Vector2 Offset){
        var Flat=new Vector2(X,Y)+Offset;
        var Left=1f-Flat.X*Flat.X/(HeadSize.X*HeadSize.X)-Flat.Y*Flat.Y/(HeadSize.Y*HeadSize.Y);
        return HeadCenter+new Vector3(Flat.X,Flat.Y,HeadSize.Z*MathF.Sqrt(Math.Max(0f,Left))+0.004f);
    }

    /// <summary>円の中の場所（-1～1）を、目の形のずれにする。<paramref name="Way"/> は表情の番号、-1 なら元の形。</summary>
    private static Vector2 Eye(float Side,float X,float Y,int Way)=>Way switch{
        0=>new(X*0.018f,MathF.Max(Y,-0.1f)*0.014f+0.003f),
        1=>new(X*0.016f,MathF.Min(Y*0.014f,0.004f-X*Side*-0.006f)),
        2=>new(X*0.014f,Y*0.01f-0.002f),
        3=>new(X*0.018f,Y*0.021f),
        4=>new(X*0.018f,Y*0.0015f-0.003f),
        _=>new(X*0.015f,Y*0.014f)
    };

    private static Vector2 Brow(float Side,float X,float Y,int Way){
        // 内側は、左の眉なら X が正、右なら負。
        var Inner=-X*Side;
        var Lift=Way switch{0=>0.006f,1=>-0.008f-Inner*0.01f,2=>Inner*0.01f,3=>0.016f,_=>0f};
        return new(X*0.022f,Y*0.0035f+Lift);
    }

    private static Vector2 Smile(float X,float Y,int Way)=>Way switch{
        0=>new(X*0.042f,Y*0.006f+X*X*0.018f-0.006f),
        1=>new(X*0.024f,Y*0.005f-X*X*0.006f+0.002f),
        2=>new(X*0.026f,Y*0.0045f-X*X*0.014f+0.005f),
        3=>new(X*0.014f,Y*0.018f-0.004f),
        5=>new(X*0.026f,Y*0.02f-0.01f),
        _=>new(X*0.028f,Y*0.0045f)
    };

    private static int AddMaterial(DccGlbFile File,string Name,Vector3 Color)=>File.Add("materials",new JsonObject{
        ["name"]=Name,["pbrMetallicRoughness"]=new JsonObject{["baseColorFactor"]=new JsonArray(Color.X,Color.Y,Color.Z,1f),["metallicFactor"]=0f,["roughnessFactor"]=0.85f}
    });

    private static void AddNode(DccGlbFile File,JsonArray Siblings,string Name,(DccShapeBuilder Shape,int Material)[] Parts,string[] Targets){
        var Primitives=new JsonArray();
        foreach(var (Shape,Material) in Parts){
            Vector3[] Points=[..Shape.Points];
            int[] Indices=[..Shape.Indices];
            var Entry=new JsonObject{
                ["attributes"]=new JsonObject{["POSITION"]=File.AddVectors(Points),["NORMAL"]=File.AddVectors(DccCharacterModel.Smooth(Points,Indices)),["TEXCOORD_0"]=File.AddVectors([..Shape.Uvs])},
                ["indices"]=File.AddIndices(Indices),["material"]=Material
            };
            if(Targets.Length>0){
                Entry["targets"]=new JsonArray([..Enumerable.Range(0,Targets.Length).Select(Way=>(JsonNode)new JsonObject{
                    ["POSITION"]=File.AddVectors([..Shape.Moved.Select((Places,Vertex)=>Places[Way]-Points[Vertex])])
                })]);
            }
            Primitives.Add((JsonNode)Entry);
        }
        var Mesh=new JsonObject{["name"]=Name,["primitives"]=Primitives};
        if(Targets.Length>0){Mesh["extras"]=new JsonObject{["targetNames"]=new JsonArray([..Targets.Select(static Target=>(JsonNode)Target)])};}
        Siblings.Add((JsonNode)File.Add("nodes",new JsonObject{["name"]=Name,["mesh"]=File.Add("meshes",Mesh)}));
    }
}
