using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace 灯守の旅;
/// <summary>
/// 冒険の今の状態を、地図のカメラ、主人公、窓として描く。画面は 256×240 ドット。見た目の色と寸法は <c>Assets/灯守.cgeuitheme</c> が持つ。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(TileMapViewDraw))]
[RunsBefore(typeof(ScreenUiSubmit))]
internal struct 冒険の描画:ISystem {
    private const int 幅=256,高さ=240,マス=16;
    private const string 旅人="Assets/絵/旅人.png",敵の絵="Assets/絵/敵.png";
    private UiTheme?テーマ;
    public void Update(ref 冒険状態 状態,ref TileMapView 眺め,in GridMover 歩き手,in GridMoverState 足,EngineHost Host){
        if(状態.進み is not{ }進み){ return; }
        this.テーマ??=UiTheme.Parse(ScreenUi.ReadBesideTheGame("Assets/灯守.cgeuitheme")??throw new FileNotFoundException("Assets/灯守.cgeuitheme"));
        var Ui=Host.Ui;
        var 部品=new UiKit(Ui,this.テーマ);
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
            if(進み.メニュー列.Count>0){ this.仲間の窓(部品,進み,4,高さ-4*this.テーマ.LineHeight-16); }
        }else if(進み.今==場面.戦い){
            this.仲間の窓(部品,進み,4,4);
            var 生存=進み.相手.Where(static 一=>一.生きている).ToArray();
            for(var 番=0;番<生存.Length;番++){
                var 一=生存[番];
                var 大きさ=一.型.主?64:32;
                var 中=幅*(番+1f)/(生存.Length+1);
                Ui.Add(new ScreenImage {
                    Image=敵の絵,Width=大きさ,Height=大きさ,OffsetX=MathF.Round(中-大きさ/2),OffsetY=124-大きさ,Layer=2,Pixelated=true,
                    SourceX=一.型.絵*32,SourceWidth=32,SourceHeight=32,
                });
                部品.Text(中,126,一.名前,this.テーマ.Text,3,ScreenAnchor.TopCenter);
            }
        }else{
            Ui.Add(new ScreenText {
                Text=進み.今==場面.題?"灯守の旅":"よるが あけた",Font=this.テーマ.Font,Size=24f,OffsetX=幅/2,OffsetY=56,Pivot=ScreenAnchor.TopCenter,
                ColorR=1f,ColorG=0.82f,ColorB=0.42f,Layer=3,Pixelated=true,
            });
            Ui.Add(new ScreenImage { Image=旅人,Width=32,Height=32,OffsetX=幅/2-16,OffsetY=96,Layer=2,Pixelated=true,SourceWidth=マス,SourceHeight=マス });
            部品.Text(幅/2,高さ-18,"矢印: 移動　Z: 決定　X: 戻る",this.テーマ.Dim,3,ScreenAnchor.TopCenter);
        }
        this.選ぶ一覧(部品,進み);
        this.言葉の窓(部品,進み,ref 状態);
    }
    private static float 端まで(float 値,int 地図の長さ,int 画面の長さ)
        =>地図の長さ<=画面の長さ?(地図の長さ-画面の長さ)/2f:Math.Clamp(値,0f,地図の長さ-画面の長さ);
    private void 仲間の窓(UiKit 部品,進行 進み,float 左,float 上){
        var テーマ=部品.Theme;
        const float 全幅=248;
        部品.Window(左,上,全幅,進み.一行.Count*テーマ.LineHeight+テーマ.Padding*2f,10);
        var 行=上+テーマ.Padding;
        foreach(var 人 in 進み.一行){
            var 色=人.生きている?テーマ.Text:テーマ.Danger;
            部品.Text(左+8,行,人.名前,色,12);
            部品.Text(左+40,行,$"Lv{人.レベル}",テーマ.Dim,12);
            部品.Text(左+132,行,$"HP {人.HP}/{人.最大HP}",色,12,ScreenAnchor.TopRight);
            部品.Gauge(左+136,行+4,40,4,人.HP,人.最大HP,人.HP*4<=人.最大HP?テーマ.Danger:テーマ.Gauge,12);
            部品.Text(左+240,行,$"MP {人.MP}",色,12,ScreenAnchor.TopRight);
            行+=テーマ.LineHeight;
        }
    }
    private void 選ぶ一覧(UiKit 部品,進行 進み){
        if(進み.メニュー列.Count==0||進み.表示中 is not null){ return; }
        var 戦い=進み.今==場面.戦い;
        var 題=進み.今==場面.題||進み.今==場面.終わり;
        // 重ねて開いた一覧は、少しずつ右へずらす。
        for(var 番=0;番<進み.メニュー列.Count;番++){
            var 一覧=進み.メニュー列[番];
            var 並び=一覧.項目.Select(static 項=>new UiListItem(項.名,項.右,項.使える)).ToArray();
            var 横幅=題?110f:一覧.項目.Any(static 項=>項.右.Length>0)?150f:96f;
            var 左=題?(幅-横幅)/2f:8f+番*26f;
            var 上=題?144f:戦い?76f+番*4f:8f+番*10f;
            var 行数=題?3:戦い?6:9;
            部品.List(左,上,横幅,題?"":一覧.題,並び,一覧.位置,行数,20+番*3);
        }
    }
    private void 言葉の窓(UiKit 部品,進行 進み,ref 冒険状態 状態){
        if(進み.表示中 is not{ }言葉){ return; }
        if(状態.見た表示番号!=進み.表示番号){
            状態.見た表示番号=進み.表示番号;
            状態.文字送り.Restart();
        }
        var 出す=状態.文字送り.Shown(言葉,部品.Theme.CharactersPerSecond);
        部品.Message(4,174,248,62,言葉,出す,60);
        if(出す>=言葉.Length&&(int)(状態.時間*3f)%2==0){ 部品.Text(244,222,"▼",部品.Theme.Accent,63,ScreenAnchor.TopRight); }
    }
}
