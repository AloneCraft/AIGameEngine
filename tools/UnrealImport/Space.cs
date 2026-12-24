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
