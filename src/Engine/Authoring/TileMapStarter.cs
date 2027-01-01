using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Maps;
using File=System.IO.File;

namespace AIGameEngine.Authoring;

/// <param name="Path">作った地図（ゲームからの道）。</param>
/// <param name="CreatedTileSet">一緒に作ったタイル定義の道。前からある定義を使ったときは null。</param>
internal sealed record NewTileMap(string Path,string? CreatedTileSet);

/// <summary>
/// 地図の作り始め。ゲームにタイル定義がなければ、絵（PNG）と定義（<c>.cgetileset</c>）を初めに作る。
/// どれも、ゲームの <c>TileMapView</c> がそのまま読む形式。すでにあるファイルは書き換えない。
/// </summary>
internal static partial class TileMapStarter{
    private const string Folder="Assets/地図";

    internal static NewTileMap CreateMap(string GameRoot,string Name,int Width,int Height){
        if(Name.Length==0||Name.StartsWith('.')||Name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0){throw new InvalidOperationException("ファイル名に使える地図の名前を入れてください。");}
        var Relative=$"{Folder}/{Name}{TileMapDocument.Extension}";
        var Target=System.IO.Path.Combine(GameRoot,Relative);
        if(File.Exists(Target)){throw new InvalidOperationException("同じ名前の地図があります。");}
        if(Width is <1 or >TileMapDocument.MaximumSize||Height is <1 or >TileMapDocument.MaximumSize){throw new InvalidOperationException($"地図の幅と高さは 1～{TileMapDocument.MaximumSize} にしてください。");}
        var Set=FindTileSet(GameRoot);
        var Created=Set==null;
        Set??=CreateTileSet(GameRoot);
        var Tiles=TileSetDocument.Parse(File.ReadAllBytes(System.IO.Path.Combine(GameRoot,Set)));
        if(Tiles.Tiles.Count==0){throw new InvalidOperationException($"タイル定義「{Set}」にタイルがありません。");}
        var Map=TileMapDocument.Create(Name,Set,Width,Height,Tiles.Tiles[0].Symbol);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Target)!);
        File.WriteAllBytes(Target,Map.ToBytes());
        return new(Relative,Created?Set:null);
    }

    /// <summary>ゲームの Assets にあるタイル定義の、名前順で最初の 1 つ。</summary>
    private static string? FindTileSet(string GameRoot){
        var Assets=System.IO.Path.Combine(GameRoot,"Assets");
        if(!Directory.Exists(Assets)){return null;}
        var Found=Directory.EnumerateFiles(Assets,"*"+TileSetDocument.Extension,SearchOption.AllDirectories).Order(StringComparer.Ordinal).FirstOrDefault();
        return Found==null?null:System.IO.Path.GetRelativePath(GameRoot,Found).Replace('\\','/');
    }

    private static string CreateTileSet(string GameRoot){
        var Directory_=System.IO.Path.Combine(GameRoot,Folder);
        Directory.CreateDirectory(Directory_);
        // 利用者が置いた絵を上書きしない。
        var Stem="地形タイル";
        for(var Number=2;File.Exists(System.IO.Path.Combine(Directory_,Stem+".png"));Number++){Stem="地形タイル"+Number;}
        var Set=new TileSetDocument{Image=$"{Folder}/{Stem}.png",TilePixels=TilePixels,Columns=Columns};
        for(var Index=0;Index<Starters.Length;Index++){
            var (Symbol,Name,Blocked,_)=Starters[Index];
            Set.Tiles.Add(new(Symbol,Name,Index,Blocked));
        }
        var (Width,Height,Rgba)=DrawSheet();
        DccVideoFileWriter.WritePngRgba8(System.IO.Path.Combine(GameRoot,Set.Image),Width,Height,Rgba);
        var Relative=$"{Folder}/地形{TileSetDocument.Extension}";
        File.WriteAllBytes(System.IO.Path.Combine(GameRoot,Relative),Set.ToBytes());
        return Relative;
    }
}
