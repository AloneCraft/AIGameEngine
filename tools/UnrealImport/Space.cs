using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// UE の置き方（cm、X 前・Y 右・Z 上）。エンジンの座標（m、R・U・F）へは R=X、U=Z、F=−Y で移す。この対応は回転なので、向きの表と裏は変わらない。
/// 形の書き出し（glTF）と、エンジンの glTF の読み込みを合わせた対応と同じである。
/// </summary>
internal readonly record struct Place(double X,double Y,double Z,double Qx,double Qy,double Qz,double Qw,double Sx,double Sy,double Sz){
    internal static readonly Place Identity=new(0,0,0,0,0,0,1,1,1,1);
    internal static Place Read(JsonElement Value){
        var Location=Numbers(Value.GetProperty("location"));
        var Rotation=Numbers(Value.GetProperty("rotation"));
        var Scale=Numbers(Value.GetProperty("scale"));
        return new(Location[0],Location[1],Location[2],Rotation[0],Rotation[1],Rotation[2],Rotation[3],Scale[0],Scale[1],Scale[2]);
    }
    private static double[] Numbers(JsonElement Value)=>[.. Value.EnumerateArray().Select(static Item=>Item.GetDouble())];
    internal (double X,double Y,double Z) Rotate(double Vx,double Vy,double Vz){
        var Tx=2*(this.Qy*Vz-this.Qz*Vy);
        var Ty=2*(this.Qz*Vx-this.Qx*Vz);
        var Tz=2*(this.Qx*Vy-this.Qy*Vx);
        return (Vx+this.Qw*Tx+this.Qy*Tz-this.Qz*Ty,Vy+this.Qw*Ty+this.Qz*Tx-this.Qx*Tz,Vz+this.Qw*Tz+this.Qx*Ty-this.Qy*Tx);
    }
    private static double Safe(double Scale){
        if(Math.Abs(Scale)<1e-8){ return 0; }
        return 1/Scale;
    }
    /// <summary>親から見た置き方。UE の FTransform と同じ計算をする。</summary>
    internal Place RelativeTo(Place Parent){
        var Back=Parent with { Qx=-Parent.Qx,Qy=-Parent.Qy,Qz=-Parent.Qz };
        var (X,Y,Z)=Back.Rotate(this.X-Parent.X,this.Y-Parent.Y,this.Z-Parent.Z);
        var (Ix,Iy,Iz)=(Safe(Parent.Sx),Safe(Parent.Sy),Safe(Parent.Sz));
        return new(X*Ix,Y*Iy,Z*Iz,
            Back.Qw*this.Qx+Back.Qx*this.Qw+Back.Qy*this.Qz-Back.Qz*this.Qy,
            Back.Qw*this.Qy-Back.Qx*this.Qz+Back.Qy*this.Qw+Back.Qz*this.Qx,
            Back.Qw*this.Qz+Back.Qx*this.Qy-Back.Qy*this.Qx+Back.Qz*this.Qw,
            Back.Qw*this.Qw-Back.Qx*this.Qx-Back.Qy*this.Qy-Back.Qz*this.Qz,
            this.Sx*Ix,this.Sy*Iy,this.Sz*Iz);
    }
    /// <summary>
    /// UE の行列（行が、部品の X・Y・Z の軸の行き先と、位置）から作る。長さが 0 の軸は、残りの軸に直角な向きとみなす。
    /// UE の FTransform は、長さが 0 の軸が 1 つでもあると向きを捨てる。絵は行列のまま描くので、それでは向きが合わない。
    /// </summary>
    internal static Place FromRows(double[] X,double[] Y,double[] Z,double[] W){
        static double Length(double[] Row)=>Math.Sqrt(Row[0]*Row[0]+Row[1]*Row[1]+Row[2]*Row[2]);
        static double[] Cross(double[] A,double[] B)=>[A[1]*B[2]-A[2]*B[1],A[2]*B[0]-A[0]*B[2],A[0]*B[1]-A[1]*B[0]];
        static double[] Side(double[] Row){
            if(Math.Abs(Row[0])<0.9){ return Cross(Row,[1,0,0]); }
            return Cross(Row,[0,1,0]);
        }
        double[][] Axes=[[.. X],[.. Y],[.. Z]];
        double[] Scale=[Length(X),Length(Y),Length(Z)];
        var Known=new bool[3];
        for(var Index=0;Index<3;Index++){
            Known[Index]=Scale[Index]>1e-8;
            if(Known[Index]){ Unit(Axes[Index]); }else{ Scale[Index]=0; }
        }
        if(!Known[0]&&!Known[1]&&!Known[2]){ return new(W[0],W[1],W[2],0,0,0,1,0,0,0); }
        // 1 つしか分からなければ、まず直角な向きを 1 つ決める。
        for(var Index=0;Index<3&&Known.Count(static Item=>Item)==1;Index++){
            var Other=Array.IndexOf(Known,true);
            if(Known[Index]){ continue; }
            Axes[Index]=Side(Axes[Other]);
            Unit(Axes[Index]);
            Known[Index]=true;
        }
        var Lost=Array.IndexOf(Known,false);
        if(Lost>=0){
            Axes[Lost]=Cross(Axes[(Lost+1)%3],Axes[(Lost+2)%3]);
            Unit(Axes[Lost]);
        }
        // 裏返しの行列は、UE と同じように X の大きさを負にして表す。
        var Up=Cross(Axes[0],Axes[1]);
        if(Up[0]*Axes[2][0]+Up[1]*Axes[2][1]+Up[2]*Axes[2][2]<0){
            Scale[0]=-Scale[0];
            Axes[0]=[-Axes[0][0],-Axes[0][1],-Axes[0][2]];
        }
        var (Qx,Qy,Qz,Qw)=Turn(Axes);
        return new(W[0],W[1],W[2],Qx,Qy,Qz,Qw,Scale[0],Scale[1],Scale[2]);
        static void Unit(double[] Row){
            var Size=Length(Row);
            for(var Index=0;Index<3;Index++){ Row[Index]/=Size; }
        }
    }
    /// <summary>軸の行き先（長さ 1、互いに直角）から向きを作る。割る数が小さくならない成分から求める。</summary>
    private static (double X,double Y,double Z,double W) Turn(double[][] Axes){
        var (Xx,Yy,Zz)=(Axes[0][0],Axes[1][1],Axes[2][2]);
        var Sum=Xx+Yy+Zz;
        if(Sum>0){
            var Root=Math.Sqrt(Sum+1)*2;
            return ((Axes[1][2]-Axes[2][1])/Root,(Axes[2][0]-Axes[0][2])/Root,(Axes[0][1]-Axes[1][0])/Root,Root/4);
        }
        if(Xx>=Yy&&Xx>=Zz){
            var Root=Math.Sqrt(1+Xx-Yy-Zz)*2;
            return (Root/4,(Axes[0][1]+Axes[1][0])/Root,(Axes[2][0]+Axes[0][2])/Root,(Axes[1][2]-Axes[2][1])/Root);
        }
        if(Yy>=Zz){
            var Root=Math.Sqrt(1+Yy-Xx-Zz)*2;
            return ((Axes[0][1]+Axes[1][0])/Root,Root/4,(Axes[1][2]+Axes[2][1])/Root,(Axes[2][0]-Axes[0][2])/Root);
        }
        var Last=Math.Sqrt(1+Zz-Xx-Yy)*2;
        return ((Axes[2][0]+Axes[0][2])/Last,(Axes[1][2]+Axes[2][1])/Last,Last/4,(Axes[0][1]-Axes[1][0])/Last);
    }
    /// <summary>エンジンの位置・向き・大きさ。</summary>
    internal (double[] Position,double[] Rotation,double[] Scale) ToEngine()=>(
        [this.X*0.01,this.Z*0.01,-this.Y*0.01],[this.Qx,this.Qz,-this.Qy,this.Qw],[this.Sx,this.Sz,this.Sy]);
    /// <summary>形の部分に置き直した時と同じ見た目になる、部品 Transform。初期値の欄は書かない。</summary>
    internal JsonObject ToTransform(){
        var (Position,Rotation,Scale)=this.ToEngine();
        return Transform(Position,Rotation,Scale);
    }
    internal static JsonObject Transform(double[] Position,double[] Rotation,double[] Scale){
        var Members=new JsonObject();
        Members["Position"]=Vector(Position);
        // 長さを 1 にそろえ、向きの符号も決めておく。同じ向きが、いつも同じ文字になる。
        var Length=Math.Sqrt(Rotation.Sum(static Value=>Value*Value));
        if(Length<1e-9){ (Rotation,Length)=([0,0,0,1],1); }
        if(Rotation[3]<0){ Length=-Length; }
        Members["Rotation"]=new JsonObject{ ["R"]=Round(Rotation[0]/Length),["U"]=Round(Rotation[1]/Length),["F"]=Round(Rotation[2]/Length),["W"]=Round(Rotation[3]/Length) };
        Members["Scale"]=Vector([.. Scale.Select(static Value=>{
            // 大きさ 0 の物は、エンジンでは逆行列を作れない。見えないほど小さくする。
            if(Math.Abs(Value)<1e-4){ return 1e-4; }
            return Value;
        })]);
        return Members;
    }
    internal static JsonObject Vector(double[] Value)=>new(){ ["R"]=Round(Value[0]),["U"]=Round(Value[1]),["F"]=Round(Value[2]) };
    internal static JsonNode Round(double Value){
        var Rounded=Math.Round(Value,6,MidpointRounding.AwayFromZero);
        if(Rounded==0){ Rounded=0; }
        return JsonValue.Create(decimal.Parse(Rounded.ToString("0.######",CultureInfo.InvariantCulture),CultureInfo.InvariantCulture));
    }
}
