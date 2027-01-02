using static AIGameEngine.Contracts.UiText;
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
        var Source=FindAsset(GameDirectory,ModelPath,".glb")??throw new FileNotFoundException(T($"モデル「{ModelPath}」がゲームにありません。",$"Model “{ModelPath}” is not in the game. ",$"El modelo «{ModelPath}» no está en el juego. ",$"游戏中没有模型“{ModelPath}”。",$"게임에 모델 ‘{ModelPath}’이(가) 없습니다. ")+DescribeModels(GameDirectory));
        var Name=AssetName.Trim();
        if(Name.Length==0){Name=Path.GetFileNameWithoutExtension(Source)+T("_軽い","_light","_ligero","_轻量","_경량");}
        Name=DccRecipeFiles.FreeName(GameDirectory,DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,Name);
        var Recipe=new DccModelOptimizeRecipe{Name=Name,Source=Source,Ratio=Ratio,CollisionTriangles=CollisionTriangles};
        var Result=DccModelOptimizer.Run(Path.Combine(GameDirectory,Source),Ratio,CollisionTriangles);
        var Saved=DccAssetBridge.SaveOptimizedModel(GameDirectory,Recipe,Result);
        var Swapped=0;
        var Summary=T($"{Source} を軽くして {Saved.ModelPath} に保存しました。",$"Optimized {Source} and saved it to {Saved.ModelPath}. ",$"Se aligeró {Source} y se guardó en {Saved.ModelPath}. ",$"已将 {Source} 减面并保存到 {Saved.ModelPath}。",$"{Source}을(를) 가볍게 만들어 {Saved.ModelPath}에 저장했습니다. ")+DccModelText.Describe(Result);
        if(ReplaceInScene){
            var Scene=PlaceInto(Workspace,GameName,ScenePath,Doc=>{
                (var Text,Swapped)=SceneEditing.SwapModel(Doc,Source,Saved.ModelPath,Saved.CollisionPath);
                return (Text,"");
            },OpenScene);
            Summary+=Scene==null?T("シーンがないため、差し替えていません。","There is no scene, so nothing was swapped.","No hay escena, así que no se sustituyó.","没有场景，因此未替换。","씬이 없어 바꾸지 않았습니다."):T($"{Scene} で {Swapped} 個を差し替えました。",$"Swapped {Swapped} in {Scene}.",$"Se sustituyeron {Swapped} en {Scene}.",$"在 {Scene} 中替换了 {Swapped} 个。",$"{Scene}에서 {Swapped}개를 바꿨습니다.");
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
        if(Sizes.Count==0){return T("ゲームに GLB のモデルがありません。","The game has no GLB models.","El juego no tiene modelos GLB.","游戏中没有 GLB 模型。","게임에 GLB 모델이 없습니다.");}
        var Listed=Sizes.OrderByDescending(static Item=>Item.Triangles).Take(5).Select(static Item=>{
            var Detail=Item.Triangles<0?T("読めません","unreadable","ilegible","无法读取","읽을 수 없음"):T($"{Item.Triangles:N0} 三角形",$"{Item.Triangles:N0} triangles",$"{Item.Triangles:N0} triángulos",$"{Item.Triangles:N0} 个三角形",$"삼각형 {Item.Triangles:N0}개");
            return T($"{Item.Path}（{Detail}）",$"{Item.Path} ({Detail})",$"{Item.Path} ({Detail})",$"{Item.Path}（{Detail}）",$"{Item.Path} ({Detail})");
        });
        return T($"ゲームのモデル {Sizes.Count} 個のうち、重い順: {string.Join("、",Listed)}。軽くするモデルの名前を指定してください。",$"Heaviest of {Sizes.Count} game models: {string.Join(", ",Listed)}. Specify the name of the model to optimize.",$"De {Sizes.Count} modelos del juego, los más pesados: {string.Join(", ",Listed)}. Indica el nombre del modelo a aligerar.",$"游戏的 {Sizes.Count} 个模型中最重的: {string.Join("、",Listed)}。请指定要减面的模型名称。",$"게임 모델 {Sizes.Count}개 중 무거운 순: {string.Join(", ",Listed)}. 가볍게 할 모델 이름을 지정하세요.");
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
        if(Same.Length>1){throw new InvalidOperationException(T($"「{Name}」は {Same.Length} 個あります。{string.Join("、",Same.Take(5))} のどれかを、場所で指定してください。",$"There are {Same.Length} files named “{Name}”. Specify one by path: {string.Join(", ",Same.Take(5))}.",$"Hay {Same.Length} llamados «{Name}». Indica por ruta uno de: {string.Join(", ",Same.Take(5))}.",$"“{Name}”有 {Same.Length} 个。请用路径指定其中之一: {string.Join("、",Same.Take(5))}。",$"‘{Name}’이(가) {Same.Length}개 있습니다. {string.Join(", ",Same.Take(5))} 중 하나를 경로로 지정하세요."));}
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
        var Text=T($"三角形 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}、頂点 {Result.Before.Vertices:N0} → {Result.After.Vertices:N0}、ファイル {Size(Result.Before.Bytes)} → {Size(Result.After.Bytes)}、面のずれの見積もり {Result.Error*100f:0.##}%（大きさに対して）。",$"Triangles {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}, vertices {Result.Before.Vertices:N0} → {Result.After.Vertices:N0}, file {Size(Result.Before.Bytes)} → {Size(Result.After.Bytes)}, estimated surface error {Result.Error*100f:0.##}% (of size). ",$"Triángulos {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}, vértices {Result.Before.Vertices:N0} → {Result.After.Vertices:N0}, archivo {Size(Result.Before.Bytes)} → {Size(Result.After.Bytes)}, error de superficie estimado {Result.Error*100f:0.##}% (respecto al tamaño). ",$"三角形 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}，顶点 {Result.Before.Vertices:N0} → {Result.After.Vertices:N0}，文件 {Size(Result.Before.Bytes)} → {Size(Result.After.Bytes)}，估计表面偏差 {Result.Error*100f:0.##}%（相对于大小）。",$"삼각형 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}, 정점 {Result.Before.Vertices:N0} → {Result.After.Vertices:N0}, 파일 {Size(Result.Before.Bytes)} → {Size(Result.After.Bytes)}, 면 오차 추정 {Result.Error*100f:0.##}%(크기 대비). ");
        if(Result.Collision!=null){Text+=T($"当たり判定 {Result.CollisionTriangles:N0} 三角形。",$"Collision: {Result.CollisionTriangles:N0} triangles.",$"Colisión: {Result.CollisionTriangles:N0} triángulos.",$"碰撞体 {Result.CollisionTriangles:N0} 个三角形。",$"충돌 판정 삼각형 {Result.CollisionTriangles:N0}개.");}
        return Text+string.Join("",Result.Notes.Distinct());
    }

    public static string Size(long Bytes)=>Bytes>=1024*1024?$"{Bytes/1048576d:0.0} MB":$"{Bytes/1024d:0.0} KB";
}
