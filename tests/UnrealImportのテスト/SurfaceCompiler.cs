using AIGameEngine.UnrealImport;
using AIGameEngine.UnrealImport.Surfaces;
namespace UnrealImportTests;
/// <summary>UE の材質の図を、材質の計算の文へ直す所。</summary>
public sealed class SurfaceCompiler:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("材質の試験").FullName;
    private int Count;
    public void Dispose()=>Directory.Delete(this.Folder,true);
    /// <summary>式 1 つ分の文。設定は 1 行ずつ。</summary>
    private static string Node(string Class,string Name,params string[] Lines)=>$"   Begin Object Class=/Script/Engine.MaterialExpression{Class} Name=\"{Name}\"\n{string.Concat(Lines.Select(static Line=>"      "+Line+"\n"))}   End Object\n";
    private static string Link(string Name,string Rest="")=>$"(Expression=\"/Script/Engine.MaterialExpression'M:{Name}'\"{Rest})";
    /// <summary>材質 1 つを書き出しの形で置いて、直した文と、直せなかった物を返す。</summary>
    private (string Text,IReadOnlyCollection<string> Lacks,string? Unusable) Made(string Settings,string Outputs,params string[] Nodes){
        var Name="M"+this.Count++;
        var File_=Path.Combine(this.Folder,"Game",Name+".t3d");
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_,$"Begin Object Class=/Script/Engine.Material Name=\"{Name}\"\n{string.Concat(Nodes)}   Begin Object Class=/Script/Engine.MaterialEditorOnlyData Name=\"Only\"\n      {Outputs}\n   End Object\n   {Settings.Replace("\n","\n   ")}\nEnd Object\n");
        var Files=new MaterialFiles(new Source(this.Folder,this.Folder,"見本"));
        var Compiler=new AIGameEngine.UnrealImport.Surfaces.SurfaceCompiler(Files,Files.Load("/Game/"+Name)!,new Overrides());
        return (Compiler.Compile(),Compiler.Lacks,Compiler.Unusable);
    }
    [Fact,Trait("Category","Unit")]public void Unusable(){
        {
            //面、画面の部品、体積、画面全体の材質は使える
            foreach(var Domain in (string[])["MD_Surface","MD_DeferredDecal","MD_UI","MD_Volume","MD_PostProcess"]){ Assert.Null(this.Made("MaterialDomain="+Domain,"").Unusable); }
        }
        {
            //光の形の材質は使えない
            Assert.NotNull(this.Made("MaterialDomain=MD_LightFunction","").Unusable);
        }
    }
    [Fact,Trait("Category","Unit")]public void Compile(){
        var Picture=Node("SceneTexture","S","SceneTextureId=PPI_PostProcessInput0");
        {
            //画面全体の材質は、前の絵を読んで置き換える
            var (Text,Lacks,_)=this.Made("MaterialDomain=MD_PostProcess\nBlendableLocation=BL_SceneColorAfterDOF","EmissiveColor="+Link("S"),Picture);
            Assert.Contains("//@blend Screen\n",Text);
            Assert.Contains("//@screen AfterFocus\n",Text);
            Assert.Contains("UeSceneColor(p",Text);
            Assert.Empty(Lacks);
        }
        {
            //焦点のぼけの前にも掛けられる
            Assert.Contains("//@screen BeforeFocus\n",this.Made("MaterialDomain=MD_PostProcess\nBlendableLocation=BL_SceneColorBeforeDOF","EmissiveColor="+Link("S"),Picture).Text);
        }
        {
            //書いていなければ、UE は色を整えた後に掛ける。まだ無い場所なので、足りない物として知らせる
            Assert.Contains(this.Made("MaterialDomain=MD_PostProcess","EmissiveColor="+Link("S"),Picture).Lacks,static Lack=>Lack.Contains("BL_SceneColorAfterTonemapping"));
        }
        {
            //ほかの場所の奥行きを読む
            var Text=this.Made("MaterialDomain=MD_PostProcess\nBlendableLocation=BL_SceneColorAfterDOF","EmissiveColor="+Link("D"),
                Node("SceneTexture","D","SceneTextureId=PPI_SceneDepth","Coordinates="+Link("P")),Node("Constant2Vector","P","R=0.25","G=0.75")).Text;
            Assert.Contains("UeSceneDepthAt(p",Text);
        }
        {
            //1 cm あたりの濃さと光を、1 m あたりにする
            var Text=this.Made("MaterialDomain=MD_Volume","SubsurfaceColor="+Link("C"),Node("Constant","C","R=0.5")).Text;
            Assert.Contains("//@blend Volume\n",Text);
            Assert.Matches(@"o\.Extinction = .* \* 100\.0;",Text);
        }
        {
            //手前の物に隠れない設定は、重ねる材質だけに書く
            Assert.Contains("//@nodepth\n",this.Made("BlendMode=BLEND_Additive\nbDisableDepthTest=True","").Text);
            Assert.DoesNotContain("//@nodepth",this.Made("bDisableDepthTest=True","").Text);
        }
        {
            //向きを書かない空の光は、面の向きから読む
            Assert.Contains("UeSkyLight(",this.Made("","EmissiveColor="+Link("K"),Node("SkyLightEnvMapSample","K")).Text);
        }
    }
}
