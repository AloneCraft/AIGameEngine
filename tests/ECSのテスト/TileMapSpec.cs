using CSharpGameEngine.Maps;
using CSharpGameEngine.Ui;
using System.Text;
using Xunit;

namespace CSharpGameEngine.Tests;

/// <summary>地図の保存形式、通行の決まり、編集と元に戻す操作。</summary>
public class TileMapDocumentSpec{
    private static TileSetDocument Tiles(){
        var Result=new TileSetDocument{Image="Assets/a.png",TilePixels=16,Columns=4};
        Result.Tiles.Add(new('.',"草",0,false));
        Result.Tiles.Add(new('#',"壁",1,true));
        return Result;
    }

    [Fact,Trait("Category","Unit")]
    public void 保存して読み直すと同じ中身になる(){
        var Map=TileMapDocument.Create("村","Assets/a.cgetileset",4,3,'.');
        Map.Rows[1][2]='#';
        Map.Blocked[0][0]=TileMapDocument.Closed;
        Map.Events.Add(new(){Id="出口",Kind=TileMapEventKind.Exit,X=3,Y=2,ToMap="野",ToX=1,ToY=2,ToFacing=GridDirection.Up});
        Map.Events.Add(new(){Id="長老",Kind=TileMapEventKind.Talk,X=1,Y=1,Tile='E',Solid=true,Text=["こんにちは\n旅の人"]});
        var Bytes=Map.ToBytes();
        var Read=TileMapDocument.Parse(Bytes);
        Assert.Equal(Bytes,Read.ToBytes());
        Assert.Equal("こんにちは\n旅の人",Read.EventAt(1,1)!.Text[0]);
        Assert.Contains("こんにちは",Encoding.UTF8.GetString(Bytes));
        var Set=Tiles().ToBytes();
        Assert.Equal(Set,TileSetDocument.Parse(Set).ToBytes());
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"schema":"cge-map/1","outside":"."}""")]
    [InlineData("""{"schema":"cge-map/1","outside":".","rows":["..","."]}""")]
    [InlineData("""{"schema":"cge-map/1","outside":".","rows":[".."],"blocked":["x."]}""")]
    [InlineData("""{"schema":"cge-map/1","outside":".","rows":[".."],"events":[{"id":"a","kind":"Talk","x":5,"y":0}]}""")]
    [InlineData("""{"schema":"cge-map/1","outside":".","rows":[".."],"events":[{"id":"a","kind":"Nothing","x":0,"y":0}]}""")]
    public void 壊れた地図は理由を示して断る(string Text){
        Assert.Throws<FormatException>(()=>TileMapDocument.Parse(Encoding.UTF8.GetBytes(Text)));
    }

    [Fact,Trait("Category","Unit")]
    public void 通行はタイルをマスの指定で上書きしイベントを加える(){
        var Map=TileMapDocument.Create("t","s",3,3,'.');
        var Set=Tiles();
        Map.Rows[0][0]='#';
        Assert.True(Map.IsBlocked(0,0,Set));
        Map.Blocked[0][0]=TileMapDocument.Open;
        Assert.False(Map.IsBlocked(0,0,Set));
        Map.Blocked[1][1]=TileMapDocument.Closed;
        Assert.True(Map.IsBlocked(1,1,Set));
        Map.Events.Add(new(){Id="a",X=2,Y=2,Solid=true});
        Assert.True(Map.IsBlocked(2,2,Set));
        Assert.True(Map.IsBlocked(-1,0,Set));
        Assert.True(Map.IsBlocked(3,0,Set));
        Assert.False(GridWalk.TryStep(Map,Set,1,0,GridDirection.Down,out var X,out var Y));
        Assert.Equal((1,0),(X,Y));
        Assert.True(GridWalk.TryStep(Map,Set,1,0,GridDirection.Right,out X,out Y));
        Assert.Equal((2,0),(X,Y));
    }
}

public class TileMapEditingSpec{
    [Fact,Trait("Category","Unit")]
    public void 塗る消す塗りつぶすを一手ずつ戻してやり直せる(){
        var Map=TileMapDocument.Create("t","s",5,5,'.');
        var Editing=new TileMapEditing(Map);
        var Start=Map.Joined();
        Editing.Begin();
        for(var X=0;X<5;X++){Editing.Paint(X,2,'#');}
        Editing.End();
        var Wall=Editing.Map.Joined();
        Assert.Equal(10,Editing.Fill(0,0,'~'));
        var Filled=Editing.Map.Joined();
        Assert.Equal("~~~~~/~~~~~/#####/...../.....",Filled);
        Assert.True(Editing.Erase(0,0));
        Assert.True(Editing.Undo());
        Assert.Equal(Filled,Editing.Map.Joined());
        Assert.True(Editing.Undo());
        Assert.Equal(Wall,Editing.Map.Joined());
        Assert.True(Editing.Undo());
        Assert.Equal(Start,Editing.Map.Joined());
        Assert.False(Editing.Undo());
        Assert.True(Editing.Redo());
        Assert.Equal(Wall,Editing.Map.Joined());
    }

    [Fact,Trait("Category","Unit")]
    public void 変わらない操作は手に数えずイベントは同じマスに重ねない(){
        var Editing=new TileMapEditing(TileMapDocument.Create("t","s",3,3,'.'));
        Assert.False(Editing.Paint(0,0,'.'));
        Assert.False(Editing.Paint(9,9,'#'));
        Assert.False(Editing.CanUndo);
        Assert.False(Editing.Changed);
        Assert.True(Editing.Place(new(){Id="a",X=1,Y=1}));
        Assert.False(Editing.Place(new(){Id="b",X=1,Y=1}));
        Assert.True(Editing.Place(new(){Id="a",X=2,Y=1}));
        Assert.True(Editing.Mark(0,0,TileMapDocument.Closed));
        Assert.True(Editing.Remove("a"));
        Assert.True(Editing.Undo());
        Assert.Single(Editing.Map.Events);
        Assert.Equal(2,Editing.Map.Events[0].X);
    }
}

#pragma warning disable CS0618 // 次の版で無くなる。それまでは、読み方を確かめる。
public class UiThemeSpec{
    [Fact,Trait("Category","Unit")]
    public void 書いた値だけを置き換え誤りは断る(){
        var Theme=UiTheme.Parse(Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/1","border":"#102030","fontSize":8}"""));
        Assert.Equal(new UiColor(16,32,48),Theme.Border);
        Assert.Equal(8f,Theme.FontSize);
        Assert.Equal(new UiTheme().Text,Theme.Text);
        Assert.Throws<FormatException>(()=>UiTheme.Parse(Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/1","border":"red"}""")));
        Assert.Throws<FormatException>(()=>UiTheme.Parse(Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/1","fontSize":-1}""")));
    }
}
