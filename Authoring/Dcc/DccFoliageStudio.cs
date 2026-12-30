using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccFoliageKind{
    OakTree,
    PineTree,
    SakuraTree,
    MeadowBush
}

public enum DccSeasonKind{
    Spring,
    Summer,
    Autumn,
    Winter
}

/// <summary>
/// #5 プロシージャル植生・季節変化＆風揺れスタジオのレシピ。
/// パラメトリック樹木・草花を 3D メッシュ（GLB）＋風揺れパラメータとして出力する。
/// </summary>
public sealed class DccFoliageRecipe{
    public required string Name{get;set;}
    public DccFoliageKind Kind{get;set;}=DccFoliageKind.OakTree;
    public DccSeasonKind Season{get;set;}=DccSeasonKind.Spring;
    public float HeightMeters{get;set;}=4.2f;
    public float CanopyRadiusMeters{get;set;}=1.8f;
    public int BranchCount{get;set;}=5;
    public float WindSpeedMps{get;set;}=3.5f;
    public float WindTurbulence{get;set;}=0.45f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccFoliageRecipe);

    public static DccFoliageRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccFoliageRecipe)
            ??throw new InvalidOperationException("植生レシピの読み込みに失敗しました。");
    }

    public static DccFoliageRecipe CreatePreset(string Preset="oak",string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "pine" or "松" or "針葉樹"=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"AlpinePine":Name,
                Kind=DccFoliageKind.PineTree,Season=DccSeasonKind.Winter,
                HeightMeters=5.5f,CanopyRadiusMeters=1.4f,BranchCount=6,WindSpeedMps=4.5f
            },
            "sakura" or "cherry" or "桜"=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"SpringSakura":Name,
                Kind=DccFoliageKind.SakuraTree,Season=DccSeasonKind.Spring,
                HeightMeters=4.0f,CanopyRadiusMeters=2.2f,BranchCount=7,WindSpeedMps=2.8f
            },
            "bush" or "草" or "低木"=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"MeadowBush":Name,
                Kind=DccFoliageKind.MeadowBush,Season=DccSeasonKind.Summer,
                HeightMeters=1.1f,CanopyRadiusMeters=0.9f,BranchCount=4,WindSpeedMps=3.0f
            },
            _=>new DccFoliageRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"AncientOak":Name,
                Kind=DccFoliageKind.OakTree,Season=DccSeasonKind.Autumn,
                HeightMeters=4.6f,CanopyRadiusMeters=2.0f,BranchCount=5,WindSpeedMps=3.5f
            }
        };
    }
}

public sealed record DccFoliageBuildResult(
    DccMeshData Mesh,
    string LeafColorHex,
    string TrunkColorHex,
    float MaxWindSwayMeters,
    int LodClusterCount,
    string Summary);

/// <summary>
/// プロシージャル樹木・草花の 3D メッシュ生成・季節カラー・風揺れ計算エンジン。
/// </summary>
public static class DccFoliageGenerator{
    public static DccFoliageBuildResult Generate(DccFoliageRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var H=Math.Clamp(Recipe.HeightMeters,0.6f,12f);
        var R=Math.Clamp(Recipe.CanopyRadiusMeters,0.4f,5f);
        var Branches=Math.Clamp(Recipe.BranchCount,2,10);

        var Positions=new List<Vector3>();
        var Normals=new List<Vector3>();
        var Uvs=new List<Vector2>();
        var Indices=new List<int>();

        void AddPrism(Vector3 Center,float BottomR,float TopR,float Height,int Sides=6){
            var BaseIdx=Positions.Count;
            var HalfH=Height*0.5f;
            for(var I=0;I<Sides;I++){
                var A=MathF.Tau*I/Sides;
                var C=MathF.Cos(A);
                var S=MathF.Sin(A);
                var N=Vector3.Normalize(new Vector3(C,0.15f,S));
                Positions.Add(Center+new Vector3(C*BottomR,-HalfH,S*BottomR));
                Normals.Add(N);
                Uvs.Add(new Vector2(I/(float)Sides,0f));

                Positions.Add(Center+new Vector3(C*TopR,HalfH,S*TopR));
                Normals.Add(N);
                Uvs.Add(new Vector2(I/(float)Sides,1f));
            }
            for(var I=0;I<Sides;I++){
                var Next=(I+1)%Sides;
                var B0=BaseIdx+I*2;
                var T0=B0+1;
                var B1=BaseIdx+Next*2;
                var T1=B1+1;
                Indices.Add(B0);Indices.Add(B1);Indices.Add(T1);
                Indices.Add(B0);Indices.Add(T1);Indices.Add(T0);
            }
        }

        // 幹
        if(Recipe.Kind!=DccFoliageKind.MeadowBush){
            var TrunkH=H*0.58f;
            AddPrism(new Vector3(0f,TrunkH*0.5f,0f),R*0.18f,R*0.10f,TrunkH,6);
        }

        // 葉冠・枝クラスタ
        for(var B=0;B<Branches;B++){
            var Ang=MathF.Tau*B/Branches;
            var OffsetR=Recipe.Kind==DccFoliageKind.PineTree?0.15f*R:0.42f*R;
            var YPos=Recipe.Kind==DccFoliageKind.PineTree
                ?H*(0.35f+0.55f*(B/(float)Math.Max(1,Branches-1)))
                :Recipe.Kind==DccFoliageKind.MeadowBush?H*0.45f:H*0.72f+(B%2)*R*0.22f;
            var CrownR=Recipe.Kind==DccFoliageKind.PineTree?R*(1.1f-0.65f*(B/(float)Math.Max(1,Branches-1))):R*0.55f;
            var Cx=MathF.Cos(Ang)*OffsetR;
            var Cz=MathF.Sin(Ang)*OffsetR;
            AddPrism(new Vector3(Cx,YPos,Cz),CrownR,CrownR*0.28f,CrownR*1.15f,6);
        }

        var Mesh=new DccMeshData{
            Positions=Positions.ToArray(),
            Normals=Normals.ToArray(),
            Uvs=Uvs.ToArray(),
            Indices=Indices.ToArray()
        };

        var LeafHex=(Recipe.Kind,Recipe.Season) switch{
            (DccFoliageKind.SakuraTree,DccSeasonKind.Spring)=>"#F6A8C8",
            (_,DccSeasonKind.Spring)=>"#6CC45C",
            (_,DccSeasonKind.Summer)=>"#3B8E3A",
            (_,DccSeasonKind.Autumn)=>"#D96B27",
            _=>"#C8DCE8" // Winter snow-dusted
        };
        var TrunkHex=Recipe.Kind==DccFoliageKind.SakuraTree?"#59413A":"#63462F";
        var MaxSway=Math.Clamp(Recipe.WindSpeedMps*0.035f*(1f+Recipe.WindTurbulence)*(H/4f),0.02f,0.85f);
        var LodClusters=Math.Max(1,Mesh.TriangleCount/16);
        var Summary=$"植生「{Recipe.Name}」({Recipe.Kind}/{Recipe.Season}) · {Mesh.TriangleCount}三角形 / 最大風揺れ {MaxSway:0.00}m / 葉色 {LeafHex}";
        return new DccFoliageBuildResult(Mesh,LeafHex,TrunkHex,MaxSway,LodClusters,Summary);
    }
}
