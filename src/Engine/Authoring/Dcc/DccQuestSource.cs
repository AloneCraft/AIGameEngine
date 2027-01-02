using System.Globalization;
using System.Text;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// クエストの図から、ゲームが使う C# を書き出す。進め方は <see cref="SharedFile"/> に 1 つだけ置き、クエストごとのファイルには図の中身だけを書く。
/// 進み方の規則は <see cref="DccQuestGraphAnalyzer"/> と同じにする。
/// </summary>
public static class DccQuestSource{
    public const string SharedFile="Source/Dcc/Quest.cs";

    public static string FileName(string Stem)=>$"Source/Quests/{Stem}Quest.cs";

    public static string Write(DccQuestGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(string.IsNullOrWhiteSpace(Recipe.Name)){throw new InvalidOperationException(T("クエストの名前を入れてください。","Enter the quest name.","Escribe el nombre de la misión.","请输入任务名称。","퀘스트 이름을 입력하세요."));}
        if(Recipe.Nodes.Count(static Node=>Node.Kind==DccQuestNodeKind.Start)!=1){throw new InvalidOperationException(T("始まりの節を 1 つにしてください。","Keep exactly one start node.","Debe haber exactamente un nodo inicial.","请使起始节点为 1 个。","시작 노드를 1개로 하세요."));}
        if(Recipe.Nodes.Select(static Node=>Node.Id).Distinct(StringComparer.Ordinal).Count()!=Recipe.Nodes.Count){throw new InvalidOperationException(T("同じ番号の節があります。","There are nodes with the same ID.","Hay nodos con el mismo número.","存在编号相同的节点。","같은 번호의 노드가 있습니다."));}
        foreach(var Flag in Recipe.Nodes.SelectMany(static Node=>new[]{Node.RequiredFlag,Node.SetFlag})){
            if(Flag.Contains('|')){throw new InvalidOperationException(T($"旗「{Flag}」の名前に「|」は使えません。",$"The flag name “{Flag}” cannot contain “|”.",$"El nombre de la marca “{Flag}” no puede contener “|”.",$"标记“{Flag}”的名称不能使用“|”。",$"플래그 '{Flag}'의 이름에는 '|'를 사용할 수 없습니다."));}
        }
        var Known=Recipe.Nodes.Select(static Node=>Node.Id).ToHashSet(StringComparer.Ordinal);
        var Code=new StringBuilder("namespace DccTools;\n");
        Code.Append("internal static class ").Append(RegisterType(Recipe.Name,"Quest")).Append("{\n");
        Code.Append("    [System.Runtime.CompilerServices.ModuleInitializer]\n    internal static void Register()=>QuestStories.Add(new(").Append(Literal(Recipe.Name)).Append(',').Append(Literal(Recipe.QuestTitle)).Append(",[\n");
        foreach(var Node in Recipe.Nodes){
            Code.Append("        new(").AppendJoin(',',[
                Literal(Node.Id),Literal(Node.Title),"QuestNodeKind."+Node.Kind,Literal(Node.Speaker),Literal(Node.TextJa),
                Literal(Node.RequiredFlag),Literal(Node.SetFlag),Literal(Node.RewardItem),Node.RewardExp.ToString(CultureInfo.InvariantCulture)
            ]).Append(",[");
            Code.AppendJoin(',',Recipe.Edges.Where(Edge=>Edge.FromNodeId==Node.Id&&Known.Contains(Edge.ToNodeId)).Select(static Edge=>$"new({Literal(Edge.ChoiceLabel)},{Literal(Edge.ToNodeId)})"));
            Code.Append("]),\n");
        }
        return Code.Append("    ]));\n}\n").ToString();
    }

    /// <summary>中身を登録する型の名前。記号だけが違う名前でも重ならないように、番号を付ける。</summary>
    internal static string RegisterType(string Name,string Kind)=>DccVfxSource.TypeStem(Name)+Kind+Fnv1aHash64.ComputeString(Name).ToString("x16",CultureInfo.InvariantCulture)[..8];

    /// <summary>C# の文字の書き方にする。</summary>
    internal static string Literal(string? Text){
        var Result=new StringBuilder("\"");
        foreach(var Letter in Text??""){
            if(Letter is '"' or '\\'){Result.Append('\\').Append(Letter);}
            else if(Letter=='\n'){Result.Append("\\n");}
            else if(char.IsControl(Letter)||Letter is '\u2028' or '\u2029'){
                if(Letter!='\r'){Result.Append("\\u").Append(((int)Letter).ToString("x4",CultureInfo.InvariantCulture));}
            }else{Result.Append(Letter);}
        }
        return Result.Append('"').ToString();
    }

    public const string SharedCode="""
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text;
        using AIGameEngine.Authoring;
        using AIGameEngine.Contracts;
        using AIGameEngine.Entities;
        using AIGameEngine.Input;
        using AIGameEngine.Rendering;
        using AIGameEngine.Runtime.Character;
        using AIGameEngine.Runtime.Physics;
        using AIGameEngine.Runtime.Windows;
        namespace DccTools;

        public enum QuestNodeKind{Start,Dialogue,Choice,Condition,QuestReward,Ending}
        /// <summary>次の節への道。</summary>
        public sealed record QuestWay(string Label,string To);
        /// <param name="Needs">この節に入るのに要る旗。要らなければ空。</param>
        /// <param name="Sets">この節に入ると立つ旗。</param>
        public sealed record QuestNode(string Id,string Title,QuestNodeKind Kind,string Speaker,string Text,string Needs,string Sets,string Item,int Exp,QuestWay[] Ways);
        public sealed record QuestStory(string Name,string Title,QuestNode[] Nodes){
            public QuestNode? Find(string? Id)=>Array.Find(this.Nodes,Node=>Node.Id==Id);
        }
        /// <summary>Source/Quests のクエスト。</summary>
        public static class QuestStories{
            private static readonly Dictionary<string,QuestStory> Stories=new(StringComparer.Ordinal);
            public static void Add(QuestStory Story)=>Stories[Story.Name]=Story;
            public static QuestStory? Find(string? Name)=>Stories.GetValueOrDefault(Name??"");
        }

        // ---- ゲームから送る合図。Quest が空なら、全部のクエストに届く ----
        /// <summary>クエストを初めから始める。途中なら、やり直す。</summary>
        public struct QuestStart:IEvent{public string? Quest;}
        /// <summary>せりふを読み終えて、次へ進む。</summary>
        public struct QuestNext:IEvent{public string? Quest;}
        /// <summary>道を選ぶ。通れない道なら何も起きない。</summary>
        public struct QuestChoose:IEvent{
            public string? Quest;
            /// <summary>選ぶ場面の節の名前。空なら、どの節でも選ぶ。</summary>
            public string? Node;
            /// <summary>上から数えた番号。1 が最初の道。</summary>
            public int Way;
        }
        /// <summary>旗を立てる。<see cref="Down"/> なら下ろす。</summary>
        public struct QuestFlag:IEvent{
            public string? Quest;
            public string? Flag;
            public bool Down;
        }
        // ---- クエストから届く合図 ----
        public struct QuestEntered:IEvent{
            public Entity Entity;
            public QuestStory Quest;
            public QuestNode Node;
        }
        public struct QuestRewarded:IEvent{
            public Entity Entity;
            public QuestStory Quest;
            public string Item;
            public int Exp;
        }
        public struct QuestEnded:IEvent{
            public Entity Entity;
            public QuestStory Quest;
            public QuestNode Ending;
        }

        /// <summary>クエストを 1 つ進める。シーンの物に付ける。</summary>
        public struct Quest(){
            /// <summary>クエストの名前。</summary>
            public string Story="";
            /// <summary>ゲームが始まったら、すぐに始める。切ると <see cref="QuestStart"/> を待つ。</summary>
            public bool StartAtOnce=true;
            /// <summary>せりふを自動で送る秒。0 なら <see cref="QuestNext"/> を待つ。</summary>
            public float ReadSeconds=0f;
            /// <summary>せりふと選べる道を、画面の下に出す。自分の画面を作ったら切る。</summary>
            public bool ShowOnScreen=true;
            /// <summary>画面に出している間、数字のキーで道を選び、Enter で次へ進める。</summary>
            public bool UseKeys=true;
            /// <summary>日本語を含む字体（.cgefont）。</summary>
            public string Font="";
        }
        /// <summary>クエストの今の様子。セーブデータに残る。</summary>
        public struct QuestProgress:IRuntimeComponent<Quest>{
            public bool Begun;
            public bool Finished;
            /// <summary>今の節の番号。</summary>
            public string? Node;
            /// <summary>立っている旗。「|a|b|」の形。</summary>
            public string? Flags;
            /// <summary>もらった物。「|」で区切る。</summary>
            public string? Items;
            public int Exp;
            public float Seconds;
            public readonly bool Has(string Flag)=>this.Flags is not null&&this.Flags.Contains("|"+Flag+"|",StringComparison.Ordinal);
            internal readonly bool CanEnter(QuestNode? Node)=>Node is not null&&(Node.Needs.Length==0||this.Has(Node.Needs));
            internal void Put(string Flag,bool Down){
                if(Flag.Length==0||this.Has(Flag)!=Down){return;}
                if(Down){this.Flags=this.Flags!.Replace("|"+Flag+"|","|",StringComparison.Ordinal);}
                else{this.Flags=(this.Flags is {Length:>0}?this.Flags:"|")+Flag+"|";}
            }
        }
        /// <summary>キャラクターが近づくと、クエストへ合図を送る場所。コードを書かずに、場所でクエストを進められる。</summary>
        public struct QuestSpot(){
            /// <summary>クエストの名前。空なら全部に送る。</summary>
            public string Story="";
            /// <summary>近づくと立てる旗。</summary>
            public string Flag="";
            /// <summary>近づくと選ぶ道の番号。1 が最初の道で、0 なら選ばない。</summary>
            public int Way=0;
            /// <summary>道を選ぶ節の名前。空なら、近づいた時の節で選ぶ。</summary>
            public string Node="";
            /// <summary>この距離に入ると送る（m）。</summary>
            public LogicalScalar Reach=LogicalScalar.FromInt64(2);
        }
        public struct QuestSpotState:IRuntimeComponent<QuestSpot>{
            public bool Inside;
        }

        /// <summary>届いた合図を、次の刻みまでためる。</summary>
        [EngineService]
        public sealed class QuestInbox{
            internal enum Kind{Start,Next,Choose,Flag,NoFlag}
            internal readonly record struct Letter(Kind Kind,string? Quest,string? Name,int Way);
            internal readonly List<Letter> Letters=[];
            /// <summary>画面の下から、次のクエストの文を出す高さ。</summary>
            internal float Bottom;
            /// <summary>一番下に出していて、キーで操作するクエスト。</summary>
            internal Entity? Front;
            internal sealed class Page{
                internal string? Node;
                internal string? Flags;
                internal string Text="";
            }
            /// <summary>画面に出す文。節か旗が変わったときだけ作り直す。</summary>
            internal readonly Dictionary<Entity,Page> Pages=[];
        }
        // 合図を送るコードがゲームにまだないときの警告を出さない。
        #pragma warning disable SYSGEN042
        [SystemPhase(SystemPhase.Presentation)]
        public struct QuestReceive:ISystem{
            public void Update(in QuestStart Event,QuestInbox Inbox)=>Inbox.Letters.Add(new(QuestInbox.Kind.Start,Event.Quest,null,0));
            public void Update(in QuestNext Event,QuestInbox Inbox)=>Inbox.Letters.Add(new(QuestInbox.Kind.Next,Event.Quest,null,0));
            public void Update(in QuestChoose Event,QuestInbox Inbox)=>Inbox.Letters.Add(new(QuestInbox.Kind.Choose,Event.Quest,Event.Node,Event.Way));
            public void Update(in QuestFlag Event,QuestInbox Inbox)=>Inbox.Letters.Add(new(Event.Down?QuestInbox.Kind.NoFlag:QuestInbox.Kind.Flag,Event.Quest,Event.Flag,0));
        }
        #pragma warning restore SYSGEN042
        [SystemPhase(SystemPhase.FixedSimulation)]
        public struct QuestStep:ISystem{
            public void Update(Entity Entity,in Quest Quest,ref QuestProgress Progress,QuestInbox Inbox,in EventWriter<QuestEntered> Entered,in EventWriter<QuestRewarded> Rewarded,in EventWriter<QuestEnded> Ended,in State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime||QuestStories.Find(Quest.Story) is not {} Story){return;}
                var Out=new Sender(Entity,Story,Entered,Rewarded,Ended);
                if(!Progress.Begun&&Quest.StartAtOnce){Begin(ref Progress,in Out);}
                foreach(var Letter in Inbox.Letters){
                    if(!string.IsNullOrEmpty(Letter.Quest)&&Letter.Quest!=Story.Name){continue;}
                    switch(Letter.Kind){
                        case QuestInbox.Kind.Start:Begin(ref Progress,in Out);break;
                        case QuestInbox.Kind.Flag:Progress.Put(Letter.Name??"",false);break;
                        case QuestInbox.Kind.NoFlag:Progress.Put(Letter.Name??"",true);break;
                        case QuestInbox.Kind.Next:
                            if(Story.Find(Progress.Node) is {Ways.Length:1}){Go(ref Progress,0,in Out);}
                            break;
                        default:
                            if(string.IsNullOrEmpty(Letter.Name)||Story.Find(Progress.Node) is {} Here&&(Here.Title==Letter.Name||Here.Id==Letter.Name)){Go(ref Progress,Letter.Way-1,in Out);}
                            break;
                    }
                }
                Progress.Seconds+=State.FixedDeltaSeconds;
                // 輪になった道でも、1 刻みで回り続けない。
                for(var Count=0;Count<=Story.Nodes.Length;Count++){
                    if(Progress.Finished||Story.Find(Progress.Node) is not {} Node){return;}
                    var Way=-1;
                    if(Node.Kind==QuestNodeKind.Condition){
                        for(var Index=0;Index<Node.Ways.Length&&Way<0;Index++){
                            if(Progress.CanEnter(Story.Find(Node.Ways[Index].To))){Way=Index;}
                        }
                    }else if(Node.Kind!=QuestNodeKind.Choice&&Node.Ways.Length==1&&(Node.Text.Length==0||Quest.ReadSeconds>0f&&Progress.Seconds>=Quest.ReadSeconds)){Way=0;}
                    if(!Go(ref Progress,Way,in Out)){return;}
                }
            }
            private readonly struct Sender(Entity Entity,QuestStory Story,EventWriter<QuestEntered> Entered,EventWriter<QuestRewarded> Rewarded,EventWriter<QuestEnded> Ended){
                public readonly QuestStory Story=Story;
                public void Arrive(ref QuestProgress Progress,QuestNode Node){
                    Progress.Node=Node.Id;
                    Progress.Seconds=0f;
                    Progress.Put(Node.Sets,false);
                    Entered.Send(new(){Entity=Entity,Quest=this.Story,Node=Node});
                    if(Node.Item.Length>0||Node.Exp!=0){
                        Progress.Exp+=Node.Exp;
                        if(Node.Item.Length>0){Progress.Items=Progress.Items is {Length:>0}?Progress.Items+"|"+Node.Item:Node.Item;}
                        Rewarded.Send(new(){Entity=Entity,Quest=this.Story,Item=Node.Item,Exp=Node.Exp});
                    }
                    if(Node.Kind!=QuestNodeKind.Ending){return;}
                    Progress.Finished=true;
                    Ended.Send(new(){Entity=Entity,Quest=this.Story,Ending=Node});
                }
            }
            private static void Begin(ref QuestProgress Progress,in Sender Out){
                if(Array.Find(Out.Story.Nodes,static Node=>Node.Kind==QuestNodeKind.Start) is not {} Start){return;}
                Progress=new(){Begun=true};
                Out.Arrive(ref Progress,Start);
            }
            private static bool Go(ref QuestProgress Progress,int Way,in Sender Out){
                if(Progress.Finished||Out.Story.Find(Progress.Node) is not {} Node||Way<0||Way>=Node.Ways.Length){return false;}
                if(Out.Story.Find(Node.Ways[Way].To) is not {} Next||!Progress.CanEnter(Next)){return false;}
                Out.Arrive(ref Progress,Next);
                return true;
            }
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        [RunsAfter(typeof(QuestStep))]
        public struct QuestInboxClear:IWorldSystem{
            public void Update(QuestInbox Inbox)=>Inbox.Letters.Clear();
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        [RunsAfter(typeof(QuestInboxClear))]
        public struct QuestSpotStep:ISystem{
            private List<Logical.Vector3> Visitors;
            private ulong Tick;
            public void Update(Entity Entity,in CharacterMotionState Character,ref State State){
                this.Visitors??=[];
                if(this.Tick!=State.FixedTick){
                    this.Tick=State.FixedTick;
                    this.Visitors.Clear();
                }
                if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)==FixedTransformResolveStatus.Success){this.Visitors.Add(World.Logical.Translation);}
            }
            public void Update(Entity Entity,in QuestSpot Spot,ref QuestSpotState Memory,QuestInbox Inbox,ref State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
                var Inside=false;
                foreach(var Visitor in this.Visitors??[]){Inside|=(Visitor-World.Logical.Translation).LengthSquared<=Spot.Reach*Spot.Reach;}
                var Came=Inside&&!Memory.Inside;
                Memory.Inside=Inside;
                if(!Inside){return;}
                if(Came&&Spot.Flag.Length>0){Inbox.Letters.Add(new(QuestInbox.Kind.Flag,Spot.Story,Spot.Flag,0));}
                // 節を決めてあれば、中で待っていても、その節になった時に選ぶ。
                if(Spot.Way>0&&(Came||Spot.Node.Length>0)){Inbox.Letters.Add(new(QuestInbox.Kind.Choose,Spot.Story,Spot.Node,Spot.Way));}
            }
        }
        /// <summary>クエストを進めるキー。</summary>
        [InputActions]
        public partial struct QuestKeys{
            [Keys(Key.Enter)]public Button Next;
            [Keys(Key.Digit1)]public Button Way1;
            [Keys(Key.Digit2)]public Button Way2;
            [Keys(Key.Digit3)]public Button Way3;
            [Keys(Key.Digit4)]public Button Way4;
            [Keys(Key.Digit5)]public Button Way5;
            [Keys(Key.Digit6)]public Button Way6;
            [Keys(Key.Digit7)]public Button Way7;
            [Keys(Key.Digit8)]public Button Way8;
            [Keys(Key.Digit9)]public Button Way9;
        }
        public struct QuestInput:ISystem{
            public void Update(Entity Entity,in Quest Quest,in QuestProgress Progress,in QuestKeys Keys,QuestInbox Inbox){
                if(!Quest.UseKeys||Inbox.Front!=Entity){return;}
                if(Keys.Next.Pressed){Inbox.Letters.Add(new(QuestInbox.Kind.Next,Quest.Story,null,0));}
                ReadOnlySpan<Button> Ways=[Keys.Way1,Keys.Way2,Keys.Way3,Keys.Way4,Keys.Way5,Keys.Way6,Keys.Way7,Keys.Way8,Keys.Way9];
                for(var Index=0;Index<Ways.Length;Index++){
                    if(Ways[Index].Pressed){Inbox.Letters.Add(new(QuestInbox.Kind.Choose,Quest.Story,Progress.Node,Index+1));}
                }
            }
        }
        [SystemPhase(SystemPhase.Presentation)]
        [RunsBefore(typeof(QuestScreen))]
        public struct QuestScreenBegin:IWorldSystem{
            public void Update(QuestInbox Inbox)=>(Inbox.Bottom,Inbox.Front)=(40f,null);
        }
        /// <summary>せりふと選べる道を、画面の下に出す。二つ目からは、上に重ねる。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsBefore(typeof(ScreenUiSubmit))]
        public struct QuestScreen:ISystem{
            public void Update(Entity Entity,in Quest Quest,in QuestProgress Progress,QuestInbox Inbox,ScreenUi Ui,in State State){
                if(!Quest.ShowOnScreen||Quest.Font.Length==0||State.ExecutionMode!=EngineExecutionMode.Runtime||QuestStories.Find(Quest.Story) is not {} Story||Story.Find(Progress.Node) is not {} Node){return;}
                if(!Inbox.Pages.TryGetValue(Entity,out var Page)||Page.Node!=Progress.Node||Page.Flags!=Progress.Flags){Inbox.Pages[Entity]=Page=new(){Node=Progress.Node,Flags=Progress.Flags,Text=Write(Story,Node,in Progress)};}
                var Height=(Page.Text.AsSpan().Count('\n')+1)*44f+40f;
                Ui.Add(new ScreenImage{Anchor=ScreenAnchor.BottomCenter,Pivot=ScreenAnchor.BottomCenter,Width=1200f,Height=Height,OffsetY=-Inbox.Bottom,ColorR=0.05f,ColorG=0.05f,ColorB=0.08f,ColorA=0.8f,Layer=500});
                Ui.Add(new ScreenText{Text=Page.Text,Font=Quest.Font,Size=32f,Alignment=TextAlignment.Center,Anchor=ScreenAnchor.BottomCenter,Pivot=ScreenAnchor.BottomCenter,OffsetY=-Inbox.Bottom-20f,Layer=501});
                Inbox.Front??=Entity;
                Inbox.Bottom+=Height+10f;
            }
            private static string Write(QuestStory Story,QuestNode Node,in QuestProgress Progress){
                var Lines=new StringBuilder();
                Lines.Append(Node.Speaker.Length>0?Node.Speaker:Node.Title);
                if(Node.Text.Length>0){Lines.Append('\n').Append(Node.Text);}
                if(Node.Kind!=QuestNodeKind.Condition&&(Node.Ways.Length>1||Node.Kind==QuestNodeKind.Choice)){
                    for(var Index=0;Index<Node.Ways.Length;Index++){
                        if(Progress.CanEnter(Story.Find(Node.Ways[Index].To))){Lines.Append('\n').Append(Index+1).Append(". ").Append(Node.Ways[Index].Label);}
                    }
                }
                return Lines.ToString();
            }
        }

        """;
}
