using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using CSharpGameEngine.Contracts;

namespace AIGameEngine.Editor;

/// <summary>プラットフォーム非依存のビューポート座標（画素単位）。</summary>
internal readonly record struct ViewportPoint(int X,int Y);

/// <summary>プラットフォーム非依存のビューポート寸法（画素単位）。</summary>
internal readonly record struct ViewportSize(int Width,int Height);

/// <summary>
/// 選んだ物の移動・回転・拡縮。つかむ場所の判定と、ドラッグの結果の計算だけを行い、描画は呼び出し側に任せる。
/// 移動は親の向き、回転と拡縮は物自身の向きの軸で行う。保存する値がその向きで決まるため、見た目と値が一致する。
/// </summary>
internal sealed class SceneGizmo {
    private sealed record Handle(string Id,string Path,string Name,JsonObject Members,Matrix4x4 Parent,Matrix4x4 World);
    private static readonly string[] Keys=["R","U","F"];
    private static readonly Vector3[] Units=[Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ];
    /// <summary>軸の長さ。表示の高さに対する割合で、遠くても近くても同じ大きさに見える。</summary>
    private const float ScreenLength=.13f;

    private readonly List<Handle> Handles=[];
    private RenderPreviewCamera Camera;
    private ViewportSize Size;
    private Handle? Selected;
    private int Axis=-1;
    private ViewportPoint Start;
    private float StartAlong;
    private double? LastAngle;
    /// <summary>ドラッグの量。移動は世界の長さ、回転はラジアン、拡縮は倍率 − 1。</summary>
    private double Amount;
    private bool Dragged;

    internal string Mode="Position";
    internal string? Selection=>this.Selected?.Id;
    internal string SelectionName=>this.Selected?.Name??"";
    /// <summary>ポインターが重なっている軸。なければ -1。</summary>
    internal int Hover{get;private set;}=-1;
    /// <summary>ドラッグ中の軸。なければ -1。</summary>
    internal int Active=>this.Axis;
    /// <summary>ドラッグを始めた、輪の上の角度。</summary>
    internal float TurnFrom{get;private set;}
    /// <summary>始めてから回した角度。1 周を超えても続けて数える。</summary>
    internal bool Turning=>this.Axis>=0&&this.Mode=="Rotation";
    internal float Turned=>this.Axis>=0&&this.Mode=="Rotation"?(float)this.Amount:0;

    internal SceneGizmo(Document Doc,ViewportSize Size,RenderPreviewCamera Camera){
        this.Camera=Camera;
        this.Size=Size;
        this.Visit(JsonNode.Parse(Doc.Text)!["root"]!.AsObject(),"(root)",Matrix4x4.Identity);
    }

    // ---- シーンの値 ----

    private static Vector3 Vector(JsonNode? Value,Vector3 Default)=>
        Value is JsonObject Obj?new((float?)Obj["R"]??Default.X,(float?)Obj["U"]??Default.Y,(float?)Obj["F"]??Default.Z):Default;
    private static Quaternion Rotation(JsonNode? Value){
        if(Value is not JsonObject Obj){return Quaternion.Identity;}
        if(Obj["EulerRuf"] is { } Euler){
            var Turns=Vector(Euler,Vector3.Zero)*MathF.Tau;
            return Quaternion.CreateFromYawPitchRoll(Turns.Y,Turns.X,Turns.Z);
        }
        return Quaternion.Normalize(new Quaternion(Vector(Value,Vector3.Zero),(float?)Obj["W"]??1));
    }
    private static Matrix4x4 WorldOf(JsonObject Members,Matrix4x4 Parent)=>
        Matrix4x4.CreateScale(Vector(Members["Scale"],Vector3.One))*Matrix4x4.CreateFromQuaternion(Rotation(Members["Rotation"]))*
        Matrix4x4.CreateTranslation(Vector(Members["Position"],Vector3.Zero))*Parent;
    private void Visit(JsonObject Node,string Path,Matrix4x4 Parent){
        var Members=Node["components"]?.AsArray().OfType<JsonObject>()
            .FirstOrDefault(Component=>(string?)Component["type"]=="CSharpGameEngine.Entities.Transform")?["members"]?.AsObject();
        var World=Parent;
        if(Members!=null){
            World=WorldOf(Members,Parent);
            var Id=(string)Node["id"]!;
            this.Handles.Add(new(Id,Path,(string?)Node["name"]??Id,Members,Parent,World));
        }
        if(Node["children"] is not JsonArray Children){return;}
        for(var Index=0;Index<Children.Count;Index++){
            this.Visit(Children[Index]!.AsObject(),Path=="(root)"?Index.ToString():Path+"/"+Index,World);
        }
    }

    // ---- 画面との対応 ----

    private Vector3 Eye=>new(this.Camera.Position[0],this.Camera.Position[1],this.Camera.Position[2]);
    private Quaternion Orientation=>new(this.Camera.Rotation[0],this.Camera.Rotation[1],this.Camera.Rotation[2],this.Camera.Rotation[3]);
    private float ViewHeight=>2*MathF.Tan(this.Camera.FovYRadians/2);
    private Vector3 InView(Vector3 World)=>Vector3.Transform(World-this.Eye,Quaternion.Inverse(this.Orientation));
    private Vector2? Project(Vector3 World){
        var Local=this.InView(World);
        if(Local.Z<=this.Camera.NearZ){return null;}
        var Scale=this.Size.Height/(this.ViewHeight*Local.Z);
        return new(this.Size.Width*.5f+Local.X*Scale,this.Size.Height*.5f-Local.Y*Scale);
    }
    private Vector3 Ray(ViewportPoint At){
        var Scale=this.ViewHeight/Math.Max(1,this.Size.Height);
        return Vector3.Normalize(Vector3.Transform(new Vector3((At.X-this.Size.Width*.5f)*Scale,(this.Size.Height*.5f-At.Y)*Scale,1),this.Orientation));
    }

    /// <summary>選んだ物の中心。</summary>
    internal Vector3 Origin=>this.Selected?.World.Translation??default;
    /// <summary>移動のドラッグで、中心が動いた量。</summary>
    internal Vector3 Shift=>this.Axis>=0&&this.Mode=="Position"?this.Direction(this.Axis)*(float)this.Amount:default;
    internal float Length=>this.LengthOf(this.Origin);
    private float LengthOf(Vector3 At)=>MathF.Max(this.InView(At).Z,this.Camera.NearZ)*this.ViewHeight*ScreenLength;
    /// <summary>今の道具で使う軸の、世界での向き。</summary>
    internal Vector3 Direction(int Index){
        if(this.Selected is not { } H){return Units[Index];}
        var Frame=H.Parent;
        if(this.Mode!="Position"){Frame=Matrix4x4.CreateFromQuaternion(Rotation(H.Members["Rotation"]))*H.Parent;}
        var Found=Vector3.TransformNormal(Units[Index],Frame);
        return Found.LengthSquared()<1e-12f?Units[Index]:Vector3.Normalize(Found);
    }
    /// <summary>軸の先端。</summary>
    internal Vector3 Tip(int Index)=>this.Origin+this.Direction(Index)*this.Length;
    /// <summary>軸のまわりの輪の上の点。角度は、次の軸から、その次の軸へ向かって増える。</summary>
    internal Vector3 OnRing(int Index,float Angle,float Scale=1){
        var (Sin,Cos)=MathF.SinCos(Angle);
        return this.Origin+(this.Direction((Index+1)%3)*Cos+this.Direction((Index+2)%3)*Sin)*(this.Length*Scale);
    }
    /// <summary>待っているときに見せる 4 分の 1 の弧。カメラに近い側を向く。</summary>
    internal (float From,float To) Quarter(int Index){
        var Toward=this.Eye-this.Origin;
        var A=Vector3.Dot(this.Direction((Index+1)%3),Toward)>=0;
        var B=Vector3.Dot(this.Direction((Index+2)%3),Toward)>=0;
        const float Right=MathF.PI/2;
        if(A){return B?(0,Right):(-Right,0);}
        return B?(Right,2*Right):(2*Right,3*Right);
    }
    internal (Vector2 A,Vector2 B)? ScreenAxis(int Index)=>
        this.Selected!=null&&this.Project(this.Origin) is { } From&&this.Project(this.Tip(Index)) is { } End?(From,End):null;
    /// <summary>つかめる場所の真ん中。移動と拡縮は軸、回転は弧の中央。</summary>
    internal Vector2? GrabPoint(int Index){
        if(this.Mode!="Rotation"){return this.ScreenAxis(Index) is { } Line?(Line.A+Line.B)*.5f:null;}
        var (From,To)=this.Quarter(Index);
        return this.Selected==null?null:this.Project(this.OnRing(Index,(From+To)*.5f));
    }

    internal void Select(string? Id)=>this.Selected=this.Handles.FirstOrDefault(H=>H.Id==Id);
    internal void SetView(RenderPreviewCamera Camera,ViewportSize Size){this.Camera=Camera;this.Size=Size;}
    internal void PointerDown(ViewportPoint At){
        if(this.TryBeginAxis(At)){return;}
        var Cursor=new Vector2(At.X,At.Y);
        this.Selected=this.Handles.Select(H=>(Handle:H,Screen:this.Project(H.World.Translation)))
            .Where(Item=>Item.Screen!=null&&Vector2.Distance(Item.Screen.Value,Cursor)<20)
            .OrderBy(Item=>Vector2.DistanceSquared(Item.Screen!.Value,Cursor)).Select(Item=>Item.Handle).FirstOrDefault();
    }

    // ---- つかむ ----

    private (int Axis,float Angle) Find(ViewportPoint At){
        var Found=(Axis:-1,Angle:0f);
        if(this.Selected==null||this.Project(this.Origin) is not { } Center){return Found;}
        var Cursor=new Vector2(At.X,At.Y);
        var Best=10f;
        for(var Index=0;Index<3;Index++){
            if(this.Mode!="Rotation"){
                if(this.Project(this.Tip(Index)) is not { } End||Vector2.DistanceSquared(Center,End)<4){continue;}
                Check(Center,End,Index,0,0);
                continue;
            }
            // 扇の面は素通しにし、弧だけをつかめるようにする。
            var (From,To)=this.Quarter(Index);
            const int Steps=24;
            for(var Step=0;Step<Steps;Step++){
                var A=From+(To-From)*Step/Steps;
                var B=From+(To-From)*(Step+1)/Steps;
                if(this.Project(this.OnRing(Index,A)) is { } P&&this.Project(this.OnRing(Index,B)) is { } Q){Check(P,Q,Index,A,B);}
            }
        }
        return Found;
        void Check(Vector2 A,Vector2 B,int Index,float FromAngle,float ToAngle){
            var Part=Math.Clamp(Vector2.Dot(Cursor-A,B-A)/MathF.Max(1e-6f,Vector2.DistanceSquared(A,B)),0,1);
            var Distance=Vector2.Distance(Cursor,Vector2.Lerp(A,B,Part));
            if(Distance>=Best){return;}
            Best=Distance;
            Found=(Index,FromAngle+(ToAngle-FromAngle)*Part);
        }
    }
    /// <summary>ポインターの下の軸を調べる。変わったら真を返す。</summary>
    internal bool PointAt(ViewportPoint? At){
        var Next=At is { } Place?this.Find(Place).Axis:-1;
        var Changed=Next!=this.Hover;
        this.Hover=Next;
        return Changed;
    }
    internal bool TryBeginAxis(ViewportPoint At){
        (this.Axis,this.TurnFrom)=this.Find(At);
        this.Start=At;
        this.Amount=0;
        this.Dragged=false;
        if(this.Axis<0){return false;}
        this.LastAngle=this.AngleAt(At);
        this.StartAlong=this.AlongAxis(At)??0;
        return true;
    }
    internal void Cancel(){this.Axis=-1;this.Amount=0;}

    /// <summary>ポインターの指す場所の、輪の面の上での角度。輪が真横に近いときは null。</summary>
    private double? AngleAt(ViewportPoint At){
        var Normal=this.Direction(this.Axis);
        if(MathF.Abs(Vector3.Dot(Normal,Vector3.Normalize(this.Origin-this.Eye)))<.2f){return null;}
        var Ray=this.Ray(At);
        var Distance=Vector3.Dot(Normal,this.Origin-this.Eye)/Vector3.Dot(Normal,Ray);
        if(!float.IsFinite(Distance)||Distance<=0){return null;}
        var Local=this.Eye+Ray*Distance-this.Origin;
        return Math.Atan2(Vector3.Dot(Local,this.Direction((this.Axis+2)%3)),Vector3.Dot(Local,this.Direction((this.Axis+1)%3)));
    }
    /// <summary>軸の上で、ポインターの指す線にいちばん近い場所。軸が奥を向いているときは null。</summary>
    private float? AlongAxis(ViewportPoint At){
        var Along=this.Direction(this.Axis);
        var Ray=this.Ray(At);
        var Cos=Vector3.Dot(Along,Ray);
        var Offset=this.Origin-this.Eye;
        if(1-Cos*Cos<.02f){return null;}
        var Found=(Cos*Vector3.Dot(Ray,Offset)-Vector3.Dot(Along,Offset))/(1-Cos*Cos);
        return Vector3.Dot(Ray,Offset)+Cos*Found>0?Found:null;
    }

    // ---- ドラッグ ----

    /// <summary>ドラッグを進める。物の見た目に掛ける変換は <see cref="Moved"/>、保存する値は <see cref="Edit"/> で得る。</summary>
    internal void PointerMove(ViewportPoint At){
        if(this.Axis<0||this.Selected is not { } H){return;}
        var Drag=new Vector2(At.X-this.Start.X,At.Y-this.Start.Y);
        // 押しただけのわずかなずれでは動かさない。
        if(!this.Dragged&&Drag.LengthSquared()<4){return;}
        this.Dragged=true;
        if(this.Mode=="Rotation"){
            if(this.LastAngle==null){
                // 輪が真横を向いている。つかんだ場所の弧に沿った移動量で回す。
                if(this.Project(this.OnRing(this.Axis,this.TurnFrom)) is { } P&&this.Project(this.OnRing(this.Axis,this.TurnFrom+.01f)) is { } Q&&P!=Q){
                    var Along=(Q-P)*100;
                    // 正面を向いた端では弧が点に見える。1 画素が 0.05 ラジアンより大きくならないようにする。
                    this.Amount=Vector2.Dot(Drag,Along)/MathF.Max(Along.LengthSquared(),400);
                }
            }else if(this.AngleAt(At) is { } Angle){
                this.Amount+=Math.IEEERemainder(Angle-this.LastAngle.Value,Math.Tau);
                this.LastAngle=Angle;
            }
            return;
        }
        if(this.ScreenAxis(this.Axis) is not { } Line){return;}
        var OnScreen=Line.B-Line.A;
        var Pixels=Vector2.Dot(Drag,OnScreen)/MathF.Max(OnScreen.Length(),4);
        if(this.Mode=="Scale"){
            this.Amount=Math.Max(-.99,Pixels/Math.Max(20,OnScreen.Length()));
            return;
        }
        var Next=this.AlongAxis(At)-this.StartAlong??Pixels*this.Length/MathF.Max(OnScreen.Length(),4);
        // 地平線の近くでは、わずかな動きで無限に遠くなる。
        if(MathF.Abs(Next)<this.Length*1000){this.Amount=Next;}
    }

    /// <summary>今のドラッグの結果。動かしていなければ null。</summary>
    internal (string Id,string Member,JsonElement Value)? Edit(){
        if(this.Axis<0||!this.Dragged||this.Selected is not { } H){return null;}
        return (H.Id,this.Mode,JsonValueElement(this.Result(H)));
    }
    private JsonObject Result(Handle H){
        if(this.Mode=="Rotation"){
            return TurnsOf(Quaternion.Normalize(Rotation(H.Members["Rotation"])*Quaternion.CreateFromAxisAngle(Units[this.Axis],(float)this.Amount)));
        }
        var IsScale=this.Mode=="Scale";
        var Default=IsScale?1d:0d;
        var Axes=H.Members[this.Mode]?.DeepClone().AsObject()??new JsonObject{["R"]=Default,["U"]=Default,["F"]=Default};
        var Key=Keys[this.Axis];
        var Before=(double?)Axes[Key]??Default;
        double Delta,Step;
        if(IsScale){
            Delta=Before*this.Amount;
            Step=Math.Abs(Before)*.01;
        }else{
            // 画面の 1 画素に当たる長さより細かい端数は、合わせられないので捨てる。
            var Local=Math.Max(.0001f,Vector3.TransformNormal(Units[this.Axis],H.Parent).Length());
            Delta=this.Amount/Local;
            Step=this.Length/(ScreenLength*Math.Max(1,this.Size.Height))/Local;
        }
        var Digits=Step>0?Math.Clamp((int)Math.Ceiling(-Math.Log10(Step)),0,12):12;
        Delta=Math.Round(Delta,Digits);
        if(Axes[Key] is JsonValue Existing&&Existing.TryGetValue<decimal>(out var Current)&&
            double.IsFinite(Delta)&&Math.Abs(Delta)<1e20&&Math.Abs(Current)<decimal.MaxValue/2){
            Axes[Key]=Current+(decimal)Delta;
        }else{
            Axes[Key]=Before+Delta;
        }
        return Axes;
    }
    /// <summary>元の形に掛けると、ドラッグの結果の形になる変換。子も同じ変換で動く。</summary>
    internal Matrix4x4? Moved(){
        if(this.Axis<0||!this.Dragged||this.Selected is not { } H||!Matrix4x4.Invert(H.World,out var Back)){return null;}
        var Members=H.Members.DeepClone().AsObject();
        // 計算したばかりの値は decimal のままで、float として読めない。保存した値と同じ形に直してから読む。
        Members[this.Mode]=JsonNode.Parse(this.Result(H).ToJsonString());
        return Back*WorldOf(Members,H.Parent);
    }
    /// <summary>保存する前の値 1 つを、実行側のプレビューへ渡す形にする。</summary>
    internal RenderPreviewTransformOverride? Override(string Id,string Member,JsonElement Value){
        if(this.Handles.FirstOrDefault(Item=>Item.Id==Id) is not { } H){return null;}
        var Members=H.Members.DeepClone().AsObject();
        Members[Member]=JsonNode.Parse(Value.GetRawText());
        var (At,Turn,Size)=(Vector(Members["Position"],Vector3.Zero),Rotation(Members["Rotation"]),Vector(Members["Scale"],Vector3.One));
        return new(){ObjectId=H.Path,Position=[At.X,At.Y,At.Z],Rotation=[Turn.X,Turn.Y,Turn.Z,Turn.W],Scale=[Size.X,Size.Y,Size.Z]};
    }
    internal (string Id,string Member,JsonElement Value)? PointerUp(ViewportPoint At){
        this.PointerMove(At);
        var Found=this.Edit();
        this.Cancel();
        return Found;
    }
    private static JsonElement JsonValueElement(JsonObject Value){
        using var Document=JsonDocument.Parse(Value.ToJsonString());
        return Document.RootElement.Clone();
    }

    /// <summary>選んだ物の F の向き。光源では、光の進む向き。</summary>
    internal Vector3 Facing=>this.Selected is { } H?FacingOf(H):Vector3.UnitZ;
    private static Vector3 FacingOf(Handle H){
        var Found=Vector3.TransformNormal(Vector3.UnitZ,H.World);
        return Found.LengthSquared()<1e-12f?Vector3.UnitZ:Vector3.Normalize(Found);
    }
    /// <summary>
    /// 光源を世界の軸で回す。<paramref name="Yaw"/> は U の軸のまわり、<paramref name="Pitch"/> は高さ。
    /// 真上と真下を越えると左右が入れ替わるので、その手前で止め、止めた後の <paramref name="Pitch"/> も返す。
    /// </summary>
    internal (JsonElement Value,Vector3 Forward,float Pitch)? TurnLight(string Id,float Yaw,float Pitch){
        if(this.Handles.FirstOrDefault(Item=>Item.Id==Id) is not { } H){return null;}
        var Forward=FacingOf(H);
        const float Limit=89.5f*MathF.PI/180;
        var Rise=MathF.Asin(Math.Clamp(Forward.Y,-1,1));
        Pitch=Math.Clamp(Rise+Pitch,-Limit,Limit)-Rise;
        var Around=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw);
        var Side=Vector3.Cross(Vector3.Transform(Forward,Around),Vector3.UnitY);
        if(Side.LengthSquared()<1e-6f){Side=Vector3.UnitX;}
        var Turn=Quaternion.CreateFromAxisAngle(Vector3.Normalize(Side),Pitch)*Around;
        // 親が回っていても世界の軸で回るように、親の回転を外してから値へ戻す。
        var Outer=Matrix4x4.Decompose(H.Parent,out _,out var Parent,out _)?Parent:Quaternion.Identity;
        var Local=Quaternion.Normalize(Quaternion.Inverse(Outer)*Turn*Outer*Rotation(H.Members["Rotation"]));
        return (JsonValueElement(TurnsOf(Local)),Vector3.Transform(Forward,Turn),Pitch);
    }
    private static JsonObject TurnsOf(Quaternion Value){
        var Parts=RotationValue.Read(new JsonObject{["R"]=Value.X,["U"]=Value.Y,["F"]=Value.Z,["W"]=Value.W});
        return RotationValue.Write(Parts.Select(Part=>
            decimal.Round(decimal.Parse(Part,NumberStyles.Float,CultureInfo.InvariantCulture),5).ToString("0.#####",CultureInfo.InvariantCulture)).ToArray()).AsObject();
    }

    /// <summary>実行側のプレビューに渡す、選択と軸の線。</summary>
    internal RenderPreviewFrame Frame(){
        var Frame=new RenderPreviewFrame{Camera=this.Camera};
        if(this.Selected is not { } H){return Frame;}
        Frame.Objects=[new RenderPreviewObjectTransform{ObjectId=H.Path,SelectionWeight=1}];
        var Vertices=new List<RenderPreviewOverlayVertex>();
        for(var Index=0;Index<3;Index++){
            float[] Color=[Index==0?1:.2f,Index==1?1:.2f,Index==2?1:.2f,1];
            if(this.Mode!="Rotation"){
                Add(this.Origin,this.Tip(Index),Color);
                continue;
            }
            var (From,To)=this.Quarter(Index);
            for(var Step=0;Step<12;Step++){
                Add(this.OnRing(Index,From+(To-From)*Step/12),this.OnRing(Index,From+(To-From)*(Step+1)/12),Color);
            }
        }
        Frame.OverlayLines=Vertices.ToArray();
        return Frame;
        void Add(Vector3 A,Vector3 B,float[] Color){
            Vertices.Add(new(){Position=[A.X,A.Y,A.Z],Color=Color});
            Vertices.Add(new(){Position=[B.X,B.Y,B.Z],Color=Color});
        }
    }
}
