using CSharpGameEngine.Cooking;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>
/// 作り方（<c>.cgerecipe</c>）1 つを焼く。書く物は、レシピの型が受け持つ仕事で決まる。
/// 形は <c>.glb</c>、点の動きは <c>.cgemotion</c>、動く絵は <c>.png</c>（光る所があれば <c>.glow.png</c> も）で、どれも <c>Assets/Baked</c> に置く。
/// 失敗は <c>file: error RCPnnn: message</c> の行で返し、ビルドの Exec が知らせに変える。
/// </summary>
public sealed class RecipeCooker:IAssetCooker {
    public string Name=>"Recipe";
    public IReadOnlyList<string>InputExtensions=>[".cgerecipe"];
    public CookResult Cook(CookRequest Request){
        var FileName=Path.GetFileName(Request.InputPath);
        try{
            var File=RecipeFile.Read(Request.InputPath);
            using var Source=RecipeSource.Load(Request.ProjectDirectory);
            return Bake(File,Source,Request);
        }catch(RecipeException Error){
            return CookResult.Failure([..Error.Lines.Select(Line=>Line.StartsWith("error ",StringComparison.Ordinal)?$"{FileName}: {Line}":Line)]);
        }
    }
    private static CookResult Bake(RecipeFile File,RecipeSource Source,CookRequest Request){
        List<string>Outputs=[];
        List<string>Messages=[];
        var Base=OutputBase(Request);
        void Write(string Extension,Action<Stream>Save){
            var Relative=Base+Extension;
            var Destination=Path.Combine(Request.OutputDirectory,Relative.Replace('/',Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            using var Output=System.IO.File.Create(Destination);
            Save(Output);
            Outputs.Add(Relative);
        }
        void Report(string Text)=>Messages.Add($"{Path.GetFileName(Request.InputPath)}: {Text}");
        // 仕事ごとに、設定したばかりの値から始める。前の仕事が変えた値は残さない。
        if(File.Create(Source) is IShapeRecipe Shape){
            var Result=new ProceduralShape();
            var Random=File.Random();
            Shape.Make(Result,ref Random);
            if(Result.ToStage(false) is not { } Mesh){ throw new RecipeException("error RCP006: The recipe made no triangle."); }
            Write(".glb",Output=>GlbWriter.Write(Output,Mesh,File.Name));
            Report($"{Result.PointCount} points, {Result.TriangleCount} triangles");
        }
        if(File.Create(Source) is IMotionRecipe Motion){
            var Clip=MotionBaker.Bake(Motion,File,out var Worst);
            Write(".cgemotion",Clip.Write);
            Report($"{Clip.PointCount} points, {Clip.Keys.Length} of {Clip.FrameCount} frames kept, largest error {Worst*1000f:0.###} mm");
        }
        if(File.Create(Source) is IPictureRecipe Picture){
            var Sheet=PictureBaker.Bake(Picture,File);
            Write(".png",Output=>PngWriter.Write(Output,Sheet.Width,Sheet.Height,Sheet.Color));
            if(Sheet.Glow is { } Glow){ Write(".glow.png",Output=>PngWriter.Write(Output,Sheet.Width,Sheet.Height,Glow)); }
            Report($"{File.Frames} frames, {Sheet.Width} x {Sheet.Height} pixels");
        }
        return new(true,Outputs,Messages);
    }
    /// <summary><c>Assets</c> の中のフォルダーの分け方を、そのまま残す。</summary>
    private static string OutputBase(CookRequest Request){
        var Inside=Path.GetRelativePath(Path.Combine(Path.GetFullPath(Request.ProjectDirectory),"Assets"),Path.GetFullPath(Request.InputPath));
        if(Path.IsPathRooted(Inside)||Inside.StartsWith("..",StringComparison.Ordinal)){ Inside=Path.GetFileName(Request.InputPath); }
        return "Assets/Baked/"+Path.ChangeExtension(Inside,null).Replace('\\','/');
    }
}

/// <summary>作り方の誤り。1 行が、1 つの知らせになる。</summary>
public sealed class RecipeException(params string[]Lines):Exception(string.Join(Environment.NewLine,Lines)) {
    public IReadOnlyList<string>Lines { get; }=Lines;
}
