using AIGameEngine.Maps;
using StbImageSharp;

namespace AIGameEngine.Authoring.Tests;

/// <summary>地図の作り始め。タイル定義がないゲームでも地図を作れて、ゲームの読み手がそのまま読める。</summary>
public sealed class TileMapStarterTests{
    [Fact,Trait("Category","Unit")]public void CreateMap(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-tiles-"+Guid.NewGuid().ToString("N"))).FullName;
        byte[] Read(string Relative)=>File.ReadAllBytes(Path.Combine(Root,Relative));
        try{
            var First=TileMapStarter.CreateMap(Root,"村",24,20);
            {
                //地図、タイル定義、絵がそろい、ゲームの読み手で読める
                Assert.Equal("Assets/地図/村.cgemap",First.Path);
                Assert.Equal("Assets/地図/地形.cgetileset",First.CreatedTileSet);
                var Map=TileMapDocument.Parse(Read(First.Path));
                Assert.Equal((24,20,First.CreatedTileSet),(Map.Width,Map.Height,Map.TileSet));
                var Tiles=TileSetDocument.Parse(Read(Map.TileSet));
                var Picture=ImageResult.FromMemory(Read(Tiles.Image),ColorComponents.RedGreenBlueAlpha);
                Assert.Equal(Tiles.Columns*Tiles.TilePixels,Picture.Width);
                Assert.All(Tiles.Tiles,Tile=>Assert.True((Tile.Index/Tiles.Columns+1)*Tiles.TilePixels<=Picture.Height,Tile.Name));
                //地図を埋めるタイルは歩ける。壁になるタイルもある。
                Assert.False(Map.IsBlocked(0,0,Tiles));
                Assert.Contains(Tiles.Tiles,static Tile=>Tile.Blocked);
                //人は、地面に重ねられるよう、角が透けている
                var Person=Tiles.Tiles.Single(static Tile=>Tile.Name=="人");
                var Corner=(Person.Index/Tiles.Columns*Tiles.TilePixels*Picture.Width+Person.Index%Tiles.Columns*Tiles.TilePixels)*4;
                Assert.Equal(0,Picture.Data[Corner+3]);
            }
            {
                //2 枚目は、同じ定義と絵を使う。手で直した内容は変わらない。
                var Set=Read("Assets/地図/地形.cgetileset");
                var Edited=TileSetDocument.Parse(Set);
                Edited.Tiles[0]=Edited.Tiles[0] with{Name="芝"};
                File.WriteAllBytes(Path.Combine(Root,"Assets","地図","地形.cgetileset"),Edited.ToBytes());
                var Second=TileMapStarter.CreateMap(Root,"野",8,8);
                Assert.Null(Second.CreatedTileSet);
                Assert.Equal("芝",TileSetDocument.Parse(Read(TileMapDocument.Parse(Read(Second.Path)).TileSet)).Tiles[0].Name);
            }
            {
                //同じ名前、使えない名前、大きさの外は断り、前の地図を変えない
                var Before=Read(First.Path);
                Assert.Throws<InvalidOperationException>(()=>TileMapStarter.CreateMap(Root,"村",4,4));
                Assert.Throws<InvalidOperationException>(()=>TileMapStarter.CreateMap(Root,"a/b",4,4));
                Assert.Throws<InvalidOperationException>(()=>TileMapStarter.CreateMap(Root,"",4,4));
                Assert.Throws<InvalidOperationException>(()=>TileMapStarter.CreateMap(Root,"大",TileMapDocument.MaximumSize+1,4));
                Assert.Equal(Before,Read(First.Path));
            }
            {
                //同じ名前の絵が先にあれば、上書きせず別の名前で作る
                Directory.Delete(Path.Combine(Root,"Assets"),true);
                Directory.CreateDirectory(Path.Combine(Root,"Assets","地図"));
                File.WriteAllText(Path.Combine(Root,"Assets","地図","地形タイル.png"),"手で置いた絵");
                var Made=TileMapStarter.CreateMap(Root,"村",4,4);
                Assert.Equal("手で置いた絵",File.ReadAllText(Path.Combine(Root,"Assets","地図","地形タイル.png")));
                Assert.Equal("Assets/地図/地形タイル2.png",TileSetDocument.Parse(Read(Made.CreatedTileSet!)).Image);
            }
        }finally{Directory.Delete(Root,true);}
    }

    [Fact,Trait("Category","Unit")]public void Replace(){
        var Map=TileMapDocument.Create("t","s",4,4,'.');
        var Edit=new TileMapEditing(Map);
        Edit.Place(new(){Id="a",X=1,Y=1,Name="前"});
        Edit.Place(new(){Id="b",X=2,Y=2});
        {
            //識別名が空、ほかの出来事と重なるときは、何も変えない
            Assert.False(Edit.Replace("a",new(){Id="",X=1,Y=1}));
            Assert.False(Edit.Replace("a",new(){Id="b",X=1,Y=1}));
            Assert.False(Edit.Replace("a",new(){Id="c",X=2,Y=2}));
            Assert.Equal("前",Map.EventAt(1,1)!.Name);
        }
        {
            //識別名の書き換えは、元に戻す 1 回で戻る
            Assert.True(Edit.Replace("a",new(){Id="c",X=1,Y=1,Name="後"}));
            Assert.Equal("c",Map.EventAt(1,1)!.Id);
            Assert.True(Edit.Undo());
            Assert.Equal(("a","前"),(Map.EventAt(1,1)!.Id,Map.EventAt(1,1)!.Name));
            Assert.Equal(2,Map.Events.Count);
        }
    }
}
