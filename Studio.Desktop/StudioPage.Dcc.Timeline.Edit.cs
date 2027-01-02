using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>タイムラインに物を足す操作と、選んだ物を直す欄。</summary>
public sealed partial class StudioPage{
    private static string ClipLabel=>T("動きのファイル","Animation clip","Clip de animación","动画文件","애니메이션 파일");
    private TimelineItem? EditedTimelineItem;
    private bool TimelineEditorStale;
    private string LastKeyTarget="",LastKeyItem="";

    // ---- 足す ----

    private void AddTimelineKey(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Start=this.RequireOpenScene();
        var Scene=this.ShownSceneText()??Start;
        var Player=this.TimelinePlayerIn(Start);
        var Targets=DccTimelineScene.Targets(Scene,Player);
        if(Targets.Count==0){throw new InvalidOperationException(T("シーンに、動かせる物がありません。","The scene has nothing that can be animated.","La escena no tiene nada que animar.","场景中没有可以移动的对象。","씬에 움직일 수 있는 대상이 없습니다."));}
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(240)};
        var Popup=Ui.Flyout(Panel);
        var TargetBox=DccAsk.Field(Panel,T("動かす物","Object","Objeto","对象","대상"),new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        var ItemBox=DccAsk.Field(Panel,T("項目","Property","Propiedad","项目","항목"),new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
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
                Now.Text=T($"{SecondsText(this.TimelineTick)} に、今の値 {string.Join(" / ",(Value??[]).Select(static Number=>Number.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} {Chosen.Unit}を入れます。",$"At {SecondsText(this.TimelineTick)}, sets the current value {string.Join(" / ",(Value??[]).Select(static Number=>Number.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} {Chosen.Unit}.",$"En {SecondsText(this.TimelineTick)} se pone el valor actual {string.Join(" / ",(Value??[]).Select(static Number=>Number.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} {Chosen.Unit}.",$"在 {SecondsText(this.TimelineTick)} 写入当前值 {string.Join(" / ",(Value??[]).Select(static Number=>Number.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} {Chosen.Unit}。",$"{SecondsText(this.TimelineTick)}에 현재 값 {string.Join(" / ",(Value??[]).Select(static Number=>Number.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} {Chosen.Unit}을(를) 넣습니다.");
            }else{
                Now.Text=T($"{SecondsText(this.TimelineTick)} から、今シーンで選んである「{Clip}」を流します。",$"Plays \"{Clip}\", currently selected in the scene, from {SecondsText(this.TimelineTick)}.",$"Reproduce \"{Clip}\", elegida en la escena, desde {SecondsText(this.TimelineTick)}.",$"从 {SecondsText(this.TimelineTick)} 开始播放场景中当前选择的“{Clip}”。",$"{SecondsText(this.TimelineTick)}부터 씬에서 선택한 \"{Clip}\"을(를) 재생합니다.");
                if(string.IsNullOrEmpty(Clip)){Now.Text=T("シーンで、この物の動きを選んでいません。先に AnimationPlayer の Clip を選んでください。","No animation is selected for this object in the scene. Select the AnimationPlayer Clip first.","No hay animación elegida para este objeto en la escena. Elige antes el Clip de AnimationPlayer.","场景中未为此对象选择动画。请先选择 AnimationPlayer 的 Clip。","씬에서 이 대상의 애니메이션을 선택하지 않았습니다. 먼저 AnimationPlayer의 Clip을 선택하세요.");}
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
        Panel.Children.Add(Ui.PrimaryButton("key",T("今の値を登録","Key current value","Registrar valor","记录当前值","현재 값 등록"),()=>{
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
                var Name=Targets[TargetBox.SelectedIndex].Name;
                (this.LastKeyTarget,this.LastKeyItem)=(Name,(string)ItemBox.SelectedItem);
                if(Item() is {} Chosen){
                    var (Track,Key)=DccTimelineRoles.KeyNow(this.Timeline,Scene,Name,Chosen.Id,this.TimelineTick,Player,Start);
                    this.TimelineSelection=new(TimelineItemKind.Key,Track,Key);
                }else{
                    if(string.IsNullOrEmpty(Clip)){throw new InvalidOperationException(T("シーンで、この物の動きを選んでから登録してください。","Select this object's animation in the scene before keying.","Elige la animación de este objeto en la escena antes de registrar.","请先在场景中为此对象选择动画，再记录。","씬에서 이 대상의 애니메이션을 선택한 뒤 등록하세요."));}
                    this.TimelineSelection=new(TimelineItemKind.Notify,DccTimelineEdits.AddNotify(this.TimelineSequence,new(this.TimelineTick,DccTimelineRuntime.ClipPrefix+Name,Clip)));
                }
                this.TimelineEdited(T($"キー登録: {Name} {this.LastKeyItem}",$"Add key: {Name} {this.LastKeyItem}",$"Añadir clave: {Name} {this.LastKeyItem}",$"添加关键帧：{Name} {this.LastKeyItem}",$"키 등록: {Name} {this.LastKeyItem}"));
                this.Status.Text=T($"キーを登録しました · {Name} {this.LastKeyItem} · {SecondsText(this.TimelineTick)}",$"Key added · {Name} {this.LastKeyItem} · {SecondsText(this.TimelineTick)}",$"Clave registrada · {Name} {this.LastKeyItem} · {SecondsText(this.TimelineTick)}",$"已记录关键帧 · {Name} {this.LastKeyItem} · {SecondsText(this.TimelineTick)}",$"키를 등록했습니다 · {Name} {this.LastKeyItem} · {SecondsText(this.TimelineTick)}");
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
        var CameraBox=DccAsk.Field(Panel,T("カメラ","Camera","Cámara","摄像机","카메라"),new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        foreach(var Camera in Cameras){CameraBox.Items.Add(Camera);}
        CameraBox.Items.Add(T("新しいカメラ","New camera","Cámara nueva","新摄像机","새 카메라"));
        var NameBox=DccAsk.Field(Panel,T("新しいカメラの名前","New camera name","Nombre de la cámara nueva","新摄像机名称","새 카메라 이름"),new TextBox{Text=FreeCamera(Cameras)});
        var Fov=DccAsk.Field(Panel,T("画角（度）","Field of view (deg)","Campo de visión (°)","视角（度）","화각(도)"),DccAsk.Number(50,1,170,1,static _=>{}));
        var Seconds=DccAsk.Field(Panel,T("長さ（秒）","Length (s)","Duración (s)","时长（秒）","길이(초)"),DccAsk.Number(1,0.1,3600,0.5,static _=>{}));
        Panel.Children.Add(Ui.Text(T("新しいカメラは、「保存して置く」を押したときに、3D 画面の今の視点に置きます。前からあるカットと重なる所は、このカットになります。","A new camera is placed at the current 3D view when you press \"Save and place\". Where it overlaps existing cuts, this cut wins.","La cámara nueva se coloca en la vista 3D actual al pulsar \"Guardar y colocar\". Donde se solape con cortes existentes, prevalece este.","按“保存并放置”时，新摄像机会放在 3D 画面的当前视点。与已有镜头切换重叠的部分以本镜头为准。","새 카메라는 \"저장 후 배치\"를 누를 때 3D 화면의 현재 시점에 놓입니다. 기존 컷과 겹치는 부분은 이 컷이 됩니다."),Quiet:true));
        CameraBox.SelectionChanged+=(_,_)=>{
            var Known=CameraBox.SelectedIndex<Cameras.Count;
            NameBox.IsEnabled=!Known;
            if(Known&&Scene!=null&&DccTimelineScene.ReadValue(Scene,Cameras[CameraBox.SelectedIndex],"Fov",Player) is [var Degrees]){Fov.Value=Math.Round(Degrees,2);}
        };
        CameraBox.SelectedIndex=Cameras.Count;
        Panel.Children.Add(Ui.PrimaryButton("video",T("この時刻から入れる","Insert from here","Insertar desde aquí","从此时刻插入","이 시각부터 넣기"),()=>{
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
                var Name=NameBox.Text.Trim();
                if(CameraBox.SelectedIndex<Cameras.Count){Name=Cameras[CameraBox.SelectedIndex];}
                var Start=Math.Min(this.TimelineTick,this.TimelineSequence.LengthTicks-1);
                var End=Math.Min(this.TimelineSequence.LengthTicks,Start+Math.Max(1,(long)Math.Round(Read(Seconds)*DccTimelineDocument.TickRate)));
                var Index=DccTimelineEdits.InsertCut(this.Timeline.CameraCuts,new(Start,End,Name,(float)Read(Fov)));
                this.TimelineSelection=new(TimelineItemKind.Cut,Index);
                this.TimelineEdited(T("カット追加: ","Add cut: ","Añadir corte: ","添加镜头切换：","컷 추가: ")+Name);
                this.Status.Text=T($"カットを入れました · {Name} · {SecondsText(Start)} ～ {SecondsText(End)}",$"Cut added · {Name} · {SecondsText(Start)} – {SecondsText(End)}",$"Corte añadido · {Name} · {SecondsText(Start)} – {SecondsText(End)}",$"已插入镜头切换 · {Name} · {SecondsText(Start)} ～ {SecondsText(End)}",$"컷을 넣었습니다 · {Name} · {SecondsText(Start)} ~ {SecondsText(End)}");
                Popup.Hide();
            });
        }));
        Popup.ShowAt(this.TimelineAddCutButton);
    });

    private static string FreeCamera(IReadOnlyCollection<string> Used){
        var Number=1;
        while(Used.Contains(T("カメラ","Camera","Camara","相机","카메라")+Number)){Number++;}
        return T("カメラ","Camera","Camara","相机","카메라")+Number;
    }

    private static double Read(NumberBox Box){
        if(double.IsNaN(Box.Value)){throw new InvalidOperationException(AutomationProperties.GetName(Box)+T("を数で入れてください。",": enter a number.",": introduce un número.","请输入数值。","에 숫자를 입력하세요."));}
        return Box.Value;
    }

    private void AddTimelineNotify(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(260)};
        var Popup=Ui.Flyout(Panel);
        var NameBox=DccAsk.Field(Panel,T("合図の名前（ゲームに届く）","Cue name (sent to the game)","Nombre de la señal (llega al juego)","事件名称（发送给游戏）","신호 이름(게임에 전달)"),new TextBox{Text=T("合図","Cue","Señal","事件","신호")});
        var PayloadBox=DccAsk.Field(Panel,T("合図の中身（空でもよい）","Cue payload (optional)","Contenido de la señal (opcional)","事件内容（可留空）","신호 내용(비워도 됨)"),new TextBox());
        Panel.Children.Add(Ui.PrimaryButton("flag",T("合図を足す","Add cue","Añadir señal","添加事件","신호 추가"),()=>Add(()=>{
            if(NameBox.Text.Trim().StartsWith(DccTimelineSubtitles.Prefix,StringComparison.Ordinal)){throw new InvalidOperationException(T("字幕は、下の欄で足してください。","Add subtitles in the fields below.","Añade los subtítulos en los campos de abajo.","字幕请在下方栏中添加。","자막은 아래 칸에서 추가하세요."));}
            return new(this.TimelineTick,NameBox.Text.Trim(),PayloadBox.Text.Trim());
        })));
        Panel.Children.Add(Ui.Divider());
        var Speaker=DccAsk.Field(Panel,T("字幕の話者（空でもよい）","Speaker (optional)","Hablante (opcional)","说话人（可留空）","화자(비워도 됨)"),new TextBox());
        var Ja=DccAsk.Field(Panel,T("字幕（日本語）","Subtitle (Japanese)","Subtítulo (japonés)","字幕（日语）","자막(일본어)"),new TextBox());
        var En=DccAsk.Field(Panel,T("字幕（英語。空なら日本語を出す）","Subtitle (English; Japanese if empty)","Subtítulo (inglés; si está vacío, japonés)","字幕（英语，留空则显示日语）","자막(영어, 비우면 일본어 표시)"),new TextBox());
        var Seconds=DccAsk.Field(Panel,T("出す長さ（秒）","Display time (s)","Duración en pantalla (s)","显示时长（秒）","표시 시간(초)"),DccAsk.Number(2,0.1,600,0.5,static _=>{}));
        Panel.Children.Add(Ui.PrimaryButton("chat",T("字幕を足す","Add subtitle","Añadir subtítulo","添加字幕","자막 추가"),()=>Add(()=>{
            if(string.IsNullOrWhiteSpace(Ja.Text)){throw new InvalidOperationException(T("字幕の文を入力してください。","Enter the subtitle text.","Escribe el texto del subtítulo.","请输入字幕文字。","자막 문장을 입력하세요."));}
            return DccTimelineSubtitles.Create(this.TimelineTick,Speaker.Text.Trim(),Ja.Text,En.Text,Read(Seconds));
        })));
        Popup.ShowAt(this.TimelineAddNotifyButton);
        void Add(Func<DccMotionNotify> Make)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            var Made=Make();
            this.TimelineSelection=new(TimelineItemKind.Notify,DccTimelineEdits.AddNotify(this.TimelineSequence,Made));
            this.TimelineEdited(T("合図追加: ","Add cue: ","Añadir señal: ","添加事件：","신호 추가: ")+Made.Name);
            this.Status.Text=T($"合図を足しました · {Made.Name} · {SecondsText(Made.Tick)}",$"Cue added · {Made.Name} · {SecondsText(Made.Tick)}",$"Señal añadida · {Made.Name} · {SecondsText(Made.Tick)}",$"已添加事件 · {Made.Name} · {SecondsText(Made.Tick)}",$"신호를 추가했습니다 · {Made.Name} · {SecondsText(Made.Tick)}");
            Popup.Hide();
        });
    });

    private void AddTimelineSound(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Files=GameWavs(this.CurrentGameDirectory());
        if(Files.Count==0){throw new InvalidOperationException(T("Assets に WAV がありません。音楽の道具で保存するか、WAV を取り込んでください。","There are no WAV files in Assets. Save one with the music tool or import a WAV.","No hay WAV en Assets. Guarda uno con la herramienta de música o importa un WAV.","Assets 中没有 WAV。请用音乐工具保存，或导入 WAV。","Assets에 WAV가 없습니다. 음악 도구로 저장하거나 WAV를 가져오세요."));}
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(260)};
        var Popup=Ui.Flyout(Panel);
        var FileBox=DccAsk.Field(Panel,"WAV",new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        foreach(var Entry in Files){FileBox.Items.Add(Entry);}
        FileBox.SelectedIndex=0;
        var KindBox=DccAsk.Field(Panel,T("種類","Type","Tipo","类型","종류"),new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch});
        foreach(var (Label,_) in SoundKinds){KindBox.Items.Add(Label);}
        KindBox.SelectedIndex=0;
        Panel.Children.Add(Ui.Text(T("曲は、声の間だけ小さくなります。","Music is lowered while voices play.","La música baja mientras suenan las voces.","播放语音时音乐会自动降低。","음성이 나오는 동안에는 음악이 작아집니다."),Quiet:true));
        Panel.Children.Add(Ui.PrimaryButton("sound",T("この時刻から鳴らす","Play from here","Sonar desde aquí","从此时刻播放","이 시각부터 재생"),()=>{
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
                var PathName=(string)FileBox.SelectedItem;
                DccTimelineAudio.ReadWav(Path.Combine(this.CurrentGameDirectory(),PathName));
                this.Timeline.Sounds.Add(new(){Name=Path.GetFileNameWithoutExtension(PathName),Kind=SoundKinds[KindBox.SelectedIndex].Kind,StartTick=this.TimelineTick,WavPath=PathName});
                this.TimelineSelection=new(TimelineItemKind.Sound,this.Timeline.Sounds.Count-1);
                this.TimelineEdited(T("音を追加: ","Add sound: ","Añadir sonido: ","添加声音：","소리 추가: ")+PathName);
                this.Status.Text=T($"音を足しました · {PathName} · {SecondsText(this.TimelineTick)}",$"Sound added · {PathName} · {SecondsText(this.TimelineTick)}",$"Sonido añadido · {PathName} · {SecondsText(this.TimelineTick)}",$"已添加声音 · {PathName} · {SecondsText(this.TimelineTick)}",$"소리를 추가했습니다 · {PathName} · {SecondsText(this.TimelineTick)}");
                Popup.Hide();
            });
        }));
        Popup.ShowAt(this.TimelineAddSoundButton);
    });

    private static (string Label,DccAudioTrackKind Kind)[] SoundKinds=>[(T("曲","Music","Música","音乐","음악"),DccAudioTrackKind.Bgm),(T("声","Voice","Voz","语音","음성"),DccAudioTrackKind.Voice),(T("効果音","SFX","Efecto","音效","효과음"),DccAudioTrackKind.Sfx)];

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
        Row.Children.Add(Ui.IconButton("trash",T("選んだ物を削除","Delete selection","Borrar selección","删除所选","선택 삭제"),()=>this.DeleteTimelineItem(Item)));
        Row.Children.Add(Ui.IconButton("close",T("選択を解除","Deselect","Quitar selección","取消选择","선택 해제"),()=>this.SelectInTimeline(null)));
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
    private void AddTickField(Panel Row,TimelineItem Item)=>DccAsk.Field(Row,T("時刻（秒）","Time (s)","Tiempo (s)","时刻（秒）","시각(초)"),DccAsk.Number(Math.Round(this.TickOf(Item)/(double)DccTimelineDocument.TickRate,3),0,36000,0.1,Seconds=>{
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
            var Label=T("値","Value","Valor","值","값");
            if(Keys.Count>1){Label=T("値 ","Value ","Valor ","值 ","값 ")+Track.TargetPath[(Track.TargetPath.LastIndexOf('.')+1)..];}
            DccAsk.Field(Row,Label,DccAsk.Number(Track.Keys[Key].Value,double.MinValue,double.MaxValue,0.1,Value=>this.EditTimelineItem(Item,T("キーの値を変更","Change key value","Cambiar valor de clave","更改关键帧值","키 값 변경"),()=>
                Track.Keys[Key]=Track.Keys[Key] with{Value=Math.Round(Value,4)})));
        }
        this.AddTickField(Row,Item);
        Row.Children.Add(Ui.Button("move",T("再生位置へ","To playhead","Al cursor","移到播放位置","재생 위치로"),()=>this.MoveKeys(Item,this.TimelineTick)));
    }

    private void BuildCutEditor(StackPanel Row,TimelineItem Item){
        DccCameraCut Cut()=>this.Timeline.CameraCuts[Item.Index];
        // 長さや時刻を変えると、重なったほかのカットが縮む。並びが変わるので、欄を作り直す。
        void Change(DccCameraCut Next)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            if(Next.EndTick<=Next.StartTick){
                this.TimelineEditorStale=true;
                this.DispatcherQueue.TryEnqueue(this.ShowTimelineSelection);
                throw new InvalidOperationException(T("カットの終わりは、始まりより後にしてください。","A cut must end after it starts.","El corte debe terminar después de empezar.","镜头切换的结束必须晚于开始。","컷의 끝은 시작보다 뒤여야 합니다."));
            }
            this.Timeline.CameraCuts.RemoveAt(Item.Index);
            this.TimelineSelection=new(TimelineItemKind.Cut,DccTimelineEdits.InsertCut(this.Timeline.CameraCuts,Next));
            this.TimelineEdited(T("カットを変更: ","Change cut: ","Cambiar corte: ","更改镜头切换：","컷 변경: ")+Next.CameraName);
        });
        Row.Children.Add(Ui.Line("video",T("カット","Cut","Corte","镜头切换","컷")));
        var Mine=Cut();
        DccAsk.Field(Row,T("カメラ","Camera","Cámara","摄像机","카메라"),DccAsk.Typed(Mine.CameraName,110,Name=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
            if(Name.Length==0){throw new InvalidOperationException(T("カメラの名前を入力してください。","Enter a camera name.","Escribe el nombre de la cámara.","请输入摄像机名称。","카메라 이름을 입력하세요."));}
            // 別の物を選んだ後に届くことがある。直していたカットが残っているときだけ変える。
            if(!this.IsInTimeline(Item)||Cut().StartTick!=Mine.StartTick){return;}
            this.EditTimelineItem(Item,T("カットのカメラを変更: ","Change cut camera: ","Cambiar cámara del corte: ","更改镜头相机：","컷 카메라 변경: ")+Name,()=>this.Timeline.CameraCuts[Item.Index]=Cut() with{CameraName=Name});
        })));
        DccAsk.Field(Row,T("画角（度）","Field of view (deg)","Campo de visión (°)","视角（度）","화각(도)"),DccAsk.Number(Cut().FovDegrees,1,170,1,Value=>this.EditTimelineItem(Item,T("カットの画角を変更","Change cut field of view","Cambiar campo de visión del corte","更改镜头视角","컷 화각 변경"),()=>this.Timeline.CameraCuts[Item.Index]=Cut() with{FovDegrees=(float)Value})));
        DccAsk.Field(Row,T("始まり（秒）","Start (s)","Inicio (s)","开始（秒）","시작(초)"),DccAsk.Number(Math.Round(Cut().StartTick/60.0,3),0,36000,0.1,Value=>Change(Cut() with{StartTick=(long)Math.Round(Value*60)})));
        DccAsk.Field(Row,T("終わり（秒）","End (s)","Fin (s)","结束（秒）","끝(초)"),DccAsk.Number(Math.Round(Cut().EndTick/60.0,3),0,36000,0.1,Value=>Change(Cut() with{EndTick=(long)Math.Round(Value*60)})));
    }

    private void BuildNotifyEditor(StackPanel Row,TimelineItem Item){
        DccMotionNotify Notify()=>this.TimelineSequence.Notifies[Item.Index];
        var Tick=Notify().Tick;
        void Text(string Label,string Value,double Width,Func<string,DccMotionNotify> Make)=>DccAsk.Field(Row,Label,DccAsk.Typed(Value,Width,Typed=>{
            // 別の物を選んだ後に届くことがある。直していた合図が残っているときだけ変える。
            if(!this.IsInTimeline(Item)||Notify().Tick!=Tick){return;}
            this.EditTimelineItem(Item,T("合図を変更: ","Change cue: ","Cambiar señal: ","更改事件：","신호 변경: ")+Notify().Name,()=>{
                var Next=Make(Typed);
                if(Next.Name.Length==0){throw new InvalidOperationException(T("合図の名前を入力してください。","Enter a cue name.","Escribe el nombre de la señal.","请输入事件名称。","신호 이름을 입력하세요."));}
                this.TimelineSequence.Notifies[Item.Index]=Next;
            });
        }));
        if(Notify().Name.StartsWith(DccTimelineSubtitles.Prefix,StringComparison.Ordinal)){
            string[] Parts()=>[..Notify().Payload.Split('|',StringSplitOptions.TrimEntries),"","",""];
            double Long()=>double.TryParse(Parts()[2],System.Globalization.CultureInfo.InvariantCulture,out var Seconds)?Seconds:2;
            string Speaker()=>Notify().Name[DccTimelineSubtitles.Prefix.Length..];
            Row.Children.Add(Ui.Line("chat",T("字幕","Subtitle","Subtítulo","字幕","자막")));
            Text(T("話者","Speaker","Hablante","说话人","화자"),Speaker(),80,Value=>Notify() with{Name=DccTimelineSubtitles.Prefix+Value});
            Text(T("日本語","Japanese","Japonés","日语","일본어"),Parts()[0],200,Value=>DccTimelineSubtitles.Create(Notify().Tick,Speaker(),Value,Parts()[1],Long()));
            Text(T("英語","English","Inglés","英语","영어"),Parts()[1],160,Value=>DccTimelineSubtitles.Create(Notify().Tick,Speaker(),Parts()[0],Value,Long()));
            DccAsk.Field(Row,T("長さ（秒）","Length (s)","Duración (s)","时长（秒）","길이(초)"),DccAsk.Number(Long(),0.1,600,0.1,Value=>this.EditTimelineItem(Item,T("字幕の長さを変更","Change subtitle length","Cambiar duración del subtítulo","更改字幕时长","자막 길이 변경"),()=>
                this.TimelineSequence.Notifies[Item.Index]=DccTimelineSubtitles.Create(Notify().Tick,Speaker(),Parts()[0],Parts()[1],Value))));
        }else{
            Row.Children.Add(Ui.Line("flag",T("合図","Cue","Señal","事件","신호")));
            Text(T("名前","Name","Nombre","名称","이름"),Notify().Name,120,Value=>Notify() with{Name=Value});
            Text(T("中身","Payload","Contenido","内容","내용"),Notify().Payload,160,Value=>Notify() with{Payload=Value});
        }
        this.AddTickField(Row,Item);
    }

    private void BuildSoundEditor(StackPanel Row,TimelineItem Item){
        var Sound=this.Timeline.Sounds[Item.Index];
        Row.Children.Add(Ui.Line("sound",Sound.Name));
        if(Sound.WavPath.Length>0){ToolTipService.SetToolTip(Row.Children[0],Sound.WavPath);}
        DccAsk.Field(Row,T("大きさ（倍）","Volume (×)","Volumen (×)","音量（倍）","크기(배)"),DccAsk.Number(Sound.Gain,0,4,0.1,Value=>this.EditTimelineItem(Item,T("音の大きさを変更","Change volume","Cambiar volumen","更改音量","소리 크기 변경"),()=>Sound.Gain=(float)Value)));
        DccAsk.Field(Row,T("左右（-1～1）","Pan (-1 to 1)","Panorama (-1 a 1)","声像（-1～1）","좌우(-1~1)"),DccAsk.Number(Sound.Pan,-1,1,0.1,Value=>this.EditTimelineItem(Item,T("音の左右を変更","Change pan","Cambiar panorama","更改声像","소리 좌우 변경"),()=>Sound.Pan=(float)Value)));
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
        this.TimelineEdited(T("選んだ物を削除","Delete selection","Eliminar selección","删除所选项","선택 항목 삭제"));
        this.Status.Text=T("選んだ物を消しました。元に戻すには、履歴を使ってください。","Selection deleted. Use the history to undo.","Selección borrada. Usa el historial para deshacer.","已删除所选内容。要撤销请使用历史。","선택한 항목을 지웠습니다. 되돌리려면 기록을 사용하세요.");
    }
}
