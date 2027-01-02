using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>タイムラインに物を足す操作と、選んだ物を直す欄。</summary>
public sealed partial class StudioPage{
    private const string ClipLabel="動きのファイル";
    private TimelineItem? EditedTimelineItem;
    private bool TimelineEditorStale;
    private string LastKeyTarget="",LastKeyItem="";

    // ---- 足す ----

    private void AddTimelineKey(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Start=this.RequireOpenScene();
        var Scene=this.ShownSceneText()??Start;
        var Player=this.TimelinePlayerIn(Start);
        var Targets=DccTimelineScene.Targets(Scene,Player);
        if(Targets.Count==0){throw new InvalidOperationException("シーンに、動かせる物がありません。");}
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(240)};
        var Popup=Ui.Flyout(Panel);
        var TargetBox=DccAsk.Field(Panel,"動かす物",new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        var ItemBox=DccAsk.Field(Panel,"項目",new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        var Now=Ui.Text("",Quiet:true);
        Panel.Children.Add(Now);
        foreach(var Target in Targets){TargetBox.Items.Add(Target.Name);}
        string? Clip=null;
        double[]? Value=null;
        DccTimelineItem? Item()=>Targets[TargetBox.SelectedIndex].Items.ElementAtOrDefault(ItemBox.SelectedIndex);
        void ShowValue(){
            if(TargetBox.SelectedIndex<0||ItemBox.SelectedIndex<0){return;}
            Value=null;
            if(Item() is {} Chosen){
                Value=DccTimelineScene.ReadValue(Scene,Targets[TargetBox.SelectedIndex].Name,Chosen.Id,Player);
                Now.Text=$"{SecondsText(this.TimelineTick)} に、今の値 {string.Join(" / ",(Value??[]).Select(static Number=>Number.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} {Chosen.Unit}を入れます。";
            }else{
                Now.Text=$"{SecondsText(this.TimelineTick)} から、今シーンで選んである「{Clip}」を流します。";
                if(string.IsNullOrEmpty(Clip)){Now.Text="シーンで、この物の動きを選んでいません。先に AnimationPlayer の Clip を選んでください。";}
            }
        }
        void ShowItems(){
            ItemBox.Items.Clear();
            var Target=Targets[TargetBox.SelectedIndex];
            foreach(var Entry in Target.Items){ItemBox.Items.Add(Entry.Label);}
            Clip=DccTimelineScene.ReadClip(Scene,Target.Name,Player);
            if(Clip!=null){ItemBox.Items.Add(ClipLabel);}
            ItemBox.SelectedIndex=Math.Max(0,ItemBox.Items.IndexOf(this.LastKeyItem));
        }
        TargetBox.SelectionChanged+=(_,_)=>ShowItems();
        ItemBox.SelectionChanged+=(_,_)=>ShowValue();
        Panel.Children.Add(Ui.PrimaryButton("key","今の値を登録",()=>{
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
                var Name=Targets[TargetBox.SelectedIndex].Name;
                (this.LastKeyTarget,this.LastKeyItem)=(Name,(string)ItemBox.SelectedItem);
                if(Item() is {} Chosen){
                    var (Track,Key)=DccTimelineRoles.KeyNow(this.Timeline,Scene,Name,Chosen.Id,this.TimelineTick,Player,Start);
                    this.TimelineSelection=new(TimelineItemKind.Key,Track,Key);
                }else{
                    if(string.IsNullOrEmpty(Clip)){throw new InvalidOperationException("シーンで、この物の動きを選んでから登録してください。");}
                    this.TimelineSelection=new(TimelineItemKind.Notify,DccTimelineEdits.AddNotify(this.TimelineSequence,new(this.TimelineTick,DccTimelineRuntime.ClipPrefix+Name,Clip)));
                }
                this.TimelineEdited($"キー登録: {Name} {this.LastKeyItem}");
                this.Status.Text=$"キーを登録しました · {Name} {this.LastKeyItem} · {SecondsText(this.TimelineTick)}";
                Popup.Hide();
            });
        }));
        var Selected="";
        if(this.ActiveNodeId!=null){Selected=this.EntityTitle.Text;}
        var First=Targets.ToList().FindIndex(Target=>Target.Name==Selected);
        if(First<0){First=Targets.ToList().FindIndex(Target=>Target.Name==this.LastKeyTarget);}
        TargetBox.SelectedIndex=Math.Max(0,First);
        Popup.ShowAt(this.TimelineAddKeyButton);
    });

    private void AddTimelineCameraCut(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.ReadOpenScene();
        var Player=this.TimelinePlayerIn(Scene);
        List<string> Cameras=[];
        if(Scene!=null){Cameras=[..DccTimelineScene.Targets(Scene,Player).Where(static Target=>Target.IsCamera).Select(static Target=>Target.Name)];}
        Cameras=[..Cameras.Concat(this.Timeline.CameraCuts.Select(static Cut=>Cut.CameraName)).Distinct(StringComparer.Ordinal)];
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(240)};
        var Popup=Ui.Flyout(Panel);
        var CameraBox=DccAsk.Field(Panel,"カメラ",new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        foreach(var Camera in Cameras){CameraBox.Items.Add(Camera);}
        CameraBox.Items.Add("新しいカメラ");
        var NameBox=DccAsk.Field(Panel,"新しいカメラの名前",new TextBox{Text=FreeCamera(Cameras)});
        var Fov=DccAsk.Field(Panel,"画角（度）",DccAsk.Number(50,1,170,1,static _=>{}));
        var Seconds=DccAsk.Field(Panel,"長さ（秒）",DccAsk.Number(1,0.1,3600,0.5,static _=>{}));
        Panel.Children.Add(Ui.Text("新しいカメラは、「保存して置く」を押したときに、3D 画面の今の視点に置きます。前からあるカットと重なる所は、このカットになります。",Quiet:true));
        CameraBox.SelectionChanged+=(_,_)=>{
            var Known=CameraBox.SelectedIndex<Cameras.Count;
            NameBox.IsEnabled=!Known;
            if(Known&&Scene!=null&&DccTimelineScene.ReadValue(Scene,Cameras[CameraBox.SelectedIndex],"Fov",Player) is [var Degrees]){Fov.Value=Math.Round(Degrees,2);}
        };
        CameraBox.SelectedIndex=Cameras.Count;
        Panel.Children.Add(Ui.PrimaryButton("video","この時刻から入れる",()=>{
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
                var Name=NameBox.Text.Trim();
                if(CameraBox.SelectedIndex<Cameras.Count){Name=Cameras[CameraBox.SelectedIndex];}
                var Start=Math.Min(this.TimelineTick,this.TimelineSequence.LengthTicks-1);
                var End=Math.Min(this.TimelineSequence.LengthTicks,Start+Math.Max(1,(long)Math.Round(Read(Seconds)*DccTimelineDocument.TickRate)));
                var Index=DccTimelineEdits.InsertCut(this.Timeline.CameraCuts,new(Start,End,Name,(float)Read(Fov)));
                this.TimelineSelection=new(TimelineItemKind.Cut,Index);
                this.TimelineEdited("カット追加: "+Name);
                this.Status.Text=$"カットを入れました · {Name} · {SecondsText(Start)} ～ {SecondsText(End)}";
                Popup.Hide();
            });
        }));
        Popup.ShowAt(this.TimelineAddCutButton);
    });

    private static string FreeCamera(IReadOnlyCollection<string> Used){
        var Number=1;
        while(Used.Contains("カメラ"+Number)){Number++;}
        return "カメラ"+Number;
    }

    private static double Read(NumberBox Box){
        if(double.IsNaN(Box.Value)){throw new InvalidOperationException(AutomationProperties.GetName(Box)+"を数で入れてください。");}
        return Box.Value;
    }

    private void AddTimelineNotify(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(260)};
        var Popup=Ui.Flyout(Panel);
        var NameBox=DccAsk.Field(Panel,"合図の名前（ゲームに届く）",new TextBox{Text="合図"});
        var PayloadBox=DccAsk.Field(Panel,"合図の中身（空でもよい）",new TextBox());
        Panel.Children.Add(Ui.PrimaryButton("flag","合図を足す",()=>Add(()=>{
            if(NameBox.Text.Trim().StartsWith(DccTimelineSubtitles.Prefix,StringComparison.Ordinal)){throw new InvalidOperationException("字幕は、下の欄で足してください。");}
            return new(this.TimelineTick,NameBox.Text.Trim(),PayloadBox.Text.Trim());
        })));
        Panel.Children.Add(Ui.Divider());
        var Speaker=DccAsk.Field(Panel,"字幕の話者（空でもよい）",new TextBox());
        var Ja=DccAsk.Field(Panel,"字幕（日本語）",new TextBox());
        var En=DccAsk.Field(Panel,"字幕（英語。空なら日本語を出す）",new TextBox());
        var Seconds=DccAsk.Field(Panel,"出す長さ（秒）",DccAsk.Number(2,0.1,600,0.5,static _=>{}));
        Panel.Children.Add(Ui.PrimaryButton("chat","字幕を足す",()=>Add(()=>{
            if(string.IsNullOrWhiteSpace(Ja.Text)){throw new InvalidOperationException("字幕の文を入力してください。");}
            return DccTimelineSubtitles.Create(this.TimelineTick,Speaker.Text.Trim(),Ja.Text,En.Text,Read(Seconds));
        })));
        Popup.ShowAt(this.TimelineAddNotifyButton);
        void Add(Func<DccMotionNotify> Make)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            var Made=Make();
            this.TimelineSelection=new(TimelineItemKind.Notify,DccTimelineEdits.AddNotify(this.TimelineSequence,Made));
            this.TimelineEdited("合図追加: "+Made.Name);
            this.Status.Text=$"合図を足しました · {Made.Name} · {SecondsText(Made.Tick)}";
            Popup.Hide();
        });
    });

    private void AddTimelineSound(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Files=GameWavs(this.CurrentGameDirectory());
        if(Files.Count==0){throw new InvalidOperationException("Assets に WAV がありません。音楽の道具で保存するか、WAV を取り込んでください。");}
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(260)};
        var Popup=Ui.Flyout(Panel);
        var FileBox=DccAsk.Field(Panel,"WAV",new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        foreach(var Entry in Files){FileBox.Items.Add(Entry);}
        FileBox.SelectedIndex=0;
        var KindBox=DccAsk.Field(Panel,"種類",new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        foreach(var (Label,_) in SoundKinds){KindBox.Items.Add(Label);}
        KindBox.SelectedIndex=0;
        Panel.Children.Add(Ui.Text("曲は、声の間だけ小さくなります。",Quiet:true));
        Panel.Children.Add(Ui.PrimaryButton("sound","この時刻から鳴らす",()=>{
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
                var PathName=(string)FileBox.SelectedItem;
                DccTimelineAudio.ReadWav(Path.Combine(this.CurrentGameDirectory(),PathName));
                this.Timeline.Sounds.Add(new(){Name=Path.GetFileNameWithoutExtension(PathName),Kind=SoundKinds[KindBox.SelectedIndex].Kind,StartTick=this.TimelineTick,WavPath=PathName});
                this.TimelineSelection=new(TimelineItemKind.Sound,this.Timeline.Sounds.Count-1);
                this.TimelineEdited("音を追加: "+PathName);
                this.Status.Text=$"音を足しました · {PathName} · {SecondsText(this.TimelineTick)}";
                Popup.Hide();
            });
        }));
        Popup.ShowAt(this.TimelineAddSoundButton);
    });

    private static readonly (string Label,DccAudioTrackKind Kind)[] SoundKinds=[("曲",DccAudioTrackKind.Bgm),("声",DccAudioTrackKind.Voice),("効果音",DccAudioTrackKind.Sfx)];

    /// <summary>ゲームの素材の WAV。演出の保存で作った混ぜた音は、もう一度混ぜないように外す。</summary>
    internal static List<string> GameWavs(string GameDirectory){
        var Assets=Path.Combine(GameDirectory,"Assets");
        if(!Directory.Exists(Assets)){return [];}
        return [..Directory.EnumerateFiles(Assets,"*.wav",SearchOption.AllDirectories)
            .Where(static Entry=>!File.Exists(Path.ChangeExtension(Entry,null)+DccTimelineDocument.Suffix))
            .Select(Entry=>Path.GetRelativePath(GameDirectory,Entry).Replace('\\','/')).Order(StringComparer.OrdinalIgnoreCase)];
    }

    // ---- 選んだ物を直す ----

    private void SelectInTimeline(TimelineItem? Item){
        this.TimelineSelection=Item;
        this.ShowTimelineSelection();
        if(Item!=null){this.SetTimelineTick(this.TickOf(Item));}
        else{this.RedrawVisualTimeline();}
    }

    private bool IsInTimeline(TimelineItem Item){
        switch(Item.Kind){
            case TimelineItemKind.Key:return Item.Index<this.TimelineSequence.ScalarTracks.Count&&Item.Key<this.TimelineSequence.ScalarTracks[Item.Index].Keys.Count;
            case TimelineItemKind.Cut:return Item.Index<this.Timeline.CameraCuts.Count;
            case TimelineItemKind.Notify:return Item.Index<this.TimelineSequence.Notifies.Count;
            default:return Item.Index<this.Timeline.Sounds.Count;
        }
    }

    /// <summary>選んだ物の欄を出す。欄に入力している間は、作り直さない。</summary>
    private void ShowTimelineSelection(){
        if(this.TimelineSelection is {} Gone&&!this.IsInTimeline(Gone)){this.TimelineSelection=null;}
        if(this.TimelineSelection==this.EditedTimelineItem&&!this.TimelineEditorStale){return;}
        (this.EditedTimelineItem,this.TimelineEditorStale)=(this.TimelineSelection,false);
        if(this.TimelineSelection is not {} Item){
            this.TimelineSelectionHost.Content=null;
            this.TimelineSelectionHost.Visibility=Visibility.Collapsed;
            return;
        }
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        switch(Item.Kind){
            case TimelineItemKind.Key:this.BuildKeyEditor(Row,Item);break;
            case TimelineItemKind.Cut:this.BuildCutEditor(Row,Item);break;
            case TimelineItemKind.Notify:this.BuildNotifyEditor(Row,Item);break;
            default:this.BuildSoundEditor(Row,Item);break;
        }
        Row.Children.Add(Ui.IconButton("trash","選んだ物を削除",()=>this.DeleteTimelineItem(Item)));
        Row.Children.Add(Ui.IconButton("close","選択を解除",()=>this.SelectInTimeline(null)));
        this.TimelineSelectionHost.Content=Row;
        this.TimelineSelectionHost.Visibility=Visibility.Visible;
    }

    /// <summary>欄での変更。入力の途中で欄が消えないように、欄は作り直さない。</summary>
    private void EditTimelineItem(TimelineItem Item,string What,Action Work){
        if(!DccRecipeBar.Attempt(Text=>this.Status.Text=Text,Work)){
            this.TimelineEditorStale=true;
            this.DispatcherQueue.TryEnqueue(this.ShowTimelineSelection);
            return;
        }
        this.RecordDccHistory("Timeline",What);
        this.EditedTimelineItem=Item;
        this.RefreshTimelineView();
        this.ShowTimelineInScene();
    }

    /// <summary>時刻の欄。時刻を変えると順番が変わるので、そのときだけ欄を作り直す。</summary>
    private void AddTickField(Panel Row,TimelineItem Item)=>DccAsk.Field(Row,"時刻（秒）",DccAsk.Number(Math.Round(this.TickOf(Item)/(double)DccTimelineDocument.TickRate,3),0,36000,0.1,Seconds=>{
        var Tick=(long)Math.Round(Seconds*DccTimelineDocument.TickRate);
        if(Item.Kind==TimelineItemKind.Key){
            this.MoveKeys(Item,Tick);
            return;
        }
        this.PutTick(Item,Tick);
        this.SettleTick(Item);
    }));

    private void BuildKeyEditor(StackPanel Row,TimelineItem Item){
        var Keys=DccTimelineRoles.Together(this.Timeline,Item.Index,Item.Key);
        var Place=this.TimelineRows.FirstOrDefault(Each=>Each.Tracks.Contains(Item.Index));
        var Title=this.TimelineSequence.ScalarTracks[Item.Index].TargetPath;
        if(Place is {Role.Length:>0}){Title=Place.Role+" "+Place.Label;}
        Row.Children.Add(Ui.Line("key",Title));
        foreach(var (Index,Key) in Keys){
            var Track=this.TimelineSequence.ScalarTracks[Index];
            var Label="値";
            if(Keys.Count>1){Label="値 "+Track.TargetPath[(Track.TargetPath.LastIndexOf('.')+1)..];}
            DccAsk.Field(Row,Label,DccAsk.Number(Track.Keys[Key].Value,double.MinValue,double.MaxValue,0.1,Value=>this.EditTimelineItem(Item,"キーの値を変更",()=>
                Track.Keys[Key]=Track.Keys[Key] with{Value=Math.Round(Value,4)})));
        }
        this.AddTickField(Row,Item);
        Row.Children.Add(Ui.Button("move","再生位置へ",()=>this.MoveKeys(Item,this.TimelineTick)));
    }

    private void BuildCutEditor(StackPanel Row,TimelineItem Item){
        DccCameraCut Cut()=>this.Timeline.CameraCuts[Item.Index];
        // 長さや時刻を変えると、重なったほかのカットが縮む。並びが変わるので、欄を作り直す。
        void Change(DccCameraCut Next)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            if(Next.EndTick<=Next.StartTick){
                this.TimelineEditorStale=true;
                this.DispatcherQueue.TryEnqueue(this.ShowTimelineSelection);
                throw new InvalidOperationException("カットの終わりは、始まりより後にしてください。");
            }
            this.Timeline.CameraCuts.RemoveAt(Item.Index);
            this.TimelineSelection=new(TimelineItemKind.Cut,DccTimelineEdits.InsertCut(this.Timeline.CameraCuts,Next));
            this.TimelineEdited("カットを変更: "+Next.CameraName);
        });
        Row.Children.Add(Ui.Line("video","カット"));
        var Mine=Cut();
        DccAsk.Field(Row,"カメラ",DccAsk.Typed(Mine.CameraName,110,Name=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            if(Name.Length==0){throw new InvalidOperationException("カメラの名前を入力してください。");}
            // 別の物を選んだ後に届くことがある。直していたカットが残っているときだけ変える。
            if(!this.IsInTimeline(Item)||Cut().StartTick!=Mine.StartTick){return;}
            this.EditTimelineItem(Item,"カットのカメラを変更: "+Name,()=>this.Timeline.CameraCuts[Item.Index]=Cut() with{CameraName=Name});
        })));
        DccAsk.Field(Row,"画角（度）",DccAsk.Number(Cut().FovDegrees,1,170,1,Value=>this.EditTimelineItem(Item,"カットの画角を変更",()=>this.Timeline.CameraCuts[Item.Index]=Cut() with{FovDegrees=(float)Value})));
        DccAsk.Field(Row,"始まり（秒）",DccAsk.Number(Math.Round(Cut().StartTick/60.0,3),0,36000,0.1,Value=>Change(Cut() with{StartTick=(long)Math.Round(Value*60)})));
        DccAsk.Field(Row,"終わり（秒）",DccAsk.Number(Math.Round(Cut().EndTick/60.0,3),0,36000,0.1,Value=>Change(Cut() with{EndTick=(long)Math.Round(Value*60)})));
    }

    private void BuildNotifyEditor(StackPanel Row,TimelineItem Item){
        DccMotionNotify Notify()=>this.TimelineSequence.Notifies[Item.Index];
        var Tick=Notify().Tick;
        void Text(string Label,string Value,double Width,Func<string,DccMotionNotify> Make)=>DccAsk.Field(Row,Label,DccAsk.Typed(Value,Width,Typed=>{
            // 別の物を選んだ後に届くことがある。直していた合図が残っているときだけ変える。
            if(!this.IsInTimeline(Item)||Notify().Tick!=Tick){return;}
            this.EditTimelineItem(Item,"合図を変更: "+Notify().Name,()=>{
                var Next=Make(Typed);
                if(Next.Name.Length==0){throw new InvalidOperationException("合図の名前を入力してください。");}
                this.TimelineSequence.Notifies[Item.Index]=Next;
            });
        }));
        if(Notify().Name.StartsWith(DccTimelineSubtitles.Prefix,StringComparison.Ordinal)){
            string[] Parts()=>[..Notify().Payload.Split('|',StringSplitOptions.TrimEntries),"","",""];
            double Long()=>double.TryParse(Parts()[2],System.Globalization.CultureInfo.InvariantCulture,out var Seconds)?Seconds:2;
            string Speaker()=>Notify().Name[DccTimelineSubtitles.Prefix.Length..];
            Row.Children.Add(Ui.Line("chat","字幕"));
            Text("話者",Speaker(),80,Value=>Notify() with{Name=DccTimelineSubtitles.Prefix+Value});
            Text("日本語",Parts()[0],200,Value=>DccTimelineSubtitles.Create(Notify().Tick,Speaker(),Value,Parts()[1],Long()));
            Text("英語",Parts()[1],160,Value=>DccTimelineSubtitles.Create(Notify().Tick,Speaker(),Parts()[0],Value,Long()));
            DccAsk.Field(Row,"長さ（秒）",DccAsk.Number(Long(),0.1,600,0.1,Value=>this.EditTimelineItem(Item,"字幕の長さを変更",()=>
                this.TimelineSequence.Notifies[Item.Index]=DccTimelineSubtitles.Create(Notify().Tick,Speaker(),Parts()[0],Parts()[1],Value))));
        }else{
            Row.Children.Add(Ui.Line("flag","合図"));
            Text("名前",Notify().Name,120,Value=>Notify() with{Name=Value});
            Text("中身",Notify().Payload,160,Value=>Notify() with{Payload=Value});
        }
        this.AddTickField(Row,Item);
    }

    private void BuildSoundEditor(StackPanel Row,TimelineItem Item){
        var Sound=this.Timeline.Sounds[Item.Index];
        Row.Children.Add(Ui.Line("sound",Sound.Name));
        if(Sound.WavPath.Length>0){ToolTipService.SetToolTip(Row.Children[0],Sound.WavPath);}
        DccAsk.Field(Row,"大きさ（倍）",DccAsk.Number(Sound.Gain,0,4,0.1,Value=>this.EditTimelineItem(Item,"音の大きさを変更",()=>Sound.Gain=(float)Value)));
        DccAsk.Field(Row,"左右（-1～1）",DccAsk.Number(Sound.Pan,-1,1,0.1,Value=>this.EditTimelineItem(Item,"音の左右を変更",()=>Sound.Pan=(float)Value)));
        this.AddTickField(Row,Item);
    }

    private void DeleteTimelineItem(TimelineItem Item){
        if(!this.IsInTimeline(Item)){return;}
        switch(Item.Kind){
            case TimelineItemKind.Key:
                DccTimelineRoles.RemoveKeys(this.Timeline,DccTimelineRoles.Together(this.Timeline,Item.Index,Item.Key));
                break;
            case TimelineItemKind.Cut:this.Timeline.CameraCuts.RemoveAt(Item.Index);break;
            case TimelineItemKind.Notify:this.TimelineSequence.Notifies.RemoveAt(Item.Index);break;
            default:this.Timeline.Sounds.RemoveAt(Item.Index);break;
        }
        this.TimelineSelection=null;
        this.TimelineEdited("選んだ物を削除");
        this.Status.Text="選んだ物を消しました。元に戻すには、履歴を使ってください。";
    }
}
