using Target=AIGameEngine.Authoring.FolderSwap;

namespace AIGameEngine.Authoring.Tests;

public sealed class FolderSwap:IDisposable{
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-swap-"+Guid.NewGuid().ToString("N"))).FullName;
    private string Place=>Path.Combine(this.Root,"publish");
    public void Dispose()=>Directory.Delete(this.Root,recursive:true);
    private static void Put(string Folder,string Text)=>File.WriteAllText(Path.Combine(Directory.CreateDirectory(Folder).FullName,Text+".txt"),Text);
    private string[] Files()=>[..Directory.EnumerateFiles(this.Place).Select(Item=>Path.GetFileNameWithoutExtension(Item))];

    [Fact,Trait("Category","Unit")]public void Begin(){
        {
            //入れ替えの途中で止まっていたら、前の中身を戻し、作りかけを消す
            Put(this.Place+"-old","前");
            Put(this.Place+"-next","途中");
            new Target(this.Place).Begin();
            Assert.Equal(["前"],this.Files());
            Assert.Equal([this.Place],Directory.GetDirectories(this.Root));
        }
        {
            //入れ替えた後の残りは消す
            Put(this.Place+"-old","もっと前");
            new Target(this.Place).Begin();
            Assert.Equal(["前"],this.Files());
            Assert.Equal([this.Place],Directory.GetDirectories(this.Root));
        }
    }
    [Fact,Trait("Category","Unit")]public void Finish(){
        var Swap=new Target(this.Place);
        foreach(var Name in new[]{"一","二"}){
            //初めてのときも、前の中身があるときも、新しい中身だけになる
            Swap.Begin();
            Put(Swap.Next,Name);
            Swap.Finish();
            Assert.Equal([Name],this.Files());
            Assert.Equal([this.Place],Directory.GetDirectories(this.Root));
        }
        if(OperatingSystem.IsWindows()){
            //新しい中身を使っているプログラムがあれば、前の中身を残して失敗する
            Swap.Begin();
            Put(Swap.Next,"三");
            using(File.Open(Path.Combine(Swap.Next,"三.txt"),FileMode.Open,FileAccess.Read,FileShare.Read)){Assert.Throws<IOException>(Swap.Finish);}
            Assert.Equal(["二"],this.Files());
            Swap.Finish();
            Assert.Equal(["三"],this.Files());
        }
    }
}
