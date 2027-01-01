using AIGameEngine.Authoring.Dcc;
using SkiaSharp;

namespace AIGameEngine.Studio;

internal sealed partial class DccAudioPane{
    private static readonly (string Label,DccMusicCombatState State)[] Moods=[("探索",DccMusicCombatState.Explore),("戦闘",DccMusicCombatState.Combat),("ピンチ",DccMusicCombatState.BossPinch)];
    private static readonly (string Label,DccReverbSpaceKind Space)[] Spaces=[("屋外",DccReverbSpaceKind.OpenField),("森",DccReverbSpaceKind.Forest),("洞窟",DccReverbSpaceKind.Cave),("大聖堂",DccReverbSpaceKind.Cathedral)];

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
        this.AdaptiveBar=new DccRecipeBar("動的BGM",this.GameDirectory,"Assets/Audio",".adaptive.json",this.Recipe.Name,
            Json=>this.ShowAdaptive(DccAdaptiveAudioRecipe.ReadJson(Json)),()=>this.ShowAdaptive(DccAdaptiveAudioRecipe.CreateDefault()),this.Notify);
        this.SongBox=DccPaneParts.Choices("元にする曲",["自動の伴奏"],Index=>{
            if(this.ShowingLoaded){return;}
            this.Recipe.SourceMusic=this.Songs[Index];
            DccRecipeBar.Attempt(this.Report,()=>{
                // 元の曲の速さに合わせる。後から変えてもよい。
                if(DccAssetBridge.ReadSourceMusic(this.GameDirectory(),this.Recipe) is {} Song){this.AdaptiveBpmBox.Value=this.Recipe.Bpm=Math.Clamp(Song.Bpm,40,220);}
            });
            this.AdaptiveChanged(Rebuild:true);
        });
        this.AdaptiveBpmBox=MakeNumber("速さ（BPM）",40,220,this.Recipe.Bpm,5,Value=>{
            if(this.ShowingLoaded){return;}
            this.Recipe.Bpm=Value;
            this.AdaptiveChanged(Rebuild:true);
        });
        this.MoodBox=DccPaneParts.Choices("はじめの場面",Moods.Select(static Entry=>Entry.Label),Index=>this.Change(()=>this.Recipe.State=Moods[Index].State));
        this.SpaceBox=DccPaneParts.Choices("響く場所",Spaces.Select(static Entry=>Entry.Label),Index=>this.Change(()=>this.Recipe.ReverbSpace=Spaces[Index].Space));
        this.EverywhereBox=DccPaneParts.Check("どこにいても同じ大きさで鳴らす",this.Recipe.HeardEverywhere,On=>this.Change(()=>{
            this.Recipe.HeardEverywhere=On;
            this.DistancePanel.Visibility=On?Visibility.Collapsed:Visibility.Visible;
        }));
        var Intensity=DccPaneParts.Slider("戦闘の強さ",0,1,this.Recipe.CombatIntensity,Value=>this.Change(()=>this.Recipe.CombatIntensity=(float)Value),out this.IntensitySlider);
        var Wet=DccPaneParts.Slider("響きの強さ",0,1,this.Recipe.ReverbWet,Value=>this.Change(()=>this.Recipe.ReverbWet=(float)Value),out this.WetSlider);
        var Size=DccPaneParts.Slider("響く広さ（m）",4,200,this.Recipe.ReverbSizeMeters,Value=>this.Change(()=>this.Recipe.ReverbSizeMeters=(float)Value),out this.SizeSlider);
        this.DistancePanel=new StackPanel{Spacing=UiScale.Gap,Visibility=Visibility.Collapsed};
        this.DistancePanel.Children.Add(DccPaneParts.Slider("聞こえなくなる距離（m）",5,200,this.Recipe.MaxAudibleDistanceMeters,Value=>this.Change(()=>this.Recipe.MaxAudibleDistanceMeters=(float)Value),out this.FarthestSlider));
        this.DistancePanel.Children.Add(DccPaneParts.Slider("試しに聞く距離（m）",0,200,this.Recipe.ListenerDistanceMeters,Value=>this.Change(()=>this.Recipe.ListenerDistanceMeters=(float)Value),out this.DistanceSlider));
        foreach(var Item in new UIElement[]{
            Ui.Line("layers","場面で変わる曲"),this.AdaptiveBar,DccPaneParts.Note("元にする曲"),this.SongBox,this.AdaptiveBpmBox,
            DccPaneParts.Note("場面（ゲームの始まりも、この場面）"),this.MoodBox,Intensity,this.EverywhereBox,this.DistancePanel,
            DccPaneParts.Note("響く場所"),this.SpaceBox,Wet,Size,
            DccPaneParts.Note("ゲームでは「Music.Mood=MusicMood.Battle;」の 1 行で切り替わります。")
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
            this.SongBox.Items.Add("自動の伴奏");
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
        this.BarText.Text=$"{this.FirstBar+1}～{this.FirstBar+Layout.VisibleSteps/PerBar} / {Bars} 小節";
        this.SummaryText.Text=$"{this.Map.Bpm} BPM / {Bars} 小節（{Bars*PerBar*DccMusicRenderer.SecondsPerSixteenth(this.Map.Bpm):0.0} 秒）/ 音符 {this.Map.Notes.Count}";
    }

    /// <summary>3 つの音の波。今の場面で鳴る物を明るく描く。</summary>
    private void DrawLayers(SKCanvas Canvas,int Width,int Height){
        var Shown=this.CurrentLayers();
        var Count=DccAdaptiveAudioEngine.LayerCount(this.Recipe.State);
        using var Font=StudioPage.MakeUiFont(14f);
        using var Text=new SKPaint{Color=new SKColor(214,208,232),IsAntialias=true};
        (string Name,float[] Pcm,float Gain,SKColor Color)[] Rows=[
            ("基本の音",Shown.Base,1f,new(112,214,162)),
            ("戦闘の音",Shown.Battle,this.Recipe.CombatIntensity,new(255,168,96)),
            ("ピンチの音",Shown.Pinch,1f,new(255,110,130))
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
            Canvas.DrawText(Name+(On?"":"（今の場面では鳴りません）"),8,Row*RowHeight+18,SKTextAlign.Left,Font,Text);
        }
        this.SummaryText.Text=DccAdaptiveAudioEngine.Mix(this.Recipe,Shown).Summary;
    }
}
