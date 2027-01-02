using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// <c>--control</c> を付けて起動したときだけ開く、操作の受け口。<c>tools/StudioCli</c> が名前付きパイプで命令を送る。
/// マウスやキーの入力は使わず、画面の部品を直接動かす。接続できるのは、この PC の同じ利用者だけ。
/// </summary>
public sealed partial class StudioPage{
    internal const string ControlPipePrefix="aigameengine-studio-";

    private sealed record ControlItem(string Kind,string Name,string Value,FrameworkElement Element);

    //命令を実行している間と、その命令で窓を閉じることになったときに真。
    private int Answering;
    private bool ClosesAfterAnswer;

    /// <summary>窓を閉じる。コマンドで閉じるときは、返事が届くまで待つ。</summary>
    private void CloseHost(){
        if(this.Answering>0){
            this.ClosesAfterAnswer=true;
            // AI が返事を待っていると、いつまでも閉じない。
            this.AiStop?.Cancel();
            this.Status.Text=T("閉じます。","Closing.","Cerrando.","正在关闭。","닫습니다.");
            return;
        }
        this.CloseOutside();
        this.HostWindow?.Close();
    }

    internal void StartControl()=>_=this.ServePipe(ControlPipePrefix+Environment.ProcessId,this.RunControl,this.Lifetime.Token);

    private async Task ServePipe(string Name,Func<string[],Task<string>> Answer,CancellationToken Token){
        while(!Token.IsCancellationRequested){
            try{
                await using var Pipe=new NamedPipeServerStream(Name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await Pipe.WaitForConnectionAsync(Token);
                using var Reader=new StreamReader(Pipe,Encoding.UTF8,false,4096,true);
                var Line=await Reader.ReadLineAsync(Token);
                if(Line is null){continue;}
                var Args=JsonSerializer.Deserialize<string[]>(Line)??[];
                var Reply=await this.OnInterface(()=>Answer(Args));
                try{
                    await Pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{ok=Reply.Ok,text=Reply.Text})+"\n"),Token);
                    await Pipe.FlushAsync(Token);
                    if(OperatingSystem.IsWindows()){Pipe.WaitForPipeDrain();}
                }finally{
                    if(this.ClosesAfterAnswer){this.DispatcherQueue.TryEnqueue(()=>this.HostWindow?.Close());}
                }
                //閉じる命令は、返事が届いてから実行する。
                if(Reply.Ok&&Args is ["stop",..]){this.DispatcherQueue.TryEnqueue(()=>this.CloseNow());}
            }catch(OperationCanceledException){
                return;
            }catch(Exception Error)when(Error is IOException or JsonException){
                //相手が途中で切れた場合は、次の接続を待つ。
            }
        }
    }

    private Task<(bool Ok,string Text)> OnInterface(Func<Task<string>> Answer){
        var Done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!this.DispatcherQueue.TryEnqueue(async()=>{
            (bool,string) Reply;
            this.Answering++;
            try{
                Reply=(true,await Answer());
            }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                Reply=(false,Error.Message);
            }
            this.Answering--;
            Done.SetResult(Reply);
        })){Done.SetResult((false,T("Studio は終了処理中です。","Studio is shutting down.","Studio se está cerrando.","Studio 正在退出。","Studio가 종료 중입니다.")));}
        return Done.Task;
    }

    private async Task<string> RunControl(string[] Args){
        this.UpdateLayout();
        switch(Args){
            case ["ping"]:return "ok";
            case ["list"]:return Describe(this.ControlItems(false));
            case ["list","--all"]:return Describe(this.ControlItems(true));
            case ["commands"]:return string.Join('\n',this.FindEntries().Where(static Entry=>Entry.Note=="操作").Select(static Entry=>Entry.Label));
            case ["run",var Label]:{
                if(this.WaitingAsk is not null){throw new InvalidOperationException(T("先に、保存していない変更をどうするかを選んでください。","First choose what to do with the unsaved changes. ","Primero elige qué hacer con los cambios sin guardar. ","请先选择如何处理未保存的更改。","먼저 저장하지 않은 변경을 어떻게 할지 선택하세요. ")+this.MapAskText.Text);}
                var Entry=this.FindEntries().FirstOrDefault(Item=>Item.Note=="操作"&&Item.Label==Label)??throw new ArgumentException(T($"操作「{Label}」はありません。commands で一覧を見られます。",$"There is no action \"{Label}\". Use commands to list them.",$"No existe la acción \"{Label}\". Usa commands para ver la lista.",$"没有操作“{Label}”。可用 commands 查看列表。",$"\"{Label}\" 작업이 없습니다. commands로 목록을 볼 수 있습니다."));
                Entry.RequireUsable();
                this.CloseSheets();
                Entry.Run();
                return this.ControlStatus();
            }
            case ["click",var Target]:{
                this.Activate(this.FindControl(Target,static Item=>Item.Kind!="文"));
                return this.ControlStatus();
            }
            case ["set",var Target,var Value]:{
                Assign(this.FindControl(Target,static Item=>Item.Kind is "入力" or "数" or "選択" or "切替"),Value);
                return Value;
            }
            case ["cell",..var Points] when Points.Length is 2 or 4:{
                var Numbers=Points.Select(int.Parse).ToArray();
                var Map=this.OpenMap();
                Map.ControlDrag(Numbers[0],Numbers[1],Numbers[^2],Numbers[^1]);
                return Map.Report;
            }
            case ["key",var Key,..var Rest]:{
                var Map=this.OpenMap();
                if(!Map.ControlKey(Enum.Parse<VirtualKey>(Key,true),Rest.Contains("--ctrl"))){throw new ArgumentException(T("この道具では、そのキーは使いません: ","This tool does not use that key: ","Esta herramienta no usa esa tecla: ","此工具不使用该按键：","이 도구는 그 키를 쓰지 않습니다: ")+Key);}
                return Map.Report;
            }
            case ["status"]:return this.ControlStatus();
            case ["size",var Width,var Height]:{
                (this.HostWindow??throw new InvalidOperationException(T("窓がありません。","There is no window.","No hay ventana.","没有窗口。","창이 없습니다."))).AppWindow.Resize(new(int.Parse(Width),int.Parse(Height)));
                return Width+"x"+Height;
            }
            case ["shot",var Path]:return await this.Shot(Path);
            case ["games"]:return string.Join('\n',this.Workspace.Games());
            case ["open-game",var Name]:{
                if(!this.SwitchGame(Name)){throw new InvalidOperationException(T($"ゲーム「{Name}」を開けません: {this.Status.Text}",$"Cannot open game \"{Name}\": {this.Status.Text}",$"No se puede abrir el juego \"{Name}\": {this.Status.Text}",$"无法打开游戏“{Name}”：{this.Status.Text}",$"\"{Name}\" 게임을 열 수 없습니다: {this.Status.Text}"));}
                return this.ControlStatus();
            }
            case ["files"]:return string.Join('\n',this.LibraryFiles);
            case ["files",var Query]:return string.Join('\n',this.LibraryFiles.Where(F=>F.Contains(Query,StringComparison.OrdinalIgnoreCase)));
            case ["open-file",var PathName]:{
                if(this.Game is not {} Game){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
                if(!this.LibraryFiles.Contains(PathName,StringComparer.Ordinal)){throw new ArgumentException(T($"ファイル「{PathName}」が見つかりません。",$"File \"{PathName}\" not found.",$"No se encuentra el archivo \"{PathName}\".",$"找不到文件“{PathName}”。",$"\"{PathName}\" 파일을 찾을 수 없습니다."));}
                this.SavePending();
                this.Display(this.Workspace.Read(Game,PathName));
                this.SetViewportMode(IsScenePath(PathName));
                this.Browser.Follow(ContentLibrary.PathOf(PathName));
                if(IsScenePath(PathName)&&this.Current!=null){this.RefreshSceneViewport(this.Current);}
                // ビューポートの非同期読み込み完了を最大 15 秒待つ。
                if(IsScenePath(PathName)){
                    var Deadline=DateTime.UtcNow.AddSeconds(15);
                    while(this.ViewportLoad!=null&&DateTime.UtcNow<Deadline){await Task.Delay(50);}
                }
                return this.SceneInfoJson();
            }
            case ["scene-info"]:return this.SceneInfoJson();
            case ["focus"]:return this.FocusSelectedNode()?"focused":"none";
            case ["nodes"]:return string.Join('\n',this.NodeRows.Select(Row=>$"{Row.Entry.Id}\t{Row.Entry.Name}\t{Row.Entry.Parent??""}\t{Row.Icon}"));
            case ["select-node",var Id]:{
                var Row=this.FindNode(Id)??throw new ArgumentException(T($"ノード ID「{Id}」がありません。",$"There is no node ID \"{Id}\".",$"No existe el ID de nodo \"{Id}\".",$"没有节点 ID“{Id}”。",$"노드 ID \"{Id}\"이(가) 없습니다."));
                this.Nodes.SelectedItem=Row.Row;
                return $"{Row.Entry.Id}\t{Row.Entry.Name}\t{this.EntityTitle.Text}";
            }
            case ["prompt",..var Parts] when Parts.Length>0:{
                if(this.Game is null){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
                if(this.Reviewing){throw new InvalidOperationException(T("先にレビュー待ちの変更を ai-apply / ai-reject で処理してください。","First handle the pending review with ai-apply / ai-reject.","Primero resuelve la revisión pendiente con ai-apply / ai-reject.","请先用 ai-apply / ai-reject 处理待审核的更改。","먼저 검토 대기 중인 변경을 ai-apply / ai-reject로 처리하세요."));}
                this.ShowPane(ChatPane);
                this.Prompt.Text=string.Join(' ',Parts);
                if(this.AiRunning){throw new InvalidOperationException(T("前の依頼がまだ終わっていません。","The previous request has not finished.","La petición anterior aún no ha terminado.","上一个请求尚未完成。","이전 요청이 아직 끝나지 않았습니다."));}
                this.SendPrompt(this.SendPromptButton,new RoutedEventArgs());
                return T("AI への送信を開始しました。ai-state で進捗を確認できます。","Sending to the AI. Check progress with ai-state.","Enviando a la IA. Consulta el progreso con ai-state.","已开始发送给 AI。可用 ai-state 查看进度。","AI로 전송을 시작했습니다. ai-state로 진행 상황을 확인할 수 있습니다.");
            }
            case ["ai-state"]:{
                var Tail=this.History.Text.Length>2000?this.History.Text[^2000..]:this.History.Text;
                return JsonSerializer.Serialize(new{
                    game=this.Game,
                    status=this.Status.Text,
                    working=this.IsWorking||this.AiRunning,
                    asking=this.AiAsk!=null,
                    guide=this.Guide==null?null:this.GuideTitle.Text+"\n"+this.GuideText.Text,
                    reviewing=this.Reviewing,
                    reviewPending=this.ReviewDecision!=null,
                    history=Tail
                });
            }
            case ["ai-apply"]:{
                if(this.ReviewDecision is not {} Decision){throw new InvalidOperationException(T("レビュー待ちの変更はありません。","There are no changes awaiting review.","No hay cambios pendientes de revisión.","没有待审核的更改。","검토 대기 중인 변경이 없습니다."));}
                Decision.TrySetResult(true);
                return T("承認しました。","Approved.","Aprobado.","已批准。","승인했습니다.");
            }
            case ["ai-reject"]:{
                if(this.ReviewDecision is not {} Decision){throw new InvalidOperationException(T("レビュー待ちの変更はありません。","There are no changes awaiting review.","No hay cambios pendientes de revisión.","没有待审核的更改。","검토 대기 중인 변경이 없습니다."));}
                Decision.TrySetResult(false);
                return T("却下しました。","Rejected.","Rechazado.","已拒绝。","거부했습니다.");
            }
            case ["stop",..var Rest]:{
                if(this.MapEditor is {HasUnsaved:true}&&!Rest.Contains("--discard")){throw new InvalidOperationException(T("地図に保存していない変更があります。保存するか、--discard を付けてください。","The map has unsaved changes. Save them or add --discard.","El mapa tiene cambios sin guardar. Guárdalos o añade --discard.","地图有未保存的更改。请保存，或加上 --discard。","지도에 저장하지 않은 변경이 있습니다. 저장하거나 --discard를 붙이세요."));}
                if(this.LookPane.HasUnsaved&&!Rest.Contains("--discard")){throw new InvalidOperationException(T("画面の見た目に保存していない変更があります。保存するか、--discard を付けてください。","The UI look has unsaved changes. Save them or add --discard.","La apariencia de pantalla tiene cambios sin guardar. Guárdalos o añade --discard.","界面外观有未保存的更改。请保存，或加上 --discard。","화면 모양에 저장하지 않은 변경이 있습니다. 저장하거나 --discard를 붙이세요."));}
                return T("閉じます。","Closing.","Cerrando.","正在关闭。","닫습니다.");
            }
            default:throw new ArgumentException(T("使えない命令です: ","Unknown command: ","Comando no válido: ","无法使用的命令：","사용할 수 없는 명령입니다: ")+string.Join(' ',Args));
        }
        static string Describe(IEnumerable<ControlItem> Items)=>string.Join('\n',Items.Select(static(Item,Index)=>$"#{Index}\t{KindName(Item.Kind)}\t{Item.Name}\t{Item.Value}"));
    }

    /// <summary>部品の種類は日本語の値で比べるので、一覧に出すときだけ訳す。</summary>
    private static string KindName(string Kind){
        switch(Kind){
            case "切替":return T("切替","toggle","alternar","切换","전환");
            case "押す":return T("押す","press","pulsar","点击","누르기");
            case "入力":return T("入力","input","entrada","输入","입력");
            case "数":return T("数","number","número","数值","숫자");
            case "選択":return T("選択","choice","selección","选择","선택");
            case "行":return T("行","row","fila","行","행");
            case "文":return T("文","text","texto","文本","글");
            default:return Kind;
        }
    }

    private string ControlStatus(){
        if(this.WaitingAsk is not null){return this.MapAskText.Text;}
        if(this.PaneShown(MapTabPane)&&this.MapEditor is {} Map){return Map.Report;}
        return this.Status.Text;
    }

    private string SceneInfoJson(){
        var Geo=this.SceneGeometry;
        return JsonSerializer.Serialize(new{
            game=this.Game,
            path=this.Current?.Path,
            notice=this.SceneNotice.Text,
            status=this.Status.Text,
            hasGeometry=Geo?.HasGeometry??false,
            isPlaceholder=Geo?.IsPlaceholder??false,
            placeholderSummary=Geo?.PlaceholderSummary,
            meshes=Geo?.Meshes.Length??0,
            instances=Geo?.Instances.Length??0,
            batches=Geo?.Batches.Length??0,
            triangles=Geo?.TriangleCount??0,
            missingAssets=Geo?.MissingAssets??0,
            nodeCount=this.NodeRows.Count,
            selectedNode=this.ActiveNodeId,
            camera=new[]{this.NavigationPreview.ViewPose.Position.X,this.NavigationPreview.ViewPose.Position.Y,this.NavigationPreview.ViewPose.Position.Z}
        });
    }

    private MapPane OpenMap()=>this.PaneShown(MapTabPane)&&this.MapEditor is {} Map?Map:throw new InvalidOperationException(T("地図エディタを開いてください（run 地図を編集）。","Open the map editor (run Edit map).","Abre el editor de mapas (run Editar mapa).","请打开地图编辑器（run 编辑地图）。","지도 편집기를 여세요(run 지도 편집)."));

    /// <summary>利用者が触れる部品。確認や「探す」を出している間は、その中だけ。外へ出した窓の中も含む。</summary>
    private List<ControlItem> ControlItems(bool WithText){
        var Items=new List<ControlItem>();
        if(new FrameworkElement[]{this.AiAskLayer,this.MapAskLayer,this.FindSheet}.FirstOrDefault(static Sheet=>Sheet.Visibility==Visibility.Visible) is {} Sheet){
            Visit(Sheet);
            return Items;
        }
        Visit(this);
        foreach(var Outside in this.Docks.OutsideRoots){Visit(Outside);}
        foreach(var Small in this.OpenPopups()){Visit(Small);}
        return Items;
        void Visit(DependencyObject Node){
            if(Node is UIElement{Visibility:Visibility.Collapsed}){return;}
            ControlItem? Found=Node switch{
                CheckBox One=>new("切替",NameOf(One),One.IsChecked==true?"true":"false",One),
                ToggleButton One=>new("切替",NameOf(One),One.IsChecked==true?"true":"false",One),
                ButtonBase One=>new("押す",NameOf(One),"",One),
                TextBox One=>new("入力",NameOf(One),One.Text,One),
                NumberBox One=>new("数",NameOf(One),One.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),One),
                ComboBox One=>new("選択",NameOf(One),One.SelectedItem as string??"",One),
                ListViewItem One=>new("行",NameOf(One),One.IsSelected?T("選択中","selected","seleccionado","已选中","선택됨"):"",One),
                TextBlock One when WithText&&One.Text.Length>0=>new("文",One.Text,"",One),
                _=>null,
            };
            if(Found is not null){
                Items.Add(Found);
                //窓のタブの中には、閉じるボタンがある。
                if(Node is ToggleButton&&ButtonIn(Node) is {} Close){Items.Add(new("押す",NameOf(Close),"",Close));}
                //選んでいる行だけは、中の部品（名前を変える欄、表示の切り替えなど）も使える。
                if(Node is not ListViewItem{IsSelected:true}){return;}
            }
            var Count=VisualTreeHelper.GetChildrenCount(Node);
            for(var Index=0;Index<Count;Index++){Visit(VisualTreeHelper.GetChild(Node,Index));}
        }
        static Button? ButtonIn(DependencyObject Node){
            var Count=VisualTreeHelper.GetChildrenCount(Node);
            for(var Index=0;Index<Count;Index++){
                var Child=VisualTreeHelper.GetChild(Node,Index);
                if((Child as Button??ButtonIn(Child)) is {} Found){return Found;}
            }
            return null;
        }
        static string NameOf(FrameworkElement Element){
            var Name=AutomationProperties.GetName(Element);
            if(Name.Length>0){return Name;}
            if(Ui.GetLabel(Element) is {Length:>0} Label){return Label;}
            var Own=Element switch{
                TextBox One=>One.Header as string??One.PlaceholderText,
                NumberBox One=>One.Header as string,
                ContentControl{Content:string Text}=>Text,
                _=>null,
            };
            return !string.IsNullOrEmpty(Own)?Own:FirstText(Element)??Element.Name;
        }
        static string? FirstText(DependencyObject Node){
            if(Node is TextBlock{Text.Length:>0} Block){return Block.Text;}
            var Count=VisualTreeHelper.GetChildrenCount(Node);
            for(var Index=0;Index<Count;Index++){
                if(FirstText(VisualTreeHelper.GetChild(Node,Index)) is {} Text){return Text;}
            }
            return null;
        }
    }

    /// <summary>名前か、直前の <c>list</c> の番号（<c>#3</c>）で部品を 1 つに決める。</summary>
    private FrameworkElement FindControl(string Target,Func<ControlItem,bool> Fits){
        var Items=this.ControlItems(false);
        if(Target.StartsWith('#')&&int.TryParse(Target.AsSpan(1),out var Number)){
            return Number>=0&&Number<Items.Count?Items[Number].Element:throw new ArgumentException(T("その番号の部品はありません。","There is no element with that number.","No hay ningún elemento con ese número.","没有该编号的控件。","그 번호의 요소가 없습니다."));
        }
        var Matches=Items.Where(Item=>Item.Name==Target&&Fits(Item)).ToArray();
        if(Matches.Length>1&&this.LatestPane is {} Latest&&this.PaneShown(Latest)){
            // 同じ名前の部品がほかの窓にもあるときは、最後に開いた窓の物を指す。
            var Near=Matches.Where(Item=>Contains(this.Docks.ContentOf(Latest),Item.Element)).ToArray();
            if(Near.Length>0){Matches=Near;}
        }
        return Matches.Length switch{
            1=>Matches[0].Element,
            0=>throw new ArgumentException(T($"「{Target}」という部品はありません。list で一覧を見られます。",$"There is no element \"{Target}\". Use list to see them.",$"No hay ningún elemento \"{Target}\". Usa list para ver la lista.",$"没有控件“{Target}”。可用 list 查看列表。",$"\"{Target}\" 요소가 없습니다. list로 목록을 볼 수 있습니다.")),
            _=>throw new ArgumentException(T($"「{Target}」は {Matches.Length} 個あります。list の番号（#）で指定してください。",$"There are {Matches.Length} elements named \"{Target}\". Specify one by its list number (#).",$"Hay {Matches.Length} elementos \"{Target}\". Indica el número (#) de list.",$"“{Target}”有 {Matches.Length} 个。请用 list 的编号（#）指定。",$"\"{Target}\"이(가) {Matches.Length}개 있습니다. list의 번호(#)로 지정하세요.")),
        };
    }

    private void Activate(FrameworkElement Element){
        if(Element is Control{IsEnabled:false}){throw new InvalidOperationException(T("その部品は、今は使えません。","That element is disabled now.","Ese elemento no está disponible ahora.","该控件当前不可用。","그 요소는 지금 사용할 수 없습니다."));}
        switch(Element){
            case ButtonBase Button:
                //自動化の Toggle は Click を起こさないので、押したときと同じ処理を呼ぶ。
                var Press=typeof(ButtonBase).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic)??throw new MissingMethodException("ButtonBase.OnClick");
                Press.Invoke(Button,null);
                return;
            case ListViewItem Row:
                DependencyObject? Parent=Row;
                while(Parent is not null and not ListView){Parent=VisualTreeHelper.GetParent(Parent);}
                var List=Parent as ListView??throw new InvalidOperationException(T("一覧が見つかりません。","List not found.","No se encuentra la lista.","找不到列表。","목록을 찾을 수 없습니다."));
                List.SelectedItem=List.ItemFromContainer(Row);
                return;
            default:throw new InvalidOperationException(T("その部品は押せません。set を使ってください。","That element cannot be pressed. Use set.","Ese elemento no se puede pulsar. Usa set.","该控件无法点击。请使用 set。","그 요소는 누를 수 없습니다. set을 사용하세요."));
        }
    }

    private static void Assign(FrameworkElement Element,string Value){
        switch(Element){
            case TextBox Box:
                Box.Text=Value;
                //フォーカスを外すまで書かない欄は、ここで書く。
                (Box.Tag as Action)?.Invoke();
                return;
            case NumberBox Box:Box.Value=double.Parse(Value,System.Globalization.CultureInfo.InvariantCulture);return;
            case ComboBox Box:
                var Item=Box.Items.FirstOrDefault(One=>One as string==Value)??throw new ArgumentException(T($"選べるのは: {string.Join("、",Box.Items.OfType<string>())}",$"Choices: {string.Join(", ",Box.Items.OfType<string>())}",$"Opciones: {string.Join(", ",Box.Items.OfType<string>())}",$"可选项：{string.Join("、",Box.Items.OfType<string>())}",$"선택 가능: {string.Join(", ",Box.Items.OfType<string>())}"));
                Box.SelectedItem=Item;
                return;
            case ToggleButton Box:Box.IsChecked=bool.Parse(Value);return;
            default:throw new InvalidOperationException(T("その部品には値を入れられません。","Cannot set a value on that element.","No se puede poner un valor en ese elemento.","无法向该控件输入值。","그 요소에는 값을 넣을 수 없습니다."));
        }
    }

    private async Task<string> Shot(string Path){
        var Picture=new RenderTargetBitmap();
        await Picture.RenderAsync(this);
        var Pixels=(await Picture.GetPixelsAsync()).ToArray();
        using var Bitmap=new SKBitmap(new SKImageInfo(Picture.PixelWidth,Picture.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(Pixels,0,Bitmap.GetPixels(),Pixels.Length);
        using var Data=Bitmap.Encode(SKEncodedImageFormat.Png,100);
        await File.WriteAllBytesAsync(Path,Data.ToArray());
        return Path;
    }
}
