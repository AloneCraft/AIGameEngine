using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace 灯守の旅;
/// <summary>
/// 冒険の今の状態を、地図のカメラ、主人公、敵として描く。画面は 256×240 ドット。窓は <see cref="冒険の窓"/> が受け持つ。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(TileMapViewDraw))]
[RunsBefore(typeof(ScreenUiSubmit))]
internal struct 冒険の描画:ISystem {
    private const int 幅=256,高さ=240,マス=16;
    private const string 旅人="Assets/絵/旅人.png",敵の絵="Assets/絵/敵.png",字体="Assets/Fonts/NotoSansJP.cgefont";
    public void Update(in 冒険状態 状態,ref TileMapView 眺め,in GridMover 歩き手,in GridMoverState 足,EngineHost Host){
        if(状態.進み is not{ }進み){ return; }
        var Ui=Host.Ui;
        var 歩き中=進み.今==場面.歩き;
        眺め.Visible=歩き中;
        if(歩き中){
            var (横,縦)=足.Position(in 歩き手);
            var 地=進み.地;
            眺め.ScrollX=端まで(横*マス+マス/2-幅/2,地.Width*マス,幅);
            眺め.ScrollY=端まで(縦*マス+マス/2-高さ/2,地.Height*マス,高さ);
            // 歩いている間だけ足を交互に出す。
            var こま=足.Moving&&足.Progress is>0.25f and<0.75f?1-(足.Steps&1):(足.Moving?足.Steps&1:0);
            Ui.Add(new ScreenImage {
                Image=旅人,Width=マス,Height=マス,Layer=2,Pixelated=true,
                OffsetX=MathF.Round(横*マス)-MathF.Round(眺め.ScrollX),OffsetY=MathF.Round(縦*マス)-MathF.Round(眺め.ScrollY),
                SourceX=((int)歩き手.Facing*2+こま)*マス,SourceWidth=マス,SourceHeight=マス,
            });
        }else if(進み.今==場面.戦い){
            var 生存=進み.相手.Where(static 一=>一.生きている).ToArray();
            for(var 番=0;番<生存.Length;番++){
                var 一=生存[番];
                var 大きさ=一.型.主?64:32;
                var 中=幅*(番+1f)/(生存.Length+1);
                Ui.Add(new ScreenImage {
                    Image=敵の絵,Width=大きさ,Height=大きさ,OffsetX=MathF.Round(中-大きさ/2),OffsetY=124-大きさ,Layer=2,Pixelated=true,
                    SourceX=一.型.絵*32,SourceWidth=32,SourceHeight=32,
                });
                Ui.Add(new ScreenText {
                    Text=一.名前,Font=字体,Size=11f,OffsetX=MathF.Round(中),OffsetY=126,Pivot=ScreenAnchor.TopCenter,
                    ColorR=240f/255f,ColorG=236f/255f,ColorB=220f/255f,Layer=3,Pixelated=true,
                });
            }
        }else{
            Ui.Add(new ScreenImage { Image=旅人,Width=32,Height=32,OffsetX=幅/2-16,OffsetY=96,Layer=2,Pixelated=true,SourceWidth=マス,SourceHeight=マス });
        }
    }
    private static float 端まで(float 値,int 地図の長さ,int 画面の長さ)
        =>地図の長さ<=画面の長さ?(地図の長さ-画面の長さ)/2f:Math.Clamp(値,0f,地図の長さ-画面の長さ);
}
