namespace AIGameEngine.Authoring.Dcc;

/// <param name="ModelPath">軽くしたモデル。調べただけなら空。</param>
/// <param name="SwappedCount">シーンの中で差し替えた物の数。</param>
public sealed record DccAiOptimizeResult(
    string SourcePath,
    string ModelPath,
    string CollisionPath,
    int TrianglesBefore,
    int TrianglesAfter,
    int CollisionTriangles,
    int SwappedCount,
    string Summary);

public static partial class DccAiCommandService{
    /// <summary>ゲームのモデルを軽くし、別の名前で保存する。モデルを指定しなければ、重い順に大きさだけを答える。</summary>
    /// <param name="ReplaceInScene">シーンの中で元のモデルを使う所を、軽くした物に替える。</param>
    public static DccAiOptimizeResult OptimizeModel(GameWorkspace Workspace,string GameName,string ModelPath="",float Ratio=0.5f,int CollisionTriangles=200,
        string AssetName="",bool ReplaceInScene=false,string? ScenePath=null,DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDirectory=Workspace.GameDirectory(GameName);
        if(string.IsNullOrWhiteSpace(ModelPath)){return new("","","",0,0,0,0,DescribeModels(GameDirectory));}
        var Source=FindAsset(GameDirectory,ModelPath,".glb")??throw new FileNotFoundException($"モデル「{ModelPath}」がゲームにありません。"+DescribeModels(GameDirectory));
        var Name=AssetName.Trim();
        if(Name.Length==0){Name=Path.GetFileNameWithoutExtension(Source)+"_軽い";}
        Name=DccRecipeFiles.FreeName(GameDirectory,DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,Name);
        var Recipe=new DccModelOptimizeRecipe{Name=Name,Source=Source,Ratio=Ratio,CollisionTriangles=CollisionTriangles};
        var Result=DccModelOptimizer.Run(Path.Combine(GameDirectory,Source),Ratio,CollisionTriangles);
        var Saved=DccAssetBridge.SaveOptimizedModel(GameDirectory,Recipe,Result);
        var Swapped=0;
        var Summary=$"{Source} を軽くして {Saved.ModelPath} に保存しました。"+DccModelText.Describe(Result);
        if(ReplaceInScene){
            var Scene=PlaceInto(Workspace,GameName,ScenePath,Doc=>{
                (var Text,Swapped)=SceneEditing.SwapModel(Doc,Source,Saved.ModelPath,Saved.CollisionPath);
                return (Text,"");
            },OpenScene);
            Summary+=Scene==null?"シーンがないため、差し替えていません。":$"{Scene} で {Swapped} 個を差し替えました。";
        }
        return new(Source,Saved.ModelPath,Saved.CollisionPath,Result.Before.Triangles,Result.After.Triangles,Result.CollisionTriangles,Swapped,Summary);
    }

    /// <summary>重い順に、ゲームのモデルの大きさを書く。</summary>
    private static string DescribeModels(string GameDirectory){
        var Sizes=new List<(string Path,int Triangles)>();
        foreach(var Item in AssetsOf(GameDirectory,".glb")){
            try{
                Sizes.Add((Item,DccModelOptimizer.MeasureFile(Path.Combine(GameDirectory,Item)).Triangles));
            }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                Sizes.Add((Item,-1));
            }
        }
        if(Sizes.Count==0){return "ゲームに GLB のモデルがありません。";}
        var Listed=Sizes.OrderByDescending(static Item=>Item.Triangles).Take(5).Select(static Item=>$"{Item.Path}（{(Item.Triangles<0?"読めません":$"{Item.Triangles:N0} 三角形")}）");
        return $"ゲームのモデル {Sizes.Count} 個のうち、重い順: {string.Join("、",Listed)}。軽くするモデルの名前を指定してください。";
    }

    internal static string[] AssetsOf(string GameDirectory,params string[] Extensions){
        var Folder=Path.Combine(GameDirectory,"Assets");
        if(!Directory.Exists(Folder)){return [];}
        return [..Directory.EnumerateFiles(Folder,"*",SearchOption.AllDirectories).Where(Item=>Extensions.Contains(Path.GetExtension(Item),StringComparer.OrdinalIgnoreCase))
            .Select(Item=>Path.GetRelativePath(GameDirectory,Item).Replace('\\','/')).Order(StringComparer.Ordinal)];
    }

    /// <summary>場所か、ファイルの名前か、末尾のない名前で、素材を 1 つ探す。2 つ以上に当てはまれば、場所で選んでもらう。</summary>
    internal static string? FindAsset(string GameDirectory,string Name,params string[] Extensions){
        Name=Name.Trim().Replace('\\','/');
        var Items=AssetsOf(GameDirectory,Extensions);
        if(Items.FirstOrDefault(Item=>Item.Equals(Name,StringComparison.OrdinalIgnoreCase)) is {} Exact){return Exact;}
        var Same=Items.Where(Item=>Path.GetFileName(Item).Equals(Name,StringComparison.OrdinalIgnoreCase)||Path.GetFileNameWithoutExtension(Item).Equals(Name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(Same.Length>1){throw new InvalidOperationException($"「{Name}」は {Same.Length} 個あります。{string.Join("、",Same.Take(5))} のどれかを、場所で指定してください。");}
        return Same.FirstOrDefault();
    }

    /// <summary>文の中に名前が出てくる素材。なければ空。</summary>
    public static string FindAssetInText(string GameDirectory,string Text,params string[] Extensions)=>
        AssetsOf(GameDirectory,Extensions).Where(Item=>Text.Contains(Path.GetFileNameWithoutExtension(Item),StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(Item=>Text.Contains(Item,StringComparison.OrdinalIgnoreCase)).ThenByDescending(static Item=>Path.GetFileNameWithoutExtension(Item).Length).FirstOrDefault()??"";
}

/// <summary>軽くした結果を、画面と返事で同じ文にする。</summary>
public static class DccModelText{
    public static string Describe(DccOptimizedModel Result){
        ArgumentNullException.ThrowIfNull(Result);
        var Text=$"三角形 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}、頂点 {Result.Before.Vertices:N0} → {Result.After.Vertices:N0}、ファイル {Size(Result.Before.Bytes)} → {Size(Result.After.Bytes)}、面のずれの見積もり {Result.Error*100f:0.##}%（大きさに対して）。";
        if(Result.Collision!=null){Text+=$"当たり判定 {Result.CollisionTriangles:N0} 三角形。";}
        return Text+string.Join("",Result.Notes.Distinct());
    }

    public static string Size(long Bytes)=>Bytes>=1024*1024?$"{Bytes/1048576d:0.0} MB":$"{Bytes/1024d:0.0} KB";
}
