using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AIGameEngine.Studio;

/// <summary>
/// 素材のデータ（演出、動きの表、状態の木など）を、欄とボタンだけで作る画面。
/// 欄の名前は値の場所（例: <c>tracks.0.keys.1.t</c>）。
/// </summary>
public sealed partial class StudioPage {
    private static readonly string[] DataKinds=["文字","数","真偽","組","一覧"];

    private void EditDataAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Game=this.Game??throw new InvalidOperationException("ゲームを開いてください。");
        var Anchor=this.ScenePopupAnchor(Sender);
        JsonNode? Data=null;
        var File="";
        var Name=new TextBox{PlaceholderText="Assets/演出/開幕.sequence.json",Width=UiScale.Size(340)};
        AutomationProperties.SetName(Name,"素材の場所");
        var Files=new ComboBox{ItemsSource=this.Workspace.DataAssets(Game),Width=UiScale.Size(340),PlaceholderText="今ある素材"};
        AutomationProperties.SetName(Files,"今ある素材");
        var Body=new StackPanel{Spacing=UiScale.Gap};
        void Rebuild(){
            Body.Children.Clear();
            if(Data!=null){this.AddDataRows(Body,Data,"全体","",0,Rebuild);}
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
        Head.Children.Add(Make("plus","組で作る","素材を組で作る",()=>Open(new JsonObject())));
        Head.Children.Add(Make("save","保存","素材を保存",()=>{
            if(Data==null){throw new InvalidOperationException("素材を開くか作ってください。");}
            this.Workspace.SaveDataAsset(Game,File,Data);
            Files.ItemsSource=this.Workspace.DataAssets(Game);
            this.Status.Text="保存しました · "+File;
        },Primary:true));
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(Ui.Line("asset","素材を編集"));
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
        var Key=new TextBox{PlaceholderText="名前",Width=UiScale.Size(128)};
        AutomationProperties.SetName(Key,Path+" に足す名前");
        if(Node is JsonObject){Add.Children.Add(Key);}
        var Kind=new ComboBox{ItemsSource=DataKinds,SelectedIndex=0};
        AutomationProperties.SetName(Kind,Path+" に足す種類");
        Add.Children.Add(Kind);
        var Button=Ui.Button("plus",Path+" に足す");
        AutomationProperties.SetName(Button,Path+" に足す");
        Button.Click+=(_,_)=>this.Command(Button,()=>{
            JsonNode Item=Kind.SelectedIndex switch{
                1=>JsonValue.Create(0),
                2=>JsonValue.Create(false),
                3=>new JsonObject(),
                4=>new JsonArray(),
                _=>JsonValue.Create(""),
            };
            if(Node is JsonObject Object){
                if(Key.Text.Length==0||Object.ContainsKey(Key.Text)){throw new InvalidOperationException("重ならない名前を入力してください。");}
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
            var Remove=Ui.IconButton("trash",ChildPath+" を消す");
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
