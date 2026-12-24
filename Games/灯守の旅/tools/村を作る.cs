// 村の地図を、Studio の地図エディタと同じ編集操作（TileMapEditing）で作る。
// 一度作ったら、直すのは Studio の「地図を編集」で行う。同じ名前の地図があれば上書きしない。
// 使い方（ゲームの場所で）: dotnet run --file tools/村を作る.cs
#:project ../../../src/Engine/Engine.csproj
using CSharpGameEngine.Maps;

const string 道="Assets/地図/村.cgemap",定義="Assets/地図/地形.cgetileset";
if(File.Exists(道)){
    Console.WriteLine($"{道} は、もうあります。Studio で直してください。");
    return;
}
var タイル=TileSetDocument.Parse(File.ReadAllBytes(定義));
var 図=TileMapDocument.Create("ミナト村",定義,24,21,'t');
var 編集=new TileMapEditing(図);

// 草地を塗りつぶしてから、道、建物、池の順に塗る。
塗る(1,1,22,19,'.');
塗る(11,1,2,19,'=');
塗る(4,10,18,1,'=');
塗る(4,9,1,1,'=');
塗る(18,9,1,1,'=');
塗る(4,18,9,1,'=');
家(2,2,"rrrrr","rrrrr","#,,,#","#,,,#","#nnn#","#,,,#","##+##");
家(16,2,"rrrrr","rrrrr","#,,,#","#,,,#","#nnn#","#,,,#","##+##");
家(2,12,"rrrrr","rrrrr","#,,,#","#nnn#","#,,,#","##+##");
塗る(16,14,4,3,'~');
塗る(9,8,1,1,'f');
塗る(14,8,1,1,'f');
塗る(17,18,1,1,'f');
塗る(21,18,1,1,'f');
塗る(11,20,2,1,'T');

人("長老",19,12,'E',"長老","長老","長老「こだまの洞は 北東に ある。\n　川の 橋を わたるのだ。」","長老「洞へ 行く前に\n　店で 身じたくを せよ。」");
人("村人",10,12,'V',"村人","","村人「よるの 野には\n　まものが 出るよ。」","村人「つかれたら\n　宿で 休みな。\n　きろくは 歩きの 一覧から。」");
人("子ども",8,16,'W',"子ども","","子ども「ぼく 知ってる。\n　洞の 宝箱は 三つだよ！」");
人("道具屋",4,5,'S',"道具屋の店番","道具屋");
人("武具屋",18,5,'S',"武具屋の店番","武具屋");
人("宿の主",4,14,'I',"宿の主","宿");
foreach(var x in new[]{11,12}){
    Place(new(){ Id=$"野へ{x}",Name="ひがたの野",Kind=TileMapEventKind.Exit,X=x,Y=20,ToMap="野",ToX=10,ToY=18,ToFacing=GridDirection.Down });
}

File.WriteAllBytes(道,図.ToBytes());
Console.WriteLine($"村: {図.Width}×{図.Height}、イベント {図.Events.Count} 件");

void 塗る(int 左,int 上,int 幅,int 高さ,char 字){
    編集.Begin();
    for(var y=上;y<上+高さ;y++){
        for(var x=左;x<左+幅;x++){ 編集.Paint(x,y,字); }
    }
    編集.End();
}
void 家(int 左,int 上,params string[]段){
    編集.Begin();
    for(var y=0;y<段.Length;y++){
        for(var x=0;x<段[y].Length;x++){ 編集.Paint(左+x,上+y,段[y][x]); }
    }
    編集.End();
}
void 人(string id,int x,int y,char 絵,string 名,string 印,params string[]言葉)
    =>Place(new(){ Id=id,Name=名,Kind=TileMapEventKind.Talk,X=x,Y=y,Tile=絵,Solid=true,Tag=印,Text=[.. 言葉] });
void Place(TileMapEvent 出来事){
    if(!編集.Place(出来事)){ throw new InvalidOperationException($"{出来事.Id} を置けません。"); }
}
