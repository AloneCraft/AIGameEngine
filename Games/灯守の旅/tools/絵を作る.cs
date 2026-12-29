// このゲームの絵をすべて作る。使い方（ゲームの場所で）: dotnet run --file tools/絵を作る.cs
using System.IO.Compression;
using System.Text;

var 色=new Dictionary<char,uint>{
    [' ']=0x00000000,['k']=0x1B1A24FF,['w']=0xF2EEDCFF,['g']=0x3F7A45FF,['G']=0x5C9C4EFF,['d']=0x27502FFF,['b']=0x2E5C9AFF,['B']=0x5A92CCFF,
    ['s']=0xD9A876FF,['S']=0xF0C99AFF,['r']=0xB0473CFF,['R']=0xD9705AFF,['y']=0xD6AA5CFF,['Y']=0xF6D27AFF,['n']=0x6B4A33FF,['N']=0x93694AFF,
    ['a']=0x6E7480FF,['A']=0xA6AEB8FF,['p']=0x6B4C8CFF,['P']=0x9A78BCFF,['t']=0x2F8C86FF,['T']=0x5FBFB0FF,['c']=0x3A3346FF,['C']=0x57506AFF,
    ['q']=0x1A252AFF,['o']=0xFFCD64FF,
};
var 地=new Canvas(8*16,4*16);
var 番=0;
void 敷く(Action<Canvas,int,int>描く){
    描く(地,番%8*16,番/8*16);
    番++;
}
uint 色の(char 字)=>色[字];
void 塗り(Canvas 面,int x,int y,char 地色,char 粒=' ',int 密=0,int 種=1){
    for(var j=0;j<16;j++){
        for(var i=0;i<16;i++){
            var 値=(uint)((i*73856093)^(j*19349663)^(種*83492791));
            面[x+i,y+j]=色の(密>0&&値%100<密?粒:地色);
        }
    }
}
void 型(Canvas 面,int x,int y,params string[]行){
    for(var j=0;j<行.Length;j++){
        for(var i=0;i<行[j].Length;i++){
            if(行[j][i]!=' '){ 面[x+i,y+j]=色の(行[j][i]); }
        }
    }
}
void 草(Canvas 面,int x,int y)=>塗り(面,x,y,'g','G',9);
// 並びは Assets/地図/地形.cgetileset の記号と合わせる。
敷く(草);
敷く((面,x,y)=>{ 草(面,x,y); 型(面,x,y,"","     kkkk","   kkdGGdkk","  kdGGGGddkk"," kdGGddGddddk"," kddddGGdddkk","  kddddddddk","  kkdddddddkk","    kkkdkkk","       nn","       nN","      knNk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'b'); 型(面,x,y,"","","  BB"," B  B","","","          BB","         B  B","","","    BB","   B  B"); });
敷く((面,x,y)=>{ 草(面,x,y); 型(面,x,y,"","","       ww","      wAAk","     wAAakk","     AAaaakk","    AAaaaaakk","   AAaaAaaaakk","  AAaaAaaaaaakk"," AAaaAaaaaaaaakk"," AaaAaaaaaaaaaak","AaaaaaaaaaaaaaAk"); });
敷く((面,x,y)=>塗り(面,x,y,'N','y',12,3));
敷く((面,x,y)=>{ 塗り(面,x,y,'n'); for(var j=0;j<16;j++){ for(var i=0;i<16;i++){ if(j%4==3||(i+(j/4)*5)%12==0){ 面[x+i,y+j]=色の('k'); } } } });
敷く((面,x,y)=>{ 塗り(面,x,y,'a'); for(var j=0;j<16;j++){ for(var i=0;i<16;i++){ if(j%5==4||(i+(j/5%2)*4)%8==0){ 面[x+i,y+j]=色の('c'); }else if(j%5==0){ 面[x+i,y+j]=色の('A'); } } } });
敷く((面,x,y)=>{ 塗り(面,x,y,'c'); 型(面,x+2,y+1,"   kkkkkk","  kNNNNNNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnYNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnnNk"," kNnnnnnnNk"," kkkkkkkkkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'n'); 型(面,x,y,"","","","kkkkkkkkkkkkkkkk","NNNNNNNNNNNNNNNN","NyNNNNNNNNNNNNyN","kkkkkkkkkkkkkkkk"," nnnnnnnnnnnnnn "," nNnnnnnnnnnnNn "," nNnnnnnnnnnnNn "," nnnnnnnnnnnnnn ","kkkkkkkkkkkkkkkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'r'); for(var j=0;j<16;j++){ for(var i=0;i<16;i++){ if(j%4==3){ 面[x+i,y+j]=色の('k'); }else if((i+(j/4%2)*3)%6==0){ 面[x+i,y+j]=色の('R'); } } } });
敷く((面,x,y)=>塗り(面,x,y,'c','C',14,5));
敷く((面,x,y)=>{ 塗り(面,x,y,'k'); 型(面,x,y,"  CCCk    CCk","  Cccck  CcccCk","  ccckk  cccckk","   kk     kkk",""," CCk    CCCk","CcccCk  Cccck","cccckk  ccckkk"," kkk     kk",""," CCCk    CCk","Cccccck CcccCk","ccccckk cccckk"," kkkkk   kkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'c','C',14,5); 型(面,x+1,y+3,""," kkkkkkkkkkkk"," kNNNNNNNNNNk"," kNnnnnnnnnNk"," kyyyyYYyyyyk"," kNnnnYkYnnNk"," kNnnnnYnnnNk"," kNnnnnnnnnNk"," kkkkkkkkkkkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'c','C',14,5); 型(面,x+1,y+3,"  kkkkkkkkkk"," knnnnnnnnnnk"," kkkkkkkkkkkk"," kkkkkkkkkkkk"," kyyyyyyyyyyk"," kNnnnnnnnnNk"," kNnnnnnnnnNk"," kNnnnnnnnnNk"," kkkkkkkkkkkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'k'); for(var 段=0;段<5;段++){ for(var i=段;i<16-段;i++){ 面[x+i,y+15-段*3]=色の('A'); 面[x+i,y+14-段*3]=色の('a'); } } });
敷く((面,x,y)=>{ 草(面,x,y); 型(面,x,y,"","   w","  wYw       r","   w       rYr","            r","","","      R","     RYR","      R     w","           wYw","            w"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'b'); for(var i=0;i<16;i++){ for(var j=2;j<14;j++){ 面[x+i,y+j]=色の(j is 2 or 13?'k':i%4==3?'n':'N'); } } });
// 村の人（長老、村人、子ども、店番、宿の主）
string[]人=[
    "     kkkkkk","    khhhhhhk","   khhhhhhhhk","   khSSSSSShk","   kSkSSSSkSk","   kSSSSSSSSk","    kSSRRSSk","   kkuuuuuukk",
    "  kuuuuuuuuuuk","  kSkuuuuuukSk","  kSkuUUUUukSk","   kkuuuuuukk","    kuuuuuuk","    kuuk kuuk","    knnk knnk","    kkk  kkk",
];
void 人を敷く(char 地色,char 髪,char 服,char 縁,int 下げ=0){
    敷く((面,x,y)=>{
        if(地色=='g'){ 草(面,x,y); }else{ 塗り(面,x,y,地色); }
        型(面,x,y+下げ,[.. 人.Take(16-下げ).Select(行=>行.Replace('h',髪).Replace('u',服).Replace('U',縁))]);
    });
}
人を敷く('g','w','p','P');
人を敷く('g','n','t','T');
人を敷く('g','y','r','R',2);
人を敷く('n','r','a','A');
人を敷く('n','n','b','B');
敷く((面,x,y)=>{ 草(面,x,y); 型(面,x,y,"","kkkkkkkkkkkkkkkk","kYyYyYyYyYyYyYyk","kkkkkkkkkkkkkkkk"," knk        knk"," knk        knk"," knk        knk"," knk        knk"," knk        knk"," knk        knk"," knk        knk"," kkk        kkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'a','c',20,7); 型(面,x+3,y+4,"  kkkkkk"," kkkkkkkk","kkkkkkkkkk","kkkkkkkkkk","kkkkkkkkkk","kkkkkkkkkk","kkkkkkkkkk","kkkkkkkkkk","kkkkkkkkkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'c','C',14,5); 型(面,x,y,"     kkkkkk","    kaaaaaak","    kAkkkkAk","    kAkccckAk","    kAkccckAk","    kAkkkkAk","    kaaaaaak","     kkaakk","       aa","       aa","       aa","      kaak","     kaaaak","    kaaaaaak","   kkkkkkkkkk"); });
敷く((面,x,y)=>{ 塗り(面,x,y,'c','C',14,5); 型(面,x,y,"","     kkkkkk","   kkppppppkk","  kppppppppppk"," kpppYYppYYpppk"," kpppYrppYrpppk","kpppppppppppppk","kpppkkkkkkkpppk","kppkwkwkwkwkppk","kpppkkkkkkkpppk"," kppppppppppppk"," kpkpppkppkppk","  k kpk kk kk"); });
save(地,"Assets/絵/地形.png");

// 先頭の旅人。下・上・左・右の順で、それぞれ 2 こま。
string[]前=[
    "     kkkkkk","    ktttttTk","   ktttttttTk","   kttSSSSttk","   ktSkSSkStk","    kSSSSSSk","   kkyyyyyykk","  kTkyyyyyykTk",
    "  kSkttttttkSk","  kSkttYYttkSk","   kkttttttkk","    ktttttTk","    ktttkttk",
];
string[]後=[
    "     kkkkkk","    ktttttTk","   ktttttttTk","   kttttttttk","   kttttttttk","    ktttttTk","   kkyyyyyykk","  kTkNNNNNNkTk",
    "  kSkNnnnnNkSk","  kSkNnnnnNkSk","   kkNNNNNNkk","    ktttttTk","    ktttkttk",
];
string[]横=[
    "     kkkkk","    kttttTk","   kttttttTk","   kSSSttttk","   kSkSSttk","    kSSSStk","    kyyyyykk","   kttttkNNk",
    "   ktSkttkNNk","   ktSSktkNNk","   kttttkkk","    ktttttk","    kttkttk",
];
string[]足1=["    knnk knnk","    knnk kkkk","    kkkk"];
string[]足2=["    knnk knnk","    kkkk knnk","         kkkk"];
var 旅=new Canvas(8*16,16);
var 姿=new[]{前,後,横,横};
for(var 向=0;向<4;向++){
    for(var こま=0;こま<2;こま++){
        var x=(向*2+こま)*16;
        型(旅,x,0,[.. 姿[向],.. こま==0?足1:足2]);
        if(向==3){ 旅.Mirror(x,0,16,16); }
    }
}
save(旅,"Assets/絵/旅人.png");

// 敵（32×32）。16×16 の形を 2 倍にする。
string[][]敵=[
    ["","","","","      kkkk","    kkNNNNkk","   kNNNNNNNNk","  kNNwkNNwkNNk","  kNNkkNNkkNNk"," kNNNNNNNNNNNNk"," kNNNkkkkkkNNNk","kNNNNNkrrkNNNNNk","kNnNNNNNNNNNNnNk","knnnNNNNNNNNnnnk"," kkkkkkkkkkkkkk"],
    ["","","","  kk"," kRRk   kk"," kRRk  kRRk","  kaakkkaak","  kaaaaaaak"," kaaYkaaYkak"," kaaaaaaaaaak    ","kRkaaaaaaaaakk","  kwkaaaaaaaaakk","   kaaaaaaaaakkRk","   kk akk akk  kR","                k"],
    ["","k              k","kk            kk","kpk   kk  kk  kpk","kppk  kpkkpk kppk","kpppk kppppk kpppk","kppppkkYppYkkpppk","kpppppkppppkppppk","kpkppppwppwppppkk","kk kppppppppppk k","k   kpkppppkpk","     k kppk k","        kk"],
    ["     kkkkkk","    kwwwwwwk","    kwkkwkkwk","    kwkrwkrwk","    kwwwkwwwk","     kwkwkwk  kk","      kkkkk  kAk","   kwwkwwwkwwkAk","  kwk kkwkk kwAk","  kwk kwwwk  kYk","  kk   kwk   kk","      kwkwk","     kwk kwk","     kwk kwk","    kkkk kkkk"],
    ["","","","      kkkkkk","    kkaAAAAakk","   kaAakAAkaAak","  kaAaaakkaaaAak"," kaAAkaaaaaakAAak"," kaakAAkaakAAkaak","kkkaAAaakkaaAAakkk","kGGkaaaaaaaaaakk","kGYkkkkkkkkkkkk","kGGGk kGk  kGk"," kkk  kkk  kkk"],
    ["    k      k","    kk    kk","    kpkkkkpk","   kppppppppk","  kppppppppppk","  kpYrppppYrpk"," kpprrppppprrpk"," kppppkkkkppppk","kpppkwkwkwkpppk","kpppkkkkkkkppppk","kppppkwkwkppppk","kpcppppppppppcpk","kcccppppppppccck"," kcckccppcckcck","  kk kkcckk kk"],
];
var 敵面=new Canvas(6*32,32);
for(var i=0;i<敵.Length;i++){
    for(var j=0;j<敵[i].Length&&j<16;j++){
        for(var x=0;x<敵[i][j].Length&&x<16;x++){
            if(敵[i][j][x]==' '){ continue; }
            for(var p=0;p<4;p++){ 敵面[i*32+x*2+p%2,j*2+p/2]=色の(敵[i][j][x]); }
        }
    }
}
save(敵面,"Assets/絵/敵.png");

// 窓の部品。枠は 4 ドットの縁を残して伸ばす。印は、窓の縁と字の間に入る高さにする。
void 部品の絵(string 名,params string[]行){
    var 面=new Canvas(行.Max(static 一=>一.Length),行.Length);
    型(面,0,0,行);
    save(面,$"Assets/絵/{名}.png");
}
部品の絵("窓枠",[
    "  yyyyyyyy  ","  yyyyyyyy  ","yyyqqqqqqyyy",.. Enumerable.Repeat("yyqqqqqqqqyy",6),"yyyqqqqqqyyy","  yyyyyyyy  ","  yyyyyyyy  ",
]);
部品の絵("矢印","","","","","","","       o   ","        o  ","ooooooooooo","        oo ","       oo  ","","");
部品の絵("上に続く","","","   o   ","  ooo  "," ooooo ","ooooooo");
部品の絵("下に続く","ooooooo"," ooooo ","  ooo  ","   o   ","","");

// タイルの定義。地図はこのファイルの記号を使う。
(char 記号,string 名,bool 通れない)[]定義=[
    ('.',"草",false),('t',"木",true),('~',"水",true),('^',"山",true),('=',"道",false),(',',"床",false),('#',"壁",true),('+',"扉",false),
    ('n',"台",true),('r',"屋根",true),(':',"洞の床",false),('%',"洞の壁",true),('C',"閉じた箱",true),('c',"開いた箱",true),('H',"階段",false),('f',"花",false),
    ('-',"橋",false),('E',"長老",true),('V',"村人",true),('W',"子ども",true),('S',"店番",true),('I',"宿の主",true),('T',"町の門",false),('D',"洞の口",false),
    ('L',"灯台",true),('B',"影の主",true),
];
if(定義.Length!=番){ throw new InvalidOperationException($"絵は {番} 枚、定義は {定義.Length} 件です。"); }
var 文=new StringBuilder("{\n  \"schema\": \"cge-tileset/1\",\n  \"image\": \"Assets/絵/地形.png\",\n  \"tilePixels\": 16,\n  \"columns\": 8,\n  \"tiles\": [\n");
文.AppendJoin(",\n",定義.Select((一,i)=>$"    {{\"symbol\": \"{一.記号}\", \"name\": \"{一.名}\", \"index\": {i}, \"blocked\": {(一.通れない?"true":"false")}}}"));
文.Append("\n  ]\n}\n");
Directory.CreateDirectory("Assets/地図");
File.WriteAllText("Assets/地図/地形.cgetileset",文.ToString(),new UTF8Encoding(false));
Console.WriteLine($"地形 {番} 枚、旅人、敵、窓の部品を書き出しました。");

static void save(Canvas 面,string 道){
    Directory.CreateDirectory(Path.GetDirectoryName(道)!);
    using var 出=File.Create(道);
    出.Write([137,80,78,71,13,10,26,10]);
    var 頭=new byte[13];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(頭,面.Width);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(頭.AsSpan(4),面.Height);
    頭[8]=8;
    頭[9]=6;
    塊("IHDR",頭);
    using var 圧=new MemoryStream();
    using(var z=new ZLibStream(圧,CompressionLevel.SmallestSize,true)){
        for(var y=0;y<面.Height;y++){
            z.WriteByte(0);
            for(var x=0;x<面.Width;x++){
                var c=面[x,y];
                z.Write([(byte)(c>>24),(byte)(c>>16),(byte)(c>>8),(byte)c]);
            }
        }
    }
    塊("IDAT",圧.ToArray());
    塊("IEND",[]);
    void 塊(string 名,byte[]中){
        var 長=new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(長,中.Length);
        出.Write(長);
        byte[]全=[.. Encoding.ASCII.GetBytes(名),.. 中];
        出.Write(全);
        var crc=0xFFFFFFFFu;
        foreach(var b in 全){
            crc^=b;
            for(var k=0;k<8;k++){ crc=(crc&1)!=0?(crc>>1)^0xEDB88320u:crc>>1; }
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(長,~crc);
        出.Write(長);
    }
}
sealed class Canvas(int width,int height){
    public readonly int Width=width,Height=height;
    private readonly uint[]点=new uint[width*height];
    public uint this[int x,int y]{
        get=>this.点[y*this.Width+x];
        set{ if(x>=0&&y>=0&&x<this.Width&&y<this.Height){ this.点[y*this.Width+x]=value; } }
    }
    public void Mirror(int x,int y,int w,int h){
        for(var j=0;j<h;j++){
            for(var i=0;i<w/2;i++){ (this[x+i,y+j],this[x+w-1-i,y+j])=(this[x+w-1-i,y+j],this[x+i,y+j]); }
        }
    }
}
