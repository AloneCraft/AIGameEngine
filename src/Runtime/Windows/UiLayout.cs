using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary><see cref="UiElement"/> の種類。</summary>
[Obsolete("この UiKind は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public enum UiKind:byte { Text,Button,Toggle,Slider,Progress,Image,Space }
/// <summary>並べる向き。</summary>
[Obsolete("UiFlow は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public enum UiFlow:byte { Down,Right }
/// <summary>
/// 画面の部品を自動で並べる箱。直接の子の <see cref="UiElement"/> と、入れ子の <see cref="UiPanel"/> を、番号の順に並べる。大きさは中身から決まる。
/// 長さは <see cref="ScreenText"/> と同じで、短辺が 1080 の画面での値。
/// </summary>
[Obsolete("UiPanel は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
[SceneComponentOrder(SceneComponentCategory.Rendering,24)]
public struct UiPanel() {
    public UiFlow Flow=UiFlow.Down;
    /// <summary>画面の中の置き場所。入れ子の箱では使わない。</summary>
    public ScreenAnchor Anchor=ScreenAnchor.Center;
    public float OffsetX=0f;
    public float OffsetY=0f;
    /// <summary>部品どうしの間と、箱の縁からの間。</summary>
    public float Gap=10f;
    public float Padding=18f;
    /// <summary>箱の幅と高さの、小さいほうの限り。</summary>
    public float MinimumWidth=0f;
    public float MinimumHeight=0f;
    /// <summary>並べる向きと直角の方向に、部品を箱いっぱいに伸ばす。</summary>
    public bool Stretch=true;
    /// <summary>入れ子にするときの、親の箱の中の順番。</summary>
    public int Order=0;
    public float ColorR=0.05f;
    public float ColorG=0.07f;
    public float ColorB=0.1f;
    public float ColorA=0.86f;
    public int Layer=100;
    public bool Visible=true;
}
/// <summary>箱の中の部品 1 つ。<see cref="UiPanel"/> の直接の子に置く。押されたかどうかは <see cref="UiElementState"/> で読む。</summary>
[Obsolete("UiElement は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
[SceneComponentOrder(SceneComponentCategory.Rendering,25)]
public struct UiElement() {
    public UiKind Kind=UiKind.Text;
    /// <summary>並べる順番。小さい順。</summary>
    public int Order=0;
    public string Text="";
    /// <summary>焼いた字体。</summary>
    public string Font=ScreenUi.RobotoRegular;
    public float FontSize=26f;
    /// <summary>0 なら、中身から決める。</summary>
    public float Width=0f;
    public float Height=0f;
    /// <summary>つまみと進み具合の値。</summary>
    public float Value=0f;
    public float Minimum=0f;
    public float Maximum=1f;
    /// <summary>切り替えの入り切り。</summary>
    public bool On=false;
    /// <summary>false なら、薄くなって押せない。</summary>
    public bool Enabled=true;
    public string Image="";
    public float ColorR=0.2f;
    public float ColorG=0.62f;
    public float ColorB=0.9f;
}
/// <summary>部品の今の様子。<see cref="Clicked"/> と <see cref="Changed"/> は、起きたフレームだけ true。</summary>
[Obsolete("UiElementState は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public struct UiElementState:IRuntimeComponent<UiElement> {
    public bool Hovered;
    /// <summary>キーかゲームパッドで選ばれている。</summary>
    public bool Focused;
    public bool Held;
    public bool Clicked;
    public bool Changed;
}
/// <summary>箱と部品を集め、並べ、入力を当て、<see cref="ScreenUi"/> へ渡す。</summary>
[Obsolete("UiTree は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
[EngineService]
public sealed class UiTree {
    internal sealed class Node {
        internal Entity Entity;
        internal Entity?Parent;
        internal int Order;
        internal UiPanel?Panel;
        internal UiElement Element;
        internal UiElementState State;
        internal Vector2 Size;
        internal Vector2 Place;
        internal readonly List<Node>Children=[];
        internal bool Usable=>this.Panel is null&&this.Element.Enabled&&this.Element.Kind is UiKind.Button or UiKind.Toggle or UiKind.Slider;
    }
    private readonly Dictionary<Entity,Node>Nodes=[];
    private readonly List<Node>Flat=[];
    private UiInput?Input;
    private Entity?Focus;
    private Entity?Grabbed;
    private bool HeldBefore;
    private bool SubmitBefore;
    private float Repeat;
    /// <summary>この順に、選ぶ物が動く。</summary>
    internal IReadOnlyList<Node>Order=>this.Flat;
    /// <summary>カーソルが部品か箱の上にある。ゲームは、このとき世界の物を選ばないようにできる。</summary>
    public bool PointerOver { get;private set; }
    /// <summary>選ばれている部品。</summary>
    public Entity?Focused=>this.Focus;
    internal void Begin(){
        this.Nodes.Clear();
        this.Flat.Clear();
        this.Input=null;
    }
    internal void Set(in UiInput Input)=>this.Input=Input;
    internal void Add(Entity Entity,Entity?Parent,in UiPanel Panel)=>this.Nodes[Entity]=new(){ Entity=Entity,Parent=Parent,Order=Panel.Order,Panel=Panel };
    internal void Add(Entity Entity,Entity Parent,in UiElement Element)=>this.Nodes[Entity]=new(){ Entity=Entity,Parent=Parent,Order=Element.Order,Element=Element };
    internal bool TryRead(Entity Entity,out UiElement Element,out UiElementState State){
        var Found=this.Nodes.TryGetValue(Entity,out var Node);
        Element=Node?.Element??default;
        State=Node?.State??default;
        return Found;
    }
    /// <param name="Screen">画面の大きさ（短辺が 1080 の値）。</param>
    /// <param name="Pointer">カーソルの場所（同じ値）。画面の外なら null。</param>
    internal void Solve(Vector2 Screen,Vector2?Pointer,float Seconds,Func<string,string,float,Vector2>Measure,ScreenUi?Ui){
        List<Node>Roots=[];
        foreach(var Node in this.Nodes.Values){
            if(Node.Parent is{ } Parent&&this.Nodes.TryGetValue(Parent,out var Owner)&&Owner.Panel is not null&&!ReferenceEquals(Owner,Node)){ Owner.Children.Add(Node); } else if(Node.Panel is not null){ Roots.Add(Node); }
        }
        static int Compare(Node Left,Node Right)=>Left.Order!=Right.Order?Left.Order.CompareTo(Right.Order):Left.Entity.Id.CompareTo(Right.Entity.Id);
        Roots.Sort(Compare);
        foreach(var Node in this.Nodes.Values){ Node.Children.Sort(Compare); }
        Roots.RemoveAll(static Root=>!Root.Panel!.Value.Visible);
        foreach(var Root in Roots){
            Fit(Root,Measure);
            var Panel=Root.Panel!.Value;
            var Share=new Vector2(ScreenUiPlacement.FractionX(Panel.Anchor),ScreenUiPlacement.FractionY(Panel.Anchor));
            Arrange(Root,Share*(Screen-Root.Size)+new Vector2(Panel.OffsetX,Panel.OffsetY),Root.Size);
            this.Collect(Root);
        }
        if(Pointer is{ } Inside&&this.Input is not{ UsePointer:true }){ Pointer=null; }
        this.PointerOver=Pointer is{ } Over&&Roots.Exists(Root=>Contains(Root,Over));
        this.Apply(Pointer,Seconds);
        if(Ui is null){ return; }
        foreach(var Root in Roots){ this.Draw(Root,Ui,Root.Panel!.Value.Layer,Measure); }
    }
    private void Collect(Node Panel){
        foreach(var Child in Panel.Children){
            if(Child.Panel is{ } Inner){
                if(Inner.Visible){ this.Collect(Child); }
            } else {
                this.Flat.Add(Child);
            }
        }
    }
    /// <summary>中身から、箱と部品の大きさを決める。</summary>
    private static void Fit(Node Node,Func<string,string,float,Vector2>Measure){
        if(Node.Panel is not{ } Panel){
            var Element=Node.Element;
            var Text=string.IsNullOrEmpty(Element.Text)?Vector2.Zero:Measure(Element.Font,Element.Text,Element.FontSize);
            var Natural=Element.Kind switch {
                UiKind.Button=>Text+new Vector2(44f,20f),
                UiKind.Toggle=>new(Text.X+Element.FontSize*2.2f+14f,MathF.Max(Text.Y,Element.FontSize*1.2f)+8f),
                UiKind.Slider=>new(MathF.Max(Text.X,300f),Text.Y+30f),
                UiKind.Progress=>new(MathF.Max(Text.X,300f),Text.Y+18f),
                UiKind.Image=>new(96f),
                UiKind.Space=>new(12f),
                _=>Text,
            };
            Node.Size=new(Element.Width>0f?Element.Width:Natural.X,Element.Height>0f?Element.Height:Natural.Y);
            return;
        }
        var Along=0f;
        var Across=0f;
        var Down=Panel.Flow==UiFlow.Down;
        var Count=0;
        foreach(var Child in Node.Children){
            if(Child.Panel is{ Visible:false }){ continue; }
            Fit(Child,Measure);
            Along+=Down?Child.Size.Y:Child.Size.X;
            Across=MathF.Max(Across,Down?Child.Size.X:Child.Size.Y);
            Count++;
        }
        Along+=Math.Max(Count-1,0)*Panel.Gap;
        var Inner=Down?new Vector2(Across,Along):new Vector2(Along,Across);
        Node.Size=Vector2.Max(Inner+new Vector2(Panel.Padding*2f),new(Panel.MinimumWidth,Panel.MinimumHeight));
    }
    private static void Arrange(Node Node,Vector2 Place,Vector2 Size){
        Node.Place=Place;
        Node.Size=Size;
        if(Node.Panel is not{ } Panel){ return; }
        var Next=Place+new Vector2(Panel.Padding);
        var Room=Size-new Vector2(Panel.Padding*2f);
        foreach(var Child in Node.Children){
            if(Child.Panel is{ Visible:false }){ continue; }
            var Space=Child.Size;
            if(Panel.Flow==UiFlow.Down){
                if(Panel.Stretch&&Child.Element.Width<=0f){ Space.X=Room.X; }
                Arrange(Child,Next,Space);
                Next.Y+=Space.Y+Panel.Gap;
            } else {
                if(Panel.Stretch&&Child.Element.Height<=0f){ Space.Y=Room.Y; }
                Arrange(Child,Next,Space);
                Next.X+=Space.X+Panel.Gap;
            }
        }
    }
    private static bool Contains(Node Node,Vector2 Point)=>Point.X>=Node.Place.X&&Point.Y>=Node.Place.Y&&Point.X<Node.Place.X+Node.Size.X&&Point.Y<Node.Place.Y+Node.Size.Y;
    private void Apply(Vector2?Pointer,float Seconds){
        var Now=this.Input??new UiInput { UsePointer=false };
        var Pressed=Now.Held&&!this.HeldBefore;
        var Submitted=Now.Submit&&!this.SubmitBefore;
        this.HeldBefore=Now.Held;
        this.SubmitBefore=Now.Submit;
        // 押す場所が変わったときに、消えた部品や薄い部品を覚えたままにしない。
        if(this.Focus is{ } Chosen&&!this.Flat.Exists(Node=>Node.Entity==Chosen&&Node.Usable)){ this.Focus=null; }
        if(this.Grabbed is{ } Held&&!this.Flat.Exists(Node=>Node.Entity==Held&&Node.Usable)){ this.Grabbed=null; }
        foreach(var Node in this.Flat){
            if(!Node.Usable){ continue; }
            Node.State.Hovered=Pointer is{ } Point&&Contains(Node,Point);
            if(Node.State.Hovered&&Pressed){
                this.Grabbed=Node.Entity;
                this.Focus=Node.Entity;
            }
        }
        var Step=this.Step(in Now,Seconds);
        if(Step.Y!=0){ this.Move(Step.Y); }
        foreach(var Node in this.Flat){
            if(!Node.Usable){ continue; }
            ref var Element=ref Node.Element;
            var Mine=this.Grabbed==Node.Entity;
            Node.State.Focused=this.Focus==Node.Entity;
            Node.State.Held=Mine&&Now.Held||Node.State.Focused&&Now.Submit;
            // 押した部品の上で離したときに、押したことにする。
            var Click=Mine&&!Now.Held&&Node.State.Hovered||Node.State.Focused&&Submitted;
            if(Element.Kind==UiKind.Slider){
                var Before=Element.Value;
                var Range=Element.Maximum-Element.Minimum;
                if(Mine&&Now.Held&&Pointer is{ } At){ Element.Value=Element.Minimum+Math.Clamp((At.X-Node.Place.X-10f)/MathF.Max(Node.Size.X-20f,1f),0f,1f)*Range; }
                if(Node.State.Focused&&Step.X!=0){ Element.Value+=Step.X*Range*0.05f; }
                Element.Value=Math.Clamp(Element.Value,MathF.Min(Element.Minimum,Element.Maximum),MathF.Max(Element.Minimum,Element.Maximum));
                Node.State.Changed=Element.Value!=Before;
                continue;
            }
            Node.State.Clicked=Click;
            if(Click&&Element.Kind==UiKind.Toggle){
                Element.On=!Element.On;
                Node.State.Changed=true;
            }
        }
        if(!Now.Held){ this.Grabbed=null; }
    }
    /// <summary>倒し始めと、押し続けたときの繰り返しだけを、1 歩として返す。</summary>
    private (int X,int Y)Step(in UiInput Now,float Seconds){
        var X=MathF.Abs(Now.MoveX)>0.5f?MathF.Sign(Now.MoveX):0;
        var Y=MathF.Abs(Now.MoveY)>0.5f?MathF.Sign(Now.MoveY):0;
        if(X==0&&Y==0){
            this.Repeat=0f;
            return (0,0);
        }
        var First=this.Repeat==0f;
        this.Repeat+=MathF.Max(Seconds,1e-4f);
        if(!First&&this.Repeat<0.4f){ return (0,0); }
        if(!First){ this.Repeat-=0.1f; }
        return (X,Y);
    }
    private void Move(int Step){
        var Usable=this.Flat.FindAll(static Node=>Node.Usable);
        if(Usable.Count==0){ return; }
        var Index=Usable.FindIndex(Node=>Node.Entity==this.Focus);
        if(Index<0){ Index=Step>0?0:Usable.Count-1; } else { Index=(Index+Step+Usable.Count)%Usable.Count; }
        this.Focus=Usable[Index].Entity;
    }
    private void Draw(Node Node,ScreenUi Ui,int Layer,Func<string,string,float,Vector2>Measure){
        if(Node.Panel is{ } Panel){
            Box(Ui,Node.Place,Node.Size,new(Panel.ColorR,Panel.ColorG,Panel.ColorB,Panel.ColorA),Layer);
            foreach(var Child in Node.Children){
                if(Child.Panel is not{ Visible:false }){ this.Draw(Child,Ui,Layer+1,Measure); }
            }
            return;
        }
        var Element=Node.Element;
        var Main=new Vector4(Element.ColorR,Element.ColorG,Element.ColorB,1f);
        var White=new Vector4(1f);
        var Dark=new Vector4(0.16f,0.19f,0.24f,1f);
        if(!Element.Enabled){
            Main.W=0.3f;
            White.W=0.35f;
            Dark.W=0.5f;
        }
        if(Node.State.Focused){ Box(Ui,Node.Place-new Vector2(3f),Node.Size+new Vector2(6f),new(1f,0.82f,0.3f,1f),Layer); }
        var Place=Node.Place;
        var Size=Node.Size;
        var Text=string.IsNullOrEmpty(Element.Text)?Vector2.Zero:Measure(Element.Font,Element.Text,Element.FontSize);
        switch(Element.Kind){
            case UiKind.Text:
                Write(Ui,in Element,Place+new Vector2(0f,(Size.Y-Text.Y)*0.5f),White,Layer+2);
                break;
            case UiKind.Button:
                Box(Ui,Place,Size,Shade(Main,Node.State.Held?0.6f:Node.State.Hovered?1f:0.8f),Layer+1);
                Write(Ui,in Element,Place+(Size-Text)*0.5f,White,Layer+2);
                break;
            case UiKind.Toggle:{
                var Wide=Element.FontSize*2f;
                var Tall=Element.FontSize*1.1f;
                var Track=Place+new Vector2(4f,(Size.Y-Tall)*0.5f);
                if(Node.State.Focused||Node.State.Hovered){ Box(Ui,Place,Size,Dark,Layer+1); }
                Box(Ui,Track,new(Wide,Tall),Element.On?Main:new(0.32f,0.35f,0.4f,Main.W),Layer+1);
                Box(Ui,Track+new Vector2(Element.On?Wide-Tall+3f:3f,3f),new(Tall-6f),White,Layer+2);
                Write(Ui,in Element,Place+new Vector2(Wide+14f,(Size.Y-Text.Y)*0.5f),White,Layer+2);
                break;
            }
            case UiKind.Slider:
            case UiKind.Progress:{
                if(Node.State.Focused){ Box(Ui,Place,Size,Dark,Layer+1); }
                Write(Ui,in Element,Place,White,Layer+3);
                var Range=Element.Maximum-Element.Minimum;
                var Part=Range==0f?0f:Math.Clamp((Element.Value-Element.Minimum)/Range,0f,1f);
                var Slider=Element.Kind==UiKind.Slider;
                var Inset=Slider?10f:0f;
                var Bar=Place+new Vector2(Inset,Text.Y+(Slider?12f:6f));
                var Wide=Size.X-Inset*2f;
                var Tall=Slider?6f:12f;
                Box(Ui,Bar,new(Wide,Tall),new(0.32f,0.35f,0.4f,Main.W),Layer+2);
                Box(Ui,Bar,new(Wide*Part,Tall),Main,Layer+3);
                if(Slider){ Box(Ui,Bar+new Vector2(Wide*Part-8f,Tall*0.5f-11f),new(16f,22f),Node.State.Hovered||Node.State.Held?new(1f,0.92f,0.6f,1f):White,Layer+4); }
                break;
            }
            case UiKind.Image:
                Ui.Add(new ScreenImage { Image=Element.Image??"",Width=Size.X,Height=Size.Y,OffsetX=Place.X,OffsetY=Place.Y,ColorA=White.W,Layer=Layer+2 });
                break;
        }
    }
    private static Vector4 Shade(Vector4 Color,float Amount)=>new(Color.X*Amount,Color.Y*Amount,Color.Z*Amount,Color.W);
    private static void Box(ScreenUi Ui,Vector2 Place,Vector2 Size,Vector4 Color,int Layer){
        // 大きさ 0 の画像は「画像の大きさ」の意味になるので、出さない。
        if(!(Size.X>0f)||!(Size.Y>0f)||!(Color.W>0f)){ return; }
        Ui.Add(new ScreenImage { Width=Size.X,Height=Size.Y,OffsetX=Place.X,OffsetY=Place.Y,ColorR=Color.X,ColorG=Color.Y,ColorB=Color.Z,ColorA=Color.W,Layer=Layer });
    }
    private static void Write(ScreenUi Ui,in UiElement Element,Vector2 Place,Vector4 Color,int Layer){
        if(!string.IsNullOrEmpty(Element.Text)){ Ui.Add(new ScreenText { Text=Element.Text,Font=Element.Font,Size=Element.FontSize,OffsetX=Place.X,OffsetY=Place.Y,ColorR=Color.X,ColorG=Color.Y,ColorB=Color.Z,ColorA=Color.W,Layer=Layer }); }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[Obsolete("UiTree と一緒に無くなる。")]
internal struct UiTreeBegin:IWorldSystem {
    public void Update(UiTree Tree,ref State State)=>Tree.Begin();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiTreeBegin))]
[Obsolete("UiTree と一緒に無くなる。")]
internal struct UiTreeCollect:ISystem {
    public void Update(in UiInput Input,UiTree Tree)=>Tree.Set(in Input);
    public void Update(Entity Entity,in UiPanel Panel,UiTree Tree,ref State State){
        Entity?Owner=null;
        if(State.World.TryGetComponent(Entity,out Parent Parent)){ Owner=Parent.Value; }
        Tree.Add(Entity,Owner,in Panel);
    }
    public void Update(Entity Entity,in UiElement Element,in Parent Owner,UiTree Tree)=>Tree.Add(Entity,Owner.Value,in Element);
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiTreeCollect))]
[RunsBefore(typeof(ScreenTextCollect))]
[Obsolete("UiTree と一緒に無くなる。")]
internal struct UiTreeSolve:IWorldSystem {
    public void Update(UiTree Tree,EngineHost Host,ref State State){
        if(Host.Renderer is not{ } Renderer||Renderer.SurfaceWidth<=0||Renderer.SurfaceHeight<=0){ return; }
        var Ui=Host.Ui;
        var Scale=ScreenUi.ScaleOf(Renderer.SurfaceWidth,Renderer.SurfaceHeight,Ui.ReferenceShortestSide);
        var Screen=new Vector2(Renderer.SurfaceWidth,Renderer.SurfaceHeight)/Scale;
        var Cursor=Host.Cursor;
        Vector2?Pointer=null;
        if(Cursor.Inside){ Pointer=new Vector2(Cursor.X,Cursor.Y)*Screen; }
        Tree.Solve(Screen,Pointer,State.FrameDeltaSeconds,Ui.MeasureText,Ui);
    }
}
/// <summary>結果を部品へ書き戻す。次のフレームのゲームの System が読む。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiTreeSolve))]
[Obsolete("UiTree と一緒に無くなる。")]
internal struct UiTreeWriteback:ISystem {
    public void Update(Entity Entity,ref UiElement Element,ref UiElementState Result,UiTree Tree){
        if(!Tree.TryRead(Entity,out var Solved,out var State)){
            Result=default;
            return;
        }
        Element.Value=Solved.Value;
        Element.On=Solved.On;
        Result=State;
    }
}
