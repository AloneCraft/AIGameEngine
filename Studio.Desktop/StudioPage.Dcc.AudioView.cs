using AIGameEngine.Authoring.Dcc;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal sealed partial class DccAudioPane{
    private static (string Label,DccMusicCombatState State)[] Moods=>[(T("探索","Explore","Explorar","探索","탐색"),DccMusicCombatState.Explore),(T("戦闘","Combat","Combate","战斗","전투"),DccMusicCombatState.Combat),(T("ピンチ","Danger","Peligro","危机","위기"),DccMusicCombatState.BossPinch)];
    private static (string Label,DccReverbSpaceKind Space)[] Spaces=>[(T("屋外","Outdoors","Exterior","户外","야외"),DccReverbSpaceKind.OpenField),(T("森","Forest","Bosque","森林","숲"),DccReverbSpaceKind.Forest),(T("洞窟","Cave","Cueva","洞窟","동굴"),DccReverbSpaceKind.Cave),(T("大聖堂","Cathedral","Catedral","大教堂","대성당"),DccReverbSpaceKind.Cathedral)];

    private readonly StackPanel AdaptivePanel=new(){Spacing=UiScale.Gap,Visibility=Visibility.Collapsed};
    private DccAdaptiveAudioRecipe Recipe=DccAdaptiveAudioRecipe.CreateDefault();
    private DccAdaptiveLayers? Layers;
    private DccRecipeBar AdaptiveBar=null!;
    private NumberBox AdaptiveBpmBox=null!;
    private ComboBox SongBox=null!,MoodBox=null!,SpaceBox=null!;
    private Slider IntensitySlider=null!,WetSlider=null!,SizeSlider=null!,DistanceSlider=null!,FarthestSlider=null!;
    private CheckBox EverywhereBox=null!;
    private StackPanel DistancePanel=null!;
    private string[] Songs=[""];

    private void BuildAdaptivePanel(){
        this.AdaptiveBar=new DccRecipeBar(T("動的BGM","Dynamic BGM","BGM dinámico","动态 BGM","동적 BGM"),this.GameDirectory,"Assets/Audio",".adaptive.json",this.Recipe.Name,
            Json=>this.ShowAdaptive(DccAdaptiveAudioRecipe.ReadJson(Json)),()=>this.ShowAdaptive(DccAdaptiveAudioRecipe.CreateDefault()),this.Notify);
        this.SongBox=DccPaneParts.Choices(T("元にする曲","Source song","Canción base","原曲","바탕 곡"),[T("自動の伴奏","Auto accompaniment","Acompañamiento automático","自动伴奏","자동 반주")],Index=>{
            if(this.ShowingLoaded){return;}
            this.Recipe.SourceMusic=this.Songs[Index];
            DccRecipeBar.Attempt(this.Report,()=>{
                // 元の曲の速さに合わせる。後から変えてもよい。
                if(DccAssetBridge.ReadSourceMusic(this.GameDirectory(),this.Recipe) is {} Song){this.AdaptiveBpmBox.Value=this.Recipe.Bpm=Math.Clamp(Song.Bpm,40,220);}
            });
            this.AdaptiveChanged(Rebuild:true);
        });
        this.AdaptiveBpmBox=MakeNumber(T("速さ（BPM）","Tempo (BPM)","Tempo (BPM)","速度（BPM）","빠르기(BPM)"),40,220,this.Recipe.Bpm,5,Value=>{
            if(this.ShowingLoaded){return;}
            this.Recipe.Bpm=Value;
            this.AdaptiveChanged(Rebuild:true);
        });
        this.MoodBox=DccPaneParts.Choices(T("はじめの場面","Starting scene","Escena inicial","初始场面","처음 장면"),Moods.Select(static Entry=>Entry.Label),Index=>this.Change(()=>this.Recipe.State=Moods[Index].State));
        this.SpaceBox=DccPaneParts.Choices(T("響く場所","Reverb space","Espacio de reverberación","混响场所","울리는 장소"),Spaces.Select(static Entry=>Entry.Label),Index=>this.Change(()=>this.Recipe.ReverbSpace=Spaces[Index].Space));
        this.EverywhereBox=DccPaneParts.Check(T("どこにいても同じ大きさで鳴らす","Same volume everywhere","Mismo volumen en todas partes","任何位置音量相同","어디서나 같은 크기로 재생"),this.Recipe.HeardEverywhere,On=>this.Change(()=>{
            this.Recipe.HeardEverywhere=On;
            this.DistancePanel.Visibility=On?Visibility.Collapsed:Visibility.Visible;
        }));
        var Intensity=DccPaneParts.Slider(T("戦闘の強さ","Combat intensity","Intensidad de combate","战斗强度","전투 강도"),0,1,this.Recipe.CombatIntensity,Value=>this.Change(()=>this.Recipe.CombatIntensity=(float)Value),out this.IntensitySlider);
        var Wet=DccPaneParts.Slider(T("響きの強さ","Reverb amount","Cantidad de reverberación","混响强度","울림 강도"),0,1,this.Recipe.ReverbWet,Value=>this.Change(()=>this.Recipe.ReverbWet=(float)Value),out this.WetSlider);
        var Size=DccPaneParts.Slider(T("響く広さ（m）","Reverb size (m)","Tamaño del espacio (m)","混响空间大小（m）","울림 넓이(m)"),4,200,this.Recipe.ReverbSizeMeters,Value=>this.Change(()=>this.Recipe.ReverbSizeMeters=(float)Value),out this.SizeSlider);
        this.DistancePanel=new StackPanel{Spacing=UiScale.Gap,Visibility=Visibility.Collapsed};
        this.DistancePanel.Children.Add(DccPaneParts.Slider(T("聞こえなくなる距離（m）","Inaudible distance (m)","Distancia inaudible (m)","听不见的距离（m）","들리지 않는 거리(m)"),5,200,this.Recipe.MaxAudibleDistanceMeters,Value=>this.Change(()=>this.Recipe.MaxAudibleDistanceMeters=(float)Value),out this.FarthestSlider));
        this.DistancePanel.Children.Add(DccPaneParts.Slider(T("試しに聞く距離（m）","Test listening distance (m)","Distancia de prueba (m)","试听距离（m）","시험 청취 거리(m)"),0,200,this.Recipe.ListenerDistanceMeters,Value=>this.Change(()=>this.Recipe.ListenerDistanceMeters=(float)Value),out this.DistanceSlider));
        foreach(var Item in new UIElement[]{
            Ui.Line("layers",T("場面で変わる曲","Scene-adaptive music","Música según escena","随场面变化的音乐","장면에 따라 바뀌는 곡")),this.AdaptiveBar,DccPaneParts.Note(T("元にする曲","Source song","Canción base","原曲","바탕 곡")),this.SongBox,this.AdaptiveBpmBox,
            DccPaneParts.Note(T("場面（ゲームの始まりも、この場面）","Scene (also used at game start)","Escena (también al empezar)","场面（游戏开始时也用此场面）","장면(게임 시작 때도 이 장면)")),this.MoodBox,Intensity,this.EverywhereBox,this.DistancePanel,
            DccPaneParts.Note(T("響く場所","Reverb space","Espacio de reverberación","混响场所","울리는 장소")),this.SpaceBox,Wet,Size,
            DccPaneParts.Note(T("ゲームでは「Music.Mood=MusicMood.Battle;」の 1 行で切り替わります。","In the game, switch with one line: “Music.Mood=MusicMood.Battle;”.","En el juego se cambia con una línea: “Music.Mood=MusicMood.Battle;”.","游戏中用一行“Music.Mood=MusicMood.Battle;”即可切换。","게임에서는 “Music.Mood=MusicMood.Battle;” 한 줄로 바뀝니다."))
        }){this.AdaptivePanel.Children.Add(Item);}
        this.ShowAdaptive(this.Recipe);
    }

    private void Change(Action Edit){
        if(this.ShowingLoaded){return;}
        Edit();
        this.AdaptiveChanged(Rebuild:false);
    }

    private void AdaptiveChanged(bool Rebuild){
        if(Rebuild){this.Layers=null;}
        this.AdaptiveBar.MarkChanged();
        if(StudioAudio.IsPreviewing){DccRecipeBar.Attempt(this.Report,this.Listen);}
        this.Redraw();
    }

    private void ShowAdaptive(DccAdaptiveAudioRecipe Next){
        this.Recipe=Next;
        this.Layers=null;
        this.RefreshSongs();
        this.ShowingLoaded=true;
        try{
            this.AdaptiveBpmBox.Value=Next.Bpm;
            this.MoodBox.SelectedIndex=Array.FindIndex(Moods,Entry=>Entry.State==Next.State);
            this.SpaceBox.SelectedIndex=Array.FindIndex(Spaces,Entry=>Entry.Space==Next.ReverbSpace);
            this.IntensitySlider.Value=Next.CombatIntensity;
            this.WetSlider.Value=Next.ReverbWet;
            this.SizeSlider.Value=Next.ReverbSizeMeters;
            this.FarthestSlider.Value=Next.MaxAudibleDistanceMeters;
            this.DistanceSlider.Value=Next.ListenerDistanceMeters;
            this.EverywhereBox.IsChecked=Next.HeardEverywhere;
            this.DistancePanel.Visibility=Next.HeardEverywhere?Visibility.Collapsed:Visibility.Visible;
        }finally{this.ShowingLoaded=false;}
        if(this.Adaptive){this.Redraw();}
    }

    /// <summary>保存してある曲を、元にする曲の候補にする。</summary>
    private void RefreshSongs(){
        this.Songs=["",..DccRecipeFiles.List(this.GameDirectory(),"Assets/Audio",".music.json").Select(static Entry=>$"Assets/Audio/{Entry.Name}.music.json")];
        if(this.Recipe.SourceMusic.Length>0&&!this.Songs.Contains(this.Recipe.SourceMusic)){this.Songs=[..this.Songs,this.Recipe.SourceMusic];}
        this.ShowingLoaded=true;
        try{
            this.SongBox.Items.Clear();
            this.SongBox.Items.Add(T("自動の伴奏","Auto accompaniment","Acompañamiento automático","自动伴奏","자동 반주"));
            foreach(var Song in this.Songs.Skip(1)){this.SongBox.Items.Add(Path.GetFileName(Song)[..^".music.json".Length]);}
            this.SongBox.SelectedIndex=Array.IndexOf(this.Songs,this.Recipe.SourceMusic);
        }finally{this.ShowingLoaded=false;}
    }

    private DccAdaptiveLayers CurrentLayers()=>this.Layers??=DccAdaptiveAudioEngine.RenderLayers(this.Recipe,DccAssetBridge.ReadSourceMusic(this.GameDirectory(),this.Recipe));

    // ---- 絵 ----

    private void Redraw(){
        var Width=Math.Clamp((int)Math.Round(this.RollHost.ActualWidth-2),200,2400);
        var Height=Math.Clamp((int)Math.Round(this.RollHost.ActualHeight-2),160,1600);
        using var Bitmap=DccPreview.Bitmap(this.RollImage,Width,Height);
        using var Canvas=DccPreview.Canvas(Bitmap,Width);
        Canvas.Clear(new SKColor(15,14,20));
        if(this.Adaptive){DccRecipeBar.Attempt(this.Report,()=>this.DrawLayers(Canvas,Width,Height));}
        else{this.DrawRoll(Canvas,Width,Height);}
        this.RollImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    private void DrawRoll(SKCanvas Canvas,int Width,int Height){
        // 判定と同じ寸法で描く。画面の大きさが決まる前だけ、絵の大きさを使う。
        var Layout=this.CurrentLayout();
        if(this.RollHost.ActualWidth<=DccPianoRollLayout.KeyWidth||this.RollHost.ActualHeight<=2){Layout=Layout with{Width=Width,Height=Height};}
        Canvas.Scale((float)(Width/Layout.Width),(float)(Height/Layout.Height));
        var RowHeight=(float)Layout.RowHeight;
        using var BlackRow=new SKPaint{Color=new SKColor(10,9,14)};
        using var WhiteKey=new SKPaint{Color=new SKColor(206,202,220)};
        using var BlackKey=new SKPaint{Color=new SKColor(40,36,52)};
        using var Line=new SKPaint{Color=new SKColor(42,38,54),StrokeWidth=1};
        using var BeatLine=new SKPaint{Color=new SKColor(68,62,88),StrokeWidth=1};
        using var BarLine=new SKPaint{Color=new SKColor(126,114,164),StrokeWidth=1.5f};
        using var KeyText=new SKPaint{Color=new SKColor(40,34,58),IsAntialias=true};
        using var Font=StudioPage.MakeUiFont(Math.Clamp(RowHeight*0.82f,8f,13f));
        for(var Midi=Layout.LowestMidi;Midi<=Layout.HighestMidi;Midi++){
            var Top=(float)Layout.TopOf(Midi);
            var Black=DccPianoRollLayout.IsBlackKey(Midi);
            if(Black){Canvas.DrawRect((float)DccPianoRollLayout.KeyWidth,Top,(float)Layout.Width,RowHeight,BlackRow);}
            Canvas.DrawRect(0,Top,(float)DccPianoRollLayout.KeyWidth-2,RowHeight-0.7f,Black?BlackKey:WhiteKey);
            Canvas.DrawLine((float)DccPianoRollLayout.KeyWidth,Top,(float)Layout.Width,Top,Line);
            if(Midi%12==0||RowHeight>=15&&!Black){Canvas.DrawText(DccPianoRollLayout.NameOf(Midi),6,Top+RowHeight*0.82f,SKTextAlign.Left,Font,KeyText);}
        }
        var PerBar=DccMusicRenderer.SixteenthsPerBar(this.Map);
        for(var Step=Layout.FirstStep;Step<=Layout.FirstStep+Layout.VisibleSteps;Step++){
            var Left=(float)Layout.LeftOf(Step);
            Canvas.DrawLine(Left,0,Left,(float)Layout.Height,Step%PerBar==0?BarLine:Step%4==0?BeatLine:Line);
        }
        using var NoteFill=new SKPaint{Color=new SKColor(154,108,255)};
        using var NoteEdge=new SKPaint{Color=new SKColor(226,214,255),StrokeWidth=1,Style=SKPaintStyle.Stroke};
        Canvas.Save();
        Canvas.ClipRect(new SKRect((float)DccPianoRollLayout.KeyWidth,0,(float)Layout.Width,(float)Layout.Height));
        foreach(var Note in this.Map.Notes){
            var Box=SKRect.Create((float)Layout.LeftOf(Note.StartSixteenth)+1,(float)Layout.TopOf(Note.MidiNote)+1,
                (float)(Note.DurationSixteenth*Layout.StepWidth)-2,Math.Max(2,RowHeight-2));
            Canvas.DrawRect(Box,NoteFill);
            Canvas.DrawRect(Box,NoteEdge);
        }
        Canvas.Restore();
        var Bars=DccMusicRenderer.BarCount(this.Map);
        this.BarText.Text=T($"{this.FirstBar+1}～{this.FirstBar+Layout.VisibleSteps/PerBar} / {Bars} 小節",$"{this.FirstBar+1}–{this.FirstBar+Layout.VisibleSteps/PerBar} / {Bars} bars",$"{this.FirstBar+1}–{this.FirstBar+Layout.VisibleSteps/PerBar} / {Bars} compases",$"{this.FirstBar+1}～{this.FirstBar+Layout.VisibleSteps/PerBar} / {Bars} 小节",$"{this.FirstBar+1}~{this.FirstBar+Layout.VisibleSteps/PerBar} / {Bars}마디");
        this.SummaryText.Text=T($"{this.Map.Bpm} BPM / {Bars} 小節（{Bars*PerBar*DccMusicRenderer.SecondsPerSixteenth(this.Map.Bpm):0.0} 秒）/ 音符 {this.Map.Notes.Count}",$"{this.Map.Bpm} BPM / {Bars} bars ({Bars*PerBar*DccMusicRenderer.SecondsPerSixteenth(this.Map.Bpm):0.0} s) / notes {this.Map.Notes.Count}",$"{this.Map.Bpm} BPM / {Bars} compases ({Bars*PerBar*DccMusicRenderer.SecondsPerSixteenth(this.Map.Bpm):0.0} s) / notas {this.Map.Notes.Count}",$"{this.Map.Bpm} BPM / {Bars} 小节（{Bars*PerBar*DccMusicRenderer.SecondsPerSixteenth(this.Map.Bpm):0.0} 秒）/ 音符 {this.Map.Notes.Count}",$"{this.Map.Bpm} BPM / {Bars}마디({Bars*PerBar*DccMusicRenderer.SecondsPerSixteenth(this.Map.Bpm):0.0}초) / 음표 {this.Map.Notes.Count}");
    }

    /// <summary>3 つの音の波。今の場面で鳴る物を明るく描く。</summary>
    private void DrawLayers(SKCanvas Canvas,int Width,int Height){
        var Shown=this.CurrentLayers();
        var Count=DccAdaptiveAudioEngine.LayerCount(this.Recipe.State);
        using var Font=StudioPage.MakeUiFont(14f);
        using var Text=new SKPaint{Color=new SKColor(214,208,232),IsAntialias=true};
        (string Name,float[] Pcm,float Gain,SKColor Color)[] Rows=[
            (T("基本の音","Base","Base","基本音轨","기본 음"),Shown.Base,1f,new(112,214,162)),
            (T("戦闘の音","Combat","Combate","战斗音轨","전투 음"),Shown.Battle,this.Recipe.CombatIntensity,new(255,168,96)),
            (T("ピンチの音","Danger","Peligro","危机音轨","위기 음"),Shown.Pinch,1f,new(255,110,130))
        ];
        var RowHeight=Height/(float)Rows.Length;
        for(var Row=0;Row<Rows.Length;Row++){
            var (Name,Pcm,Gain,Color)=Rows[Row];
            var On=Row<Count&&Gain>0f;
            using var Wave=new SKPaint{Color=On?Color:new SKColor(58,54,72),StrokeWidth=1};
            var Middle=(Row+0.5f)*RowHeight;
            for(var X=0;X<Width;X++){
                var Peak=0f;
                var End=(int)((long)Pcm.Length*(X+1)/Width);
                for(var Index=(int)((long)Pcm.Length*X/Width);Index<End;Index+=4){Peak=Math.Max(Peak,MathF.Abs(Pcm[Index]));}
                var Tall=Math.Max(0.5f,Peak*(On?Gain:1f)*RowHeight);
                Canvas.DrawLine(X,Middle-Tall,X,Middle+Tall,Wave);
            }
            Canvas.DrawText(Name+(On?"":T("（今の場面では鳴りません）"," (silent in this scene)"," (no suena en esta escena)","（当前场面不播放）","(지금 장면에서는 소리 없음)")),8,Row*RowHeight+18,SKTextAlign.Left,Font,Text);
        }
        this.SummaryText.Text=DccAdaptiveAudioEngine.Mix(this.Recipe,Shown).Summary;
    }
}
