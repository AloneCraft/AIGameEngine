// 野と洞窟の地図を、文字の並びから書き出す。村は Studio の地図エディタで作るので、ここでは触らない。
// 使い方（ゲームの場所で）: dotnet run --file tools/野と洞を作る.cs
#:project ../../../src/Engine/Engine.csproj
using CSharpGameEngine.Maps;

string[]野=[
    "~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~",
    "~~....tttt....^^^^^^^^^^^^...~~~",
    "~....tt.......^^^^^^D^^^^^....~~",
    "~...tt.........^^^^^=^^^^......~",
    "~...t...........^^^^=^^^.......~",
    "~................^^^=^^....tt..~",
    "~....ff..........===.=....ttt..~",
    "~................=...=.....t...~",
    "~~~~~~~~~--~~~~~~=~~~=~~~~~~~~~~",
    "~~~~~~~~~--~~~~~~=~~~~~~~~~~~~~~",
    "~.........=......=.............~",
    "~...tt....=......=.....ttt.....~",
    "~..ttt....========....tttt.....~",
    "~...t.....=............tt......~",
    "~.........=....................~",
    "~...^^....=.........f..........~",
    "~..^^^....=....................~",
    "~...^.....T..........tt........~",
    "~....................ttt.......~",
    "~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~",
];
string[]洞=[
    "%%%%%%%%%%%%%%%%%%%%%%%%",
    "%%%%%%%%%::L::%%%%%%%%%%",
    "%%%%%%%%%:::::%%%%%%%%%%",
    "%%%%%%%%%%:B:%%%%%%%%%%%",
    "%%%%%%%%%%%:%%%%%%%%%%%%",
    "%C:::::%%%%:%%%%%%:::C%%",
    "%:::::::::::::::::::::%%",
    "%%%%:%%%%%%%%%%%%:%%%%%%",
    "%%%%:%%%%::::%%%%:%%%%%%",
    "%%::::::%:%%:%%%%::::%%%",
    "%%:%%%%:::%%:::::::%:%%%",
    "%%:%%%%%%%%%%%%%%%%%:%%%",
    "%%:::::::%%C:%%%::::::%%",
    "%%%%%%%%:%%%:%%%:%%%%%%%",
    "%%%%%%%%::::::::::%%%%%%",
    "%%%%%%%%%%%:%%%%%%%%%%%%",
    "%%%%%%%%%%%H%%%%%%%%%%%%",
    "%%%%%%%%%%%%%%%%%%%%%%%%",
];
const string 定義="Assets/地図/地形.cgetileset";
var タイル=TileSetDocument.Parse(File.ReadAllBytes(定義));

var 野の図=作る("ひがたの野",野,'~');
野の図.Events.Add(new(){ Id="町へ",Name="ミナト村",Kind=TileMapEventKind.Exit,X=10,Y=17,ToMap="村",ToX=11,ToY=19,ToFacing=GridDirection.Up });
野の図.Events.Add(new(){ Id="洞へ",Name="こだまの洞",Kind=TileMapEventKind.Exit,X=20,Y=2,ToMap="洞",ToX=11,ToY=15,ToFacing=GridDirection.Up });
書く("野",野の図);

var 洞の図=作る("こだまの洞",洞,'%');
洞の図.Events.Add(new(){ Id="出口",Name="出口",Kind=TileMapEventKind.Exit,X=11,Y=16,ToMap="野",ToX=20,ToY=3,ToFacing=GridDirection.Down });
箱("箱西",1,5,"金:150");
箱("箱東",21,5,"道具:2:1");
箱("箱中",11,12,"道具:1:2");
置き換える(11,1,':');
洞の図.Events.Add(new(){ Id="灯台",Name="きえた灯台",Kind=TileMapEventKind.Talk,X=11,Y=1,Tile='L',Solid=true,Text=["きえた 灯台だ。"] });
置き換える(11,3,':');
洞の図.Events.Add(new(){ Id="主",Name="かげぐらい",Kind=TileMapEventKind.Talk,X=11,Y=3,Tile='B',Solid=true,Tag="主",Text=["くらやみが うごめく。","かげぐらい「灯は\n　われの えさだ……。」"] });
書く("洞",洞の図);

TileMapDocument 作る(string 名,string[]段,char 外){
    var 図=TileMapDocument.Create(名,定義,段[0].Length,段.Length,外);
    for(var y=0;y<段.Length;y++){
        for(var x=0;x<段[y].Length;x++){
            var 字=段[y][x];
            // 箱・灯台・主・門は、下の地面とイベントに分ける。
            図.Rows[y][x]=字 switch{ 'C' or 'L' or 'B'=>':','T'=>'T',_=>字 };
        }
    }
    return 図;
}
void 置き換える(int x,int y,char 字)=>洞の図.Rows[y][x]=字;
void 箱(string id,int x,int y,string 中身)=>洞の図.Events.Add(new(){ Id=id,Name="宝箱",Kind=TileMapEventKind.Chest,X=x,Y=y,Tile='C',Solid=true,Tag=中身 });
void 書く(string 名,TileMapDocument 図){
    foreach(var 段 in 図.Rows){
        foreach(var 字 in 段){
            if(タイル.Find(字) is null){ throw new InvalidOperationException($"{名}: 定義にない記号 '{字}'"); }
        }
    }
    File.WriteAllBytes($"Assets/地図/{名}.cgemap",図.ToBytes());
    Console.WriteLine($"{名}: {図.Width}×{図.Height}、イベント {図.Events.Count} 件");
}
