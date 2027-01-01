using Target=AIGameEngine.Authoring.GameChangeReview;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameChangeReview{
    [Fact,Trait("Category","Unit")]public void Changes(){
        const string Game="灯台",Plan="企画/物語.md",Added="企画/人物/長老.md";
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-review-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            File.WriteAllText(Path.Combine(Root,"game.json"),"""{"template":"Own"}""");
            Directory.CreateDirectory(Path.Combine(Root,"企画"));
            File.WriteAllText(Path.Combine(Root,Plan),"# 物語");
            var Options=new WorkspaceOptions(ComponentForms.RepositoryRoot(),Games,null);
            var Workspace=Options.Open();
            using var Review=new Target(Options,Workspace,Game);
            var Copy=Review.Options.Open();
            {
                //Studio の AI は作業コピーで今の企画書を読め、読むだけなら変更にならない
                Assert.Equal("# 物語",Copy.Read(Game,Plan).Text);
                Assert.Empty(Review.Changes());
            }
            {
                //直した企画書と足した企画書が、作者の選ぶ変更に出る。選ぶまで元は変わらない
                Copy.Save(Game,Plan,"# 直した物語",Copy.Read(Game,Plan).Revision);
                Copy.Save(Game,Added,"# 長老","new");
                var Changes=Review.Changes();
                Assert.Equal(new[]{Plan,Added}.Order(),Changes.Select(Change=>Change.Before.Path).Order());
                Assert.Equal("# 物語",File.ReadAllText(Path.Combine(Root,Plan)));
                Review.Apply([..Changes.Where(Change=>Change.Before.Path==Added)]);
                Assert.Equal("# 長老",File.ReadAllText(Path.Combine(Root,Added)));
                Assert.Equal("# 物語",File.ReadAllText(Path.Combine(Root,Plan)));
            }
        }finally{Directory.Delete(Games,true);}
    }

    [Fact,Trait("Category","Unit")]public void AssetChanges(){
        const string Game="灯台",Kept="Assets/Models/石.glb",Made="Assets/Audio/波.wav",Plan="企画/物語.md";
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-review-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            File.WriteAllText(Path.Combine(Root,"game.json"),"""{"template":"Own"}""");
            Directory.CreateDirectory(Path.Combine(Root,"企画"));
            File.WriteAllText(Path.Combine(Root,Plan),"# 物語");
            Directory.CreateDirectory(Path.Combine(Root,"Assets","Models"));
            File.WriteAllBytes(Path.Combine(Root,Kept),[1,2,3]);
            var Options=new WorkspaceOptions(ComponentForms.RepositoryRoot(),Games,null);
            var Workspace=Options.Open();
            {
                //AI からも今の素材が見え、触らなければ変更にならない。作った素材は選べる変更に出て、取り込める
                using var Review=new Target(Options,Workspace,Game);
                var Stage=Path.Combine(Review.Options.Games,Game);
                Assert.Equal([1,2,3],File.ReadAllBytes(Path.Combine(Stage,Kept)));
                Assert.Empty(Review.AssetChanges());
                Directory.CreateDirectory(Path.Combine(Stage,"Assets","Audio"));
                File.WriteAllBytes(Path.Combine(Stage,Made),[9]);
                File.WriteAllBytes(Path.Combine(Stage,Kept),[4]);
                var Found=Review.AssetChanges();
                Assert.Equal([(Made,true),(Kept,false)],Found.Select(static Change=>(Change.Path,Change.IsNew)));
                Assert.False(File.Exists(Path.Combine(Root,Made)));
                Review.Apply([],Found);
                Assert.Equal([9],File.ReadAllBytes(Path.Combine(Root,Made)));
                Assert.Equal([4],File.ReadAllBytes(Path.Combine(Root,Kept)));
            }
            {
                //作業の間に元の素材か文書が変わっていたら、何も取り込まない
                using var Review=new Target(Options,Workspace,Game);
                var Stage=Path.Combine(Review.Options.Games,Game);
                File.WriteAllBytes(Path.Combine(Stage,Kept),[5]);
                var Copy=Review.Options.Open();
                Copy.Save(Game,Plan,"# AI の物語",Copy.Read(Game,Plan).Revision);
                var (Documents,Assets)=(Review.Changes(),Review.AssetChanges());
                File.WriteAllText(Path.Combine(Root,Plan),"# 手で直した物語");
                Assert.Throws<IOException>(()=>Review.Apply(Documents,Assets));
                Assert.Equal([4],File.ReadAllBytes(Path.Combine(Root,Kept)));
                File.WriteAllBytes(Path.Combine(Root,Kept),[6]);
                Assert.Throws<IOException>(()=>Review.Apply([],Assets));
                Assert.Equal([6],File.ReadAllBytes(Path.Combine(Root,Kept)));
            }
        }finally{Directory.Delete(Games,true);}
    }
}
