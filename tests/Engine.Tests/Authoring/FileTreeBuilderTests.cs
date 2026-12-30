using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class FileTreeBuilderTests{
    private static readonly string[] SampleFiles=[
        "LogicalPrecision.cs",
        "Scenes/起動.json",
        "Scenes/Maps/00_ロビー.json",
        "Scenes/Maps/01_照明.json",
        "Scenes/Blueprints/区画の家.json",
        "Scenes/Blueprints/区画の木.json",
        "Gameplay/Player.cs",
    ];

    [Fact,Trait("Category","Unit")]public void InitialCollapsedExpandsMapsOnly(){
        var Collapsed=FileTreeBuilder.InitialCollapsed(SampleFiles);
        Assert.DoesNotContain("Scenes",Collapsed);
        Assert.DoesNotContain("Scenes/Maps",Collapsed);
        Assert.Contains("Scenes/Blueprints",Collapsed);
        Assert.Contains("Gameplay",Collapsed);

        var Rows=FileTreeBuilder.Build(SampleFiles,"",Collapsed);
        Assert.Contains(Rows,R=>R.IsFolder&&R.Path=="Scenes"&&R.Expanded&&R.FileCount==5);
        Assert.Contains(Rows,R=>R.IsFolder&&R.Path=="Scenes/Maps"&&R.Expanded&&R.FileCount==2);
        Assert.Contains(Rows,R=>R.IsFolder&&R.Path=="Scenes/Blueprints"&&!R.Expanded&&R.FileCount==2);
        Assert.Contains(Rows,R=>R.IsFile&&R.Path=="Scenes/Maps/00_ロビー.json");
        Assert.DoesNotContain(Rows,R=>R.IsFile&&R.Path=="Scenes/Blueprints/区画の家.json");
        Assert.DoesNotContain(Rows,R=>R.IsFile&&R.Path=="Gameplay/Player.cs");
    }

    [Fact,Trait("Category","Unit")]public void SearchAutoExpandsMatchingFolders(){
        var Collapsed=FileTreeBuilder.InitialCollapsed(SampleFiles);
        var Rows=FileTreeBuilder.Build(SampleFiles,"区画の家",Collapsed);
        Assert.Contains(Rows,R=>R.IsFolder&&R.Path=="Scenes"&&R.Expanded&&R.FileCount==1);
        Assert.Contains(Rows,R=>R.IsFolder&&R.Path=="Scenes/Blueprints"&&R.Expanded&&R.FileCount==1);
        Assert.Contains(Rows,R=>R.IsFile&&R.Path=="Scenes/Blueprints/区画の家.json");
        Assert.DoesNotContain(Rows,R=>R.IsFile&&R.Path=="Scenes/Maps/00_ロビー.json");
    }

    [Fact,Trait("Category","Unit")]public void FolderOrderAndJapaneseSampleFolders(){
        string[] UeFiles=[
            "Scenes/場面/AI_Mass.json",
            "Scenes/部品/BP_Demo.json",
            "Scenes/UE/足す粒子.json",
        ];
        var Collapsed=FileTreeBuilder.InitialCollapsed(UeFiles);
        Assert.DoesNotContain("Scenes/場面",Collapsed);
        Assert.Contains("Scenes/部品",Collapsed);
        Assert.Contains("Scenes/UE",Collapsed);
        var Rows=FileTreeBuilder.Build(UeFiles,null,Collapsed);
        Assert.Contains(Rows,R=>R.IsFile&&R.Path=="Scenes/場面/AI_Mass.json");
        Assert.DoesNotContain(Rows,R=>R.IsFile&&R.Path=="Scenes/部品/BP_Demo.json");
    }
}
