using System.Globalization;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private DccSavedAssetResult SaveBalanceToAssets(DccBalanceRecipe Recipe){
        var Saved=DccAssetBridge.SaveBalanceAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Balance",T("バランスの設定を保存: ","Save balance settings: ","Guardar ajustes de equilibrio: ","保存平衡设置：","밸런스 설정 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    /// <summary>計算の値を、ゲームのデータへ書き戻す。編集中のファイルは、先に保存する。</summary>
    private IReadOnlyList<DccBalanceChange> WriteBalanceToGame(DccBalanceRecipe Recipe){
        this.SavePending();
        var Changes=new DccBalanceLink(this.CurrentGameDirectory()).WriteBack(Recipe);
        string[] Files=[..Changes.Select(static Change=>Change.Source[..Change.Source.LastIndexOf('#')]).Distinct()];
        if(this.Game is {} Name&&this.Current is {} Shown&&Files.Contains(Shown.Path,StringComparer.OrdinalIgnoreCase)){this.Display(this.Workspace.Read(Name,Shown.Path));}
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Balance",T($"ゲームのデータへ書き戻した: {Recipe.Name}（{Changes.Count} か所）",$"Written back to game data: {Recipe.Name} ({Changes.Count} places)",$"Escrito en los datos del juego: {Recipe.Name} ({Changes.Count} puntos)",$"已写回游戏数据：{Recipe.Name}（{Changes.Count} 处）",$"게임 데이터에 되써 넣음: {Recipe.Name}({Changes.Count}곳)"),"Author",new Dictionary<string,string>{
            ["Changes"]=string.Join("\n",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Source}: {Change.Before} → {Change.After}")))
        });
        return Changes;
    }
}

/// <param name="Write">ゲームのデータへ書き戻し、変えた所を返す。</param>
internal sealed record DccBalanceActions(Func<DccBalanceRecipe,DccSavedAssetResult> Save,Func<DccBalanceRecipe,IReadOnlyList<DccBalanceChange>> Write);

/// <summary>ゲームのデータの値で模擬の戦いを計算し、値を調整して、ゲームのデータへ書き戻す。</summary>
internal sealed class DccBalanceView:UserControl{
    private static (string Label,string Key)[] Samples=>[(T("見本: やさしい","Sample: Easy","Ejemplo: fácil","示例：简单","예시: 쉬움"),"casual"),(T("見本: 標準","Sample: Normal","Ejemplo: normal","示例：标准","예시: 보통"),"standard"),(T("見本: 難しい","Sample: Hard","Ejemplo: difícil","示例：困难","예시: 어려움"),"hardcore")];
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly DccBalanceActions Actions;
    private readonly DccRecipeBar Bar;
    private readonly StackPanel Results=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Table=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Proposal=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note("");
    private DccBalanceRecipe Recipe=DccBalanceRecipe.CreatePreset("standard",T("バランス","Balance","Equilibrio","平衡","밸런스"));
    private DccBalanceRecipe? Tuned;
    private DccBalanceRecipe? BeforeTune;
    private IReadOnlyList<string> Problems=[];
    private int TestLevel=5;
    private bool Edited;
    private bool Started;

    internal DccBalanceView(Action<string> Notify,Func<string> GameDirectory,DccBalanceActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.Actions)=(Notify,GameDirectory,Actions);
        this.Bar=new(T("バランスの設定","Balance settings","Ajustes de equilibrio","平衡设置","밸런스 설정"),GameDirectory,DccBalanceRecipe.Folder,DccBalanceRecipe.Suffix,T("バランス","Balance","Equilibrio","平衡","밸런스"),Json=>this.Open(DccBalanceRecipe.ReadJson(Json)),this.StartFromGame,Notify);
        var Reload=Ui.Button("asset",T("ゲームから読み直す","Reload from game","Releer del juego","从游戏重新读取","게임에서 다시 읽기"));
        Reload.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>{
            if(!this.Edited){this.ReadGame();}
            else{DccAsk.Show(Reload,T("変えた値を捨てて、ゲームのデータの値に戻しますか？","Discard your changes and go back to the values in the game data?","¿Descartar los cambios y volver a los valores de los datos del juego?","要放弃修改，恢复游戏数据中的值吗？","바꾼 값을 버리고 게임 데이터의 값으로 되돌릴까요?"),T("読み直す","Reload","Releer","重新读取","다시 읽기"),Notify,this.ReadGame);}
        });
        var Write=Ui.Button("export",T("ゲームへ書き戻す","Write to game","Escribir al juego","写回游戏","게임에 반영"));
        Write.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>this.AskWrite(Write));
        var Main=new StackPanel{Spacing=UiScale.Gap};
        Main.Children.Add(this.Results);
        Main.Children.Add(this.Proposal);
        Main.Children.Add(this.Table);
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Main};
        this.Content=DccPaneParts.Layout([..Tabs,Reload,Ui.PrimaryButton("spark",T("調整の案を出す","Suggest tuning","Proponer ajustes","给出调整方案","조정안 만들기"),()=>DccRecipeBar.Attempt(Notify,this.Tune)),Write,Ui.Button("save",T("設定を保存","Save settings","Guardar ajustes","保存设置","설정 저장"),this.Save)],Body,this.Side,UiScale.Size(270),this.Summary);
    }

    /// <summary>初めて見せるときに、ゲームのデータと仮に結び付ける。2 回目からは、続きのまま出す。</summary>
    internal void Begin(){
        if(this.Started){return;}
        this.Started=DccRecipeBar.Attempt(this.Notify,this.StartFromGame);
    }

    private void StartFromGame(){
        var Made=DccBalanceRecipe.CreatePreset("standard",T("バランス","Balance","Equilibrio","平衡","밸런스"));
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
        if(this.Recipe.Sources.Count==0){return T("見本の数値です。このゲームのデータとは結び付いていません。","These are sample numbers, not linked to this game's data.","Son cifras de ejemplo, no vinculadas a los datos de este juego.","这是示例数值，未与本游戏数据关联。","예시 수치이며 이 게임의 데이터와 연결되어 있지 않습니다.");}
        return T($"{this.ReadCount} 個の値を、ゲームのデータと結び付けています。残りの {DccBalanceValues.All.Count-this.ReadCount} 個は、打ち込んだ値か見本の値です。",$"{this.ReadCount} values are linked to game data. The other {DccBalanceValues.All.Count-this.ReadCount} are typed or sample values.",$"{this.ReadCount} valores están vinculados a los datos del juego. Los {DccBalanceValues.All.Count-this.ReadCount} restantes son escritos o de ejemplo.",$"{this.ReadCount} 个值已与游戏数据关联。其余 {DccBalanceValues.All.Count-this.ReadCount} 个是输入值或示例值。",$"{this.ReadCount}개 값이 게임 데이터와 연결되어 있습니다. 나머지 {DccBalanceValues.All.Count-this.ReadCount}개는 입력값 또는 예시값입니다.");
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
        Items.Add(DccPaneParts.Slider(T("調べるレベル","Test level","Nivel de prueba","测试等级","검사 레벨"),1,20,1,this.TestLevel,Value=>{
            this.TestLevel=(int)MathF.Round(Value);
            this.Tuned=null;
            this.ShowResults();
            this.ShowProposal();
        }));
        foreach(var (Label,Key) in Samples){
            var Made=Ui.Button("sliders",Label+T(" の値にする"," values"," (valores)","的值"," 값으로"));
            Made.HorizontalAlignment=HorizontalAlignment.Stretch;
            Made.Click+=(_,_)=>DccAsk.Show(Made,T("全部の値を見本に替えますか？ ゲームのデータは変えません。今の値は、保存していなければ消えます。","Replace all values with the sample? Game data is not changed. Unsaved current values are lost.","¿Sustituir todos los valores por el ejemplo? Los datos del juego no cambian. Los valores no guardados se perderán.","要将全部值换成示例吗？游戏数据不会改变。未保存的当前值会丢失。","모든 값을 예시로 바꿀까요? 게임 데이터는 바뀌지 않습니다. 저장하지 않은 현재 값은 사라집니다."),T("見本に替える","Use sample","Usar ejemplo","换成示例","예시로 바꾸기"),this.Notify,()=>{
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
        Items.Add(Ui.Line("info",T("計算の前提","Calculation assumptions","Supuestos del cálculo","计算前提","계산 전제")));
        Items.Add(DccPaneParts.Note(DccBalanceSimulator.Assumptions));
    }

    private void ShowResults()=>DccRecipeBar.Attempt(this.Notify,()=>{
        var Items=this.Results.Children;
        Items.Clear();
        var Found=DccBalanceSimulator.SimulateBattles(this.Recipe,this.TestLevel);
        var (Icon,Verdict)=("error",T("目安の外","Out of target","Fuera del objetivo","超出目标","목표 벗어남"));
        if(Found.IsBalanced){(Icon,Verdict)=("ok",T("目安の中","On target","En el objetivo","符合目标","목표 범위"));}
        if(this.Recipe.Sources.Count==0){Items.Add(Ui.Line("info",T("【見本の数値】このゲームの結果ではありません。下の表で、ゲームのデータと結び付けてください。","[Sample numbers] This is not a result for this game. Link to game data in the table below.","[Cifras de ejemplo] No es un resultado de este juego. Vincula los datos en la tabla de abajo.","【示例数值】并非本游戏的结果。请在下表中关联游戏数据。","[예시 수치] 이 게임의 결과가 아닙니다. 아래 표에서 게임 데이터와 연결하세요.")));}
        foreach(var Problem in this.Problems){Items.Add(DccPaneParts.Note(T("読めませんでした。","Could not read. {0}","No se pudo leer. {0}","无法读取。{0}","읽지 못했습니다. {0}")+Problem));}
        Items.Add(Ui.Line(Icon,T($"レベル {Found.TestLevel} で {Found.BattleCount} 回の計算: 勝つ割合 {Found.WinRate*100f:0.#}%",$"Level {Found.TestLevel}, {Found.BattleCount} battles: win rate {Found.WinRate*100f:0.#}%",$"Nivel {Found.TestLevel}, {Found.BattleCount} combates: victorias {Found.WinRate*100f:0.#}%",$"等级 {Found.TestLevel}，{Found.BattleCount} 次计算：胜率 {Found.WinRate*100f:0.#}%",$"레벨 {Found.TestLevel}, {Found.BattleCount}회 계산: 승률 {Found.WinRate*100f:0.#}%"),Verdict));
        if(Found.Wins>0){
            Items.Add(DccPaneParts.Note(T($"倒す時間の平均 {Found.AverageKillSeconds:0.0} 秒、勝った時に残る HP の平均 {Found.AverageRemainingHpRatio*100f:0.#}%、珍しい物は 100 回に {Found.ExpectedRareDropsPer100:0.#} 個",$"Average kill time {Found.AverageKillSeconds:0.0} s, average HP left on win {Found.AverageRemainingHpRatio*100f:0.#}%, rare drops {Found.ExpectedRareDropsPer100:0.#} per 100",$"Tiempo medio para derrotar {Found.AverageKillSeconds:0.0} s, HP restante medio al ganar {Found.AverageRemainingHpRatio*100f:0.#}%, objetos raros {Found.ExpectedRareDropsPer100:0.#} cada 100",$"击败平均耗时 {Found.AverageKillSeconds:0.0} 秒，获胜时平均剩余 HP {Found.AverageRemainingHpRatio*100f:0.#}%，稀有物品每 100 次 {Found.ExpectedRareDropsPer100:0.#} 个",$"평균 처치 시간 {Found.AverageKillSeconds:0.0}초, 승리 시 평균 남은 HP {Found.AverageRemainingHpRatio*100f:0.#}%, 희귀 아이템 100회당 {Found.ExpectedRareDropsPer100:0.#}개")));
        }else{
            Items.Add(DccPaneParts.Note(T("1 回も勝てないので、倒す時間と残る HP は出せません。","No wins at all, so kill time and HP left cannot be shown.","Sin ninguna victoria: no se puede dar tiempo ni HP restante.","一次也没赢，无法给出击败耗时和剩余 HP。","한 번도 이기지 못해 처치 시간과 남은 HP를 표시할 수 없습니다.")));
        }
        foreach(var Level in new[]{1,5,10,15,20}){
            if(Level>Found.Curves.Count){continue;}
            var Point=Found.Curves[Level-1];
            Items.Add(Ui.Line(null,T($"レベル {Level}",$"Level {Level}",$"Nivel {Level}",$"等级 {Level}",$"레벨 {Level}"),T($"自分 HP {Point.PlayerHp:0} 攻撃 {Point.PlayerAttack:0} / 敵 HP {Point.EnemyHp:0} 攻撃 {Point.EnemyAttack:0}",$"You HP {Point.PlayerHp:0} ATK {Point.PlayerAttack:0} / Enemy HP {Point.EnemyHp:0} ATK {Point.EnemyAttack:0}",$"Tú HP {Point.PlayerHp:0} ATQ {Point.PlayerAttack:0} / Enemigo HP {Point.EnemyHp:0} ATQ {Point.EnemyAttack:0}",$"己方 HP {Point.PlayerHp:0} 攻击 {Point.PlayerAttack:0} / 敌方 HP {Point.EnemyHp:0} 攻击 {Point.EnemyAttack:0}",$"아군 HP {Point.PlayerHp:0} 공격 {Point.PlayerAttack:0} / 적 HP {Point.EnemyHp:0} 공격 {Point.EnemyAttack:0}")));
        }
        this.Summary.Text=this.SourceText()+Found.Summary+T("。","{0}{1}.","{0}{1}.","{0}{1}。","{0}{1}.");
    });

    private void ShowTable(){
        var Items=this.Table.Children;
        Items.Clear();
        Items.Add(Ui.Line("sliders",T("計算に使う値","Values used","Valores usados","计算用的值","계산에 쓰는 값"),T("右のボタンで、ゲームのデータの項目と結び付けます","Use the right buttons to link game data entries","Usa los botones de la derecha para vincular datos del juego","用右侧按钮关联游戏数据项目","오른쪽 버튼으로 게임 데이터 항목과 연결합니다")));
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
            var Link=Ui.Button("asset",T("（結び付けていない）","(not linked)","(sin vincular)","（未关联）","(연결 안 함)"));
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
        if(Found.Count==0){throw new InvalidOperationException(T("ゲームのデータ（.cgeasset）に、数の項目がありません。","The game data (.cgeasset) has no numeric entries.{0}","Los datos del juego (.cgeasset) no tienen entradas numéricas.{0}","游戏数据（.cgeasset）中没有数值项目。{0}","게임 데이터(.cgeasset)에 숫자 항목이 없습니다.{0}")+string.Join("",Problems));}
        DccPicker.Show(Anchor,T($"「{Value.Label}」に使う項目",$"Entry for “{Value.Label}”",$"Entrada para “{Value.Label}”",$"用于“{Value.Label}”的项目",$"‘{Value.Label}’에 쓸 항목"),"asset",
            [(T("結び付けない（打ち込んだ値を使う）","Don't link (use typed value)","No vincular (usar el valor escrito)","不关联（使用输入值）","연결 안 함(입력값 사용)"),"",""),..Found.Select(static Item=>($"{Item.Source}　= {Item.Number.Value.ToString(CultureInfo.InvariantCulture)}","",Item.Source))],this.Notify,Chosen=>{
                if(Chosen.Length==0){this.Recipe.Sources.Remove(Value.Key);}
                else{
                    var Number=(float)Found.First(Item=>Item.Source==Chosen).Number.Value;
                    if(!(Number>=Value.Min&&Number<=Value.Max)){throw new InvalidOperationException(T($"{Number:0.###} は「{Value.Label}」に使えません。{Value.Min:0.##}～{Value.Max:#,0.##} の項目を選んでください。",$"{Number:0.###} cannot be used for “{Value.Label}”. Choose an entry from {Value.Min:0.##} to {Value.Max:#,0.##}.",$"{Number:0.###} no sirve para “{Value.Label}”. Elige una entrada entre {Value.Min:0.##} y {Value.Max:#,0.##}.",$"{Number:0.###} 不能用于“{Value.Label}”。请选择 {Value.Min:0.##}～{Value.Max:#,0.##} 的项目。",$"{Number:0.###}은(는) ‘{Value.Label}’에 쓸 수 없습니다. {Value.Min:0.##}~{Value.Max:#,0.##} 항목을 고르세요."));}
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
            this.Notify(T("目安の中なので、変える案はありません。","Already on target; no changes to suggest.","Ya está en el objetivo; no hay cambios que proponer.","已符合目标，没有修改方案。","목표 범위이므로 바꿀 안이 없습니다."));
            return;
        }
        this.Tuned=Next;
        this.ShowProposal();
        this.Notify(T("案を出しました。まだ値は変えていません。","Suggestion ready. No values changed yet.{0}","Propuesta lista. Aún no se ha cambiado nada.{0}","已给出方案，尚未更改任何值。{0}","안을 만들었습니다. 아직 값은 바꾸지 않았습니다.{0}")+Report.Summary);
    }

    private void ShowProposal(){
        var Items=this.Proposal.Children;
        Items.Clear();
        if(this.Tuned is {} Next){
            Items.Add(Ui.Line("spark",T("調整の案（まだ使っていません）","Tuning suggestion (not applied)","Propuesta de ajuste (sin aplicar)","调整方案（尚未使用）","조정안(아직 미적용)")));
            foreach(var Value in DccBalanceValues.All.Where(Value=>Value.Get(Next)!=Value.Get(this.Recipe))){Items.Add(Ui.Line(null,Value.Label,$"{Value.Get(this.Recipe):0.##} → {Value.Get(Next):0.##}"));}
            Items.Add(DccPaneParts.Note(T("案での結果: ","Result with suggestion: ","Resultado con la propuesta: ","方案结果：","조정안 결과: ")+DccBalanceSimulator.SimulateBattles(Next,this.TestLevel).Summary));
            Items.Add(DccPaneParts.Pairs(Ui.Button("ok",T("案を使う","Use suggestion","Usar propuesta","使用方案","조정안 사용"),()=>{
                this.BeforeTune=this.Recipe;
                this.Recipe=Next;
                this.ShowTable();
                this.Changed();
            }),Ui.Button("close",T("案を捨てる","Discard","Descartar","放弃方案","조정안 버리기"),()=>{
                this.Tuned=null;
                this.ShowProposal();
            })));
        }else if(this.BeforeTune is {} Old){
            Items.Add(Ui.Button("undo",T("案を使う前の値に戻す","Revert to values before suggestion","Volver a los valores previos","恢复使用方案前的值","조정안 적용 전 값으로"),()=>{
                this.Recipe=Old;
                this.BeforeTune=null;
                this.ShowTable();
                this.Changed();
            }));
        }
        DccRecipeBar.Attempt(this.Notify,()=>{
            var Changes=this.GameChanges();
            if(Changes.Count==0){return;}
            Items.Add(Ui.Line("export",T("ゲームのデータと違う所","Differences from game data","Diferencias con los datos del juego","与游戏数据的差异","게임 데이터와 다른 곳"),T("「ゲームへ書き戻す」で反映します","Apply with “Write to game”","Se aplican con “Escribir al juego”","用“写回游戏”生效","‘게임에 반영’으로 적용합니다")));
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
        if(this.Problems.Count>0){throw new InvalidOperationException(T("読めない項目があります。結び付けを直してから書き戻してください。","Some entries cannot be read. Fix the links before writing back. {0}","Hay entradas ilegibles. Corrige los vínculos antes de escribir. {0}","有无法读取的项目。请修正关联后再写回。{0}","읽을 수 없는 항목이 있습니다. 연결을 고친 뒤 반영하세요. {0}")+this.Problems[0]);}
        if(this.Recipe.Sources.Count==0){throw new InvalidOperationException(T("ゲームのデータと結び付いていないので、書き戻す先がありません。表の右のボタンで選んでください。","Not linked to game data, so there is nowhere to write. Use the buttons right of the table.","Sin vínculo con los datos del juego: no hay dónde escribir. Usa los botones a la derecha de la tabla.","未与游戏数据关联，没有可写回的位置。请用表格右侧按钮选择。","게임 데이터와 연결되어 있지 않아 반영할 곳이 없습니다. 표 오른쪽 버튼으로 고르세요."));}
        var Changes=this.GameChanges();
        if(Changes.Count==0){throw new InvalidOperationException(T("ゲームのデータと同じ値です。書き戻す所はありません。","Same values as game data. Nothing to write.","Los valores coinciden con los del juego. No hay nada que escribir.","与游戏数据相同，没有需要写回的内容。","게임 데이터와 같은 값입니다. 반영할 곳이 없습니다."));}
        DccAsk.Show(Anchor,T($"ゲームのデータの次の {Changes.Count} か所を書き換えますか？\n{string.Join("\n",Changes.Select(static Change=>$"{Change.Source}: {ChangeText(Change)}"))}",$"Rewrite these {Changes.Count} entries in game data?\n{string.Join("\n",Changes.Select(static Change=>$"{Change.Source}: {ChangeText(Change)}"))}",$"¿Reescribir estas {Changes.Count} entradas de los datos del juego?\n{string.Join("\n",Changes.Select(static Change=>$"{Change.Source}: {ChangeText(Change)}"))}",$"要改写游戏数据中以下 {Changes.Count} 处吗？\n{string.Join("\n",Changes.Select(static Change=>$"{Change.Source}: {ChangeText(Change)}"))}",$"게임 데이터의 다음 {Changes.Count}곳을 고칠까요?\n{string.Join("\n",Changes.Select(static Change=>$"{Change.Source}: {ChangeText(Change)}"))}"),T("書き戻す","Write back","Escribir","写回","반영"),this.Notify,()=>{
            var Written=this.Actions.Write(this.Recipe);
            (this.Edited,this.BeforeTune)=(false,null);
            this.ShowAll();
            this.Notify(T($"ゲームのデータの {Written.Count} か所へ書き戻しました。ゲームを動かすと、この値になります。",$"Wrote {Written.Count} entries to game data. The game will use these values when run.",$"Se escribieron {Written.Count} entradas en los datos del juego. El juego usará estos valores al ejecutarse.",$"已写回游戏数据 {Written.Count} 处。运行游戏时即为这些值。",$"게임 데이터 {Written.Count}곳에 반영했습니다. 게임을 실행하면 이 값이 됩니다."));
        });
    }

    private void Save()=>this.Bar.Save(Name=>{
        this.Recipe.Name=Name;
        var Saved=this.Actions.Save(this.Recipe);
        this.Notify(T($"保存しました · {Saved.RelativePath}。ゲームのデータは、まだ変えていません。",$"Saved · {Saved.RelativePath}. Game data is not changed yet.",$"Guardado · {Saved.RelativePath}. Los datos del juego aún no cambian.",$"已保存 · {Saved.RelativePath}。游戏数据尚未更改。",$"저장했습니다 · {Saved.RelativePath}. 게임 데이터는 아직 바뀌지 않았습니다."));
    });
}
