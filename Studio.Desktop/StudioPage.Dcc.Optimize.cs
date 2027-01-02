using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>軽くしたモデルの保存と、開いているシーンへの反映。</summary>
public sealed partial class StudioPage{
    private DccOptimizePane CreateOptimizePane()=>new(
        Text=>this.Status.Text=Text,this.CurrentGameDirectory,
        new(this.SaveOptimizedModel,this.PlaceOptimizedModel,this.SwapOptimizedModel),
        new(this.SavePending,this.UnsavedText,this.AfterAssetTidy));

    private DccSavedModel SaveOptimizedModel(DccModelOptimizeRecipe Recipe,DccOptimizedModel Result){
        var Saved=DccAssetBridge.SaveOptimizedModel(this.CurrentGameDirectory(),Recipe,Result);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Optimize",T($"モデルを軽くした: {Recipe.Name}（三角形 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}）",$"Made the model lighter: {Recipe.Name} ({Result.Before.Triangles:N0} → {Result.After.Triangles:N0} triangles)",$"Modelo aligerado: {Recipe.Name} (triángulos {Result.Before.Triangles:N0} → {Result.After.Triangles:N0})",$"模型减面：{Recipe.Name}（三角形 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}）",$"모델 경량화: {Recipe.Name}(삼각형 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0})"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.ModelPath,["Source"]=Recipe.Source});
        return Saved;
    }

    private bool PlaceOptimizedModel(DccModelOptimizeRecipe Recipe,DccSavedModel Saved)=>
        this.PlaceInOpenScene(Recipe.Name,Saved.ModelPath,Scene=>SceneEditing.PlaceWithCollision(Scene,Recipe.Name,Saved.ModelPath,Saved.CollisionPath));

    /// <returns>差し替えた物の数。</returns>
    private int SwapOptimizedModel(DccModelOptimizeRecipe Recipe,DccSavedModel Saved){
        var Count=0;
        var Placed=this.PlaceInOpenScene(Recipe.Name+T(" への差し替え"," replacement"," (sustitución)"," 替换"," 교체"),Saved.ModelPath,Scene=>{
            (var Text,Count)=SceneEditing.SwapModel(Scene,Recipe.Source,Saved.ModelPath,Saved.CollisionPath);
            if(Count==0){throw new InvalidOperationException(T($"保存はしました。開いているシーンは「{Recipe.Source}」を使っていないので、差し替えていません。",$"Saved. Nothing was replaced because the open scene does not use \"{Recipe.Source}\".",$"Guardado. No se sustituyó nada porque la escena abierta no usa \"{Recipe.Source}\".",$"已保存。打开的场景未使用“{Recipe.Source}”，因此未替换。",$"저장했습니다. 열린 씬이 \"{Recipe.Source}\"을(를) 쓰지 않아 교체하지 않았습니다."));}
            return (Text,this.ActiveNodeId??"");
        });
        if(!Placed){throw new InvalidOperationException(T("保存はしました。シーンを開いていないので、差し替えていません。","Saved. Nothing was replaced because no scene is open.","Guardado. No se sustituyó nada porque no hay ninguna escena abierta.","已保存。未打开场景，因此未替换。","저장했습니다. 씬을 열지 않아 교체하지 않았습니다."));}
        return Count;
    }
}

/// <summary>軽くしたモデルを、ゲームに反映する操作。</summary>
internal sealed record DccOptimizeActions(
    Func<DccModelOptimizeRecipe,DccOptimizedModel,DccSavedModel> Save,
    Func<DccModelOptimizeRecipe,DccSavedModel,bool> Place,
    Func<DccModelOptimizeRecipe,DccSavedModel,int> Swap);

/// <summary>モデルを軽くする画面と、素材の使われ方を調べて片付ける画面。</summary>
internal sealed class DccOptimizePane:UserControl{
    private readonly DccModelOptimizeView Models;
    private readonly DccDependencyView Assets;

    internal DccOptimizePane(Action<string> Notify,Func<string> GameDirectory,DccOptimizeActions ModelActions,DccTidyActions TidyActions){
        this.Models=new(Notify,GameDirectory,ModelActions,this.Tabs(0));
        this.Assets=new(Notify,GameDirectory,TidyActions,this.Tabs(1));
        this.Content=this.Models;
    }

    private IEnumerable<ToggleButton> Tabs(int Shown)=>DccPaneTabs.Make(Shown,Next=>this.SetDependencyMode(Next==1),("cube",T("モデルを軽くする","Optimize model","Aligerar modelo","模型减面","모델 경량화")),("flow",T("素材の整理","Organize assets","Ordenar recursos","整理素材","소재 정리")));

    internal void SetDependencyMode(bool Enabled){
        if(Enabled){
            this.Content=this.Assets;
            this.Assets.Scan();
        }else{
            this.Content=this.Models;
            this.Models.ListModels();
        }
    }
}

/// <summary>ゲームのモデルを選び、三角形を減らし、当たり判定を作って、別の名前で保存する。</summary>
internal sealed class DccModelOptimizeView:UserControl{
    private const int PictureSize=480;
    private const int MostDrawn=300_000;
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly DccOptimizeActions Actions;
    private readonly DccRecipeBar Bar;
    private readonly DccPaneWork Listing;
    private readonly DccPaneWork Working;
    private readonly Button SourceButton;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel Options=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Results=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note(T("軽くするモデルを選んでください。元のモデルは変えません。","Choose a model to optimize. The original is not changed.","Elige un modelo para aligerar. El original no cambia.","请选择要减面的模型。原模型不会改变。","경량화할 모델을 선택하세요. 원본은 바뀌지 않습니다."));
    private readonly DccShapeCamera Camera=new();
    private DccModelOptimizeRecipe Recipe=Fresh();
    private DccOptimizedModel? Result;
    private DccMeshData? Before;
    private DccMeshData? After;
    private DccMeshData? Collision;
    private bool ShowCollision;
    private bool Turning;
    private bool Waiting;
    private Vector2 LastPlace;
    private IReadOnlyList<(string Path,DccModelSize? Size)> Found=[];

    internal DccModelOptimizeView(Action<string> Notify,Func<string> GameDirectory,DccOptimizeActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.Actions)=(Notify,GameDirectory,Actions);
        this.Listing=new(Notify);
        this.Working=new(Notify);
        this.Bar=new(T("軽くする設定","Optimize settings","Ajustes de aligerado","减面设置","경량화 설정"),GameDirectory,DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,T("軽いモデル","Light model","Modelo ligero","轻量模型","경량 모델"),this.Load,()=>this.Open(Fresh()),Notify);
        this.SourceButton=Ui.Button("cube",T("モデルを選ぶ","Choose model","Elegir modelo","选择模型","모델 선택"));
        this.SourceButton.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,this.PickModel);
        var Host=new Border{Background=Ui.Brush("UiVoid"),Child=this.Preview};
        Host.PointerPressed+=(_,Args)=>{
            this.Turning=Host.CapturePointer(Args.Pointer);
            this.LastPlace=this.PlaceOf(Args);
        };
        Host.PointerMoved+=(_,Args)=>{
            if(!this.Turning){return;}
            var Place=this.PlaceOf(Args);
            this.Camera.Turn(Place.X-this.LastPlace.X,Place.Y-this.LastPlace.Y);
            this.LastPlace=Place;
            this.RenderSoon();
        };
        Host.PointerReleased+=(_,_)=>this.Turning=false;
        Host.PointerCaptureLost+=(_,_)=>this.Turning=false;
        var Side=new StackPanel{Spacing=UiScale.Gap};
        Side.Children.Add(this.Bar);
        Side.Children.Add(this.Options);
        Side.Children.Add(this.Results);
        this.Content=DccPaneParts.Layout([..Tabs,this.SourceButton,Ui.PrimaryButton("run",T("軽くする","Optimize","Aligerar","减面","경량화"),()=>DccRecipeBar.Attempt(Notify,this.Run)),Ui.Button("save",T("保存","Save","Guardar","保存","저장"),()=>this.Save("")),Ui.Button("plus",T("保存＋シーンに置く","Save + place","Guardar + colocar","保存并放入场景","저장+씬에 배치"),()=>this.Save("place")),Ui.Button("asset",T("保存＋元と差し替える","Save + replace","Guardar + sustituir","保存并替换原件","저장+원본 교체"),()=>this.Save("swap"))],Host,Side,UiScale.Size(270),this.Summary);
        DccPaneParts.RedrawWhenResized(this.Preview,this.Render);
        this.Show();
    }

    private static DccModelOptimizeRecipe Fresh()=>new(){Name=T("軽いモデル","Light model","Modelo ligero","轻量模型","경량 모델")};

    private Vector2 PlaceOf(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs Args){
        var At=Args.GetCurrentPoint(this.Preview).Position;
        var Size=Math.Max(1,this.Preview.ActualHeight);
        return new((float)(At.X/Size),(float)(At.Y/Size));
    }

    private void Load(string Json)=>this.Open(DccModelOptimizeRecipe.ReadJson(Json));

    private void Open(DccModelOptimizeRecipe Next){
        this.Recipe=Next;
        this.DropResult();
        this.Before=null;
        this.Show();
        if(Next.Source.Length>0){this.Run();}
    }

    private void Edited(){
        this.Bar.MarkChanged();
        this.DropResult();
        this.Summary.Text=T("設定を変えました。「軽くする」で作り直します。","Settings changed. Press \"Optimize\" to rebuild.","Ajustes cambiados. Pulsa \"Aligerar\" para rehacer.","设置已更改。按“减面”重新生成。","설정을 바꿨습니다. \"경량화\"로 다시 만듭니다.");
        this.RenderSoon();
    }

    private void DropResult(){
        this.Working.Forget();
        (this.Result,this.After,this.Collision)=(null,null,null);
        this.Results.Children.Clear();
    }

    private void Show(){
        var Name=T("モデルを選ぶ","Choose model","Elegir modelo","选择模型","모델 선택");
        if(this.Recipe.Source.Length>0){Name=Path.GetFileName(this.Recipe.Source);}
        Ui.SetLabel(this.SourceButton,Name);
        ToolTipService.SetToolTip(this.SourceButton,this.Recipe.Source.Length>0?this.Recipe.Source:T("ゲームにある GLB から選びます","Choose from the GLB files in the game","Elige entre los GLB del juego","从游戏中的 GLB 中选择","게임의 GLB에서 선택합니다"));
        this.Options.Children.Clear();
        this.Options.Children.Add(DccPaneParts.Slider(T("残す三角形 (%)","Triangles to keep (%)","Triángulos a conservar (%)","保留三角形 (%)","남길 삼각형 (%)"),2,100,1,this.Recipe.Ratio*100f,Value=>{this.Recipe.Ratio=Value/100f;this.Edited();}));
        this.Options.Children.Add(DccPaneParts.Check(T("当たり判定のモデルも作る","Also make a collision model","Crear también modelo de colisión","同时生成碰撞模型","충돌 모델도 만들기"),this.Recipe.CollisionTriangles>0,Value=>{
            this.Recipe.CollisionTriangles=Value?200:0;
            this.Edited();
            this.Show();
        }));
        if(this.Recipe.CollisionTriangles>0){this.Options.Children.Add(DccPaneParts.Number(T("当たり判定の三角形の上限","Max collision triangles","Máx. triángulos de colisión","碰撞三角形上限","충돌 삼각형 상한"),this.Recipe.CollisionTriangles,12,20000,Value=>{
            // 欄を作った直後にも、同じ値で知らせが来る
            if(Value==this.Recipe.CollisionTriangles){return;}
            this.Recipe.CollisionTriangles=Value;
            this.Edited();
        }));}
        this.Options.Children.Add(DccPaneParts.Check(T("右の絵を当たり判定にする","Show collision on the right","Ver colisión a la derecha","右图显示碰撞体","오른쪽 그림에 충돌체 표시"),this.ShowCollision,Value=>{this.ShowCollision=Value;this.Render();}));
        this.Options.Children.Add(DccPaneParts.Note(T("左が元、右が軽くした後です。ドラッグで向きを変えます。","Left: original; right: optimized. Drag to rotate.","Izquierda: original; derecha: aligerado. Arrastra para girar.","左为原模型，右为减面后。拖动可旋转。","왼쪽은 원본, 오른쪽은 경량화 후입니다. 드래그해 회전합니다.")));
        this.Render();
    }

    /// <summary>ゲームにあるモデルを調べ直す。</summary>
    internal void ListModels(){
        if(!DccRecipeBar.Attempt(this.Notify,()=>_=this.GameDirectory())){return;}
        var Directory=this.GameDirectory();
        this.Listing.Run(()=>Measure(Directory),Items=>{
            this.Found=Items;
            if(this.Recipe.Source.Length>0){return;}
            if(Items.Count==0){this.Summary.Text=T("ゲームに GLB のモデルがありません。先にモデルを入れてください。","The game has no GLB models. Add a model first.","El juego no tiene modelos GLB. Añade uno primero.","游戏中没有 GLB 模型。请先放入模型。","게임에 GLB 모델이 없습니다. 먼저 모델을 넣으세요.");}
            else{this.Summary.Text=T($"ゲームに GLB が {Items.Count} 個あります。いちばん重いのは {Items[0].Path}（{SizeText(Items[0].Size)}）です。",$"The game has {Items.Count} GLB files. The heaviest is {Items[0].Path} ({SizeText(Items[0].Size)}).",$"El juego tiene {Items.Count} GLB. El más pesado es {Items[0].Path} ({SizeText(Items[0].Size)}).",$"游戏中有 {Items.Count} 个 GLB。最重的是 {Items[0].Path}（{SizeText(Items[0].Size)}）。",$"게임에 GLB가 {Items.Count}개 있습니다. 가장 무거운 것은 {Items[0].Path}({SizeText(Items[0].Size)})입니다.");}
        });
    }

    private static List<(string Path,DccModelSize? Size)> Measure(string GameDirectory){
        var Result=new List<(string Path,DccModelSize? Size)>();
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,".glb")){
            try{
                Result.Add((Item,DccModelOptimizer.MeasureFile(Path.Combine(GameDirectory,Item))));
            }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                Result.Add((Item,null));
            }
        }
        return [..Result.OrderByDescending(static Item=>Item.Size?.Triangles??-1)];
    }

    private static string SizeText(DccModelSize? Size){
        if(Size==null){return T("読めません","Unreadable","No legible","无法读取","읽을 수 없음");}
        return T($"{Size.Triangles:N0} 三角形、{DccModelText.Size(Size.Bytes)}",$"{Size.Triangles:N0} triangles, {DccModelText.Size(Size.Bytes)}",$"{Size.Triangles:N0} triángulos, {DccModelText.Size(Size.Bytes)}",$"{Size.Triangles:N0} 个三角形，{DccModelText.Size(Size.Bytes)}",$"삼각형 {Size.Triangles:N0}개, {DccModelText.Size(Size.Bytes)}");
    }

    private void PickModel(){
        if(this.Found.Count==0){
            if(this.Listing.IsBusy){throw new InvalidOperationException(T("モデルを調べています。少し待ってください。","Scanning models. Please wait.","Examinando modelos. Espera un momento.","正在检查模型，请稍候。","모델을 조사 중입니다. 잠시 기다려 주세요."));}
            this.ListModels();
            throw new InvalidOperationException(T("ゲームに GLB のモデルがありません。","The game has no GLB models.","El juego no tiene modelos GLB.","游戏中没有 GLB 模型。","게임에 GLB 모델이 없습니다."));
        }
        DccPicker.Show(this.SourceButton,T("軽くするモデル（重い順）","Model to optimize (heaviest first)","Modelo a aligerar (más pesados primero)","要减面的模型（按大小）","경량화할 모델(무거운 순)"),"cube",[..this.Found.Select(static Item=>(T($"{Item.Path}（{SizeText(Item.Size)}）",$"{Item.Path} ({SizeText(Item.Size)})",$"{Item.Path} ({SizeText(Item.Size)})",$"{Item.Path}（{SizeText(Item.Size)}）",$"{Item.Path}({SizeText(Item.Size)})"),Item.Path,Item.Path))],this.Notify,Chosen=>{
            this.Recipe.Source=Chosen;
            this.Bar.StartAs(DccRecipeFiles.FreeName(this.GameDirectory(),DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,Path.GetFileNameWithoutExtension(Chosen)+T("_軽い","_light","_ligero","_轻量","_경량")));
            this.DropResult();
            this.Show();
            this.Run();
        });
    }

    private void Run(){
        if(this.Recipe.Source.Length==0){throw new InvalidOperationException(T("先にモデルを選んでください。","Choose a model first.","Elige primero un modelo.","请先选择模型。","먼저 모델을 선택하세요."));}
        var Full=Path.Combine(this.GameDirectory(),this.Recipe.Source);
        if(!File.Exists(Full)){throw new FileNotFoundException(T($"「{this.Recipe.Source}」がありません。モデルを選び直してください。",$"\"{this.Recipe.Source}\" not found. Choose the model again.",$"No existe \"{this.Recipe.Source}\". Vuelve a elegir el modelo.",$"找不到“{this.Recipe.Source}”。请重新选择模型。",$"\"{this.Recipe.Source}\"이(가) 없습니다. 모델을 다시 선택하세요."));}
        var (Ratio,Limit)=(this.Recipe.Ratio,this.Recipe.CollisionTriangles);
        this.DropResult();
        this.Summary.Text=T("軽くしています…","Optimizing…","Aligerando…","正在减面…","경량화 중…");
        this.Working.Run(()=>{
            var Made=DccModelOptimizer.Run(Full,Ratio,Limit);
            return (Made,Before:Shape(File.ReadAllBytes(Full),Path.GetDirectoryName(Full)!),After:Shape(Made.Glb,""),Collision:Made.Collision==null?null:Shape(Made.Collision,""));
        },Done=>{
            (this.Result,this.Before,this.After,this.Collision)=Done;
            this.ShowResult();
            this.Render();
        },()=>this.Summary.Text=T("軽くできませんでした。理由は下の行にあります。","Could not optimize. See the reason below.","No se pudo aligerar. El motivo está abajo.","减面失败。原因见下方。","경량화하지 못했습니다. 이유는 아래 줄에 있습니다."));
    }

    private void ShowResult(){
        var Done=this.Result!;
        this.Results.Children.Clear();
        void Row(string Icon,string Label,string Value)=>this.Results.Children.Add(Ui.Line(Icon,Label,Value));
        Row("cube",T("三角形","Triangles","Triángulos","三角形","삼각형"),$"{Done.Before.Triangles:N0} → {Done.After.Triangles:N0}");
        Row("target",T("頂点","Vertices","Vértices","顶点","정점"),$"{Done.Before.Vertices:N0} → {Done.After.Vertices:N0}");
        Row("layers",T("部分","Parts","Partes","部分","부분"),$"{Done.Before.Parts:N0} → {Done.After.Parts:N0}");
        Row("file",T("ファイル","File","Archivo","文件","파일"),$"{DccModelText.Size(Done.Before.Bytes)} → {DccModelText.Size(Done.After.Bytes)}");
        Row("sliders",T("面のずれの見積もり","Estimated surface error","Error de superficie estimado","表面偏差估计","표면 오차 추정"),$"{Done.Error*100f:0.##}%");
        if(Done.Collision!=null){Row("floor",T("当たり判定","Collision","Colisión","碰撞体","충돌"),T($"{Done.CollisionTriangles:N0} 三角形",$"{Done.CollisionTriangles:N0} triangles",$"{Done.CollisionTriangles:N0} triángulos",$"{Done.CollisionTriangles:N0} 个三角形",$"삼각형 {Done.CollisionTriangles:N0}개"));}
        foreach(var Note in Done.Notes.Distinct()){this.Results.Children.Add(DccPaneParts.Note(Note));}
        this.Summary.Text=DccModelText.Describe(Done);
    }

    private void Save(string After){
        this.Bar.Save(Name=>{
            if(this.Result is not {} Done){throw new InvalidOperationException(T("先に「軽くする」を押してください。","Press \"Optimize\" first.","Pulsa primero \"Aligerar\".","请先按“减面”。","먼저 \"경량화\"를 누르세요."));}
            this.Recipe.Name=Name;
            var Saved=this.Actions.Save(this.Recipe,Done);
            var Text=T($"保存しました · {Saved.ModelPath}",$"Saved · {Saved.ModelPath}",$"Guardado · {Saved.ModelPath}",$"已保存 · {Saved.ModelPath}",$"저장했습니다 · {Saved.ModelPath}");
            if(Saved.CollisionPath.Length>0){Text+=T($" と {Saved.CollisionPath}",$" and {Saved.CollisionPath}",$" y {Saved.CollisionPath}",$" 和 {Saved.CollisionPath}",$" 및 {Saved.CollisionPath}");}
            if(After=="place"){
                if(this.Actions.Place(this.Recipe,Saved)){Text+=T("。シーンに置きました。Ctrl+S でシーンも保存してください",". Placed in the scene. Press Ctrl+S to save the scene too",". Colocado en la escena. Guarda también la escena con Ctrl+S","。已放入场景。请按 Ctrl+S 同时保存场景",". 씬에 배치했습니다. Ctrl+S로 씬도 저장하세요");}
                else{Text+=T("。シーンを開いていないので、置いていません",". Not placed because no scene is open",". No se colocó porque no hay escena abierta","。未打开场景，因此未放置",". 씬을 열지 않아 배치하지 않았습니다");}
            }else if(After=="swap"){
                // 差し替えに失敗しても、保存した物は残る。次に保存できるように、失敗はここで文にする。
                try{
                    Text+=T($"。シーンの {this.Actions.Swap(this.Recipe,Saved)} 個を差し替えました。Ctrl+S でシーンも保存してください",$". Replaced {this.Actions.Swap(this.Recipe,Saved)} in the scene. Press Ctrl+S to save the scene too",$". Sustituidos en la escena: {this.Actions.Swap(this.Recipe,Saved)}. Guarda también la escena con Ctrl+S",$"。已替换场景中的 {this.Actions.Swap(this.Recipe,Saved)} 个。请按 Ctrl+S 同时保存场景",$". 씬의 {this.Actions.Swap(this.Recipe,Saved)}개를 교체했습니다. Ctrl+S로 씬도 저장하세요");
                }catch(InvalidOperationException Error){
                    Text=$"{Error.Message} · {Saved.ModelPath}";
                }
            }
            this.Summary.Text=Text;
            this.Notify(Text);
            this.ListModels();
        });
    }

    /// <summary>モデル全体を、絵にちょうど入る大きさの 1 つの形にする。</summary>
    private static DccMeshData Shape(byte[] Glb,string Folder){
        var Model=DccCharacterModel.Parse(Glb,Folder);
        var (Low,High)=(new Vector3(float.MaxValue),new Vector3(float.MinValue));
        foreach(var Place in Model.Parts.SelectMany(static Part=>Part.Positions)){(Low,High)=(Vector3.Min(Low,Place),Vector3.Max(High,Place));}
        var (Center,Length)=((Low+High)/2f,Math.Max((High-Low).Length(),1e-6f));
        var (Positions,Normals,Uvs,Indices)=(new List<Vector3>(),new List<Vector3>(),new List<Vector2>(),new List<int>());
        foreach(var Part in Model.Parts){
            var Start=Positions.Count;
            Positions.AddRange(Part.Positions.Select(Place=>(Place-Center)*(2.4f/Length)));
            Normals.AddRange(Part.Normals);
            Uvs.AddRange(new Vector2[Part.Positions.Length]);
            Indices.AddRange(Part.Indices.Select(Index=>Start+Index));
        }
        return new(){Positions=[..Positions],Normals=[..Normals],Uvs=[..Uvs],Indices=[..Indices]};
    }

    private void RenderSoon(){
        if(this.Waiting){return;}
        this.Waiting=this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            this.Waiting=false;
            this.Render();
        });
    }

    private void Render(){
        using var Bitmap=DccPreview.Bitmap(this.Preview,PictureSize*2,PictureSize);
        var Right=this.After;
        var Name=T("軽くした後","Optimized","Aligerado","减面后","경량화 후");
        if(this.ShowCollision){(Right,Name)=(this.Collision,T("当たり判定","Collision","Colisión","碰撞体","충돌"));}
        DccMeshPicture.DrawSmooth(Bitmap,Bitmap.Width/(float)(PictureSize*2),Canvas=>{
            Canvas.Clear(new SKColor(15,14,20));
            this.Draw(Canvas,0,T("元","Original","Original","原模型","원본"),this.Before);
            this.Draw(Canvas,PictureSize,Name,Right);
        });
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
    }

    private void Draw(SKCanvas Canvas,int Left,string Name,DccMeshData? Mesh){
        using var Font=StudioPage.MakeUiFont(15);
        using var Ink=new SKPaint{Color=new SKColor(190,186,205),IsAntialias=true};
        var Text=Name;
        if(Mesh!=null){
            Text+=T($"　{Mesh.TriangleCount:N0} 三角形",$"  {Mesh.TriangleCount:N0} triangles",$"  {Mesh.TriangleCount:N0} triángulos",$"　{Mesh.TriangleCount:N0} 个三角形",$"  삼각형 {Mesh.TriangleCount:N0}개");
            if(Mesh.TriangleCount>MostDrawn){Text+=T("（多いので、絵は出しません）"," (too many to draw)"," (demasiados para dibujar)","（数量过多，不显示图像）","(많아서 그림은 표시하지 않음)");}
            else{
                DccMeshPicture.Draw(Canvas,Mesh,Vector3.Zero,this.Camera.Forward,Point=>{
                    var (At,Depth)=this.Camera.Project(Point);
                    return (new SKPoint(Left+At.X*PictureSize,At.Y*PictureSize),Depth);
                });
            }
        }else if(Left>0&&this.ShowCollision&&this.Result!=null){Text+=T("　作っていません","  Not made","  Sin crear","　未生成","  만들지 않음");}
        Canvas.DrawText(Text,Left+10,22,SKTextAlign.Left,Font,Ink);
    }
}
