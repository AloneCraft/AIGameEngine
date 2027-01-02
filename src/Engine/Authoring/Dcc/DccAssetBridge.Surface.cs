using System.Numerics;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    internal const string ScreenMaterialSuffix=".screen.material.json";

    /// <summary>
    /// 層の編集データ（<c>.matlayers.json</c>）と、ゲームが読む材質（<c>.material.json</c>）を保存する。
    /// 層が 2 枚以上なら、重ねる計算（<c>.cgesurface</c>）も書き出す。
    /// </summary>
    public static DccSavedAssetResult SaveMaterialRecipe(string GameDirectory,DccMaterialRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Recipe.Layers.Count==0){throw new InvalidOperationException(T("材質の層が 1 つもありません。","The material has no layers.","El material no tiene ninguna capa.","材质中一个图层也没有。","머티리얼에 레이어가 하나도 없습니다."));}
        var Base=Recipe.Layers[0];
        DccSurfaceProgram? Program=null;
        if(Recipe.Layers.Count>1||Base.MaskSource!=DccMaskSource.Uniform){Program=DccMaterialCompiler.BuildSurface(Recipe);}
        var Look=LookOf(Base.BaseLinearColor,Base.Roughness,Base.Metallic,Base.EmissiveLinear);
        if(Recipe.ToonSteps>0){
            Look["Toon"]=true;
            Look["ToonShadowEdge"]=Rounded(DccToonBands.ShadowEdge(Recipe.ToonSteps));
            AddColor(Look,"ToonShadow",DccToonBands.Shadow);
            if(Recipe.ToonSteps>=3){
                Look["ToonDeepEdge"]=Rounded(DccToonBands.DeepEdge);
                AddColor(Look,"ToonDeep",DccToonBands.Deep);
            }
        }
        var (Saved,Material,Sidecars)=SaveSurface(GameDirectory,DccMaterialRecipe.Folder,DccMaterialRecipe.Suffix,Recipe.Name,Recipe.ToJson(),Look,Program);
        return new DccSavedAssetResult(Material,Path.Combine(GameDirectory,Material),[Saved,..Sidecars]);
    }

    /// <summary>ほかの道具が提案した材質を保存する。同じ名前の材質が既にあり、中身が違えば、直した物かもしれないので番号を付けて分ける。</summary>
    internal static DccSavedAssetResult SaveSuggestedMaterial(string GameDirectory,DccMaterialRecipe Recipe){
        var Full=DccRecipeFiles.Target(GameDirectory,DccMaterialRecipe.Folder,DccMaterialRecipe.Suffix,Recipe.Name);
        if(File.Exists(Full)&&!IsSameRecipe(File.ReadAllText(Full),Recipe)){
            Recipe.Name=DccRecipeFiles.FreeName(GameDirectory,DccMaterialRecipe.Folder,DccMaterialRecipe.Suffix,Recipe.Name);
        }
        return SaveMaterialRecipe(GameDirectory,Recipe);
    }

    private static bool IsSameRecipe(string Json,DccMaterialRecipe Recipe){
        try{
            return DccMaterialRecipe.ReadJson(Json).ToJson()==Recipe.ToJson();
        }catch(Exception Error)when(Error is System.Text.Json.JsonException or InvalidDataException){
            return false;
        }
    }

    /// <summary>ノードの編集データと、ゲームが読む材質、その計算を保存する。</summary>
    public static DccSavedAssetResult SaveShaderGraphAsset(string GameDirectory,DccShaderGraphRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Program=DccShaderGraphCompiler.BuildSurface(Recipe);
        //計算を読まない Studio の下書きの絵のために、真ん中あたりの色も書いておく
        var Middle=DccShaderGraphCompiler.EvaluateCpu(Recipe,new DccShaderSample(new Vector2(0.5f),Vector3.UnitZ,Vector3.UnitZ,0f));
        var Look=LookOf(Vector3.Min(Middle.LinearColor,Vector3.One),Middle.Roughness,Middle.Metallic,Vector3.Zero);
        var (Saved,Material,Sidecars)=SaveSurface(GameDirectory,DccShaderGraphRecipe.Folder,DccShaderGraphRecipe.Suffix,Recipe.Name,Recipe.ToJson(),Look,Program);
        return new DccSavedAssetResult(Saved,Path.Combine(GameDirectory,Saved),[Material,..Sidecars]);
    }

    /// <summary>
    /// 画面の仕上げの編集データを保存する。標準の <c>PostProcessVolume</c> にない走査線と色の段だけ、画面全体に掛ける材質として書き出す。
    /// </summary>
    public static DccSavedAssetResult SavePostProcessAsset(string GameDirectory,DccPostProcessRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Full=DccRecipeFiles.Target(GameDirectory,DccPostProcessRecipe.Folder,DccPostProcessRecipe.Suffix,Recipe.Name);
        var Stem=Path.GetFileName(Full)[..^DccPostProcessRecipe.Suffix.Length];
        var Files=new DccOutputFiles(GameDirectory,Full);
        var Outputs=WriteSurface(Files,ScreenMaterialPath(Stem),$"{DccPostProcessRecipe.Folder}/{Stem}.screen.cgesurface",GameDirectory,[],DccPostProcessCompiler.BuildScreen(Recipe),KeepWithoutProgram:false);
        Files.SaveRecipe(Recipe.ToJson(),Outputs.Take(1));
        return new DccSavedAssetResult($"{DccPostProcessRecipe.Folder}/{Path.GetFileName(Full)}",Full,Outputs);
    }

    internal static string ScreenMaterialPath(string Stem)=>$"{DccPostProcessRecipe.Folder}/{Stem}{ScreenMaterialSuffix}";

    private static (string Recipe,string Material,IReadOnlyList<string> Programs) SaveSurface(string GameDirectory,string Folder,string Suffix,string Name,string Json,JsonObject Look,DccSurfaceProgram? Program){
        var Full=DccRecipeFiles.Target(GameDirectory,Folder,Suffix,Name);
        var Stem=Path.GetFileName(Full)[..^Suffix.Length];
        var Files=new DccOutputFiles(GameDirectory,Full);
        var Outputs=WriteSurface(Files,$"{Folder}/{Stem}.material.json",$"{Folder}/{Stem}.cgesurface",GameDirectory,Look,Program,KeepWithoutProgram:true);
        Files.SaveRecipe(Json,Outputs.Take(1));
        return ($"{Folder}/{Stem}{Suffix}",Outputs[0],[..Outputs.Skip(1)]);
    }

    /// <summary>材質と、あればその計算を書く。計算がなくなれば、前に書いた物を消す。</summary>
    /// <returns>書いた物。先頭が材質。</returns>
    private static IReadOnlyList<string> WriteSurface(DccOutputFiles Files,string Material,string Code,string GameDirectory,JsonObject Look,DccSurfaceProgram? Program,bool KeepWithoutProgram){
        Files.RequireOwn(Material,IsUnreadableMaterial);
        DccGeneratedSource.RequireNotEdited(GameDirectory,Code);
        if(Program==null){
            if(Directory.Exists(Path.GetDirectoryName(Path.Combine(GameDirectory,Code)))){Files.Remove(Code);}
            if(!KeepWithoutProgram){
                if(File.Exists(Path.Combine(GameDirectory,Material))){Files.Remove(Material);}
                return [];
            }
            Files.Write(Material,Look.ToJsonString(JsonOptions)+"\n");
            return [Material];
        }
        Look["Program"]=Code;
        Look["ProgramValues"]=Program.Values;
        DccGeneratedSource.Write(GameDirectory,Code,Program.Code);
        Files.Write(Material,Look.ToJsonString(JsonOptions)+"\n");
        return [Material,Code];
    }

    /// <summary>この道具が前に書いていた、ゲームが読めない形の材質。</summary>
    private static bool IsUnreadableMaterial(string FullPath){
        var Text=File.ReadAllText(FullPath);
        return Text.Contains("\"structureHash\"",StringComparison.Ordinal)&&Text.Contains("\"shaders\"",StringComparison.Ordinal);
    }

    private static JsonObject LookOf(Vector3 Color,float Roughness,float Metallic,Vector3 Glow){
        var Look=new JsonObject();
        AddColor(Look,"Color",Color);
        Look["Roughness"]=Rounded(Roughness);
        Look["Metallic"]=Rounded(Metallic);
        if(Glow!=Vector3.Zero){AddColor(Look,"Emissive",Glow);}
        return Look;
    }

    private static void AddColor(JsonObject Look,string Name,Vector3 Color){
        Look[Name+"R"]=Rounded(Color.X);
        Look[Name+"G"]=Rounded(Color.Y);
        Look[Name+"B"]=Rounded(Color.Z);
    }

    private static decimal Rounded(float Value)=>decimal.Round((decimal)Value,4);
}
