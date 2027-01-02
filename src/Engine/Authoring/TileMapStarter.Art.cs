using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>初期のタイルの絵。1 枚 16 ドット四方で、色の並びを式で決める。</summary>
internal static partial class TileMapStarter{
    private const int TilePixels=16,Columns=8;

    private readonly record struct Rgba(byte R,byte G,byte B,byte A=255);
    private static readonly Rgba Clear=new(0,0,0,0),Grass=new(86,160,72),GrassDark=new(66,132,58),Path_=new(190,162,112),PathDark=new(164,136,92),
        Water=new(52,110,196),WaterLight=new(122,176,232),Trunk=new(112,78,46),Leaf=new(40,112,52),LeafLight=new(68,146,70),Rock=new(126,116,108),Snow=new(232,236,240),
        Floor=new(172,128,84),FloorDark=new(136,98,62),Wall=new(138,138,146),Mortar=new(88,88,96),Wood=new(150,98,54),WoodDark=new(104,66,34),Gold=new(236,198,72),
        Petal=new(232,116,150),Sand=new(222,204,148),SandDark=new(196,176,122),Roof=new(176,68,58),RoofDark=new(130,46,42),Skin=new(240,196,156),Cloth=new(70,96,180),Ink=new(32,28,36);

    /// <summary>記号、名前、通れないか、絵。最初の 1 つは、新しい地図を埋めるタイル。人、箱、看板は、地面に重ねられるよう背景が透ける。</summary>
    private static (char Symbol,string Name,bool Blocked,Func<int,int,Rgba> Color)[] Starters=>[
        ('.',T("草","Grass","Hierba","草","풀"),false,static(X,Y)=>Speckle(X,Y,5)?GrassDark:Grass),
        ('=',T("道","Path","Camino","道路","길"),false,static(X,Y)=>Speckle(X,Y,7)?PathDark:Path_),
        ('~',T("水","Water","Agua","水","물"),true,static(X,Y)=>(Y%5==2&&(X+Y)%8<4)?WaterLight:Water),
        ('t',T("木","Tree","Árbol","树","나무"),true,Tree),
        ('^',T("山","Mountain","Montaña","山","산"),true,Mountain),
        (',',T("床","Floor","Suelo","地板","바닥"),false,static(X,Y)=>Y%4==0||(X+Y/4*5)%11==0?FloorDark:Floor),
        ('#',T("壁","Wall","Pared","墙","벽"),true,static(X,Y)=>Y%5==0||(X+(Y/5%2*4))%8==0?Mortar:Wall),
        ('+',T("扉","Door","Puerta","门","문"),false,Door),
        ('f',T("花","Flower","Flor","花","꽃"),false,static(X,Y)=>Flower(X,Y)??(Speckle(X,Y,5)?GrassDark:Grass)),
        ('-',T("橋","Bridge","Puente","桥","다리"),false,static(X,Y)=>Y is <2 or >13?WoodDark:X%4==0?WoodDark:Wood),
        (':',T("砂","Sand","Arena","沙","모래"),false,static(X,Y)=>Speckle(X,Y,6)?SandDark:Sand),
        ('r',T("屋根","Roof","Tejado","屋顶","지붕"),true,static(X,Y)=>Y%4==3||(X+(Y/4%2*3))%6==0?RoofDark:Roof),
        ('H',T("階段","Stairs","Escaleras","楼梯","계단"),false,static(X,Y)=>Y%4==0?Mortar:Y%4==1?Snow:Wall),
        ('C',T("箱","Chest","Cofre","箱子","상자"),true,Chest),
        ('E',T("人","Person","Persona","人","사람"),true,Person),
        ('S',T("看板","Sign","Cartel","告示牌","간판"),true,Sign),
    ];

    private static (int Width,int Height,byte[] Rgba8) DrawSheet(){
        var Tiles=Starters;
        var Rows=(Tiles.Length+Columns-1)/Columns;
        var Width=Columns*TilePixels;
        var Height=Rows*TilePixels;
        var Pixels=new byte[Width*Height*4];
        for(var Index=0;Index<Tiles.Length;Index++){
            var Left=Index%Columns*TilePixels;
            var Top=Index/Columns*TilePixels;
            for(var Y=0;Y<TilePixels;Y++){
                for(var X=0;X<TilePixels;X++){
                    var Color=Tiles[Index].Color(X,Y);
                    var At=((Top+Y)*Width+Left+X)*4;
                    Pixels[At]=Color.R;
                    Pixels[At+1]=Color.G;
                    Pixels[At+2]=Color.B;
                    Pixels[At+3]=Color.A;
                }
            }
        }
        return (Width,Height,Pixels);
    }

    private static bool Speckle(int X,int Y,int Spread)=>(X*7+Y*13+X*Y*3)%(Spread*3)==0;
    private static int Distance(int X,int Y,int CenterX,int CenterY)=>(X-CenterX)*(X-CenterX)+(Y-CenterY)*(Y-CenterY);
    private static Rgba Tree(int X,int Y){
        if(Distance(X,Y,8,6)<=30){return Distance(X,Y,6,4)<=7?LeafLight:Leaf;}
        if(X is >=6 and <=9&&Y>=9){return Trunk;}
        return Grass;
    }
    private static Rgba Mountain(int X,int Y){
        var Half=(Y-1)*7/14;
        if(Y<2||Math.Abs(X-8)>Half+1){return Grass;}
        return Y<6?Snow:X>8?Mortar:Rock;
    }
    private static Rgba Door(int X,int Y){
        if(X is <3 or >12||Y<1){return Mortar;}
        if(X==10&&Y is 8 or 9){return Gold;}
        return X==3||X==12||Y==1?WoodDark:Wood;
    }
    private static Rgba? Flower(int X,int Y){
        foreach(var (CenterX,CenterY) in new[]{(4,4),(11,10)}){
            var Near=Distance(X,Y,CenterX,CenterY);
            if(Near==0){return Gold;}
            if(Near<=2){return Petal;}
        }
        return null;
    }
    private static Rgba Chest(int X,int Y){
        if(X is <2 or >13||Y is <4 or >13){return Clear;}
        if(X is 7 or 8&&Y is >=7 and <=9){return Gold;}
        return X is 2 or 13||Y is 4 or 8 or 13?WoodDark:Wood;
    }
    private static Rgba Person(int X,int Y){
        if(Distance(X,Y,8,4)<=9){return Y<=2?Trunk:X is 7 or 9&&Y==4?Ink:Skin;}
        if(Y is >=7 and <=11&&X is >=4 and <=12){return X is 4 or 12?Skin:Cloth;}
        if(Y is >=12 and <=15&&X is 6 or 7 or 9 or 10){return Ink;}
        return Clear;
    }
    private static Rgba Sign(int X,int Y){
        if(Y is >=2 and <=9&&X is >=2 and <=13){return Y is 2 or 9||X is 2 or 13?WoodDark:Y is 4 or 6&&X is >=4 and <=11?Ink:Wood;}
        if(Y>9&&X is 7 or 8){return WoodDark;}
        return Clear;
    }
}
