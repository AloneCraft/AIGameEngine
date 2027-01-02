using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 素材のデータ（演出、動きの表、状態の木など）を、欄とボタンだけで作る画面。
/// 欄の名前は値の場所（例: <c>tracks.0.keys.1.t</c>）。
/// </summary>
public sealed partial class StudioPage{
    private static string[] DataKinds=>[T("文字","Text","Texto","文字","문자"),T("数","Number","Número","数值","숫자"),T("真偽","Boolean","Booleano","布尔","참/거짓"),T("組","Object","Grupo","组","묶음"),T("一覧","List","Lista","列表","목록")];

    private void EditDataAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Game=this.Game??throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));
        var Anchor=this.ScenePopupAnchor(Sender);
        JsonNode? Data=null;
        var File="";
        var Name=new TextBox{PlaceholderText=T("Assets/演出/開幕.sequence.json","Assets/Cinematics/Opening.sequence.json","Assets/Cinematicas/Apertura.sequence.json","Assets/演出/开场.sequence.json","Assets/연출/오프닝.sequence.json"),Width=UiScale.Size(340)};
        AutomationProperties.SetName(Name,T("素材の場所","Asset location","Ubicación del recurso","素材位置","에셋 위치"));
        var Files=new ComboBox{ItemsSource=this.Workspace.DataAssets(Game),Width=UiScale.Size(340),PlaceholderText=T("今ある素材","Existing assets","Recursos existentes","现有素材","기존 에셋")};
        AutomationProperties.SetName(Files,T("今ある素材","Existing assets","Recursos existentes","现有素材","기존 에셋"));
        var Body=new StackPanel{Spacing=UiScale.Gap};
        void Rebuild(){
            Body.Children.Clear();
            if(Data!=null){this.AddDataRows(Body,Data,T("全体","All","Todo","整体","전체"),"",0,Rebuild);}
        }
        Button Make(string Icon,string Label,string Automation,Action Run,bool Primary=false){
            var Button=Primary?Ui.PrimaryButton(Icon,Label):Ui.Button(Icon,Label);
            AutomationProperties.SetName(Button,Automation);
            Button.Click+=(_,_)=>this.Command(Button,Run);
            return Button;
        }
        void Open(JsonNode Next){
            Data=Next;
            File=Name.Text;
            Rebuild();
        }
        Files.SelectionChanged+=(_,_)=>{
            if(Files.SelectedItem is not string Chosen){return;}
            Name.Text=Chosen;
            this.Command(Files,()=>Open(this.Workspace.ReadDataAsset(Game,Chosen)));
        };
        var Head=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Head.Children.Add(Make("plus",T("組で作る","New object","Crear grupo","按组创建","묶음 생성"),T("素材を組で作る","Create asset as object","Crear recurso como grupo","以组创建素材","에셋을 묶음으로 만들기"),()=>Open(new JsonObject())));
        Head.Children.Add(Make("save",T("保存","Save","Guardar","保存","저장"),T("素材を保存","Save asset","Guardar recurso","保存素材","에셋 저장"),()=>{
            if(Data==null){throw new InvalidOperationException(T("素材を開くか作ってください。","Open or create an asset.","Abre o crea un recurso.","请打开或创建素材。","에셋을 열거나 만드세요."));}
            this.Workspace.SaveDataAsset(Game,File,Data);
            Files.ItemsSource=this.Workspace.DataAssets(Game);
            this.Status.Text=T("保存しました · ","Saved · ","Guardado · ","已保存 · ","저장했습니다 · ")+File;
        },Primary:true));
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("asset",T("素材を編集","Edit asset","Editar recurso","编辑素材","에셋 편집")));
        Panel.Children.Add(Files);
        Panel.Children.Add(Name);
        Panel.Children.Add(Head);
        Panel.Children.Add(new ScrollViewer{Content=Body,MaxHeight=UiScale.Size(420),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto});
        Ui.Flyout(Panel).ShowAt(Anchor);
    });

    /// <summary>組と一覧には足す行を、値には入力欄を出す。</summary>
    private void AddDataRows(StackPanel Body,JsonNode Node,string Path,string Prefix,int Depth,Action Rebuild){
        var Indent=new Thickness(Depth*12,0,0,0);
        var Add=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap,Margin=Indent};
        var Key=new TextBox{PlaceholderText=T("名前","Name","Nombre","名称","이름"),Width=UiScale.Size(128)};
        AutomationProperties.SetName(Key,T($"{Path} に足す名前",$"Name to add to {Path}",$"Nombre que añadir a {Path}",$"添加到 {Path} 的名称",$"{Path}에 추가할 이름"));
        if(Node is JsonObject){Add.Children.Add(Key);}
        var Kind=new ComboBox{ItemsSource=DataKinds,SelectedIndex=0};
        AutomationProperties.SetName(Kind,T($"{Path} に足す種類",$"Type to add to {Path}",$"Tipo que añadir a {Path}",$"添加到 {Path} 的种类",$"{Path}에 추가할 종류"));
        Add.Children.Add(Kind);
        var Button=Ui.Button("plus",T($"{Path} に足す",$"Add to {Path}",$"Añadir a {Path}",$"添加到 {Path}",$"{Path}에 추가"));
        AutomationProperties.SetName(Button,T($"{Path} に足す",$"Add to {Path}",$"Añadir a {Path}",$"添加到 {Path}",$"{Path}에 추가"));
        Button.Click+=(_,_)=>this.Command(Button,()=>{
            JsonNode Item=Kind.SelectedIndex switch{
                1=>JsonValue.Create(0),
                2=>JsonValue.Create(false),
                3=>new JsonObject(),
                4=>new JsonArray(),
                _=>JsonValue.Create(""),
            };
            if(Node is JsonObject Object){
                if(Key.Text.Length==0||Object.ContainsKey(Key.Text)){throw new InvalidOperationException(T("重ならない名前を入力してください。","Enter a name that isn't already used.","Escribe un nombre que no se repita.","请输入不重复的名称。","겹치지 않는 이름을 입력하세요."));}
                Object[Key.Text]=Item;
            }else{
                ((JsonArray)Node).Add(Item);
            }
            Rebuild();
        });
        Add.Children.Add(Button);
        var Children=Node is JsonObject Group
            ?Group.Select(Pair=>(Name:Pair.Key,Value:Pair.Value)).ToArray()
            :((JsonArray)Node).Select((Value,Index)=>(Name:Index.ToString(CultureInfo.InvariantCulture),Value)).ToArray();
        foreach(var (ChildName,Value) in Children){
            var ChildPath=Prefix+ChildName;
            var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap,Margin=Indent};
            Row.Children.Add(new TextBlock{Text=ChildName,MinWidth=UiScale.Size(84),VerticalAlignment=VerticalAlignment.Center});
            if(Value is JsonValue Leaf){
                var Input=new TextBox{Text=Leaf.TryGetValue<string>(out var Text)?Text:Leaf.ToJsonString(),MinWidth=UiScale.Size(168)};
                AutomationProperties.SetName(Input,ChildPath);
                var Written=Leaf.GetValueKind();
                Input.TextChanged+=(_,_)=>{
                    JsonNode? Next=null;
                    if(Written==System.Text.Json.JsonValueKind.String){
                        Next=JsonValue.Create(Input.Text);
                    }else if(Written==System.Text.Json.JsonValueKind.Number){
                        if(decimal.TryParse(Input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)){Next=JsonValue.Create(Number);}
                    }else if(bool.TryParse(Input.Text,out var Flag)){
                        Next=JsonValue.Create(Flag);
                    }
                    // 入力の途中で値にならない間は、前の値を残す。
                    if(Next==null){return;}
                    if(Node is JsonObject Object){
                        Object[ChildName]=Next;
                    }else{
                        ((JsonArray)Node)[int.Parse(ChildName,CultureInfo.InvariantCulture)]=Next;
                    }
                };
                Row.Children.Add(Input);
            }
            var Remove=Ui.IconButton("trash",T($"{ChildPath} を消す",$"Remove {ChildPath}",$"Quitar {ChildPath}",$"删除 {ChildPath}",$"{ChildPath} 지우기"));
            Remove.Click+=(_,_)=>this.Command(Remove,()=>{
                if(Node is JsonObject Object){
                    Object.Remove(ChildName);
                }else{
                    ((JsonArray)Node).RemoveAt(int.Parse(ChildName,CultureInfo.InvariantCulture));
                }
                Rebuild();
            });
            Row.Children.Add(Remove);
            Body.Children.Add(Row);
            if(Value is JsonObject or JsonArray){this.AddDataRows(Body,Value,ChildPath,ChildPath+".",Depth+1,Rebuild);}
        }
        Body.Children.Add(Add);
    }
}
