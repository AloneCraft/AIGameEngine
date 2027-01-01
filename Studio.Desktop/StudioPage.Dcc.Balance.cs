using System.Globalization;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private DccSavedAssetResult SaveBalanceToAssets(DccBalanceRecipe Recipe){
        var Saved=DccAssetBridge.SaveBalanceAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Balance","バランスの設定を保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    /// <summary>計算の値を、ゲームのデータへ書き戻す。編集中のファイルは、先に保存する。</summary>
    private IReadOnlyList<DccBalanceChange> WriteBalanceToGame(DccBalanceRecipe Recipe){
        this.SavePending();
        var Changes=new DccBalanceLink(this.CurrentGameDirectory()).WriteBack(Recipe);
        string[] Files=[..Changes.Select(static Change=>Change.Source[..Change.Source.LastIndexOf('#')]).Distinct()];
        if(this.Game is {} Name&&this.Current is {} Shown&&Files.Contains(Shown.Path,StringComparer.OrdinalIgnoreCase)){this.Display(this.Workspace.Read(Name,Shown.Path));}
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Balance",$"ゲームのデータへ書き戻した: {Recipe.Name}（{Changes.Count} か所）","Author",new Dictionary<string,string>{
            ["Changes"]=string.Join("\n",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Source}: {Change.Before} → {Change.After}")))
        });
        return Changes;
    }
}

/// <param name="Write">ゲームのデータへ書き戻し、変えた所を返す。</param>
internal sealed record DccBalanceActions(Func<DccBalanceRecipe,DccSavedAssetResult> Save,Func<DccBalanceRecipe,IReadOnlyList<DccBalanceChange>> Write);

/// <summary>ゲームのデータの値で模擬の戦いを計算し、値を調整して、ゲームのデータへ書き戻す。</summary>
internal sealed class DccBalanceView:UserControl{
    private static readonly (string Label,string Key)[] Samples=[("見本: やさしい","casual"),("見本: 標準","standard"),("見本: 難しい","hardcore")];
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly DccBalanceActions Actions;
    private readonly DccRecipeBar Bar;
    private readonly StackPanel Results=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Table=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Proposal=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note("");
    private DccBalanceRecipe Recipe=DccBalanceRecipe.CreatePreset("standard","バランス");
    private DccBalanceRecipe? Tuned;
    private DccBalanceRecipe? BeforeTune;
    private IReadOnlyList<string> Problems=[];
    private int TestLevel=5;
    private bool Edited;
    private bool Started;

    internal DccBalanceView(Action<string> Notify,Func<string> GameDirectory,DccBalanceActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.Actions)=(Notify,GameDirectory,Actions);
        this.Bar=new("バランスの設定",GameDirectory,DccBalanceRecipe.Folder,DccBalanceRecipe.Suffix,"バランス",Json=>this.Open(DccBalanceRecipe.ReadJson(Json)),this.StartFromGame,Notify);
        var Reload=Ui.Button("asset","ゲームから読み直す");
        Reload.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>{
            if(!this.Edited){this.ReadGame();}
            else{DccAsk.Show(Reload,"変えた値を捨てて、ゲームのデータの値に戻しますか？","読み直す",Notify,this.ReadGame);}
        });
        var Write=Ui.Button("export","ゲームへ書き戻す");
        Write.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>this.AskWrite(Write));
        var Main=new StackPanel{Spacing=UiScale.Gap};
        Main.Children.Add(this.Results);
        Main.Children.Add(this.Proposal);
        Main.Children.Add(this.Table);
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Main};
        this.Content=DccPaneParts.Layout([..Tabs,Reload,Ui.PrimaryButton("spark","調整の案を出す",()=>DccRecipeBar.Attempt(Notify,this.Tune)),Write,Ui.Button("save","設定を保存",this.Save)],Body,this.Side,UiScale.Size(270),this.Summary);
    }

    /// <summary>初めて見せるときに、ゲームのデータと仮に結び付ける。2 回目からは、続きのまま出す。</summary>
    internal void Begin(){
        if(this.Started){return;}
        this.Started=DccRecipeBar.Attempt(this.Notify,this.StartFromGame);
    }

    private void StartFromGame(){
        var Made=DccBalanceRecipe.CreatePreset("standard","バランス");
        new DccBalanceLink(this.GameDirectory()).Suggest(Made);
        this.Recipe=Made;
        this.ReadGame();
    }

    /// <summary>保存した値のまま開く。まだ書き戻していない調整を、ゲームの値で消さない。</summary>
    private void Open(DccBalanceRecipe Saved){
        this.Recipe=Saved;
        this.Problems=new DccBalanceLink(this.GameDirectory()).Read(Saved.Copy());
        (this.Tuned,this.BeforeTune)=(null,null);
        this.Edited=this.GameChanges().Count>0;
        this.ShowAll();
    }

    private void ReadGame(){
        this.Problems=new DccBalanceLink(this.GameDirectory()).Read(this.Recipe);
        (this.Tuned,this.BeforeTune,this.Edited)=(null,null,false);
        this.ShowAll();
        this.Notify(this.SourceText());
    }

    private int ReadCount=>this.Recipe.Sources.Count-this.Problems.Count;

    private string SourceText(){
        if(this.Recipe.Sources.Count==0){return "見本の数値です。このゲームのデータとは結び付いていません。";}
        return $"{this.ReadCount} 個の値を、ゲームのデータと結び付けています。残りの {DccBalanceValues.All.Count-this.ReadCount} 個は、打ち込んだ値か見本の値です。";
    }

    private void Changed(){
        this.Edited=true;
        this.Tuned=null;
        this.Bar.MarkChanged();
        this.ShowResults();
        this.ShowProposal();
    }

    private void ShowAll(){
        this.ShowSide();
        this.ShowTable();
        this.ShowResults();
        this.ShowProposal();
    }

    private void ShowSide(){
        var Items=this.Side.Children;
        Items.Clear();
        Items.Add(this.Bar);
        Items.Add(DccPaneParts.Slider("調べるレベル",1,20,1,this.TestLevel,Value=>{
            this.TestLevel=(int)MathF.Round(Value);
            this.Tuned=null;
            this.ShowResults();
            this.ShowProposal();
        }));
        foreach(var (Label,Key) in Samples){
            var Made=Ui.Button("sliders",Label+" の値にする");
            Made.HorizontalAlignment=HorizontalAlignment.Stretch;
            Made.Click+=(_,_)=>DccAsk.Show(Made,"全部の値を見本に替えますか？ ゲームのデータは変えません。今の値は、保存していなければ消えます。","見本に替える",this.Notify,()=>{
                var Links=this.Recipe.Sources;
                this.Recipe=DccBalanceRecipe.CreatePreset(Key,this.Bar.AssetName);
                this.Recipe.Sources=Links;
                this.Problems=[];
                this.BeforeTune=null;
                this.ShowTable();
                this.Changed();
            });
            Items.Add(Made);
        }
        Items.Add(Ui.Line("info","計算の前提"));
        Items.Add(DccPaneParts.Note(DccBalanceSimulator.Assumptions));
    }

    private void ShowResults()=>DccRecipeBar.Attempt(this.Notify,()=>{
        var Items=this.Results.Children;
        Items.Clear();
        var Found=DccBalanceSimulator.SimulateBattles(this.Recipe,this.TestLevel);
        var (Icon,Verdict)=("error","目安の外");
        if(Found.IsBalanced){(Icon,Verdict)=("ok","目安の中");}
        if(this.Recipe.Sources.Count==0){Items.Add(Ui.Line("info","【見本の数値】このゲームの結果ではありません。下の表で、ゲームのデータと結び付けてください。"));}
        foreach(var Problem in this.Problems){Items.Add(DccPaneParts.Note("読めませんでした。"+Problem));}
        Items.Add(Ui.Line(Icon,$"レベル {Found.TestLevel} で {Found.BattleCount} 回の計算: 勝つ割合 {Found.WinRate*100f:0.#}%",Verdict));
        if(Found.Wins>0){
            Items.Add(DccPaneParts.Note($"倒す時間の平均 {Found.AverageKillSeconds:0.0} 秒、勝った時に残る HP の平均 {Found.AverageRemainingHpRatio*100f:0.#}%、珍しい物は 100 回に {Found.ExpectedRareDropsPer100:0.#} 個"));
        }else{
            Items.Add(DccPaneParts.Note("1 回も勝てないので、倒す時間と残る HP は出せません。"));
        }
        foreach(var Level in new[]{1,5,10,15,20}){
            if(Level>Found.Curves.Count){continue;}
            var Point=Found.Curves[Level-1];
            Items.Add(Ui.Line(null,$"レベル {Level}",$"自分 HP {Point.PlayerHp:0} 攻撃 {Point.PlayerAttack:0} / 敵 HP {Point.EnemyHp:0} 攻撃 {Point.EnemyAttack:0}"));
        }
        this.Summary.Text=this.SourceText()+Found.Summary+"。";
    });

    private void ShowTable(){
        var Items=this.Table.Children;
        Items.Clear();
        Items.Add(Ui.Line("sliders","計算に使う値","右のボタンで、ゲームのデータの項目と結び付けます"));
        foreach(var Value in DccBalanceValues.All){
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(150))});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(100))});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.Children.Add(new TextBlock{Text=Value.Label,VerticalAlignment=VerticalAlignment.Center,FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub")});
            var Box=DccAsk.Number(Math.Round((double)Value.Get(this.Recipe),4),Value.Min,Value.Max,Step(Value),Next=>{
                // 欄を作った直後にも、同じ値で知らせが来る
                if(Next==Math.Round((double)Value.Get(this.Recipe),4)){return;}
                Value.Set(this.Recipe,(float)Next);
                this.Changed();
            });
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Box,Value.Label);
            Grid.SetColumn(Box,1);
            Row.Children.Add(Box);
            var Linked=this.Recipe.Sources.TryGetValue(Value.Key,out var Source);
            var Link=Ui.Button("asset","（結び付けていない）");
            if(Linked){
                Ui.SetLabel(Link,Source![(Source!.LastIndexOf('/')+1)..]);
                ToolTipService.SetToolTip(Link,Source);
            }
            Link.HorizontalAlignment=HorizontalAlignment.Stretch;
            Link.Click+=(_,_)=>DccRecipeBar.Attempt(this.Notify,()=>this.PickSource(Link,Value));
            Grid.SetColumn(Link,2);
            Row.Children.Add(Link);
            Items.Add(Row);
        }
    }

    private static double Step(DccBalanceValue Value){
        if(Value.Max<=1f){return 0.01;}
        if(Value.Max<=60f){return 0.05;}
        return 1;
    }

    private void PickSource(FrameworkElement Anchor,DccBalanceValue Value){
        var Problems=new List<string>();
        var Found=new DccBalanceLink(this.GameDirectory()).Candidates(Problems);
        if(Found.Count==0){throw new InvalidOperationException("ゲームのデータ（.cgeasset）に、数の項目がありません。"+string.Join("",Problems));}
        DccPicker.Show(Anchor,$"「{Value.Label}」に使う項目","asset",
            [("結び付けない（打ち込んだ値を使う）","",""),..Found.Select(static Item=>($"{Item.Source}　= {Item.Number.Value.ToString(CultureInfo.InvariantCulture)}","",Item.Source))],this.Notify,Chosen=>{
                if(Chosen.Length==0){this.Recipe.Sources.Remove(Value.Key);}
                else{
                    var Number=(float)Found.First(Item=>Item.Source==Chosen).Number.Value;
                    if(!(Number>=Value.Min&&Number<=Value.Max)){throw new InvalidOperationException($"{Number:0.###} は「{Value.Label}」に使えません。{Value.Min:0.##}～{Value.Max:#,0.##} の項目を選んでください。");}
                    this.Recipe.Sources[Value.Key]=Chosen;
                    Value.Set(this.Recipe,Number);
                }
                this.Problems=[];
                this.ShowTable();
                this.Changed();
            });
    }

    /// <summary>今の値は変えずに、案だけを出す。</summary>
    private void Tune(){
        var Next=this.Recipe.Copy();
        var Report=DccBalanceSimulator.AutoTune(Next,this.TestLevel);
        if(DccBalanceValues.All.All(Value=>Value.Get(Next)==Value.Get(this.Recipe))){
            this.Notify("目安の中なので、変える案はありません。");
            return;
        }
        this.Tuned=Next;
        this.ShowProposal();
        this.Notify("案を出しました。まだ値は変えていません。"+Report.Summary);
    }

    private void ShowProposal(){
        var Items=this.Proposal.Children;
        Items.Clear();
        if(this.Tuned is {} Next){
            Items.Add(Ui.Line("spark","調整の案（まだ使っていません）"));
            foreach(var Value in DccBalanceValues.All.Where(Value=>Value.Get(Next)!=Value.Get(this.Recipe))){Items.Add(Ui.Line(null,Value.Label,$"{Value.Get(this.Recipe):0.##} → {Value.Get(Next):0.##}"));}
            Items.Add(DccPaneParts.Note("案での結果: "+DccBalanceSimulator.SimulateBattles(Next,this.TestLevel).Summary));
            Items.Add(DccPaneParts.Pairs(Ui.Button("ok","案を使う",()=>{
                this.BeforeTune=this.Recipe;
                this.Recipe=Next;
                this.ShowTable();
                this.Changed();
            }),Ui.Button("close","案を捨てる",()=>{
                this.Tuned=null;
                this.ShowProposal();
            })));
        }else if(this.BeforeTune is {} Old){
            Items.Add(Ui.Button("undo","案を使う前の値に戻す",()=>{
                this.Recipe=Old;
                this.BeforeTune=null;
                this.ShowTable();
                this.Changed();
            }));
        }
        DccRecipeBar.Attempt(this.Notify,()=>{
            var Changes=this.GameChanges();
            if(Changes.Count==0){return;}
            Items.Add(Ui.Line("export","ゲームのデータと違う所","「ゲームへ書き戻す」で反映します"));
            foreach(var Change in Changes){Items.Add(Ui.Line(null,Change.Label,ChangeText(Change)));}
        });
    }

    private static string ChangeText(DccBalanceChange Change)=>string.Create(CultureInfo.InvariantCulture,$"{Change.Before} → {Change.After}");

    /// <summary>読めない結び付けがある間は、その値を比べられないので、先に直してもらう。</summary>
    private IReadOnlyList<DccBalanceChange> GameChanges(){
        if(this.Problems.Count>0){return [];}
        return new DccBalanceLink(this.GameDirectory()).Changes(this.Recipe);
    }

    private void AskWrite(FrameworkElement Anchor){
        if(this.Problems.Count>0){throw new InvalidOperationException("読めない項目があります。結び付けを直してから書き戻してください。"+this.Problems[0]);}
        if(this.Recipe.Sources.Count==0){throw new InvalidOperationException("ゲームのデータと結び付いていないので、書き戻す先がありません。表の右のボタンで選んでください。");}
        var Changes=this.GameChanges();
        if(Changes.Count==0){throw new InvalidOperationException("ゲームのデータと同じ値です。書き戻す所はありません。");}
        DccAsk.Show(Anchor,$"ゲームのデータの次の {Changes.Count} か所を書き換えますか？\n{string.Join("\n",Changes.Select(static Change=>$"{Change.Source}: {ChangeText(Change)}"))}","書き戻す",this.Notify,()=>{
            var Written=this.Actions.Write(this.Recipe);
            (this.Edited,this.BeforeTune)=(false,null);
            this.ShowAll();
            this.Notify($"ゲームのデータの {Written.Count} か所へ書き戻しました。ゲームを動かすと、この値になります。");
        });
    }

    private void Save()=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        var Saved=this.Actions.Save(this.Recipe);
        this.Notify($"保存しました · {Saved.RelativePath}。ゲームのデータは、まだ変えていません。");
    });
}
