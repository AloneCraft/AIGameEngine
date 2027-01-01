using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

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
        this.RecordDccHistory("Optimize",$"モデルを軽くした: {Recipe.Name}（三角形 {Result.Before.Triangles:N0} → {Result.After.Triangles:N0}）","Author",new Dictionary<string,string>{["LastAsset"]=Saved.ModelPath,["Source"]=Recipe.Source});
        return Saved;
    }

    private bool PlaceOptimizedModel(DccModelOptimizeRecipe Recipe,DccSavedModel Saved)=>
        this.PlaceInOpenScene(Recipe.Name,Saved.ModelPath,Scene=>SceneEditing.PlaceWithCollision(Scene,Recipe.Name,Saved.ModelPath,Saved.CollisionPath));

    /// <returns>差し替えた物の数。</returns>
    private int SwapOptimizedModel(DccModelOptimizeRecipe Recipe,DccSavedModel Saved){
        var Count=0;
        var Placed=this.PlaceInOpenScene(Recipe.Name+" への差し替え",Saved.ModelPath,Scene=>{
            (var Text,Count)=SceneEditing.SwapModel(Scene,Recipe.Source,Saved.ModelPath,Saved.CollisionPath);
            if(Count==0){throw new InvalidOperationException($"保存はしました。開いているシーンは「{Recipe.Source}」を使っていないので、差し替えていません。");}
            return (Text,this.ActiveNodeId??"");
        });
        if(!Placed){throw new InvalidOperationException("保存はしました。シーンを開いていないので、差し替えていません。");}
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

    private IEnumerable<ToggleButton> Tabs(int Shown)=>DccPaneTabs.Make(Shown,Next=>this.SetDependencyMode(Next==1),("cube","モデルを軽くする"),("flow","素材の整理"));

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
    private readonly TextBlock Summary=DccPaneParts.Note("軽くするモデルを選んでください。元のモデルは変えません。");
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
        this.Bar=new("軽くする設定",GameDirectory,DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,"軽いモデル",this.Load,()=>this.Open(Fresh()),Notify);
        this.SourceButton=Ui.Button("cube","モデルを選ぶ");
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
        this.Content=DccPaneParts.Layout([..Tabs,this.SourceButton,Ui.PrimaryButton("run","軽くする",()=>DccRecipeBar.Attempt(Notify,this.Run)),Ui.Button("save","保存",()=>this.Save("")),Ui.Button("plus","保存＋シーンに置く",()=>this.Save("place")),Ui.Button("asset","保存＋元と差し替える",()=>this.Save("swap"))],Host,Side,UiScale.Size(270),this.Summary);
        DccPaneParts.RedrawWhenResized(this.Preview,this.Render);
        this.Show();
    }

    private static DccModelOptimizeRecipe Fresh()=>new(){Name="軽いモデル"};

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
        this.Summary.Text="設定を変えました。「軽くする」で作り直します。";
        this.RenderSoon();
    }

    private void DropResult(){
        this.Working.Forget();
        (this.Result,this.After,this.Collision)=(null,null,null);
        this.Results.Children.Clear();
    }

    private void Show(){
        var Name="モデルを選ぶ";
        if(this.Recipe.Source.Length>0){Name=Path.GetFileName(this.Recipe.Source);}
        Ui.SetLabel(this.SourceButton,Name);
        ToolTipService.SetToolTip(this.SourceButton,this.Recipe.Source.Length>0?this.Recipe.Source:"ゲームにある GLB から選びます");
        this.Options.Children.Clear();
        this.Options.Children.Add(DccPaneParts.Slider("残す三角形 (%)",2,100,1,this.Recipe.Ratio*100f,Value=>{this.Recipe.Ratio=Value/100f;this.Edited();}));
        this.Options.Children.Add(DccPaneParts.Check("当たり判定のモデルも作る",this.Recipe.CollisionTriangles>0,Value=>{
            this.Recipe.CollisionTriangles=Value?200:0;
            this.Edited();
            this.Show();
        }));
        if(this.Recipe.CollisionTriangles>0){this.Options.Children.Add(DccPaneParts.Number("当たり判定の三角形の上限",this.Recipe.CollisionTriangles,12,20000,Value=>{
            // 欄を作った直後にも、同じ値で知らせが来る
            if(Value==this.Recipe.CollisionTriangles){return;}
            this.Recipe.CollisionTriangles=Value;
            this.Edited();
        }));}
        this.Options.Children.Add(DccPaneParts.Check("右の絵を当たり判定にする",this.ShowCollision,Value=>{this.ShowCollision=Value;this.Render();}));
        this.Options.Children.Add(DccPaneParts.Note("左が元、右が軽くした後です。ドラッグで向きを変えます。"));
        this.Render();
    }

    /// <summary>ゲームにあるモデルを調べ直す。</summary>
    internal void ListModels(){
        if(!DccRecipeBar.Attempt(this.Notify,()=>_=this.GameDirectory())){return;}
        var Directory=this.GameDirectory();
        this.Listing.Run(()=>Measure(Directory),Items=>{
            this.Found=Items;
            if(this.Recipe.Source.Length>0){return;}
            if(Items.Count==0){this.Summary.Text="ゲームに GLB のモデルがありません。先にモデルを入れてください。";}
            else{this.Summary.Text=$"ゲームに GLB が {Items.Count} 個あります。いちばん重いのは {Items[0].Path}（{SizeText(Items[0].Size)}）です。";}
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
        if(Size==null){return "読めません";}
        return $"{Size.Triangles:N0} 三角形、{DccModelText.Size(Size.Bytes)}";
    }

    private void PickModel(){
        if(this.Found.Count==0){
            if(this.Listing.IsBusy){throw new InvalidOperationException("モデルを調べています。少し待ってください。");}
            this.ListModels();
            throw new InvalidOperationException("ゲームに GLB のモデルがありません。");
        }
        DccPicker.Show(this.SourceButton,"軽くするモデル（重い順）","cube",[..this.Found.Select(static Item=>($"{Item.Path}（{SizeText(Item.Size)}）",Item.Path,Item.Path))],this.Notify,Chosen=>{
            this.Recipe.Source=Chosen;
            this.Bar.StartAs(DccRecipeFiles.FreeName(this.GameDirectory(),DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,Path.GetFileNameWithoutExtension(Chosen)+"_軽い"));
            this.DropResult();
            this.Show();
            this.Run();
        });
    }

    private void Run(){
        if(this.Recipe.Source.Length==0){throw new InvalidOperationException("先にモデルを選んでください。");}
        var Full=Path.Combine(this.GameDirectory(),this.Recipe.Source);
        if(!File.Exists(Full)){throw new FileNotFoundException($"「{this.Recipe.Source}」がありません。モデルを選び直してください。");}
        var (Ratio,Limit)=(this.Recipe.Ratio,this.Recipe.CollisionTriangles);
        this.DropResult();
        this.Summary.Text="軽くしています…";
        this.Working.Run(()=>{
            var Made=DccModelOptimizer.Run(Full,Ratio,Limit);
            return (Made,Before:Shape(File.ReadAllBytes(Full),Path.GetDirectoryName(Full)!),After:Shape(Made.Glb,""),Collision:Made.Collision==null?null:Shape(Made.Collision,""));
        },Done=>{
            (this.Result,this.Before,this.After,this.Collision)=Done;
            this.ShowResult();
            this.Render();
        },()=>this.Summary.Text="軽くできませんでした。理由は下の行にあります。");
    }

    private void ShowResult(){
        var Done=this.Result!;
        this.Results.Children.Clear();
        void Row(string Icon,string Label,string Value)=>this.Results.Children.Add(Ui.Line(Icon,Label,Value));
        Row("cube","三角形",$"{Done.Before.Triangles:N0} → {Done.After.Triangles:N0}");
        Row("target","頂点",$"{Done.Before.Vertices:N0} → {Done.After.Vertices:N0}");
        Row("layers","部分",$"{Done.Before.Parts:N0} → {Done.After.Parts:N0}");
        Row("file","ファイル",$"{DccModelText.Size(Done.Before.Bytes)} → {DccModelText.Size(Done.After.Bytes)}");
        Row("sliders","面のずれの見積もり",$"{Done.Error*100f:0.##}%");
        if(Done.Collision!=null){Row("floor","当たり判定",$"{Done.CollisionTriangles:N0} 三角形");}
        foreach(var Note in Done.Notes.Distinct()){this.Results.Children.Add(DccPaneParts.Note(Note));}
        this.Summary.Text=DccModelText.Describe(Done);
    }

    private void Save(string After){
        this.Bar.Save(Name=>{
            if(this.Result is not {} Done){throw new InvalidOperationException("先に「軽くする」を押してください。");}
            this.Recipe.Name=Name;
            var Saved=this.Actions.Save(this.Recipe,Done);
            var Text=$"保存しました · {Saved.ModelPath}";
            if(Saved.CollisionPath.Length>0){Text+=$" と {Saved.CollisionPath}";}
            if(After=="place"){
                if(this.Actions.Place(this.Recipe,Saved)){Text+="。シーンに置きました。Ctrl+S でシーンも保存してください";}
                else{Text+="。シーンを開いていないので、置いていません";}
            }else if(After=="swap"){
                // 差し替えに失敗しても、保存した物は残る。次に保存できるように、失敗はここで文にする。
                try{
                    Text+=$"。シーンの {this.Actions.Swap(this.Recipe,Saved)} 個を差し替えました。Ctrl+S でシーンも保存してください";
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
        var Name="軽くした後";
        if(this.ShowCollision){(Right,Name)=(this.Collision,"当たり判定");}
        DccMeshPicture.DrawSmooth(Bitmap,Bitmap.Width/(float)(PictureSize*2),Canvas=>{
            Canvas.Clear(new SKColor(15,14,20));
            this.Draw(Canvas,0,"元",this.Before);
            this.Draw(Canvas,PictureSize,Name,Right);
        });
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
    }

    private void Draw(SKCanvas Canvas,int Left,string Name,DccMeshData? Mesh){
        using var Font=StudioPage.MakeUiFont(15);
        using var Ink=new SKPaint{Color=new SKColor(190,186,205),IsAntialias=true};
        var Text=Name;
        if(Mesh!=null){
            Text+=$"　{Mesh.TriangleCount:N0} 三角形";
            if(Mesh.TriangleCount>MostDrawn){Text+="（多いので、絵は出しません）";}
            else{
                DccMeshPicture.Draw(Canvas,Mesh,Vector3.Zero,this.Camera.Forward,Point=>{
                    var (At,Depth)=this.Camera.Project(Point);
                    return (new SKPoint(Left+At.X*PictureSize,At.Y*PictureSize),Depth);
                });
            }
        }else if(Left>0&&this.ShowCollision&&this.Result!=null){Text+="　作っていません";}
        Canvas.DrawText(Text,Left+10,22,SKTextAlign.Left,Font,Ink);
    }
}
