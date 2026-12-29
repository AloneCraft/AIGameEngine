using CSharpGameEngine.Cooking;
using CSharpGameEngine.Recipes.Cook;

namespace CSharpGameEngine.Recipes.Tests;

/// <summary>見本のレシピを持つ、試験ごとの小さなプロジェクト。</summary>
internal sealed class Kitchen:IDisposable {
    internal string Project { get; }=Directory.CreateTempSubdirectory("cge-recipes-").FullName;
    internal Kitchen(bool HasSamples=true){
        if(!HasSamples){ return; }
        foreach(var Sample in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"見本","Recipes"),"*.cs")){ this.Write("Recipes/"+Path.GetFileName(Sample),File.ReadAllText(Sample)); }
    }
    /// <summary>プロジェクトの中にファイルを書く。返す場所の区切りの文字は、Windows でも 1 種類にそろえる。</summary>
    internal string Write(string Relative,string Text){
        var Full=Path.GetFullPath(Path.Combine(this.Project,Relative));
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text);
        return Full;
    }
    /// <summary>作り方 1 つを、毎回新しいフォルダーへ焼く。</summary>
    internal (CookResult Result,string Output)Cook(string Json,string Relative="Assets/Made.cgerecipe"){
        var Input=this.Write(Relative,Json);
        var Output=Directory.CreateDirectory(Path.Combine(this.Project,"out",Guid.NewGuid().ToString("N"))).FullName;
        return (new RecipeCooker().Cook(new CookRequest(Input,Output,this.Project)),Output);
    }
    /// <summary>成功した焼き上がりの、ファイルごとの中身。</summary>
    internal Dictionary<string,byte[]>Bake(string Json,string Relative="Assets/Made.cgerecipe"){
        var (Result,Output)=this.Cook(Json,Relative);
        Assert.True(Result.Succeeded,string.Join(Environment.NewLine,Result.Messages));
        return Result.Outputs.ToDictionary(static Name=>Name,Name=>File.ReadAllBytes(Path.Combine(Output,Name)));
    }
    /// <summary>失敗した知らせ。</summary>
    internal string Fail(string Json){
        var (Result,Output)=this.Cook(Json);
        Assert.False(Result.Succeeded);
        Assert.Empty(Directory.GetFiles(Output,"*",SearchOption.AllDirectories));
        return Assert.Single(Result.Messages);
    }
    /// <summary>焼く前の計算を、焼く側と同じ順で動かした答え。</summary>
    internal (RecipeFile File,object Recipe,RecipeSource Source)Open(string Json){
        var File=RecipeFile.Read(this.Write("Assets/Direct.cgerecipe",Json));
        var Source=RecipeSource.Load(this.Project);
        return (File,File.Create(Source),Source);
    }
    public void Dispose()=>Directory.Delete(this.Project,recursive:true);
}
