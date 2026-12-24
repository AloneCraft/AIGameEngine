using Target=AIGameEngine.Authoring.BehaviorGraphFiles;

namespace AIGameEngine.Authoring.Tests;

public sealed class BehaviorGraphFiles{
    private static void InGame(Action<Authoring.GameWorkspace,string> Work){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-graphs-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"");
            var Game=Directory.CreateDirectory(Path.Combine(Root,"Games","Own")).FullName;
            File.WriteAllText(Path.Combine(Game,"game.json"),"""{"template":"Own"}""");
            Directory.CreateDirectory(Path.Combine(Game,"Behaviour"));
            File.WriteAllText(Path.Combine(Game,"Behaviour","見張り.cs"),"struct A{}");
            Work(new(Root,Path.Combine(Root,"Games"),null),Game);
        }finally{Directory.Delete(Root,true);}
    }

    [Fact,Trait("Category","Unit")]public void SaveLayout()=>InGame(static(Workspace,Game)=>{
        const string Source="Behaviour/見張り.cs";
        var Beside=Path.Combine(Game,"Behaviour","見張り.cs.graph.json");
        Assert.Null(Target.ReadLayout(Workspace,"Own",Source));
        //空なら、ファイルを作らない
        Target.SaveLayout(Workspace,"Own",Source,"");
        Assert.False(File.Exists(Beside));
        Target.SaveLayout(Workspace,"Own",Source,"{}");
        Assert.Equal(("{}","{}"),(File.ReadAllText(Beside),Target.ReadLayout(Workspace,"Own",Source)));
        //ファイルの一覧にも、編集できる文書にも混ざらない
        Assert.Equal([Source],Workspace.Inspect("Own").Files);
        Target.SaveLayout(Workspace,"Own",Source,"");
        Assert.False(File.Exists(Beside));
        Assert.Equal(["見張り.cs"],Directory.GetFiles(Path.Combine(Game,"Behaviour")).Select(Path.GetFileName));
        Assert.Throws<ArgumentException>(()=>Target.SaveLayout(Workspace,"Own","../x.cs","{}"));
        Assert.Throws<ArgumentException>(()=>Target.ReadLayout(Workspace,"Own","game.json"));
    });

    [Fact,Trait("Category","Unit")]public void FindTypes(){
        var Found=Target.FindTypes(["namespace N; struct 追う:IBehaviorAction{} struct 歩く:X,CSharpGameEngine.Runtime.Behaviour.IBehaviorAction{} struct Y:ISystem{} class Z{ partial struct 中:IBehaviorGraph{} }","namespace M; struct 歩く:IBehaviorAction{} partial struct 見張り:IBehaviorGraph{}","壊れた{ IBehaviorAction"]);
        //名前の順。同じ名前には名前空間が付く
        Assert.Equal(["M.歩く","N.歩く","追う"],Found.Actions);
        Assert.Equal(["中","見張り"],Found.Graphs);
    }
}
