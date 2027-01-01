using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class DockPresetsTests{
    private static readonly string[] Middle=["viewport","timeline","source","map","tool.geo","tool.mat","tool.vfx","profile"];

    [Fact,Trait("Category","Unit")]public void BuiltIn(){
        Assert.Equal(["標準","造形と材質","動きと演出","コード","地形と地図","実行と調整"],DockPresets.BuiltIn.Select(static Item=>Item.Title));
        Assert.Equal(DockPresets.BuiltIn.Length,DockPresets.BuiltIn.Select(static Item=>Item.Id).Distinct().Count());
        foreach(var Item in DockPresets.BuiltIn){
            //同じ窓は 1 度だけ現れ、3D 画面はいつも見える。
            Assert.Equal(Item.Layout.Panes.Count(),Item.Layout.Panes.Distinct().Count());
            Assert.True(Item.Layout.IsShown("viewport"),Item.Title);
            Assert.False(Item.IsMine);
            //保存して読み直しても「変更あり」にならない。
            Assert.True(Item.Layout.SameAs(DockLayout.Parse(Item.Layout.ToJson())!),Item.Title);
            //ほかの並びとは区別できる。
            Assert.All(DockPresets.BuiltIn.Where(Other=>Other!=Item),Other=>Assert.False(Item.Layout.SameAs(Other.Layout)));
        }
    }

    [Fact,Trait("Category","Unit")]public void Problem(){
        Assert.Null(DockPresets.Problem("夜の作業",["昼の作業"]));
        Assert.Contains("入力",DockPresets.Problem(" ",[])!);
        Assert.Contains("もうあります",DockPresets.Problem("標準",[])!);
        Assert.Contains("もうあります",DockPresets.Problem("昼の作業",["昼の作業"])!);
    }

    [Fact,Trait("Category","Unit")]public void FreeTitle(){
        Assert.Equal("自分の並び 1",DockPresets.FreeTitle([]));
        Assert.Equal("自分の並び 3",DockPresets.FreeTitle(["自分の並び 1","自分の並び 2"]));
    }

    [Fact,Trait("Category","Unit")]public void Guide(){
        {
            //標準では、道具は 3D 画面と同じ場所のタブに開く。
            var Plan=DockPresets.Guide(DockPresets.Standard.Layout,Middle);
            Assert.Equal(["viewport","timeline","source","map","tool.geo","tool.mat","tool.vfx","profile"],Plan.GroupOf("viewport")!.Panes);
        }
        {
            //3D 画面だけの場所があっても、道具は 3D 画面を隠さず、道具の場所に開く。
            var Layout=DockPresets.BuiltIn.Single(static Item=>Item.Id=="shape").Layout;
            var Opened=Layout.Open("tool.vfx",DockPresets.Guide(Layout,Middle));
            Assert.Contains("tool.geo",Opened.GroupOf("tool.vfx")!.Panes);
            Assert.True(Opened.IsShown("viewport"));
        }
        {
            //3D 画面しかなければ、そこに加える。
            var Only=new DockLayout(new DockTabs(1,["viewport"],"viewport"),[]);
            Assert.Contains("map",DockPresets.Guide(Only,Middle).GroupOf("viewport")!.Panes);
        }
        {
            //中央の窓が 1 つもない並びは、そのまま返す。
            var None=new DockLayout(new DockTabs(1,["log"],"log"),[]);
            Assert.Same(None,DockPresets.Guide(None,Middle));
            Assert.Null(DockPresets.Guide(new(null,[]),Middle).Root);
        }
    }
}
