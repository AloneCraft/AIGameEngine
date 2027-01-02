using System.Text;
using System.Text.Json;
using AIGameEngine.Ui;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 見た目ファイルを、絵を見ながら直す。ファイルの読み書きの決まりは <see cref="UiLookEditor"/> が持つので、ここは見せ方と入力だけ。
/// 保存していない中身は、一時ファイルに書いて絵を撮る。
/// </summary>
internal sealed partial class UiLookPane:UserControl{
    private static string Named=>T("名前の値","Named values","Valores con nombre","命名值","이름 붙인 값");
    private static readonly string[] Addable=["fill","color","points","tilt","scale","x","y","width","height","size","opacity","padding","gap","motion"];

    private readonly ComboBox Screens=new(){MinWidth=160,Header=T("画面","Screen","Pantalla","画面","화면")},Looks=new(){MinWidth=160,Header=T("見た目","Look","Apariencia","外观","모양")},Targets=new(){MinWidth=200,Header=T("直す所","Edit target","Qué editar","修改位置","고칠 곳")},Adding=new(){MinWidth=110};
    private readonly StackPanel Rows=new(){Spacing=UiScale.Gap};
    private readonly Image Picture=new(){Stretch=Stretch.Uniform};
    private readonly Canvas Overlay=new(){Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)};
    private readonly Border Selection=new(){BorderThickness=new Thickness(2),Visibility=Visibility.Collapsed,IsHitTestVisible=false};
    private readonly TextBlock Message=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(1)};
    private readonly TextBox AddValue=new(){MinWidth=120,PlaceholderText=T("値","Value","Valor","值","값")};
    private readonly Button UndoButton,RedoButton,SaveButton;
    /// <summary>開いた見た目ファイル。別のファイルへ移っても、保存していない分を残す。</summary>
    private readonly Dictionary<string,UiLookEditor> Editors=new(StringComparer.OrdinalIgnoreCase);
    private readonly string WorkFolder=Path.Combine(Path.GetTempPath(),"aige-ui-preview-"+Environment.ProcessId);
    private IReadOnlyList<UiPreviewPart> Parts=[];
    private string? EngineRoot,GameRoot,Chosen;
    private string CanvasSize="";
    private bool Filling,Shooting,Again;

    /// <summary>撮り終わった。試験が待つ。</summary>
    internal event Action<UiPreviewShot>? Shot;
    /// <summary>絵を撮っている間は false。</summary>
    internal bool IsIdle=>!this.Shooting;
    internal bool HasUnsaved=>this.Editors.Values.Any(static Item=>Item.Document.IsChanged);
    internal string UnsavedNames=>string.Join(T("、",", ",", ","、",", "),this.Editors.Where(static Item=>Item.Value.Document.IsChanged).Select(Item=>Path.GetRelativePath(this.GameRoot??"",Item.Key).Replace('\\','/')));
    /// <summary>保存していない見た目を全部保存する。できなければ理由を返す。</summary>
    internal string? SaveAll(){
        foreach(var (File_,Item) in this.Editors){
            if(!Item.Document.IsChanged){continue;}
            try{
                if(!Item.Document.Save()){return File_+T(" は外で変わっています。上書きしていません。"," was changed outside Studio. Not overwritten."," cambió fuera de Studio. No se sobrescribió."," 已在外部更改，未覆盖。","이(가) 외부에서 바뀌었습니다. 덮어쓰지 않았습니다.");}
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
                return Error.Message;
            }
        }
        this.ShowState();
        return null;
    }
    /// <summary>保存していない見た目を捨てて、ファイルを読み直す。</summary>
    internal void DiscardUnsaved(){
        this.Editors.Clear();
        this.LoadLook();
        this.ShowValues(Named);
    }
    internal UiLookEditor? Editing{
        get{
            if(this.GameRoot is null||this.Looks.SelectedItem is not string Look){return null;}
            return this.Editors.GetValueOrDefault(Path.Combine(this.GameRoot,Look));
        }
    }

    internal UiLookPane(){
        AutomationProperties.SetName(this.Screens,T("映す画面","Screen to preview","Pantalla a mostrar","预览画面","표시할 화면"));
        AutomationProperties.SetName(this.Looks,T("直す見た目ファイル","Look file to edit","Archivo de apariencia","要修改的外观文件","고칠 모양 파일"));
        AutomationProperties.SetName(this.Targets,T("直す所","Edit target","Qué editar","修改位置","고칠 곳"));
        AutomationProperties.SetName(this.Adding,T("足す値の名前","Name of value to add","Nombre del valor a añadir","要添加的值名称","추가할 값 이름"));
        AutomationProperties.SetName(this.AddValue,T("足す値","Value to add","Valor a añadir","要添加的值","추가할 값"));
        AutomationProperties.SetName(this.Picture,T("画面の絵","Screen preview","Vista de la pantalla","画面预览图","화면 그림"));
        AutomationProperties.SetName(this.Message,T("画面の知らせ","Screen messages","Avisos de pantalla","画面提示","화면 알림"));
        AutomationProperties.SetLiveSetting(this.Message,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        this.Selection.BorderBrush=Ui.Brush("UiViolet");
        this.InitializePoints();
        this.UndoButton=Ui.IconButton("undo",T("元に戻す（Ctrl+Z）","Undo (Ctrl+Z)","Deshacer (Ctrl+Z)","撤销（Ctrl+Z）","실행 취소(Ctrl+Z)"),()=>this.Step(static Document=>Document.Undo()));
        this.RedoButton=Ui.IconButton("redo",T("やり直す（Ctrl+Y）","Redo (Ctrl+Y)","Rehacer (Ctrl+Y)","重做（Ctrl+Y）","다시 실행(Ctrl+Y)"),()=>this.Step(static Document=>Document.Redo()));
        this.SaveButton=Ui.PrimaryButton("save",T("見た目を保存","Save look","Guardar apariencia","保存外观","모양 저장"),this.Save);
        foreach(var Name in Addable){this.Adding.Items.Add(Name);}
        this.Adding.SelectedIndex=0;

        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap,Padding=new Thickness(1)};
        foreach(var Item in new FrameworkElement[]{this.Screens,this.Looks,this.UndoButton,this.RedoButton,this.SaveButton}){
            Item.VerticalAlignment=VerticalAlignment.Bottom;
            Top.Children.Add(Item);
        }
        this.Overlay.Children.Add(this.Selection);
        var Stage=new Grid{Background=Ui.Brush("UiVoid")};
        Stage.Children.Add(this.Picture);
        Stage.Children.Add(this.Overlay);

        var AddRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        AddRow.Children.Add(this.Adding);
        AddRow.Children.Add(this.AddValue);
        AddRow.Children.Add(Ui.Button("plus",T("足す","Add","Añadir","添加","추가"),this.Add));
        var Side=new StackPanel{Spacing=UiScale.Gap,Padding=new Thickness(1),Children={this.Targets,this.Rows,AddRow,this.Shapes,this.Sources}};
        var Middle=new Grid{ColumnSpacing=UiScale.Gap};
        Middle.ColumnDefinitions.Add(new(){Width=new(3,GridUnitType.Star)});
        Middle.ColumnDefinitions.Add(new(){Width=new(2,GridUnitType.Star),MinWidth=UiScale.Size(260)});
        Middle.Children.Add(Stage);
        var SideView=new ScrollViewer{Content=Side,Background=Ui.Brush("UiPanel"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetColumn(SideView,1);
        Middle.Children.Add(SideView);
        var All=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        foreach(var Height in new[]{GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto}){All.RowDefinitions.Add(new(){Height=Height});}
        foreach(var (Part,Row) in new(FrameworkElement,int)[]{(Top,0),(this.InitializeView(),1),(Middle,2),(new Border{Background=Ui.Brush("UiPanel"),Child=this.Message},3)}){
            Grid.SetRow(Part,Row);
            All.Children.Add(Part);
        }
        this.Content=All;

        this.Screens.SelectionChanged+=(_,_)=>{
            if(this.Filling){return;}
            this.Chosen=null;
            this.Refresh();
        };
        this.Looks.SelectionChanged+=(_,_)=>{
            if(this.Filling){return;}
            this.LoadLook();
            this.ShowValues(Named);
            this.Refresh();
        };
        this.Targets.SelectionChanged+=(_,_)=>{
            if(!this.Filling&&this.Targets.SelectedItem is string Target){this.ShowRows(Target);}
        };
        this.Overlay.PointerPressed+=(_,Args)=>this.Pick(Args.GetCurrentPoint(this.Overlay).Position);
        this.Overlay.SizeChanged+=(_,_)=>{
            this.MarkSelection();
            this.ShowHandles();
        };
        this.KeyDown+=(_,Args)=>{
            if(Args.OriginalSource is TextBox){return;}
            if(!Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)){return;}
            if(Args.Key==VirtualKey.Z){this.Step(static Document=>Document.Undo());Args.Handled=true;}
            if(Args.Key==VirtualKey.Y){this.Step(static Document=>Document.Redo());Args.Handled=true;}
        };
    }

    /// <summary>ゲームを開く。同じゲームなら、選んでいる物を変えずに撮り直す。</summary>
    internal void Open(string EngineRoot,string GameRoot){
        if(this.GameRoot==GameRoot){
            this.Refresh();
            return;
        }
        (this.EngineRoot,this.GameRoot,this.Chosen)=(EngineRoot,GameRoot,null);
        this.CanvasSize=ReadCanvasSize(GameRoot);
        this.Filling=true;
        foreach(var (List,Pattern) in new[]{(this.Screens,"*.cgeui"),(this.Looks,"*.cgeuitheme")}){
            List.Items.Clear();
            var Assets=Path.Combine(GameRoot,"Assets");
            if(Directory.Exists(Assets)){
                foreach(var File_ in Directory.EnumerateFiles(Assets,Pattern,SearchOption.AllDirectories).Where(File_=>File_.EndsWith(Pattern[1..],StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)){
                    List.Items.Add(Path.GetRelativePath(GameRoot,File_).Replace('\\','/'));
                }
            }
            if(List.Items.Count>0){List.SelectedIndex=0;}
        }
        this.Filling=false;
        this.LoadLook();
        this.ShowValues(Named);
        this.Refresh();
    }
    /// <summary>映す画面と見た目を選ぶ。</summary>
    internal void Choose(string Screen,string Look){
        this.Screens.SelectedItem=Screen;
        this.Looks.SelectedItem=Look;
    }

    /// <summary>ドット絵のゲームは、シーンに書いた画面の大きさで映す。</summary>
    private static string ReadCanvasSize(string GameRoot){
        var Scenes=Path.Combine(GameRoot,"Scenes");
        if(!Directory.Exists(Scenes)){return "";}
        foreach(var Scene in Directory.EnumerateFiles(Scenes,"*.json").Order(StringComparer.Ordinal)){
            var Found=System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Scene),@"PixelScreen""\s*,\s*""members""\s*:\s*\{\s*""Width""\s*:\s*(\d+)\s*,\s*""Height""\s*:\s*(\d+)");
            if(Found.Success){return Found.Groups[1].Value+"x"+Found.Groups[2].Value;}
        }
        return "";
    }

    private void LoadLook(){
        if(this.GameRoot is not {} Root||this.Looks.SelectedItem is not string Look){return;}
        var File_=Path.Combine(Root,Look);
        // 保存していない分があれば、そのまま使う。なければ、読み直して外の変更を取り込む。
        if(this.Editors.GetValueOrDefault(File_)?.Document.IsChanged==true){return;}
        try{
            this.Editors[File_]=new(new(File.ReadAllBytes(File_),File_),Path_=>{
                var Full=Path.Combine(Root,Path_);
                if(File.Exists(Full)){return File.ReadAllBytes(Full);}
                return null;
            });
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or ArgumentException){
            this.Editors.Remove(File_);
            this.Say(Error.Message,Wrong:true);
        }
    }

    // ---- 値の欄 ----

    /// <summary>直す所の一覧を作り直して、指した所を開く。</summary>
    private void ShowValues(string Target){
        this.Filling=true;
        this.Targets.Items.Clear();
        this.Targets.Items.Add(Named);
        if(this.Editing?.Document.Find("rules") is {} Rules){
            foreach(var Rule in Rules.Members){this.Targets.Items.Add(Rule.Name);}
        }
        if(this.Editing?.Document.Find("clips") is {} Clips){
            foreach(var Clip in Clips.Members){this.Targets.Items.Add(ClipPrefix+Clip.Name);}
        }
        // 見た目にまだ書いていない部品も、値を足せるように並べる。
        if(!this.Targets.Items.Contains(Target)){this.Targets.Items.Add(Target);}
        this.Targets.SelectedItem=Target;
        this.Filling=false;
        this.ShowRows(Target);
    }
    private static object[] PathOf(string Target,string Member){
        if(Target==Named){return ["values",Member];}
        return ["rules",Target,Member];
    }
    private void ShowRows(string Target){
        this.Rows.Children.Clear();
        this.Sources.Text="";
        this.ShowState();
        this.ListShapes(Target);
        if(this.Editing is not {} Editing){return;}
        if(ClipOf(Target) is {} Clip){
            this.ShowClip(Target,Clip);
            return;
        }
        UiJsonNode? Owner;
        if(Target==Named){
            Owner=Editing.Document.Find("values");
        }else{
            Owner=Editing.Document.Find("rules",Target);
        }
        if(Owner is null){
            this.Rows.Children.Add(new TextBlock{Text=T("まだ値がありません。下から足せます。","No values yet. Add them below.","Aún no hay valores. Añádelos abajo.","还没有值。可在下方添加。","아직 값이 없습니다. 아래에서 추가할 수 있습니다."),Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap});
            return;
        }
        foreach(var Member in Owner.Members){
            object[] Path=PathOf(Target,Member.Name);
            // motion のように中に値を持つ物は、中の値を 1 行ずつ直す。
            if(Member.Value is {Kind:JsonValueKind.Object,Members.Count:>0}){
                foreach(var Inner in Member.Value.Members){this.AddRow(Target,Member.Name+"."+Inner.Name,[..Path,Inner.Name],Inner.Value,this.Rows);}
            }else{
                this.AddRow(Target,Member.Name,Path,Member.Value,this.Rows);
            }
        }
    }
    /// <summary>値 1 つの行。<paramref name="Path"/> は見た目ファイルの中の道。</summary>
    private void AddRow(string Target,string Label,object[] Path,UiJsonNode Value,Panel Into){
        if(this.Editing is not {} Editing){return;}
        var Shown=this.TextOf(Value);
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var Width in new[]{new GridLength(UiScale.Size(90)),GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto,GridLength.Auto}){Row.ColumnDefinitions.Add(new(){Width=Width});}
        Put(new TextBlock{Text=Label,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis},0);
        if(ColorOf(Editing,Shown) is {} Color){
            Put(new Border{Width=UiScale.Size(18),Height=UiScale.Size(18),VerticalAlignment=VerticalAlignment.Center,Background=new SolidColorBrush(Color),BorderBrush=Ui.Brush("UiSub"),BorderThickness=new Thickness(1)},1);
        }
        Put(this.ValueBox(Target,Target+T(" の "," · "," · "," 的 ","의 ")+Label,Path,Shown),2);
        if(Target!=Named&&Shown.StartsWith('$')){
            var Jump=Ui.IconButton("link",T("名前の値を直す（使っている所が全部変わる）","Edit named value (changes every use)","Editar valor con nombre (cambia todos sus usos)","修改命名值（所有使用处都会改变）","이름 붙인 값 고치기(사용하는 곳이 모두 바뀜)"),()=>this.ShowValues(Named));
            Put(Jump,3);
        }
        Put(Ui.IconButton("close",Label+T(" を消す",": delete",": borrar"," 删除"," 삭제"),()=>this.Apply(Target,Editing.TryRemove(Path))),4);
        if(Path is ["rules",..]){Put(Ui.IconButton("info",Label+T(" の出どころ",": source",": origen"," 的来源","의 출처"),()=>this.ShowSource(Target,Label)),5);}
        Into.Children.Add(Row);
        void Put(FrameworkElement Item,int Column){
            Grid.SetColumn(Item,Column);
            Row.Children.Add(Item);
        }
    }
    /// <summary>欄に出す字。字の値は引用符なし、ほかはファイルに書いてあるまま。</summary>
    private string TextOf(UiJsonNode Value){
        if(Value.Kind==JsonValueKind.String){return Value.Text;}
        return Encoding.UTF8.GetString(this.Editing!.Document.Current,Value.Start,Value.End-Value.Start);
    }
    private TextBox ValueBox(string Target,string Name,object[] Path,string Shown){
        var Box=new TextBox{Text=Shown,MinWidth=60};
        AutomationProperties.SetName(Box,Name);
        void Commit(){
            if(Box.Text!=Shown&&Box.IsLoaded){this.SetAt(Target,Box.Text,Path);}
        }
        Box.LostFocus+=(_,_)=>Commit();
        Box.Tag=(Action)Commit;
        Box.KeyDown+=(_,Args)=>{
            if(Args.Key==VirtualKey.Enter){
                Args.Handled=true;
                Commit();
            }
        };
        return Box;
    }
    private static Windows.UI.Color? ColorOf(UiLookEditor Editing,string Text){
        if(Text.StartsWith('$')){
            if(Editing.Document.Find("values",Text[1..]) is not {Kind:JsonValueKind.String} Named_){return null;}
            Text=Named_.Text;
        }
        if(Text.Length is not (7 or 9)||Text[0]!='#'||!uint.TryParse(Text.AsSpan(1),System.Globalization.NumberStyles.HexNumber,null,out var Bits)){return null;}
        if(Text.Length==7){Bits=(Bits<<8)|0xFF;}
        return Windows.UI.Color.FromArgb((byte)Bits,(byte)(Bits>>24),(byte)(Bits>>16),(byte)(Bits>>8));
    }
    /// <summary>引用符を書かなくても、字として読めるようにする。</summary>
    private static string AsJson(string Text){
        try{
            using var Parsed=JsonDocument.Parse(Text);
            return Text;
        }catch(JsonException){
            return JsonSerializer.Serialize(Text,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        }
    }
    /// <summary>値を 1 つ書く。間違いが増える値は、書かずに理由を出す。</summary>
    internal bool Set(string Target,string Member,string Value)=>this.SetAt(Target,Value,PathOf(Target,Member));
    private bool SetAt(string Target,string Value,object[] Path){
        if(this.Editing is not {} Editing){return false;}
        return this.Apply(Target,Editing.TrySet(AsJson(Value.Trim()),Path));
    }
    private bool Apply(string Target,IReadOnlyList<UiProblem> Problems){
        if(Problems.Count>0){
            this.Say(string.Join("\n",Problems.Select(static Item=>Item.ToString())),Wrong:true);
            return false;
        }
        this.Say("");
        this.ShowValues(Target);
        this.Refresh();
        return true;
    }
    private void Add(){
        if(this.Targets.SelectedItem is not string Target||this.Adding.SelectedItem is not string Member||this.AddValue.Text.Trim().Length==0){return;}
        if(Target==Named){
            this.Say(T("名前の値は、すでにある物を直せます。新しい名前は足せません。","You can edit existing named values, but cannot add new names.","Puedes editar valores existentes, pero no añadir nombres nuevos.","命名值只能修改已有项，不能添加新名称。","이름 붙인 값은 기존 것만 고칠 수 있고 새 이름은 추가할 수 없습니다."),Wrong:true);
            return;
        }
        if(this.Set(Target,Member,this.AddValue.Text)){this.AddValue.Text="";}
    }
    private void Step(Action<UiTextDocument> Work){
        if(this.Editing is not {} Editing||this.Targets.SelectedItem is not string Target){return;}
        Work(Editing.Document);
        this.Say("");
        this.ShowValues(Target);
        this.Refresh();
    }
    private void Save(){
        if(this.Editing is not {} Editing){return;}
        try{
            if(!Editing.Document.Save()){
                this.Say(T("このファイルは外で変わっています。上書きしていません。","This file was changed outside Studio. Not overwritten.","El archivo cambió fuera de Studio. No se sobrescribió.","此文件已在外部更改，未覆盖。","이 파일은 외부에서 바뀌었습니다. 덮어쓰지 않았습니다."),Wrong:true);
                return;
            }
            this.Say(T("保存しました。","Saved.","Guardado.","已保存。","저장했습니다."));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            this.Say(Error.Message,Wrong:true);
        }
        this.ShowState();
    }
    private void ShowState(){
        var Document=this.Editing?.Document;
        this.UndoButton.IsEnabled=Document?.CanUndo==true;
        this.RedoButton.IsEnabled=Document?.CanRedo==true;
        this.SaveButton.IsEnabled=Document?.IsChanged==true;
    }
    private void Say(string Text,bool Wrong=false){
        this.Message.Text=Text;
        var Color="UiSub";
        if(Wrong){Color="UiError";}
        this.Message.Foreground=Ui.Brush(Color);
    }

    // ---- 絵 ----

    /// <summary>絵を撮り直す。撮っている間の変更は、終わってからまとめて 1 回撮る。</summary>
    private async void Refresh(){
        if(this.Shooting){
            this.Again=true;
            return;
        }
        this.Shooting=true;
        try{
            do{
                this.Again=false;
                if(this.EngineRoot is not {} Engine||this.GameRoot is not {} Root||this.Screens.SelectedItem is not string Screen||this.Editing is not {} Editing){
                    this.Say(T("このゲームに、画面ファイル（.cgeui）か見た目ファイル（.cgeuitheme）がありません。","This game has no screen file (.cgeui) or look file (.cgeuitheme).","Este juego no tiene archivo de pantalla (.cgeui) o de apariencia (.cgeuitheme).","此游戏没有画面文件（.cgeui）或外观文件（.cgeuitheme）。","이 게임에 화면 파일(.cgeui)이나 모양 파일(.cgeuitheme)이 없습니다."));
                    break;
                }
                Directory.CreateDirectory(this.WorkFolder);
                var Copy=Path.Combine(this.WorkFolder,"now.cgeuitheme");
                File.WriteAllBytes(Copy,Editing.Document.Current);
                if(this.Picture.Source is null){this.Say(T("絵を撮っています。","Capturing the screen.","Capturando la imagen.","正在截取画面。","그림을 찍는 중입니다."));}
                var View=this.CurrentView();
                var Selected="";
                if(View.State.Length>0){Selected=this.Chosen??"";}
                var Result=await UiPreviewRunner.Shoot(Engine,Root,Screen,Copy,Selected,this.CanvasSize,this.WorkFolder,CancellationToken.None,View);
                if(Result.Frames.Count>0){
                    await this.ShowPlayed(Result.Frames);
                    this.Parts=Result.Parts;
                    this.ListParts();
                    this.MarkSelection();
                }else if(Result.Picture.Length>0){
                    var Bitmap=new BitmapImage();
                    using(var Stream_=File.OpenRead(Result.Picture)){await Bitmap.SetSourceAsync(Stream_.AsRandomAccessStream());}
                    this.Picture.Source=Bitmap;
                    File.Delete(Result.Picture);
                    this.Parts=Result.Parts;
                    this.ListParts();
                    this.MarkSelection();
                }
                if(Result.Messages.Count>0){this.Say(string.Join("\n",Result.Messages),Wrong:true);}
                else if(this.Message.Text==T("絵を撮っています。","Capturing the screen.","Capturando la imagen.","正在截取画面。","그림을 찍는 중입니다.")||this.Message.Text==T("動きを撮っています。","Capturing motion.","Grabando el movimiento.","正在拍摄动态。","움직임을 촬영하고 있습니다.")){this.Say("");}
                this.Shot?.Invoke(Result);
            }while(this.Again);
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException){
            this.Say(Error.Message,Wrong:true);
        }finally{
            this.Shooting=false;
        }
    }
    /// <summary>絵が欄の中で占める場所の、拡大率と左上。</summary>
    private (double Scale,double X,double Y)? Fit(){
        if(this.Picture.Source is not BitmapImage{PixelWidth:>0} Bitmap||this.Overlay.ActualWidth<=0){return null;}
        var Scale=Math.Min(this.Overlay.ActualWidth/Bitmap.PixelWidth,this.Overlay.ActualHeight/Bitmap.PixelHeight);
        return (Scale,(this.Overlay.ActualWidth-Bitmap.PixelWidth*Scale)/2,(this.Overlay.ActualHeight-Bitmap.PixelHeight*Scale)/2);
    }
    private void Pick(Point At){
        if(this.Fit() is not {} Fit){return;}
        var Point_=new Point((At.X-Fit.X)/Fit.Scale,(At.Y-Fit.Y)/Fit.Scale);
        // 重なった部品は、いちばん小さい物を選ぶ。
        if(this.Parts.Where(Item=>Item.Bounds.Contains(Point_)).OrderBy(static Item=>Item.Bounds.Width*Item.Bounds.Height).FirstOrDefault() is {} Part){
            this.Select(Part);
        }
    }
    internal void Select(string Name){
        if(this.Parts.FirstOrDefault(Item=>Item.Name==Name) is {} Part){this.Select(Part);}
    }
    private void Select(UiPreviewPart Part){
        this.Chosen=Part.Name;
        this.ShowChosen();
        var Target=Part.Kind+"#"+Part.Name;
        if(this.Editing?.Document.Find("rules",Target) is null){this.Say(Target+T(" の値は、まだ見た目ファイルにありません。"," has no values in the look file yet."," aún no tiene valores en el archivo de apariencia."," 的值尚未写入外观文件。","의 값은 아직 모양 파일에 없습니다."));}
        this.ShowValues(Target);
        this.MarkSelection();
        if(this.State_.SelectedIndex>0){this.Refresh();}
    }
    private void MarkSelection(){
        this.ShowHandles();
        if(this.Fit() is not {} Fit||this.Parts.FirstOrDefault(Item=>Item.Name==this.Chosen) is not {} Part){
            this.Selection.Visibility=Visibility.Collapsed;
            return;
        }
        Canvas.SetLeft(this.Selection,Fit.X+Part.Bounds.X*Fit.Scale);
        Canvas.SetTop(this.Selection,Fit.Y+Part.Bounds.Y*Fit.Scale);
        this.Selection.Width=Part.Bounds.Width*Fit.Scale;
        this.Selection.Height=Part.Bounds.Height*Fit.Scale;
        this.Selection.Visibility=Visibility.Visible;
    }
}
