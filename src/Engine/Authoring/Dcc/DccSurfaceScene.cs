using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>材質、ドット絵、画面の仕上げを、ゲームの標準部品としてシーンに書く。</summary>
public static class DccSurfaceScene{
    private const string SpriteType="AIGameEngine.Runtime.Windows.Sprite";
    private const string SurfaceType="AIGameEngine.Runtime.Windows.SurfaceMaterial";
    private const string PartsType="AIGameEngine.Runtime.Windows.MeshMaterials";
    private const string StaticMeshType="AIGameEngine.Runtime.Windows.StaticMesh";
    private const string SkeletalMeshType="AIGameEngine.Runtime.Animation.SkeletalMesh";
    private const string PrimitiveMeshType="AIGameEngine.Runtime.Windows.PrimitiveMesh";
    private const string VolumeType="AIGameEngine.Runtime.Lighting.PostProcessVolume";

    /// <summary>
    /// ドット絵を、立てた板の絵として置く。同じ絵が既に置いてあれば増やさず、コマの並びと速さだけを合わせる。
    /// 大きさは、縦横の比が変わった時だけ、高さを残して幅を直す。
    /// </summary>
    public static (string Text,string Id) PlaceSprite(Document Doc,string Name,string PicturePath,DccPixelRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Wide=Recipe.Width/(decimal)Recipe.Height;
        JsonObject Moving()=>new(){
            ["Columns"]=Recipe.Frames.Count,["Rows"]=1,["First"]=0,["Count"]=Recipe.Frames.Count,
            ["FramesPerSecond"]=(decimal)Recipe.FramesPerSecond,["Loop"]=Recipe.Loop
        };
        var Picture=Moving();
        Picture["Width"]=Recipe.Width*(decimal)DccPixelRecipe.MetersPerDot;
        Picture["Height"]=Recipe.Height*(decimal)DccPixelRecipe.MetersPerDot;
        Picture["Facing"]="Upright";
        var Made=new SceneGeneratedNode(Name,[
            SceneEditing.TransformComponent(0,0,0),
            SceneEditing.GeneratedComponent(SpriteType,Picture),
            SceneEditing.GeneratedComponent(SurfaceType,new(){
                ["Blend"]="Masked",["ColorR"]=1,["ColorG"]=1,["ColorB"]=1,["Roughness"]=1,["ColorMap"]=PicturePath
            })
        ],[]);
        return SceneEditing.PlaceOrMerge(Doc,
            Node=>SceneEditing.MembersOf(Node,SpriteType)!=null&&(string?)SceneEditing.MembersOf(Node,SurfaceType)?["ColorMap"]==PicturePath,
            Made,
            Node=>{
                var Members=Moving();
                var Old=SceneEditing.MembersOf(Node,SpriteType)!;
                var Height=NumberOf(Old,"Height",1);
                if(Math.Abs(NumberOf(Old,"Width",1)-Height*Wide)>Height*0.001m){Members["Width"]=Height*Wide;}
                return [SceneEditing.GeneratedComponent(SpriteType,Members)];
            });
    }

    /// <summary>
    /// 画面の仕上げを、シーンの <c>PostProcessVolume</c> に書く。既にあれば、画面で決めた項目だけを書き換え、自動露出やほかの材質は残す。
    /// </summary>
    /// <param name="ScreenMaterial">画面全体に掛ける材質。使わないなら null。</param>
    public static (string Text,string Id) ApplyPostProcess(Document Doc,DccPostProcessRecipe Recipe,string? ScreenMaterial){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Tint=DccPostProcessCompiler.TintOf(Recipe);
        var ToneMapper="UnrealFilmic";
        if(Recipe.TonemapMode==DccPostTonemapMode.Neutral){ToneMapper="Legacy";}
        JsonObject Values(string Others)=>new(){
            ["ExposureCompensation"]=Rounded(1f+Recipe.ExposureEv),
            ["ToneMapper"]=ToneMapper,
            ["BloomIntensity"]=Rounded(Recipe.BloomIntensity),
            ["VignetteIntensity"]=Rounded(Recipe.VignetteIntensity),
            ["ChromaticAberration"]=Rounded(Recipe.ChromaticAberration*5f),
            ["Saturation"]=Rounded(Recipe.Saturation),
            ["Contrast"]=Rounded(Recipe.Contrast),
            ["TintR"]=Rounded(Tint.X),["TintG"]=Rounded(Tint.Y),["TintB"]=Rounded(Tint.Z),
            ["Materials"]=Others
        };
        return SceneEditing.PlaceOrMerge(Doc,
            static Node=>SceneEditing.MembersOf(Node,VolumeType)!=null,
            new SceneGeneratedNode(T("画面の仕上げ","Screen finish","Acabado de pantalla","画面后期","화면 마무리"),[SceneEditing.TransformComponent(0,0,0),SceneEditing.GeneratedComponent(VolumeType,Values(ScreenMaterial??""))],[]),
            Node=>{
                var Old=(string?)SceneEditing.MembersOf(Node,VolumeType)!["Materials"]??"";
                //前にこの道具で付けた物は、今の物と入れ替える
                var Kept=Old.Split('|',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                    .Where(static Entry=>!Entry.Split('?')[0].EndsWith(DccAssetBridge.ScreenMaterialSuffix,StringComparison.OrdinalIgnoreCase)).ToList();
                if(ScreenMaterial!=null){Kept.Add(ScreenMaterial);}
                return [SceneEditing.GeneratedComponent(VolumeType,Values(string.Join('|',Kept)))];
            });
    }

    /// <summary>
    /// 選んだ物に材質を当てる。選んだ物が形を持たなければ、その下にある形に当てる。
    /// 読み込んだモデルには材質のファイルをつなぐので、後で材質を保存し直せば、当てた物すべてが変わる。
    /// </summary>
    /// <returns>当てた物の名前。</returns>
    public static (string Text,IReadOnlyList<string> Names) ApplyMaterial(Document Doc,string GameDirectory,string NodeId,string MaterialPath){
        ArgumentException.ThrowIfNullOrWhiteSpace(MaterialPath);
        var Look=JsonNode.Parse(File.ReadAllText(Path.Combine(GameDirectory,MaterialPath)))!.AsObject();
        var Scene=JsonNode.Parse(Doc.Text)!.AsObject();
        var Chosen=SceneEditing.Walk(Scene["root"]!.AsObject()).Select(static Entry=>Entry.Node).FirstOrDefault(Node=>(string?)Node["id"]==NodeId)
            ??throw new InvalidOperationException(T("選んだ物が、シーンにありません。","The selected object is not in the scene.","El objeto seleccionado no está en la escena.","所选对象不在场景中。","선택한 것이 씬에 없습니다."));
        var Targets=new List<JsonObject>{Chosen};
        if(!HasShape(Chosen)){Targets=[..SceneEditing.Walk(Chosen).Select(static Entry=>Entry.Node).Where(HasShape)];}
        if(Targets.Count==0){throw new InvalidOperationException(T("選んだ物には形がありません。モデルか、箱や球などの形を選んでください。","The selected object has no shape. Select a model or a shape such as a box or sphere.","El objeto seleccionado no tiene forma. Elija un modelo o una forma como una caja o esfera.","所选对象没有形状。请选择模型或长方体、球体等形状。","선택한 것에 형태가 없습니다. 모델이나 상자, 구 같은 형태를 고르세요."));}
        foreach(var Target in Targets){
            var Parts=0;
            if(SceneEditing.MembersOf(Target,SurfaceType)==null){Parts=PartsOf(GameDirectory,Target);}
            if(Parts>0){
                Doc=Doc with{Text=SceneEditing.MergeMembers(Doc,(string)Target["id"]!,PartsType,new(){["Paths"]=string.Join('|',Enumerable.Repeat(MaterialPath,Parts))})};
            }else{
                Doc=Doc with{Text=SceneEditing.ReplaceMembers(Doc,(string)Target["id"]!,SurfaceType,Look)};
            }
        }
        return (Doc.Text,[..Targets.Select(static Node=>(string?)Node["name"]??"")]);
    }

    private static bool HasShape(JsonObject Node)=>
        SceneEditing.MembersOf(Node,StaticMeshType)!=null||SceneEditing.MembersOf(Node,SkeletalMeshType)!=null||SceneEditing.MembersOf(Node,PrimitiveMeshType)!=null;

    /// <summary>読み込んだモデルの、材質を分けて持てる部分の数。箱や球、glTF でないモデルは 0。</summary>
    private static int PartsOf(string GameDirectory,JsonObject Node){
        var Asset=(string?)(SceneEditing.MembersOf(Node,StaticMeshType)??SceneEditing.MembersOf(Node,SkeletalMeshType))?["AssetPath"];
        if(Asset==null||Path.GetExtension(Asset).ToLowerInvariant() is not(".glb" or ".gltf")){return 0;}
        var Full=Path.Combine(GameDirectory,Asset);
        if(!File.Exists(Full)){return 0;}
        return AssetGltf.Read(Full).PartCount;
    }

    private static decimal NumberOf(JsonObject Members,string Name,decimal Otherwise){
        if(Members[Name] is JsonValue Value&&Value.GetValueKind()==JsonValueKind.Number){return Value.GetValue<JsonElement>().GetDecimal();}
        return Otherwise;
    }

    private static decimal Rounded(float Value)=>decimal.Round((decimal)Value,4);
}
