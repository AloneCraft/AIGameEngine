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
}
